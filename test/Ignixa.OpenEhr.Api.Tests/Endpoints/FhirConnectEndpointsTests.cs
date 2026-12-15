// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.FhirConnect;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// <c>$toopenehr</c>, <c>$commit</c> and <c>$tofhir</c> end to end over the real Application, the in-memory store and
/// the vendored blood pressure mappings bootstrapped for tenant 1.
/// </summary>
public sealed class FhirConnectEndpointsTests : IDisposable
{
    private const string ToFhirUidInvalid = "The uid parameter is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID).";

    private readonly FhirConnect _fhirConnect = new();

    [Fact]
    public async Task GivenABloodPressureObservation_WhenConvertedToOpenEhr_Then200WithTheParametersAndNoStore()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, ToOpenEhr(), BloodPressure);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType!.MediaType.ShouldBe(FhirJson);
        response.Content.Headers.ContentType.CharSet.ShouldBe("utf-8");
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        using JsonDocument body = await response.ReadJsonAsync();
        body.RootElement.GetProperty("resourceType").GetString().ShouldBe("Parameters");
        Dictionary<string, JsonElement> parameters = ParametersByName(body);
        parameters.Keys.ShouldContain("composition");
        parameters.Keys.ShouldContain("fidelity");
        parameters["sourceAdmitted"].GetProperty("valueBoolean").GetBoolean().ShouldBeTrue();
        using JsonDocument composition = JsonDocument.Parse(parameters["composition"].GetProperty("valueString").GetString()!);
        composition.RootElement.GetProperty("_type").GetString().ShouldBe("COMPOSITION");
    }

    // The body reaches the Application byte for byte (a byte order mark and formatting included), as R4, with the
    // templateId as given.
    [Theory]
    [InlineData("toopenehr")]
    [InlineData("commit")]
    public async Task GivenASourceBody_WhenPosted_ThenTheApplicationGetsTheRawBytesAsR4AndTheTemplateIdAsGiven(string operation)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        byte[] body = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("  \n"), .. BloodPressure, (byte)'\n'];
        string uri = operation == "commit" ? Commit(templateId: "blood pressure") : ToOpenEhr(templateId: "blood pressure");

        using HttpResponseMessage response = await PostAsync(client, uri, body);

        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldBe(["The templateId is not a template this tenant's FHIR Connect mappings convert to."]);
        object sent = Sent(requests).ShouldHaveSingleItem();
        (ReadOnlyMemory<byte> Body, FhirVersion? Version, string TemplateId, TenantId Tenant) command = sent switch
        {
            ToOpenEhrCommand toOpenEhr => (toOpenEhr.Body, toOpenEhr.FhirVersion, toOpenEhr.TemplateId, toOpenEhr.TenantId),
            CommitFhirCommand commit => (commit.Body, commit.FhirVersion, commit.TemplateId, commit.TenantId),
            _ => throw new InvalidOperationException(sent.GetType().Name),
        };
        command.Body.ToArray().ShouldBe(body);
        command.Version.ShouldBe(FhirVersion.R4);
        command.TemplateId.ShouldBe("blood pressure");
        command.Tenant.ShouldBe(new TenantId(1));
    }

    [Theory]
    [InlineData("application/fhir+json")]
    [InlineData("application/fhir+json; charset=utf-8")]
    [InlineData("application/fhir+json; fhirVersion=4.0")]
    [InlineData("application/fhir+json; fhirVersion=4.0.0")]
    [InlineData("application/fhir+json; fhirVersion=4.0.1")]
    [InlineData("application/fhir+json; fhirVersion=\"4.0\"")]
    [InlineData("application/json")]
    [InlineData("application/json; fhirVersion=4.0")]
    [InlineData("Application/FHIR+JSON; FHIRVERSION=4.0")]
    public async Task GivenAnR4ContentType_WhenConvertedToOpenEhr_Then200(string contentType)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, ToOpenEhr(), BloodPressure, contentType);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    // Another FHIR release is refused with a fixed message that never echoes the value, before anything is read or sent.
    [Theory]
    [InlineData("toopenehr", "application/fhir+json; fhirVersion=5.0")]
    [InlineData("toopenehr", "application/fhir+json; fhirVersion=Zq7Secret")]
    [InlineData("toopenehr", "application/json; fhirVersion=3.0")]
    [InlineData("toopenehr", "application/fhir+json; fhirVersion=4.0.2")]
    [InlineData("toopenehr", "application/fhir+json; fhirVersion=")]
    [InlineData("toopenehr", "application/fhir+json; fhirVersion=4.0; fhirVersion=5.0")]
    [InlineData("commit", "application/fhir+json; fhirVersion=4.3")]
    [InlineData("tofhir", "application/fhir+json; fhirVersion=5.0")]
    [InlineData("tofhir", "application/json; fhirVersion=Zq7Secret")]
    public async Task GivenAnotherFhirVersion_WhenPosted_Then415WithAFixedMessage(string operation, string contentType)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        string uri = operation switch { "commit" => Commit(), "tofhir" => ToFhir(), _ => ToOpenEhr() };

        using HttpResponseMessage response = await PostAsync(client, uri, BloodPressure, contentType);

        (await response.ShouldBeOpenEhrErrorAsync(415)).ShouldBe(
            "The request content type names a FHIR version this server does not accept; only FHIR R4 (fhirVersion 4.0) is accepted.");
        Sent(requests).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("toopenehr", "text/plain")]
    [InlineData("commit", "application/xml")]
    [InlineData("tofhir", "application/fhir+xml")]
    public async Task GivenANonJsonContentType_WhenPosted_Then415(string operation, string contentType)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string uri = operation switch { "commit" => Commit(), "tofhir" => ToFhir(), _ => ToOpenEhr() };

        using HttpResponseMessage response = await PostAsync(client, uri, BloodPressure, contentType);

        (await response.ShouldBeOpenEhrErrorAsync(415)).ShouldBe(
            "The request content type is not supported; this resource consumes application/fhir+json, application/json.");
    }

    [Fact]
    public async Task GivenAnAcceptThatExcludesFhirJson_WhenConvertedToOpenEhr_Then406()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, ToOpenEhr(), BloodPressure, FhirJson, ("Accept", "application/xml"));

        await response.ShouldBeOpenEhrErrorAsync(406);
    }

    [Fact]
    public async Task GivenNoTemplateId_WhenConvertedToOpenEhr_Then400FromTheApplication()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, ToOpenEhr(templateId: null), BloodPressure);

        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldBe(["The templateId parameter is required."]);
    }

    [Theory]
    [InlineData("toopenehr")]
    [InlineData("commit")]
    public async Task GivenARepeatedTemplateId_WhenPosted_Then400AndNothingIsSent(string operation)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        string uri = (operation == "commit" ? Commit() : ToOpenEhr()) + "&templateId=Other";

        using HttpResponseMessage response = await PostAsync(client, uri, BloodPressure);

        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldBe(["The templateId parameter must be given at most once."]);
        Sent(requests).ShouldBeEmpty();
    }

    // Tenant 2 is served but has no FHIR Connect engine.
    [Theory]
    [InlineData("toopenehr")]
    [InlineData("commit")]
    [InlineData("tofhir")]
    public async Task GivenATenantWithoutAnEngine_WhenAnOperationIsPosted_Then501(string operation)
    {
        await using OpenEhrFactory factory = Factory()
            .WithSetting("OpenEhr:Tenancy:Mode", "MultiTenant")
            .WithSetting("OpenEhr:Tenancy:Tenants:1:TenantId", "2");
        using HttpClient client = factory.CreateClient();
        (string uri, byte[] body) = operation switch
        {
            "commit" => (Commit(tenant: 2), BloodPressure),
            "tofhir" => (ToFhir(tenant: 2), Parameters(("composition", ValueString("{}")))),
            _ => (ToOpenEhr(tenant: 2), BloodPressure),
        };

        using HttpResponseMessage response = await PostAsync(client, uri, body);

        (await response.ShouldBeOpenEhrErrorAsync(501)).ShouldBe("FHIR Connect is not configured for this tenant.");
    }

    [Fact]
    public async Task GivenANewSource_WhenCommittedTwice_Then201WithItsLocationThen200Replayed()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage created = await PostAsync(client, Commit(), BloodPressure);
        using HttpResponseMessage replayed = await PostAsync(client, Commit(), BloodPressure);

        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        created.Content.Headers.ContentType!.MediaType.ShouldBe(FhirJson);
        created.Headers.CacheControl!.NoStore.ShouldBeTrue();
        using JsonDocument createdBody = await created.ReadJsonAsync();
        Dictionary<string, JsonElement> first = ParametersByName(createdBody);
        first["status"].GetProperty("valueCode").GetString().ShouldBe("created");
        string ehrId = first["ehr_id"].GetProperty("valueString").GetString()!;
        string versionUid = first["composition_uid"].GetProperty("valueString").GetString()!;
        created.Headers.Location!.OriginalString.ShouldBe($"/tenant/1/openehr/v1/ehr/{ehrId}/composition/{versionUid}");

        replayed.StatusCode.ShouldBe(HttpStatusCode.OK);
        replayed.Headers.Location.ShouldBeNull();
        using JsonDocument replayedBody = await replayed.ReadJsonAsync();
        Dictionary<string, JsonElement> second = ParametersByName(replayedBody);
        second["status"].GetProperty("valueCode").GetString().ShouldBe("replayed");
        second["composition_uid"].GetProperty("valueString").GetString().ShouldBe(versionUid);

        using HttpResponseMessage stored = await client.GetAsync(created.Headers.Location);
        stored.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // The contract's Unprocessable is 422 on these routes, never the 400 some openEHR routes answer.
    [Fact]
    public async Task GivenASourceWithoutAPatient_WhenCommitted_Then422()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string withoutSubject = BloodPressureObservation.Replace("\"subject\":{\"reference\":\"Patient/p1\"},", string.Empty, StringComparison.Ordinal);

        using HttpResponseMessage response = await PostAsync(client, Commit(), Encoding.UTF8.GetBytes(withoutSubject));

        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(422);
        errors.ShouldContain("The FHIR source names no Patient subject.");
    }

    [Fact]
    public async Task GivenACommittedComposition_WhenConvertedToFhirByEhrIdAndUid_Then200WithACollectionBundle()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage created = await PostAsync(client, Commit(), BloodPressure);
        using JsonDocument createdBody = await created.ReadJsonAsync();
        Dictionary<string, JsonElement> committed = ParametersByName(createdBody);

        using HttpResponseMessage response = await PostAsync(
            client,
            ToFhir(),
            Parameters(
                ("ehr_id", ValueString(committed["ehr_id"].GetProperty("valueString").GetString()!)),
                ("uid", ValueString(committed["composition_uid"].GetProperty("valueString").GetString()!))));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType!.MediaType.ShouldBe(FhirJson);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        using JsonDocument bundle = await response.ReadJsonAsync();
        bundle.RootElement.GetProperty("resourceType").GetString().ShouldBe("Bundle");
        bundle.RootElement.GetProperty("type").GetString().ShouldBe("collection");
        bundle.RootElement.GetProperty("entry").EnumerateArray()
            .ShouldContain(entry => entry.GetProperty("resource").GetProperty("resourceType").GetString() == "Observation");
    }

    [Fact]
    public async Task GivenAnInlineComposition_WhenConvertedToFhir_Then200WithACollectionBundle()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage converted = await PostAsync(client, ToOpenEhr(), BloodPressure);
        using JsonDocument convertedBody = await converted.ReadJsonAsync();
        string composition = ParametersByName(convertedBody)["composition"].GetProperty("valueString").GetString()!;

        using HttpResponseMessage response = await PostAsync(client, ToFhir(), Parameters(("composition", ValueString(composition))), "application/json");

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        using JsonDocument bundle = await response.ReadJsonAsync();
        bundle.RootElement.GetProperty("resourceType").GetString().ShouldBe("Bundle");
    }

    [Fact]
    public async Task GivenTheParameters_WhenConvertedToFhir_ThenTheQueryCarriesEachParameter()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        const string EhrId = "4f2a6c4e-6a43-4c7b-a1c4-0b3f2a1d9e10";
        const string Uid = "5b1e9a3d-2c4f-4e8a-9b7d-6f0c1e2d3a4b::ignixa-openehr::1";

        using HttpResponseMessage response = await PostAsync(
            client,
            ToFhir(),
            Parameters(("composition", ValueString("{\"_type\":\"COMPOSITION\"}")), ("ehr_id", ValueString(EhrId)), ("uid", ValueString(Uid)), ("patient", "\"resource\":{\"resourceType\":\"Patient\"}")));

        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldBe(["The patient parameter is not supported."]);
        Sent(requests).ShouldHaveSingleItem().ShouldBe(
            new ToFhirQuery(new TenantId(1), "{\"_type\":\"COMPOSITION\"}", Guid.Parse(EhrId), Uid, PatientSupplied: true));
    }

    [Fact]
    public async Task GivenNoParameters_WhenConvertedToFhir_ThenTheQueryHasNoneAndTheApplicationAsksForASource()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, ToFhir(), Encoding.UTF8.GetBytes("{\"resourceType\":\"Parameters\"}"));

        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldBe(["Give either the composition parameter, or both the ehr_id and uid parameters."]);
        Sent(requests).ShouldHaveSingleItem().ShouldBe(new ToFhirQuery(new TenantId(1), null, null, null, PatientSupplied: false));
    }

    // Each refusal is a fixed sentence: a known parameter is named, an unknown one and every value are not.
    [Theory]
    [InlineData("{\"resourceType\":\"Parameters\",", "The request body is not valid JSON.")]
    [InlineData("{\"resourceType\":\"Parameters\",\"resourceType\":\"Parameters\"}", "The request body is not valid JSON.")]
    [InlineData("[]", "The request body is not a FHIR Parameters resource.")]
    [InlineData("{\"resourceType\":\"Zq7Secret\"}", "The request body is not a FHIR Parameters resource.")]
    [InlineData("{\"parameter\":[]}", "The request body is not a FHIR Parameters resource.")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":{}}", "The request body is not a FHIR Parameters resource.")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[\"composition\"]}", "The request body is not a FHIR Parameters resource.")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"valueString\":\"x\"}]}", "The request body is not a FHIR Parameters resource.")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"Zq7Secret\",\"valueString\":\"x\"}]}", "The Parameters resource has an unknown parameter.")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"Composition\",\"valueString\":\"x\"}]}", "The Parameters resource has an unknown parameter.")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"composition\",\"valueString\":\"x\"},{\"name\":\"composition\",\"valueString\":\"y\"}]}", "The composition parameter is repeated.")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"patient\"},{\"name\":\"patient\"}]}", "The patient parameter is repeated.")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"composition\",\"valueInteger\":5}]}", "The composition parameter must have a valueString.")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"ehr_id\",\"valueString\":5}]}", "The ehr_id parameter must have a valueString.")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"ehr_id\",\"valueString\":\"Zq7Secret\"}]}", "ehr_id is not a UUID.")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"ehr_id\",\"valueString\":\"{4f2a6c4e-6a43-4c7b-a1c4-0b3f2a1d9e10}\"}]}", "ehr_id is not a UUID.")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"uid\",\"valueString\":\"Zq7Secret\"}]}", ToFhirUidInvalid)]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"uid\",\"valueString\":\" 5b1e9a3d-2c4f-4e8a-9b7d-6f0c1e2d3a4b\"}]}", ToFhirUidInvalid)]
    public async Task GivenAMalformedParametersBody_WhenConvertedToFhir_Then400WithAFixedSentenceAndNothingIsSent(string body, string expected)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, ToFhir(), Encoding.UTF8.GetBytes(body));

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe("The request is not valid.");
        errors.ShouldBe([expected]);
        Sent(requests).ShouldBeEmpty();
    }

    // Text that is not valid Unicode (a lone surrogate escape, or a byte that is not UTF-8, written here as <FF>) is read
    // lazily, when a value is decoded: wherever it is, it is the fixed 400, never a 500, and nothing is sent.
    [Theory]
    [InlineData("{\"resourceType\":\"Param\\uD800\"}")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"\\uD800\",\"valueString\":\"x\"}]}")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"composition\",\"valueString\":\"{\\uDC00}\"}]}")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"ehr_id\",\"valueString\":\"\\uD800\"}]}")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"uid\",\"valueString\":\"a\\uD800::b\"}]}")]
    [InlineData("{\"resourceType\":\"Param<FF>\"}")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"<FF>\",\"valueString\":\"x\"}]}")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"composition\",\"valueString\":\"{<FF>}\"}]}")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"ehr_id\",\"valueString\":\"<FF>\"}]}")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"name\":\"uid\",\"valueString\":\"a<FF>::b\"}]}")]
    [InlineData("{\"\\uD800\":1,\"resourceType\":\"Parameters\"}")]
    [InlineData("{\"resourceType\":\"Parameters\",\"\\uD800\":1,\"\\uDBFF\":2}")]
    [InlineData("{\"resourceType\":\"Parameters\",\"parameter\":[{\"\\uD800\":1,\"name\":\"composition\",\"valueString\":\"x\"}]}")]
    public async Task GivenParameterTextThatIsNotValidUnicode_WhenConvertedToFhir_Then400WithAFixedSentence(string body)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        byte[][] parts = [.. body.Split("<FF>").Select(Encoding.UTF8.GetBytes)];
        byte[] bytes = [.. parts.SelectMany((part, index) => index == 0 ? part : [0xFF, .. part])];

        using HttpResponseMessage response = await PostAsync(client, ToFhir(), bytes);

        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldBe(["The request body has text that is not valid Unicode."]);
        Sent(requests).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnEhrIdThatIsNotAnEhr_WhenConvertedToFhir_Then404()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(
            client,
            ToFhir(),
            Parameters(("ehr_id", ValueString("4f2a6c4e-6a43-4c7b-a1c4-0b3f2a1d9e10")), ("uid", ValueString("5b1e9a3d-2c4f-4e8a-9b7d-6f0c1e2d3a4b"))));

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR was not found.");
    }

    // The server is R4-only, and $tofhir's body is a FHIR Parameters resource: an R4 assertion reaches the Application.
    [Theory]
    [InlineData("application/fhir+json; fhirVersion=4.0")]
    [InlineData("application/json; fhirVersion=4.0.1")]
    public async Task GivenAnR4ContentType_WhenParametersAreConvertedToFhir_ThenTheyReachTheApplication(string contentType)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(
            client, ToFhir(), Encoding.UTF8.GetBytes("{\"resourceType\":\"Parameters\"}"), contentType);

        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldBe(["Give either the composition parameter, or both the ehr_id and uid parameters."]);
    }

    // The routes are tenant-qualified only, also in single-tenant mode.
    [Theory]
    [InlineData("/fhir-connect/$toopenehr?templateId=Blood%20Pressure")]
    [InlineData("/openehr/v1/fhir-connect/$toopenehr?templateId=Blood%20Pressure")]
    [InlineData("/tenant/0/fhir-connect/$toopenehr?templateId=Blood%20Pressure")]
    [InlineData("/tenant/01/fhir-connect/$toopenehr?templateId=Blood%20Pressure")]
    public async Task GivenARouteThatIsNotTenantQualified_WhenPosted_Then404(string uri)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, uri, BloodPressure);

        await response.ShouldBeOpenEhrErrorAsync(404);
    }

    public void Dispose() => _fhirConnect.Dispose();

    private static Dictionary<string, JsonElement> ParametersByName(JsonDocument parameters) =>
        parameters.RootElement.GetProperty("parameter").EnumerateArray()
            .ToDictionary(parameter => parameter.GetProperty("name").GetString()!, parameter => parameter.Clone());

    private OpenEhrFactory Factory() => _fhirConnect.Configure(OpenEhrFactory.LocalDemo(), 1);
}
