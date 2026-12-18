// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text.Json;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Headers;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// <c>/ehr</c> and <c>/ehr/{ehr_id}</c> through the real Web composition on the InMemory store (ITS-REST 1.1.0 EHR API,
/// specifications-ITS-REST commit 9d25ea783f790512e05f908ef743626b4f7e8d2c).
/// </summary>
public sealed class EhrEndpointsTests
{
    private const string Created = "2026-03-01T10:00:00.123+00:00";
    private const string CreatedHttpDate = "Sun, 01 Mar 2026 10:00:00 GMT";

    private readonly ManualClock _clock = new(DateTimeOffset.Parse(Created, System.Globalization.CultureInfo.InvariantCulture));

    [Theory]
    [InlineData("/openehr/v1")]
    [InlineData("/tenant/1/openehr/v1")]
    public async Task GivenNoBodyAndNoPrefer_WhenAnEhrIsCreated_Then201WithLocationETagAndLastModifiedAndNoBody(string basePath)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Post, $"{basePath}/ehr");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        string ehrId = response.ETagUid();
        Guid.TryParseExact(ehrId, "D", out _).ShouldBeTrue();
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"{basePath}/ehr/{ehrId}");
        response.Content.Headers.GetValues("Last-Modified").ShouldBe([CreatedHttpDate]);
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        response.Headers.Contains(OpenEhrPrefer.AppliedHeaderName).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenPreferIdentifier_WhenAnEhrIsCreated_ThenTheBodyIsTheEhrIdAsTheSpecIdentifier()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Post, "/openehr/v1/ehr", null, Header("Prefer", "return=identifier"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        (await response.Content.ReadAsStringAsync()).ShouldBe($$"""{"uid":"{{response.ETagUid()}}"}""");
        response.Headers.GetValues(OpenEhrPrefer.AppliedHeaderName).ShouldBe(["return=identifier"]);
    }

    [Fact]
    public async Task GivenPreferMinimal_WhenAnEhrIsCreated_ThenNoBodyAndThePreferenceIsConfirmed()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Post, "/openehr/v1/ehr", null, Header("Prefer", "return=minimal"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        response.Headers.GetValues(OpenEhrPrefer.AppliedHeaderName).ShouldBe(["return=minimal"]);
    }

    [Fact]
    public async Task GivenPreferRepresentation_WhenAnEhrIsCreated_ThenTheBodyIsTheEhrResourceWithoutEhrAccess()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Post, "/openehr/v1/ehr", null, Header("Prefer", "return=representation"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.GetValues(OpenEhrPrefer.AppliedHeaderName).ShouldBe(["return=representation"]);
        using JsonDocument body = await response.ReadJsonAsync();
        AssertEhrResource(body.RootElement, response.ETagUid());
    }

    [Fact]
    public async Task GivenAnEhr_WhenReadById_Then200WithTheEhrResource()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/ehr/{ehrId}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        using JsonDocument body = await response.ReadJsonAsync();
        AssertEhrResource(body.RootElement, ehrId);
    }

    [Fact]
    public async Task GivenAnUpdatedStatus_WhenTheEhrIsRead_ThenItsEhrStatusReferencesTheNewVersion()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        using HttpResponseMessage status = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/ehr/{ehrId}/ehr_status");
        using HttpResponseMessage update = await client.SendJsonAsync(
            HttpMethod.Put, $"/openehr/v1/ehr/{ehrId}/ehr_status", EhrStatuses.Anonymous(), Header("If-Match", $"\"{status.ETagUid()}\""));

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/ehr/{ehrId}");

        update.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        string second = update.ETagUid();
        second.ShouldBe(status.ETagUid()[..^1] + "2");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument body = await response.ReadJsonAsync();
        body.RootElement.GetProperty("ehr_status").GetProperty("id").GetProperty("value").GetString().ShouldBe(second);
    }

    [Fact]
    public async Task GivenAnUnknownEhrId_WhenRead_Then404()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/ehr/{Guid.NewGuid():D}");

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe(OpenEhrProblemResults.EhrNotFoundMessage);
    }

    [Theory]
    [InlineData("GET", "not-a-uuid")]
    [InlineData("PUT", "not-a-uuid")]
    [InlineData("PUT", "7d44b88c41994bad97dcd78268e01398")]
    [InlineData("GET", "{7d44b88c-4199-4bad-97dc-d78268e01398}")]
    [InlineData("GET", " 7d44b88c-4199-4bad-97dc-d78268e01398")]
    [InlineData("PUT", "7d44b88c-4199-4bad-97dc-d78268e01398 ")]
    [InlineData("GET", "\t7d44b88c-4199-4bad-97dc-d78268e01398\n")]
    public async Task GivenAnEhrIdThatIsNotAUuid_WhenAddressed_Then400(string method, string ehrId)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(new HttpMethod(method), $"/openehr/v1/ehr/{Uri.EscapeDataString(ehrId)}");

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe(["ehr_id is not a UUID."]);
    }

    [Fact]
    public async Task GivenAStatusWithASubject_WhenAnEhrIsCreated_ThenItIsFoundBySubject()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage created = await client.SendJsonAsync(HttpMethod.Post, "/openehr/v1/ehr", EhrStatuses.WithSubject("ins01", "examples"));

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, "/openehr/v1/ehr?subject_id=ins01&subject_namespace=examples");

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument body = await response.ReadJsonAsync();
        body.RootElement.GetProperty("ehr_id").GetProperty("value").GetString().ShouldBe(created.ETagUid());
    }

    [Fact]
    public async Task GivenASubjectWithAnEhr_WhenAnotherEhrIsCreatedForIt_Then409()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage first = await client.SendJsonAsync(HttpMethod.Post, "/openehr/v1/ehr", EhrStatuses.WithSubject("ins01"));

        using HttpResponseMessage second = await client.SendJsonAsync(HttpMethod.Post, "/openehr/v1/ehr", EhrStatuses.WithSubject("ins01"));
        using HttpResponseMessage withId = await client.SendJsonAsync(HttpMethod.Put, $"/openehr/v1/ehr/{Guid.NewGuid():D}", EhrStatuses.WithSubject("ins01"));

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await second.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("The EHR_STATUS subject already has an EHR.");
        (await withId.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("The EHR_STATUS subject already has an EHR.");
    }

    [Theory]
    [InlineData("subject_namespace=examples")]
    [InlineData("subject_id=ins01")]
    [InlineData("")]
    [InlineData("subject_id=&subject_namespace=examples")]
    [InlineData("subject_id=ins01&subject_namespace=")]
    [InlineData("subject_id=ins01&subject_id=ins02&subject_namespace=examples")]
    public async Task GivenTheSubjectParametersAreNotBothGivenOnce_WhenAnEhrIsLookedUp_Then400(string query)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/ehr?{query}");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items
            .ShouldBe(["subject_id and subject_namespace are required, each once and not empty."]);
    }

    [Fact]
    public async Task GivenNoEhrForTheSubject_WhenLookedUp_Then404()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        await client.CreateEhrAsync();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, "/openehr/v1/ehr?subject_id=nobody&subject_namespace=examples");

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("No EHR has the given subject.");
    }

    [Theory]
    [InlineData("/openehr/v1")]
    [InlineData("/tenant/1/openehr/v1")]
    public async Task GivenAnEhrId_WhenAnEhrIsCreatedWithIt_Then201AtThatIdAndItIsReadable(string basePath)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        const string EhrId = "7d44b88c-4199-4bad-97dc-d78268e01398";

        using HttpResponseMessage created = await client.SendJsonAsync(HttpMethod.Put, $"{basePath}/ehr/{EhrId}", EhrStatuses.Anonymous(), Header("Prefer", "return=representation"));
        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, $"{basePath}/ehr/{EhrId}");

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        created.ETagUid().ShouldBe(EhrId);
        created.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"{basePath}/ehr/{EhrId}");
        created.Content.Headers.GetValues("Last-Modified").ShouldBe([CreatedHttpDate]);
        using JsonDocument body = await created.ReadJsonAsync();
        AssertEhrResource(body.RootElement, EhrId);
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenATakenEhrId_WhenCreatedAgain_Then409()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string uri = $"/openehr/v1/ehr/{Guid.NewGuid():D}";
        using HttpResponseMessage first = await client.SendJsonAsync(HttpMethod.Put, uri);

        using HttpResponseMessage second = await client.SendJsonAsync(HttpMethod.Put, uri);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await second.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("The EHR id is already used in the tenant.");
    }

    [Fact]
    public async Task GivenTheNilUuid_WhenAnEhrIsCreatedWithIt_Then400()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Put, $"/openehr/v1/ehr/{Guid.Empty:D}");

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe(["The nil UUID is not a valid EHR id."]);
    }

    [Theory]
    [InlineData("POST", "/openehr/v1/ehr")]
    [InlineData("PUT", "/openehr/v1/ehr/7d44b88c-4199-4bad-97dc-d78268e01398")]
    public async Task GivenABodyThatIsNotAnEhrStatus_WhenAnEhrIsCreated_Then400WithThePath(string method, string uri)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(new HttpMethod(method), uri, """{"_type":"COMPOSITION"}""");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items
            .ShouldBe(["The request body is not canonical JSON for a EHR_STATUS (at /_type)."]);
    }

    [Theory]
    [InlineData("POST /ehr")]
    [InlineData("PUT /ehr/{ehr_id}")]
    [InlineData("PUT /ehr/{ehr_id}/ehr_status")]
    [InlineData("POST /ehr/{ehr_id}/contribution")]
    public async Task GivenASuppliedEhrStatusWithoutSubject_WhenWritten_Then400WithTheSubjectError(string route)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response;
        string expectedError;
        switch (route)
        {
            case "POST /ehr":
                response = await client.SendJsonAsync(HttpMethod.Post, $"{SingleTenantBase}/ehr", EhrStatuses.WithoutSubject());
                expectedError = "EHR_STATUS.subject is mandatory.";
                break;

            case "PUT /ehr/{ehr_id}":
                response = await client.SendJsonAsync(
                    HttpMethod.Put, $"{SingleTenantBase}/ehr/{Guid.NewGuid():D}", EhrStatuses.WithoutSubject());
                expectedError = "EHR_STATUS.subject is mandatory.";
                break;

            case "PUT /ehr/{ehr_id}/ehr_status":
            {
                string ehrId = await client.CreateEhrAsync();
                using HttpResponseMessage status = await client.SendJsonAsync(
                    HttpMethod.Get, $"{SingleTenantBase}/ehr/{ehrId}/ehr_status");
                response = await client.SendJsonAsync(
                    HttpMethod.Put,
                    $"{SingleTenantBase}/ehr/{ehrId}/ehr_status",
                    EhrStatuses.WithoutSubject(),
                    Header("If-Match", $"\"{status.ETagUid()}\""));
                expectedError = "EHR_STATUS.subject is mandatory.";
                break;
            }

            case "POST /ehr/{ehr_id}/contribution":
            {
                string ehrId = await client.CreateEhrAsync();
                using HttpResponseMessage status = await client.SendJsonAsync(
                    HttpMethod.Get, $"{SingleTenantBase}/ehr/{ehrId}/ehr_status");
                string statusVersion = status.ETagUid();
                string contribution = Contributions.Body(
                    [Contributions.Update(EhrStatuses.WithoutSubject(), statusVersion)]);
                response = await client.SendJsonAsync(
                    HttpMethod.Post, $"{SingleTenantBase}/ehr/{ehrId}/contribution", contribution);
                expectedError = "versions[0]: EHR_STATUS.subject is mandatory.";
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(route));
        }

        using (response)
        {
            (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
            message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
            errors.ShouldBe([expectedError]);
        }
    }

    // ehr_create and ehr_create_with_id list 201, 400 and 409 (no 422), so content that breaks an RM rule is 400, still
    // with the content message and errors (ehr-validation.openapi.yaml at 9d25ea78).
    public static TheoryData<string, string, string, string[]> CreateWithAnEhrStatusBreakingAnRmRuleCases
    {
        get
        {
            TheoryData<string, string, string, string[]> cases = new();
            foreach ((string method, string uri) in new[] { ("POST", "/openehr/v1/ehr"), ("PUT", "/openehr/v1/ehr/7d44b88c-4199-4bad-97dc-d78268e01398") })
            {
                foreach (object[] row in EhrStatuses.BreakingAnRmRule)
                {
                    cases.Add(method, uri, (string)row[0], (string[])row[1]);
                }
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(CreateWithAnEhrStatusBreakingAnRmRuleCases))]
    public async Task GivenAnEhrStatusThatBreaksAnRmRule_WhenAnEhrIsCreated_Then400WithTheContentErrors(
        string method, string uri, string status, string[] expectedErrors)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(new HttpMethod(method), uri, status);

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.UnprocessableMessage);
        errors.ShouldBe(expectedErrors);
    }

    [Fact]
    public async Task GivenAMalformedAuditHeader_WhenAnEhrIsCreated_Then400AndNoEhrExists()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        const string EhrId = "7d44b88c-4199-4bad-97dc-d78268e01398";

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put, $"/openehr/v1/ehr/{EhrId}", null, Header(OpenEhrAuditHeaders.AuditDetailsHeader, "committer.name=unquoted"));
        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/ehr/{EhrId}");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([OpenEhrAuditHeaders.InvalidAuditDetailsMessage]);
        (await read.ShouldBeOpenEhrErrorAsync(404)).ShouldBe(OpenEhrProblemResults.EhrNotFoundMessage);
    }

    [Fact]
    public async Task GivenAnAcceptWithNeitherJsonNorXml_WhenAnEhrIsRead_Then406()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"/openehr/v1/ehr/{ehrId}", null, Header("Accept", "text/plain"));

        (await response.ShouldBeOpenEhrErrorAsync(406)).ShouldBe("The requested media type is not supported; this resource produces application/json, application/xml.");
    }

    // The spec's EHR schema: system_id, ehr_id, ehr_status (an OBJECT_REF to the latest EHR_STATUS version),
    // ehr_access (omitted: EHR_ACCESS is not implemented) and time_created.
    private static void AssertEhrResource(JsonElement ehr, string ehrId)
    {
        ehr.EnumerateObject().Select(property => property.Name).ShouldBe(["_type", "system_id", "ehr_id", "ehr_status", "time_created"]);
        ehr.GetProperty("_type").GetString().ShouldBe("EHR");
        ehr.GetProperty("system_id").GetProperty("value").GetString().ShouldBe("ignixa-openehr");
        ehr.GetProperty("ehr_id").GetProperty("value").GetString().ShouldBe(ehrId);
        JsonElement status = ehr.GetProperty("ehr_status");
        status.GetProperty("namespace").GetString().ShouldBe("local");
        status.GetProperty("type").GetString().ShouldBe("EHR_STATUS");
        status.GetProperty("id").GetProperty("_type").GetString().ShouldBe("OBJECT_VERSION_ID");
        status.GetProperty("id").GetProperty("value").GetString().ShouldEndWith("::ignixa-openehr::1");
        ehr.GetProperty("time_created").GetProperty("value").GetString().ShouldBe(Created);
    }

    private OpenEhrFactory Factory() => OpenEhrFactory.LocalDemo().WithContainer(_clock.Register);
}
