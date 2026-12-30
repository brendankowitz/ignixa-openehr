// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Application.Compositions;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// <c>/ehr/{ehr_id}/composition</c> and <c>/ehr/{ehr_id}/versioned_composition</c> through the real Web composition on the
/// InMemory store, with the vendored CNF minimal evaluation template and compositions that conform to it (ITS-REST 1.1.0
/// EHR API, specifications-ITS-REST commit 9d25ea783f790512e05f908ef743626b4f7e8d2c).
/// </summary>
public sealed class CompositionEndpointsTests
{
    private const string Base = SingleTenantBase;
    private const string FirstCommit = "2026-03-01T10:00:00.123+00:00";
    private const string FirstCommitHttpDate = "Sun, 01 Mar 2026 10:00:00 GMT";
    private const string SecondCommit = "2026-03-02T11:30:00.456+00:00";
    private const string SecondCommitHttpDate = "Mon, 02 Mar 2026 11:30:00 GMT";
    private const string ThirdCommit = "2026-03-03T08:15:00.789+00:00";
    private const string MalformedUidBasedId = "uid_based_id is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID).";

    // The RM validator's errors for a COMPOSITION with only its _type and archetype_node_id.
    private static readonly string[] MissingCompositionAttributes =
    [
        "/name: Mandatory attribute 'name' of COMPOSITION is missing.",
        "/language: Mandatory attribute 'language' of COMPOSITION is missing.",
        "/territory: Mandatory attribute 'territory' of COMPOSITION is missing.",
        "/category: Mandatory attribute 'category' of COMPOSITION is missing.",
        "/composer: Mandatory attribute 'composer' of COMPOSITION is missing.",
    ];

    private readonly ManualClock _clock = new(At(FirstCommit));

