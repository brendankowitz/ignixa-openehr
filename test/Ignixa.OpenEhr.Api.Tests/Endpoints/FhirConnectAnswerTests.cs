// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.FhirConnect;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// How the FHIR Connect routes answer what the Application returns: the contract's problem table (the openEHR error body,
/// <c>Unprocessable</c> 422 and <c>NotSupported</c> 501 on every operation), and a writer failure, which sends no partial
/// document.
/// </summary>
public sealed class FhirConnectAnswerTests
{
    private static readonly ObjectVersionId VersionUid = ObjectVersionId.Parse("5b1e9a3d-2c4f-4e8a-9b7d-6f0c1e2d3a4b::ignixa-openehr::1");

    public static TheoryData<string, string, int, string> Problems()
    {
        TheoryData<string, string, int, string> data = [];
        foreach (string operation in (string[])["toopenehr", "commit", "tofhir"])
        {
            data.Add(operation, "Invalid", 400, "The request is not valid.");
            data.Add(operation, "EhrNotFound", 404, "The EHR was not found.");
            data.Add(operation, "NotFound", 404, "The EHR has no composition with this uid.");
            data.Add(operation, "NotModifiable", 409, "The EHR is not modifiable, so its compositions cannot be changed.");
            data.Add(operation, "AlreadyExists", 409, "The committed FHIR resource version cannot be replayed.");
            data.Add(operation, "Unprocessable", 422, "The request content is not acceptable openEHR content.");
            data.Add(operation, "NotSupported", 501, "FHIR Connect is not configured for this tenant.");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Problems))]
    public async Task GivenAProblem_WhenAnOperationAnswers_ThenItIsMappedByTheContractTable(string operation, string problem, int status, string message)
    {
        await using OpenEhrFactory factory = Factory(operation, Problem(problem));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, Uri(operation), Body(operation));

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(status)).Message.ShouldBe(message);
    }

    [Theory]
    [InlineData("Invalid", "Fixed invalid sentence.")]
    [InlineData("Unprocessable", "Fixed unprocessable sentence.")]
    public async Task GivenAProblemWithErrors_WhenCommitAnswers_ThenTheErrorsAreListed(string problem, string error)
    {
        await using OpenEhrFactory factory = Factory("commit", Problem(problem));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, Commit(), BloodPressure);

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(problem == "Invalid" ? 400 : 422)).Items.ShouldBe([error]);
    }

    // A view the handlers never make (a fidelity the engine does not define, a Bundle whose entry is not an array) makes the
    // writer throw part-way: the response is the generic 500, never a truncated FHIR document.
    [Theory]
    [InlineData("toopenehr")]
    [InlineData("commit")]
    [InlineData("tofhir")]
    public async Task GivenAViewTheWriterRefuses_WhenAnOperationAnswers_Then500WithoutAPartialDocument(string operation)
    {
        const Fidelity Undefined = (Fidelity)99;
        object view = operation switch
        {
            "commit" => new OpenEhrResult<CommitFhirView>(new CommitFhirView(
                Guid.Parse("4f2a6c4e-6a43-4c7b-a1c4-0b3f2a1d9e10"), VersionUid, new Composition(), CommitFhirOutcome.Created, true, Undefined, [], [])),
            "tofhir" => new OpenEhrResult<ToFhirView>(new ToFhirView(
                new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection", ["entry"] = "not an array" }, Fidelity.Lossless, [])),
            _ => new OpenEhrResult<ToOpenEhrView>(new ToOpenEhrView(null, Undefined, [], [], SourceAdmitted: true)),
        };
        await using OpenEhrFactory factory = Factory(operation, view);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, Uri(operation), Body(operation));

        (await response.ShouldBeOpenEhrErrorAsync(500)).ShouldStartWith("An unexpected error occurred.");
        response.Headers.Location.ShouldBeNull();
    }

    private static OpenEhrFactory Factory(string operation, object response)
    {
        object result = response is OpenEhrProblem problem
            ? operation switch
            {
                "commit" => new OpenEhrResult<CommitFhirView>(problem),
                "tofhir" => new OpenEhrResult<ToFhirView>(problem),
                _ => new OpenEhrResult<ToOpenEhrView>(problem),
            }
            : response;

        return OpenEhrFactory.LocalDemo().WithContainer(builder => CannedMediator.Register(builder, result, new ConcurrentQueue<object>()));
    }

    private static OpenEhrProblem Problem(string kind) => kind switch
    {
        "Invalid" => new OpenEhrProblem.Invalid(["Fixed invalid sentence."]),
        "EhrNotFound" => new OpenEhrProblem.EhrNotFound(Guid.Parse("4f2a6c4e-6a43-4c7b-a1c4-0b3f2a1d9e10")),
        "NotFound" => new OpenEhrProblem.NotFound("The EHR has no composition with this uid."),
        "NotModifiable" => new OpenEhrProblem.NotModifiable(Guid.Parse("4f2a6c4e-6a43-4c7b-a1c4-0b3f2a1d9e10")),
        "AlreadyExists" => new OpenEhrProblem.AlreadyExists("The committed FHIR resource version cannot be replayed."),
        "Unprocessable" => new OpenEhrProblem.Unprocessable(["Fixed unprocessable sentence."]),
        "NotSupported" => new OpenEhrProblem.NotSupported("FHIR Connect is not configured for this tenant."),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static string Uri(string operation) => operation switch
    {
        "commit" => Commit(),
        "tofhir" => ToFhir(),
        _ => ToOpenEhr(),
    };

    private static byte[] Body(string operation) =>
        operation == "tofhir" ? Encoding.UTF8.GetBytes("{\"resourceType\":\"Parameters\"}") : BloodPressure;
}
