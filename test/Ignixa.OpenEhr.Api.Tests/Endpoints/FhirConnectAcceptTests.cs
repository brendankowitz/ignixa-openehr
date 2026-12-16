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
using Ignixa.OpenEhr.Serialization;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.FhirConnect;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// FHIR R4 treats <c>application/json</c> as a JSON format: a client whose <c>Accept</c> allows
/// <c>application/fhir+json</c> (no <c>Accept</c> and <c>*/*</c> included) gets it, one that allows only
/// <c>application/json</c> gets the same bytes as <c>application/json</c>, and anything else is 406.
/// </summary>
public sealed class FhirConnectAcceptTests
{
    private const string FhirJsonContentType = "application/fhir+json; charset=utf-8";
    private const string JsonContentType = "application/json; charset=utf-8";

    public static TheoryData<string, string?, string> Answers()
    {
        TheoryData<string, string?, string> data = [];
        foreach (string operation in (string[])["toopenehr", "commit", "tofhir"])
        {
            data.Add(operation, null, FhirJsonContentType);
            data.Add(operation, "*/*", FhirJsonContentType);
            data.Add(operation, "application/*", FhirJsonContentType);
            data.Add(operation, "application/fhir+json", FhirJsonContentType);
            data.Add(operation, "application/json, application/fhir+json", FhirJsonContentType);
            data.Add(operation, "application/json;q=0.9, application/fhir+json;q=0.1", FhirJsonContentType);
            data.Add(operation, "application/json", JsonContentType);
            data.Add(operation, "application/json, application/fhir+json;q=0", JsonContentType);
            data.Add(operation, "text/html, application/json;q=0.5", JsonContentType);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task GivenAnAccept_WhenAnOperationAnswers_ThenItsMediaTypeIsChosenAndTheBytesAreTheSame(
        string operation, string? accept, string expectedContentType)
    {
        await using OpenEhrFactory factory = Factory(operation);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage baseline = await PostAsync(client, Uri(operation), Body(operation));
        using HttpResponseMessage response = accept is null
            ? await PostAsync(client, Uri(operation), Body(operation))
            : await PostAsync(client, Uri(operation), Body(operation), FhirJson, ("Accept", accept));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType!.ToString().ShouldBe(expectedContentType);
        baseline.Content.Headers.ContentType!.ToString().ShouldBe(FhirJsonContentType);
        (await response.Content.ReadAsByteArrayAsync()).ShouldBe(await baseline.Content.ReadAsByteArrayAsync());
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    [Theory]
    [InlineData("toopenehr", "application/xml")]
    [InlineData("commit", "text/html")]
    [InlineData("tofhir", "application/fhir+json;q=0, application/json;q=0")]
    [InlineData("tofhir", "application/fhir+xml")]
    public async Task GivenAnAcceptOfNeitherJsonFormat_WhenAnOperationIsPosted_Then406NamingBoth(string operation, string accept)
    {
        await using OpenEhrFactory factory = Factory(operation);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, Uri(operation), Body(operation), FhirJson, ("Accept", accept));

        (await response.ShouldBeOpenEhrErrorAsync(406)).ShouldBe(
            "The requested media type is not supported; this resource produces application/fhir+json, application/json.");
    }

    // The content type's fhirVersion is read from the request as before, whichever format is answered.
    [Fact]
    public async Task GivenOnlyApplicationJsonAcceptedAndAnotherFhirVersion_WhenConvertedToOpenEhr_Then415()
    {
        await using OpenEhrFactory factory = Factory("toopenehr");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(
            client, ToOpenEhr(), BloodPressure, "application/json; fhirVersion=5.0", ("Accept", "application/json"));

        await response.ShouldBeOpenEhrErrorAsync(415);
    }

    // Each operation answers a fixed view, so two answers can be compared byte for byte.
    private static OpenEhrFactory Factory(string operation)
    {
        object result = operation switch
        {
            "commit" => new OpenEhrResult<CommitFhirView>(new CommitFhirView(
                Guid.Parse("4f2a6c4e-6a43-4c7b-a1c4-0b3f2a1d9e10"),
                ObjectVersionId.Parse("5b1e9a3d-2c4f-4e8a-9b7d-6f0c1e2d3a4b::ignixa-openehr::2"),
                OpenEhrJson.Deserialize<Composition>(Encoding.UTF8.GetBytes(Compositions.Evaluation)),
                CommitFhirOutcome.Updated,
                ReceiptRecorded: true,
                Fidelity.Lossless,
                [],
                [])),
            "tofhir" => new OpenEhrResult<ToFhirView>(new ToFhirView(
                new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection", ["entry"] = new JsonArray() }, Fidelity.Lossless, [])),
            _ => new OpenEhrResult<ToOpenEhrView>(new ToOpenEhrView(null, Fidelity.Unmapped, [], ["A fixed warning."], SourceAdmitted: false)),
        };

        return OpenEhrFactory.LocalDemo().WithContainer(builder => CannedMediator.Register(builder, result, new ConcurrentQueue<object>()));
    }

    private static string Uri(string operation) => operation switch
    {
        "commit" => Commit(),
        "tofhir" => ToFhir(),
        _ => ToOpenEhr(),
    };

    private static byte[] Body(string operation) =>
        operation == "tofhir" ? Encoding.UTF8.GetBytes("{\"resourceType\":\"Parameters\"}") : BloodPressure;
}