    [Theory]
    [InlineData(null, null)]
    [InlineData("candidate", "candidate")]
    [InlineData("../candidate", null)]
    public async Task GivenInvalidTemplateSelectorHeaders_WhenFlatCompositionIsPosted_ThenTheRequestIsRejectedWithoutEcho(
        string? canonical, string? alias)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client, Base);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Base}/ehr/{ehrId}/composition?templateId=candidate")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/openehr.wt.flat+json"),
        };
        if (canonical is not null)
        {
            request.Headers.Add("openehr-template-id", canonical);
        }

        if (alias is not null)
        {
            request.Headers.Add("openEHR-TEMPLATE_ID", alias);
        }

        using HttpResponseMessage response = await client.SendAsync(request);
        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);

        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        string error = errors.ShouldHaveSingleItem();
        error.ShouldContain("openehr-template-id");
        error.ShouldNotContain("candidate");
    }

    [Fact]
    public async Task GivenACommittedComposition_WhenReadAsFlat_ThenTheResponseUsesFlatAndTheStoredVersionHeaders()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client, Base);
        string uid = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation, basePath: Base);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{uid}", null, Header("Accept", "application/openehr.wt.flat+json"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/openehr.wt.flat+json");
        response.ETagUid().ShouldBe(uid);
        response.Headers.Vary.ShouldContain("Accept");
    }

    [Theory]
    [InlineData("application/openehr.wt.flat+json", "application/json")]
    [InlineData("application/openehr.wt.structured+json", "application/xml")]
    public async Task GivenAWebTemplateWithWarnings_WhenReadingComposition_ThenOnlySimplifiedRepresentationsReportThem(
        string simplifiedMediaType, string canonicalMediaType)
    {
        const string warningHeader = "OpenEhr-Sdt-Warnings";
        const string duplicateBinding = """
            <term_bindings terminology="SNOMED-CT">
              <items code="at0000"><value><terminology_id><value>SNOMED-CT</value></terminology_id><code_string>12345</code_string></value></items>
              <items code="at0000"><value><terminology_id><value>SNOMED-CT</value></terminology_id><code_string>67890</code_string></value></items>
            </term_bindings>
            """;
        string opt = Templates.Text(Evaluation)
            .Replace("</definition>", duplicateBinding + "</definition>", StringComparison.Ordinal);
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage upload = await client.UploadAsync(Base, Encoding.UTF8.GetBytes(opt));
        upload.StatusCode.ShouldBe(HttpStatusCode.Created, await upload.Content.ReadAsStringAsync());
        string ehrId = await client.CreateEhrAsync(Base);
        string uid = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation, basePath: Base);
        string path = $"{Base}/ehr/{ehrId}/composition";

        using HttpResponseMessage simplified = await client.SendJsonAsync(
            HttpMethod.Get, $"{path}/{uid}", null, Header("Accept", simplifiedMediaType));
        using HttpResponseMessage canonical = await client.SendJsonAsync(
            HttpMethod.Get, $"{path}/{uid}", null, Header("Accept", canonicalMediaType));
        using HttpResponseMessage deletion = await client.SendJsonAsync(HttpMethod.Delete, $"{path}/{uid}");
        using HttpResponseMessage deleted = await client.SendJsonAsync(
            HttpMethod.Get, $"{path}/{ObjectIdOf(uid)}", null, Header("Accept", simplifiedMediaType));

        simplified.StatusCode.ShouldBe(HttpStatusCode.OK, await simplified.Content.ReadAsStringAsync());
        simplified.Headers.TryGetValues(warningHeader, out IEnumerable<string>? warnings).ShouldBeTrue();
        warnings.ShouldBe(["duplicate-term-binding=1"]);
        canonical.StatusCode.ShouldBe(HttpStatusCode.OK, await canonical.Content.ReadAsStringAsync());
        canonical.Headers.Contains(warningHeader).ShouldBeFalse();
        deletion.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        deleted.Headers.Contains(warningHeader).ShouldBeFalse();
    }

    [Theory]
    [InlineData("application/openehr.wt.flat+json", "application/openehr.wt.structured+json", "openehr-template-id")]
    [InlineData("application/openehr.wt.structured+json", "application/openehr.wt.flat+json", "openEHR-TEMPLATE_ID")]
    public async Task GivenASimplifiedComposition_WhenCreatedThenUpdated_ThenWritesHonorIndependentAcceptAndVersionHeaders(
        string inputMediaType, string outputMediaType, string templateHeader)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client, Base);
        string original = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation, basePath: Base);
        string path = $"{Base}/ehr/{ehrId}/composition";
        using HttpResponseMessage read = await client.SendJsonAsync(
            HttpMethod.Get, $"{path}/{original}", null, Header("Accept", inputMediaType));
        read.StatusCode.ShouldBe(HttpStatusCode.OK, await read.Content.ReadAsStringAsync());
        string simplified = await read.Content.ReadAsStringAsync();

        using var createRequest = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(simplified, Encoding.UTF8, inputMediaType),
        };
        createRequest.Headers.Add(templateHeader, Templates.MinimalEvaluationId);
        createRequest.Headers.Add("Accept", outputMediaType);
        createRequest.Headers.Add("Prefer", "return=representation");
        using HttpResponseMessage created = await client.SendAsync(createRequest);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        created.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(outputMediaType);
        string first = created.ETagUid();
        first.ShouldNotBe(original);
        created.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"{path}/{first}");

        using var updateRequest = new HttpRequestMessage(HttpMethod.Put, $"{path}/{ObjectIdOf(first)}")
        {
            Content = new StringContent(await created.Content.ReadAsStringAsync(), Encoding.UTF8, outputMediaType),
        };
        updateRequest.Headers.Add(templateHeader, Templates.MinimalEvaluationId);
        updateRequest.Headers.Add("Accept", "application/json");
        updateRequest.Headers.Add("Prefer", "return=representation");
        updateRequest.Headers.Add("If-Match", $"\"{first}\"");
        using HttpResponseMessage updated = await client.SendAsync(updateRequest);

        updated.StatusCode.ShouldBe(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync());
        updated.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        string second = updated.ETagUid();
        second.ShouldBe($"{ObjectIdOf(first)}::ignixa-openehr::2");
        using JsonDocument document = await updated.ReadJsonAsync();
        document.RootElement.GetProperty("uid").GetProperty("value").GetString().ShouldBe(second);
    }

    [Theory]
    [InlineData("return=minimal", HttpStatusCode.Created)]
    [InlineData("return=representation", HttpStatusCode.NotAcceptable)]
    public async Task GivenSimplifiedOnlyAccept_WhenPostingCanonicalComposition_ThenOnlyMinimalCanCommit(
        string prefer, HttpStatusCode expected)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client, Base);
        requests.Clear();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Post, $"{Base}/ehr/{ehrId}/composition", Compositions.Evaluation,
            Header("Prefer", prefer), Header("Accept", "application/openehr.wt.structured+json"));

        response.StatusCode.ShouldBe(expected);
        if (expected == HttpStatusCode.NotAcceptable)
        {
            requests.ShouldBeEmpty();
            response.Headers.Location.ShouldBeNull();
            response.Headers.ETag.ShouldBeNull();
        }
        else
        {
            (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task GivenSimplifiedOnlyAccept_WhenUpdatingCanonicalComposition_Then406BeforeDispatch()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client, Base);
        string uid = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation, basePath: Base);
        requests.Clear();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(uid)}", Compositions.Evaluation,
            Header("If-Match", $"\"{uid}\""), Header("Prefer", "return=representation"),
            Header("Accept", "application/openehr.wt.flat+json"));

        response.StatusCode.ShouldBe(HttpStatusCode.NotAcceptable);
        requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/openehr/v1")]
    [InlineData("/tenant/1/openehr/v1")]
    public async Task GivenAConformingComposition_WhenCreatedWithoutPrefer_Then201WithTheVersionHeadersAndNoBody(string basePath)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client, basePath);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Post, $"{basePath}/ehr/{ehrId}/composition", Compositions.Evaluation);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        string versionUid = response.ETagUid();
        versionUid.ShouldEndWith("::ignixa-openehr::1");
        Guid.TryParseExact(ObjectIdOf(versionUid), "D", out _).ShouldBeTrue();
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"{basePath}/ehr/{ehrId}/composition/{versionUid}");
        response.Content.Headers.GetValues("Last-Modified").ShouldBe([FirstCommitHttpDate]);
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        response.Headers.Contains(OpenEhrPrefer.AppliedHeaderName).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenPreferIdentifier_WhenACompositionIsCreated_ThenTheBodyIsTheVersionUid()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Post, $"{Base}/ehr/{ehrId}/composition", Compositions.Evaluation, Header("Prefer", "return=identifier"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.Content.ReadAsStringAsync()).ShouldBe($$"""{"uid":"{{response.ETagUid()}}"}""");
        response.Headers.GetValues(OpenEhrPrefer.AppliedHeaderName).ShouldBe(["return=identifier"]);
    }

    [Fact]
    public async Task GivenPreferRepresentation_WhenACompositionIsCreated_ThenTheBodyIsTheCommittedComposition()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Post, $"{Base}/ehr/{ehrId}/composition", Compositions.Evaluation, Header("Prefer", "return=representation"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.GetValues(OpenEhrPrefer.AppliedHeaderName).ShouldBe(["return=representation"]);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        using JsonDocument body = await response.ReadJsonAsync();
        body.RootElement.GetProperty("_type").GetString().ShouldBe("COMPOSITION");
        body.RootElement.GetProperty("uid").GetProperty("value").GetString().ShouldBe(response.ETagUid());
        body.RootElement.GetProperty("name").GetProperty("value").GetString().ShouldBe("C_Minimal");
    }

    [Fact]
    public async Task GivenAnUnknownEhr_WhenACompositionIsCreated_Then404()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Post, $"{Base}/ehr/{Guid.NewGuid():D}/composition", Compositions.Evaluation);

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe(OpenEhrProblemResults.EhrNotFoundMessage);
    }

    [Fact]
    public async Task GivenATemplateTheTenantHasNot_WhenACompositionIsCreated_Then422()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Post, $"{Base}/ehr/{ehrId}/composition", Compositions.Evaluation);

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(422);
        message.ShouldBe(OpenEhrProblemResults.UnprocessableMessage);
        errors.ShouldBe(["/archetype_details/template_id: The composition's template is not known."]);
    }

    [Fact]
    public async Task GivenACompositionThatBreaksAnRmRule_WhenCreated_Then422()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Post, $"{Base}/ehr/{ehrId}/composition", """{"_type":"COMPOSITION","archetype_node_id":"openEHR-EHR-COMPOSITION.minimal.v1"}""");

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(422);
        message.ShouldBe(OpenEhrProblemResults.UnprocessableMessage);
        errors.ShouldBe(MissingCompositionAttributes);
    }

    [Theory]
    [InlineData("""{"_type":"EHR_STATUS"}""", "The request body is not canonical JSON for a COMPOSITION (at /_type).")]
    [InlineData("", "The request body is not canonical JSON for a COMPOSITION (at /).")]
    public async Task GivenABodyThatIsNotAComposition_WhenCreated_Then400(string body, string error)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Post, $"{Base}/ehr/{ehrId}/composition", body);

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([error]);
    }

    [Fact]
    public async Task GivenAMalformedAuditHeader_WhenACompositionIsCreated_Then400()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Post, $"{Base}/ehr/{ehrId}/composition", Compositions.Evaluation, Header(OpenEhrAuditHeaders.AuditDetailsHeader, "unknown.key=\"x\""));

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([OpenEhrAuditHeaders.InvalidAuditDetailsMessage]);
    }

    [Fact]
    public async Task GivenAnEhrThatIsNotModifiable_WhenACompositionIsCreatedUpdatedOrDeleted_Then409()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        string status = await StatusVersionAsync(client, ehrId);
        using HttpResponseMessage locked = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/ehr_status", EhrStatuses.Anonymous(isModifiable: false), Header("If-Match", $"\"{status}\""));

        using HttpResponseMessage create = await client.SendJsonAsync(HttpMethod.Post, $"{Base}/ehr/{ehrId}/composition", Compositions.Evaluation);
        using HttpResponseMessage update = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}", Compositions.EvaluationRevised, Header("If-Match", $"\"{first}\""));
        using HttpResponseMessage delete = await client.SendJsonAsync(HttpMethod.Delete, $"{Base}/ehr/{ehrId}/composition/{first}");

        locked.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        foreach (HttpResponseMessage response in new[] { create, update, delete })
        {
            (await response.ShouldBeOpenEhrErrorAsync(409)).ShouldBe(OpenEhrProblemResults.NotModifiableMessage);
            response.Headers.ETag.ShouldBeNull();
        }
    }

    [Fact]
    public async Task GivenAComposition_WhenReadByVersionUidOrObjectUid_Then200WithTheVersionHeaders()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);

        using HttpResponseMessage byVersion = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{first}");
        using HttpResponseMessage byObject = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}");

        foreach (HttpResponseMessage response in new[] { byVersion, byObject })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            response.ETagUid().ShouldBe(first);
            response.Content.Headers.GetValues("Last-Modified").ShouldBe([FirstCommitHttpDate]);
            response.Headers.Location.ShouldBeNull();
            using JsonDocument body = await response.ReadJsonAsync();
            body.RootElement.GetProperty("_type").GetString().ShouldBe("COMPOSITION");
            body.RootElement.GetProperty("uid").GetProperty("value").GetString().ShouldBe(first);
        }
    }

    [Fact]
    public async Task GivenTwoVersions_WhenReadByObjectUidAtTimes_ThenTheVersionCurrentAtEachTime()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, string second) = await TwoVersionsAsync(client);
        string objectUid = ObjectIdOf(first);

        using HttpResponseMessage latest = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{objectUid}");
        using HttpResponseMessage between = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{objectUid}?version_at_time=2026-03-01T12:00:00Z");
        using HttpResponseMessage before = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{objectUid}?version_at_time=2026-02-01T00:00:00Z");
        using HttpResponseMessage malformed = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{objectUid}?version_at_time=noon");
        using HttpResponseMessage versionAndTime = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{first}?version_at_time=2026-03-01T12:00:00Z");

        latest.ETagUid().ShouldBe(second);
        latest.Content.Headers.GetValues("Last-Modified").ShouldBe([SecondCommitHttpDate]);
        between.ETagUid().ShouldBe(first);
        (await before.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The composition has no version at the given time.");
        (await malformed.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(OpenEhrVersionAtTime.Invalid.Errors);
        (string message, IReadOnlyList<string> errors) = await versionAndTime.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe(["Give either a version uid or a time, not both."]);
    }

    [Theory]
    [InlineData("composition/{object}", "2026-03-01T12:00:00", false)]
    [InlineData("composition/{object}", "2026-03-02T11:30:00.456", true)]
    [InlineData("composition/{object}", "2026-03-02T11:30:00.4559999", false)]
    [InlineData("versioned_composition/{object}/version", "2026-03-01T12:00", false)]
    [InlineData("versioned_composition/{object}/version", "2026-03-02T11:30:00.45600001", true)]
    public async Task GivenTwoVersions_WhenReadAtATimeWithoutAnOffset_ThenTheVersionCurrentAtThatTimeInUtc(
        string path, string time, bool expectSecond)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, string second) = await TwoVersionsAsync(client);
        string route = $"{Base}/ehr/{ehrId}/{path.Replace("{object}", ObjectIdOf(first), StringComparison.Ordinal)}";

        using HttpResponseMessage withoutOffset = await client.SendJsonAsync(HttpMethod.Get, $"{route}?version_at_time={time}");
        using HttpResponseMessage inUtc = await client.SendJsonAsync(HttpMethod.Get, $"{route}?version_at_time={time}Z");

        withoutOffset.StatusCode.ShouldBe(HttpStatusCode.OK);
        withoutOffset.ETagUid().ShouldBe(expectSecond ? second : first);
        inUtc.ETagUid().ShouldBe(withoutOffset.ETagUid());
    }

    [Theory]
    [InlineData("composition/{object}", "20260301T120000")]
    [InlineData("composition/{object}", "20260301T120000Z")]
    [InlineData("composition/{object}", "2026-03-01T12:00:00.")]
    [InlineData("versioned_composition/{object}/version", "20260301T120000")]
    [InlineData("versioned_composition/{object}/version", "2026-03-01")]
    public async Task GivenABasicOrMalformedVersionAtTime_WhenACompositionIsRead_Then400(string path, string time)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, _) = await TwoVersionsAsync(client);
        string route = $"{Base}/ehr/{ehrId}/{path.Replace("{object}", ObjectIdOf(first), StringComparison.Ordinal)}";

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{route}?version_at_time={time}");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(OpenEhrVersionAtTime.Invalid.Errors);
    }

    [Theory]
    [InlineData("version_at_time=2026-03-03T00:00:00Z")]
    [InlineData("version_at_time=2026-02-01T00:00:00Z")]
    [InlineData("version_at_time=yesterday")]
    public async Task GivenAVersionUidAndAVersionAtTime_WhenAVersionedCompositionVersionIsRead_ThenTheTimeIsNotReadAndTheUidSelects(string query)
    {
        // The spec declares no version_at_time on /versioned_composition/{uid}/version/{version_uid}: the uid alone selects.
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, _) = await TwoVersionsAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(first)}/version/{first}?{query}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.ETagUid().ShouldBe(first);
    }

    [Fact]
    public async Task GivenAUidBasedIdThatIsNeitherForm_WhenRead_Then400()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/not-a-uid");

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe([MalformedUidBasedId]);
    }

    // {D} is an existing composition's object uid in its canonical form, {N} the same uid undelimited (32 digits).
    [Theory]
    [InlineData("composition/%20{D}")]
    [InlineData("composition/{D}%20")]
    [InlineData("composition/%09{D}%0A")]
    [InlineData("composition/%7B{D}%7D")]
    [InlineData("composition/({D})")]
    [InlineData("composition/{N}")]
    public async Task GivenAnotherSpellingOfAnExistingCompositionUid_WhenRead_Then400AndNothingIsSent(string path)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        Guid objectUid = Guid.ParseExact(ObjectIdOf(await client.CreateCompositionAsync(ehrId, Compositions.Evaluation)), "D");
        string spelled = path.Replace("{D}", objectUid.ToString("D"), StringComparison.Ordinal)
            .Replace("{N}", objectUid.ToString("N"), StringComparison.Ordinal);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/{spelled}");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([MalformedUidBasedId]);
        requests.OfType<GetCompositionQuery>().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTheCanonicalObjectUidOrAVersionUid_WhenRead_Then200AndTheQueryIsSent()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = Factory().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);

        using HttpResponseMessage byObject = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}");
        using HttpResponseMessage byVersion = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{first}");

        byObject.StatusCode.ShouldBe(HttpStatusCode.OK);
        byVersion.StatusCode.ShouldBe(HttpStatusCode.OK);
        requests.OfType<GetCompositionQuery>().Select(query => query.UidBasedId).ShouldBe([ObjectIdOf(first), first]);
    }

    [Theory]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::ignixa-openehr::1")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::ext")]
    public async Task GivenAUidBasedIdTheEhrDoesNotHave_WhenRead_Then404(string uidBasedId)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{uidBasedId}");

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no composition with this uid.");
    }

    [Theory]
    [InlineData("", "return=minimal")]
    [InlineData("return=minimal", "return=minimal")]
    public async Task GivenTheLatestVersionInIfMatch_WhenUpdatedWithMinimal_Then204WithTheNewVersionHeaders(string prefer, string applied)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        _clock.Now = At(SecondCommit);
        (string, string)[] headers = prefer.Length == 0 ? [Header("If-Match", $"\"{first}\"")] : [Header("If-Match", $"\"{first}\""), Header("Prefer", prefer)];

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}", Compositions.EvaluationRevised, headers);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
        string second = response.ETagUid();
        second.ShouldBe(first[..^1] + "2");
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"{Base}/ehr/{ehrId}/composition/{second}");
        response.Content.Headers.GetValues("Last-Modified").ShouldBe([SecondCommitHttpDate]);
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        response.Headers.Contains(OpenEhrPrefer.AppliedHeaderName).ShouldBe(prefer.Length > 0);
        if (prefer.Length > 0)
        {
            response.Headers.GetValues(OpenEhrPrefer.AppliedHeaderName).ShouldBe([applied]);
        }
    }

    [Theory]
    [InlineData("return=identifier")]
    [InlineData("return=representation")]
    public async Task GivenPreferIdentifierOrRepresentation_WhenUpdated_Then200WithTheBody(string prefer)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put,
            $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}",
            Compositions.EvaluationRevised,
            Header("If-Match", $"W/\"{first}\""),
            Header("Prefer", prefer));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string second = response.ETagUid();
        response.Headers.GetValues(OpenEhrPrefer.AppliedHeaderName).ShouldBe([prefer]);
        using JsonDocument body = await response.ReadJsonAsync();
        if (prefer == "return=identifier")
        {
            body.RootElement.GetRawText().ShouldBe($$"""{"uid":"{{second}}"}""");
        }
        else
        {
            body.RootElement.GetProperty("_type").GetString().ShouldBe("COMPOSITION");
            body.RootElement.GetProperty("uid").GetProperty("value").GetString().ShouldBe(second);
        }
    }

    [Fact]
    public async Task GivenAStaleIfMatch_WhenUpdated_Then412WithTheLatestVersionAsETag()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, string second) = await TwoVersionsAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}", Compositions.Evaluation, Header("If-Match", $"\"{first}\""));

        (await response.ShouldBeOpenEhrErrorAsync(412)).ShouldBe("The preceding version is not the latest version of the versioned object.");
        response.ETagUid().ShouldBe(second);
    }

    [Theory]
    [InlineData(null, OpenEhrIfMatch.MissingMessage)]
    [InlineData("\"a\", \"b\"", OpenEhrIfMatch.MalformedMessage)]
    public async Task GivenNoOrAMalformedIfMatch_WhenUpdated_Then400(string? ifMatch, string error)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        (string, string)[] headers = ifMatch is null ? [] : [Header("If-Match", ifMatch)];

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}", Compositions.EvaluationRevised, headers);

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([error]);
    }

    [Fact]
    public async Task GivenAVersionUidInPlaceOfTheVersionedObjectUid_WhenUpdated_Then400()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/composition/{first}", Compositions.EvaluationRevised, Header("If-Match", $"\"{first}\""));

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["versioned_object_uid is not a UUID."]);
    }

    [Fact]
    public async Task GivenAnUnknownComposition_WhenUpdated_Then404()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string objectUid = Guid.NewGuid().ToString("D");

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/composition/{objectUid}", Compositions.EvaluationRevised, Header("If-Match", $"\"{objectUid}::ignixa-openehr::1\""));

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no composition with this uid.");
        response.Headers.ETag.ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnUnknownEhr_WhenACompositionIsUpdated_Then404()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();
        string objectUid = Guid.NewGuid().ToString("D");

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put,
            $"{Base}/ehr/{Guid.NewGuid():D}/composition/{objectUid}",
            Compositions.EvaluationRevised,
            Header("If-Match", $"\"{objectUid}::ignixa-openehr::1\""));

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe(OpenEhrProblemResults.EhrNotFoundMessage);
    }

    [Fact]
    public async Task GivenAContentUidOfAnotherObject_WhenUpdated_Then400()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        string otherUid = $"{Guid.NewGuid():D}::ignixa-openehr::1";
        string body = Compositions.EvaluationRevised.Replace(
            "\"_type\": \"COMPOSITION\",",
            $"\"_type\": \"COMPOSITION\", \"uid\": {{\"_type\": \"OBJECT_VERSION_ID\", \"value\": \"{otherUid}\"}},",
            StringComparison.Ordinal);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}", body, Header("If-Match", $"\"{first}\""));

        body.ShouldContain(otherUid);
        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe(["COMPOSITION.uid does not name the versioned object being updated."]);
    }

    [Fact]
    public async Task GivenAContentUidOfAnotherObjectAndABranchIfMatch_WhenUpdated_Then400WithBothErrorsAndNothingIsCommitted()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        string composition = $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}";
        string otherUid = $"{Guid.NewGuid():D}::ignixa-openehr::1";
        string body = Compositions.EvaluationRevised.Replace(
            "\"_type\": \"COMPOSITION\",",
            $"\"_type\": \"COMPOSITION\", \"uid\": {{\"_type\": \"OBJECT_VERSION_ID\", \"value\": \"{otherUid}\"}},",
            StringComparison.Ordinal);
        body.ShouldContain(otherUid);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Put, composition, body, Header("If-Match", $"\"{first}.1.1\""));

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(
        [
            "preceding_version_uid is a branch version; only trunk versions exist.",
            "COMPOSITION.uid does not name the versioned object being updated.",
        ]);
        response.Headers.ETag.ShouldBeNull();
        using HttpResponseMessage latest = await client.SendJsonAsync(HttpMethod.Get, composition);
        latest.ETagUid().ShouldBe(first);
    }

    [Fact]
    public async Task GivenACompositionThatBreaksAnRmRule_WhenUpdated_Then422()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put,
            $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}",
            """{"_type":"COMPOSITION","archetype_node_id":"openEHR-EHR-COMPOSITION.minimal.v1"}""",
            Header("If-Match", $"\"{first}\""));

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(422);
        message.ShouldBe(OpenEhrProblemResults.UnprocessableMessage);
        errors.ShouldBe(MissingCompositionAttributes);
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task GivenAMalformedAuditHeader_WhenACompositionIsUpdatedOrDeleted_Then400AndNothingIsCommitted(string method)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        string uri = method == "PUT" ? $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}" : $"{Base}/ehr/{ehrId}/composition/{first}";

        using HttpResponseMessage response = await client.SendJsonAsync(
            new HttpMethod(method),
            uri,
            method == "PUT" ? Compositions.EvaluationRevised : null,
            Header("If-Match", $"\"{first}\""),
            Header(OpenEhrAuditHeaders.AuditDetailsHeader, "committer.external_ref.id=\"not a uid\""));
        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([OpenEhrAuditHeaders.InvalidAuditDetailsMessage]);
        read.ETagUid().ShouldBe(first);
    }

    [Fact]
    public async Task GivenTheLatestVersion_WhenDeleted_Then204WithTheDeletionAsETagAndNoLocation()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Delete, $"{Base}/ehr/{ehrId}/composition/{first}");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.ETagUid().ShouldBe(first[..^1] + "2");
        response.Headers.Location.ShouldBeNull();
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnAcceptWithoutJson_WhenTheLatestVersionIsDeleted_Then204BecauseADeleteHasNoRepresentation()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Delete, $"{Base}/ehr/{ehrId}/composition/{first}", null, Header("Accept", "application/xml"));
        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.ETagUid().ShouldBe(first[..^1] + "2");
        read.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task GivenADeletedComposition_WhenTheCompositionIsRead_Then204ButTheVersionedReadsAre200()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        _clock.Now = At(SecondCommit);
        using HttpResponseMessage delete = await client.SendJsonAsync(
            HttpMethod.Delete, $"{Base}/ehr/{ehrId}/composition/{first}", null, Header(OpenEhrAuditHeaders.AuditDetailsHeader, "description.value=\"Entered in error\""));
        string deleted = delete.ETagUid();
        string objectUid = ObjectIdOf(first);

        using HttpResponseMessage byObject = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{objectUid}");
        using HttpResponseMessage byDeletedVersion = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{deleted}");
        using HttpResponseMessage byFirstVersion = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{first}");
        using HttpResponseMessage atTimeBeforeDeletion = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{objectUid}?version_at_time=2026-03-01T12:00:00Z");
        using HttpResponseMessage latestVersion = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{objectUid}/version");
        using HttpResponseMessage deletedVersion = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{objectUid}/version/{deleted}");
        using HttpResponseMessage versioned = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{objectUid}");

        foreach (HttpResponseMessage response in new[] { byObject, byDeletedVersion })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
            response.Headers.ETag.ShouldBeNull();
        }

        byFirstVersion.StatusCode.ShouldBe(HttpStatusCode.OK);
        atTimeBeforeDeletion.ETagUid().ShouldBe(first);
        versioned.StatusCode.ShouldBe(HttpStatusCode.OK);
        foreach (HttpResponseMessage response in new[] { latestVersion, deletedVersion })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            response.ETagUid().ShouldBe(deleted);
            response.Content.Headers.GetValues("Last-Modified").ShouldBe([SecondCommitHttpDate]);
            using JsonDocument body = await response.ReadJsonAsync();
            JsonElement root = body.RootElement;
            root.GetProperty("uid").GetProperty("value").GetString().ShouldBe(deleted);
            root.GetProperty("preceding_version_uid").GetProperty("value").GetString().ShouldBe(first);
            root.GetProperty("lifecycle_state").GetProperty("value").GetString().ShouldBe("deleted");
            root.GetProperty("lifecycle_state").GetProperty("defining_code").GetProperty("code_string").GetString().ShouldBe("523");
            root.GetProperty("commit_audit").GetProperty("change_type").GetProperty("defining_code").GetProperty("code_string").GetString().ShouldBe("523");
            root.GetProperty("commit_audit").GetProperty("description").GetProperty("value").GetString().ShouldBe("Entered in error");
            root.TryGetProperty("data", out _).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task GivenAVersionThatIsNotTheLatest_WhenDeleted_Then409WithTheLatestVersionAsETag()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, string second) = await TwoVersionsAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Delete, $"{Base}/ehr/{ehrId}/composition/{first}");

        (await response.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("The preceding version is not the latest version of the versioned object.");
        response.ETagUid().ShouldBe(second);
        response.Headers.Location.ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnAcceptWithoutJson_WhenAStaleVersionIsDeleted_Then409WithJsonAndTheLatestVersionAsETag()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, string second) = await TwoVersionsAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Delete, $"{Base}/ehr/{ehrId}/composition/{first}", null, Header("Accept", "application/xml"));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        (await response.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("The preceding version is not the latest version of the versioned object.");
        response.ETagUid().ShouldBe(second);
    }

    [Fact]
    public async Task GivenADeletedComposition_WhenTheDeletionIsDeleted_Then400()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        using HttpResponseMessage delete = await client.SendJsonAsync(HttpMethod.Delete, $"{Base}/ehr/{ehrId}/composition/{first}");

        using HttpResponseMessage again = await client.SendJsonAsync(HttpMethod.Delete, $"{Base}/ehr/{ehrId}/composition/{delete.ETagUid()}");

        (string message, IReadOnlyList<string> errors) = await again.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe(["The composition is already deleted."]);
    }

    [Fact]
    public async Task GivenAPrecedingVersionUidThatIsNotAVersionUid_WhenDeleted_Then400()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Delete, $"{Base}/ehr/{ehrId}/composition/8849182c-82ad-4088-a07f-48ead4180515");

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe(["preceding_version_uid is not a version uid (object_id::creating_system_id::version_tree_id)."]);
    }

    [Fact]
    public async Task GivenAPrecedingVersionUidOfAnUnknownComposition_WhenDeleted_Then404()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Delete, $"{Base}/ehr/{ehrId}/composition/8849182c-82ad-4088-a07f-48ead4180515::ignixa-openehr::1");

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no composition with this uid.");
        response.Headers.ETag.ShouldBeNull();
    }

    [Fact]
    public async Task GivenADeletedComposition_WhenUpdatedFromTheDeletion_ThenItIsRestored()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        using HttpResponseMessage delete = await client.SendJsonAsync(HttpMethod.Delete, $"{Base}/ehr/{ehrId}/composition/{first}");

        using HttpResponseMessage restore = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}", Compositions.EvaluationRevised, Header("If-Match", $"\"{delete.ETagUid()}\""));
        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}");

        restore.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        read.ETagUid().ShouldBe(first[..^1] + "3");
    }

    [Fact]
    public async Task GivenAuditHeaders_WhenACompositionIsCreatedAndUpdated_ThenEachCommittedVersionCarriesThem()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(
            ehrId, Compositions.Evaluation, Base, Header(OpenEhrAuditHeaders.AuditDetailsHeader, "committer.name=\"Dr. House\", change_type.code_string=\"249\""));
        using HttpResponseMessage update = await client.SendJsonAsync(
            HttpMethod.Put,
            $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}",
            Compositions.EvaluationRevised,
            Header("If-Match", $"\"{first}\""),
            Header(OpenEhrAuditHeaders.VersionHeader, "lifecycle_state.code_string=\"553\""),
            Header(OpenEhrAuditHeaders.AuditDetailsHeader, "change_type.code_string=\"250\", description.value=\"Amended dose\", committer.name=\"Dr. Wilson\""));

        using HttpResponseMessage history = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(first)}/revision_history");
        using HttpResponseMessage latest = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(first)}/version");

        update.StatusCode.ShouldBe(HttpStatusCode.NoContent, await update.Content.ReadAsStringAsync());
        using JsonDocument historyBody = await history.ReadJsonAsync();
        JsonElement[] audits = [.. historyBody.RootElement.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("audits")[0])];
        audits.Select(audit => audit.GetProperty("committer").GetProperty("name").GetString()).ShouldBe(["Dr. House", "Dr. Wilson"]);
        audits.Select(audit => audit.GetProperty("change_type").GetProperty("defining_code").GetProperty("code_string").GetString()).ShouldBe(["249", "250"]);
        audits[1].GetProperty("description").GetProperty("value").GetString().ShouldBe("Amended dose");
        using JsonDocument latestBody = await latest.ReadJsonAsync();
        latestBody.RootElement.GetProperty("lifecycle_state").GetProperty("defining_code").GetProperty("code_string").GetString().ShouldBe("553");
        latestBody.RootElement.GetProperty("lifecycle_state").GetProperty("value").GetString().ShouldBe("incomplete");
    }

    [Fact]
    public async Task GivenAComposition_WhenTheVersionedCompositionIsRead_ThenTheVersionedObjectOwnedByTheEhr()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, _) = await TwoVersionsAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(first)}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument body = await response.ReadJsonAsync();
        JsonElement root = body.RootElement;
        root.EnumerateObject().Select(property => property.Name).ShouldBe(["_type", "uid", "owner_id", "time_created"]);
        root.GetProperty("_type").GetString().ShouldBe("VERSIONED_COMPOSITION");
        root.GetProperty("uid").GetProperty("value").GetString().ShouldBe(ObjectIdOf(first));
        EhrStatusEndpointsTests.AssertEhrRef(root.GetProperty("owner_id"), ehrId);
        root.GetProperty("time_created").GetProperty("value").GetString().ShouldBe(FirstCommit);
    }

    [Fact]
    public async Task GivenTwoVersions_WhenVersionsAreReadByIdOrAtATime_ThenTheOriginalVersions()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, string second) = await TwoVersionsAsync(client);
        string versioned = $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(first)}";

        using HttpResponseMessage byId = await client.SendJsonAsync(HttpMethod.Get, $"{versioned}/version/{first}");
        using HttpResponseMessage atTime = await client.SendJsonAsync(HttpMethod.Get, $"{versioned}/version?version_at_time=2026-03-01T12:00:00Z");
        using HttpResponseMessage latest = await client.SendJsonAsync(HttpMethod.Get, $"{versioned}/version");
        using HttpResponseMessage before = await client.SendJsonAsync(HttpMethod.Get, $"{versioned}/version?version_at_time=2026-02-01T00:00:00Z");
        using HttpResponseMessage otherObject = await client.SendJsonAsync(HttpMethod.Get, $"{versioned}/version/{Guid.NewGuid():D}::ignixa-openehr::1");

        byId.ETagUid().ShouldBe(first);
        atTime.ETagUid().ShouldBe(first);
        latest.ETagUid().ShouldBe(second);
        using JsonDocument body = await latest.ReadJsonAsync();
        body.RootElement.GetProperty("_type").GetString().ShouldBe("ORIGINAL_VERSION");
        body.RootElement.GetProperty("data").GetProperty("_type").GetString().ShouldBe("COMPOSITION");
        body.RootElement.GetProperty("commit_audit").GetProperty("time_committed").GetProperty("value").GetString().ShouldBe(SecondCommit);
        (await before.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The composition has no version at the given time.");
        (await otherObject.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The composition has no version with this uid.");
    }

    // A branch uid is well formed, so it is 404 (no branch is ever stored) rather than the 400 of a malformed one, and it
    // never falls back to the trunk version it branches from.
    [Theory]
    [InlineData("composition/{0}")]
    [InlineData("versioned_composition/{1}/version/{0}")]
    public async Task GivenABranchOfAStoredVersion_WhenReadByVersionUid_Then404AndTheTrunkVersionIsNotAnswered(string path)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string trunk = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        string Url(string versionUid) => $"{Base}/ehr/{ehrId}/{string.Format(CultureInfo.InvariantCulture, path, versionUid, ObjectIdOf(trunk))}";

        using HttpResponseMessage branch = await client.SendJsonAsync(HttpMethod.Get, Url($"{trunk}.1.1"));
        using HttpResponseMessage stored = await client.SendJsonAsync(HttpMethod.Get, Url(trunk));

        (await branch.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The composition has no version with this uid.");
        branch.Headers.ETag.ShouldBeNull();
        stored.ETagUid().ShouldBe(trunk);
    }

    public static TheoryData<string, string, string> VersionedCompositionReads
    {
        get
        {
            string[] basePaths = [Base, "/tenant/1/openehr/v1"];
            string[] acceptTypes = ["application/json", "application/xml"];
            string[] suffixes =
            [
                "",
                "/revision_history",
                "/version?version_at_time=2026-03-01T12:00:00Z",
                "/version/8849182c-82ad-4088-a07f-48ead4180515::ignixa-openehr::1",
            ];
            TheoryData<string, string, string> cases = new();
            foreach ((string basePath, string suffix, string accept) in
                from basePath in basePaths
                from accept in acceptTypes
                from suffix in suffixes
                select (basePath, suffix, accept))
            {
                cases.Add(basePath, suffix, accept);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(VersionedCompositionReads))]
    public async Task GivenAMalformedEhrId_WhenAVersionedCompositionIsRead_Then404(string basePath, string suffix, string accept)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"{basePath}/ehr/not-an-ehr/versioned_composition/8849182c-82ad-4088-a07f-48ead4180515{suffix}",
            headers: Header("Accept", accept));

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe(OpenEhrProblemResults.EhrNotFoundMessage);
    }

    [Fact]
    public async Task GivenAMalformedEhrId_WhenAnOrdinaryCompositionIsRead_Then400()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/not-an-ehr/composition/8849182c-82ad-4088-a07f-48ead4180515");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(["ehr_id is not a UUID."]);
    }

    [Theory]
    [InlineData("x")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::ignixa-openehr::-2")]
    [InlineData("8849182c-82ad-4088-a07f-48ead4180515::ignixa-openehr::2.0")]
    public async Task GivenAMalformedVersionUid_WhenAVersionedCompositionVersionIsRead_Then400(string versionUid)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/8849182c-82ad-4088-a07f-48ead4180515/version/{versionUid}");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items
            .ShouldBe(["version_uid is not a version uid (object_id::creating_system_id::version_tree_id)."]);
    }

    public static TheoryData<string, string, string> MalformedVersionedObjectUidReads
    {
        get
        {
            TheoryData<string, string, string> cases = new()
            {
                { Base, "%208849182c-82ad-4088-a07f-48ead4180515", "" },
                { Base, "8849182c-82ad-4088-a07f-48ead4180515%20", "/version" },
                { Base, "0x49182c-82ad-4088-a07f-48ead4180515", "/revision_history" },
                { Base, "8849182c-82ad-+088-a07f-48ead4180515", "/version" },
            };
            string[] basePaths = [Base, "/tenant/1/openehr/v1"];
            string[] suffixes =
            [
                "",
                "/revision_history",
                "/version",
                "/version/8849182c-82ad-4088-a07f-48ead4180515::ignixa-openehr::1",
            ];
            foreach ((string basePath, string suffix) in from basePath in basePaths from suffix in suffixes select (basePath, suffix))
            {
                cases.Add(basePath, "Zq7Secret", suffix);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(MalformedVersionedObjectUidReads))]
    public async Task GivenAMalformedVersionedObjectUid_WhenAVersionedCompositionIsRead_ThenTheSame404AsAnUnknownUid(
        string basePath, string objectUid, string suffix)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string versioned = $"{basePath}/ehr/{await client.CreateEhrAsync(basePath)}/versioned_composition";

        using HttpResponseMessage unknown = await client.SendJsonAsync(HttpMethod.Get, $"{versioned}/{Guid.NewGuid():D}{suffix}");
        using HttpResponseMessage malformed = await client.SendJsonAsync(HttpMethod.Get, $"{versioned}/{objectUid}{suffix}");

        (await malformed.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no composition with this uid.");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        string body = await malformed.Content.ReadAsStringAsync();
        body.ShouldBe(await unknown.Content.ReadAsStringAsync());
        body.ShouldNotContain(Uri.UnescapeDataString(objectUid));
        malformed.Headers.ETag.ShouldBeNull();
    }

    [Theory]
    [InlineData("7d44b88c-4199-4bad-97dc-d78268e01398", "")]
    [InlineData("7d44b88c-4199-4bad-97dc-d78268e01398", "/revision_history")]
    [InlineData("7d44b88c-4199-4bad-97dc-d78268e01398", "/version")]
    [InlineData("7d44b88c-4199-4bad-97dc-d78268e01398", "/version/8849182c-82ad-4088-a07f-48ead4180515::ignixa-openehr::1")]
    [InlineData("7d44b88c-4199-4bad-97dc-d78268e01398", "/version/x")]
    [InlineData("not-an-ehr", "")]
    [InlineData("not-an-ehr", "/version/x")]
    public async Task GivenAMalformedVersionedObjectUidAndAnEhrThatIsNotFound_WhenRead_ThenTheEhrIsNotFound(string ehrId, string suffix)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/Zq7Secret{suffix}");

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe(OpenEhrProblemResults.EhrNotFoundMessage);
    }

    [Fact]
    public async Task GivenAMalformedVersionedObjectUidAndAMalformedVersionUid_WhenRead_ThenTheCompositionIsNotFound()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/Zq7Secret/version/x");

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no composition with this uid.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("/revision_history")]
    [InlineData("/version")]
    public async Task GivenAnUnknownVersionedComposition_WhenRead_Then404(string suffix)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{Guid.NewGuid():D}{suffix}");

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no composition with this uid.");
    }

    [Fact]
    public async Task GivenTheEhrStatusObjectUid_WhenReadAsAVersionedComposition_Then404()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string status = await StatusVersionAsync(client, ehrId);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(status)}");

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR has no composition with this uid.");
    }

    private static DateTimeOffset At(string time) => DateTimeOffset.Parse(time, CultureInfo.InvariantCulture);

    // An EHR created an hour before FirstCommit (a composition commit is always strictly after its EHR's creation, so they
    // must not share a clock reading for the composition's times to be literal), with the clock then set to FirstCommit.
    private async Task<string> ArrangeEhrAsync(HttpClient client, string basePath = Base)
    {
        await client.UploadEvaluationTemplateAsync(basePath);
        _clock.Now = At(FirstCommit).AddHours(-1);
        string ehrId = await client.CreateEhrAsync(basePath);
        _clock.Now = At(FirstCommit);

        return ehrId;
    }

    private static async Task<string> StatusVersionAsync(HttpClient client, string ehrId)
    {
        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/ehr_status");

        return response.ETagUid();
    }

    // A composition with version 1 at FirstCommit and version 2 at SecondCommit; the clock is left at ThirdCommit.
    private async Task<(string EhrId, string First, string Second)> TwoVersionsAsync(HttpClient client)
    {
        string ehrId = await ArrangeEhrAsync(client);
        string first = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        _clock.Now = At(SecondCommit);
        using HttpResponseMessage update = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/composition/{ObjectIdOf(first)}", Compositions.EvaluationRevised, Header("If-Match", $"\"{first}\""));
        update.StatusCode.ShouldBe(HttpStatusCode.NoContent, await update.Content.ReadAsStringAsync());
        _clock.Now = At(ThirdCommit);

        return (ehrId, first, update.ETagUid());
    }

    private OpenEhrFactory Factory() => OpenEhrFactory.LocalDemo().WithContainer(_clock.Register);
}
