// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Net;
using System.Text.Json;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Headers;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// <c>/ehr/{ehr_id}/ehr_status</c> and <c>/ehr/{ehr_id}/versioned_ehr_status</c> through the real Web composition on the
/// InMemory store (ITS-REST 1.1.0 EHR API, specifications-ITS-REST commit 9d25ea783f790512e05f908ef743626b4f7e8d2c).
/// </summary>
public sealed class EhrStatusEndpointsTests
{
    private const string Base = SingleTenantBase;
    private const string FirstCommit = "2026-03-01T10:00:00.123+00:00";
    private const string FirstCommitHttpDate = "Sun, 01 Mar 2026 10:00:00 GMT";
    private const string SecondCommit = "2026-03-02T11:30:00.456+00:00";
    private const string SecondCommitHttpDate = "Mon, 02 Mar 2026 11:30:00 GMT";

    private readonly ManualClock _clock = new(At(FirstCommit));

    [Fact]
    public async Task GivenAnEhr_WhenItsStatusIsRead_Then200WithTheStatusAndItsVersionAsETagAndLastModified()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/ehr_status");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string versionUid = response.ETagUid();
        versionUid.ShouldEndWith("::ignixa-openehr::1");
        response.Content.Headers.GetValues("Last-Modified").ShouldBe([FirstCommitHttpDate]);
        response.Headers.Location.ShouldBeNull();
        using JsonDocument body = await response.ReadJsonAsync();
        body.RootElement.GetProperty("_type").GetString().ShouldBe("EHR_STATUS");
        body.RootElement.GetProperty("uid").GetProperty("value").GetString().ShouldBe(versionUid);
        body.RootElement.GetProperty("is_modifiable").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task GivenAnUnknownEhr_WhenItsStatusIsReadOrUpdated_Then404()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = Guid.NewGuid().ToString("D");

        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/ehr_status");
        using HttpResponseMessage update = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/ehr_status", EhrStatuses.Anonymous(), Header("If-Match", $"\"{ehrId}::ignixa-openehr::1\""));
        using HttpResponseMessage versioned = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_ehr_status");
        using HttpResponseMessage history = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_ehr_status/revision_history");
        using HttpResponseMessage version = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_ehr_status/version");

        foreach (HttpResponseMessage response in new[] { read, update, versioned, history, version })
        {
            (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe(OpenEhrProblemResults.EhrNotFoundMessage);
        }
    }

    // The pinned versioned_ehr_status_get, _revision_history, _version_get_at_time and _version_get_by_id responses define
    // 404 for an EHR that does not exist (_version_get_at_time also 400, for its version_at_time), so an ehr_id that cannot
    // name an EHR is an EHR that was not found.
    [Theory]
    [InlineData("versioned_ehr_status")]
    [InlineData("versioned_ehr_status/revision_history")]
    [InlineData("versioned_ehr_status/version")]
    [InlineData("versioned_ehr_status/version/{0}")]
    public async Task GivenAMalformedEhrId_WhenTheVersionedStatusIsRead_Then404(string path)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string versionUid = $"{Guid.NewGuid():D}::ignixa-openehr::1";

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/not-a-uuid/{string.Format(CultureInfo.InvariantCulture, path, versionUid)}");

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe(OpenEhrProblemResults.EhrNotFoundMessage);
    }

    [Theory]
    [InlineData("", "return=minimal")]
    [InlineData("return=minimal", "return=minimal")]
    public async Task GivenTheLatestVersionInIfMatch_WhenTheStatusIsUpdatedWithMinimal_Then204WithTheNewVersionHeadersAndNoBody(string prefer, string applied)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string first = await LatestStatusAsync(client, ehrId);
        _clock.Now = At(SecondCommit);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/ehr_status", EhrStatuses.Anonymous(isModifiable: false), Prefer(prefer, Header("If-Match", $"\"{first}\"")));

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        string second = response.ETagUid();
        second.ShouldBe(first[..^1] + "2");
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"{Base}/ehr/{ehrId}/ehr_status/{second}");
        response.Content.Headers.GetValues("Last-Modified").ShouldBe([SecondCommitHttpDate]);
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        if (prefer.Length > 0)
        {
            response.Headers.GetValues(OpenEhrPrefer.AppliedHeaderName).ShouldBe([applied]);
        }
        else
        {
            response.Headers.Contains(OpenEhrPrefer.AppliedHeaderName).ShouldBeFalse();
        }

        (await LatestStatusAsync(client, ehrId)).ShouldBe(second);
    }

    [Fact]
    public async Task GivenPreferIdentifier_WhenTheStatusIsUpdated_Then200WithTheNewVersionUid()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string first = await LatestStatusAsync(client, ehrId);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/ehr_status", EhrStatuses.Anonymous(), Header("If-Match", $"W/\"{first}\""), Header("Prefer", "return=identifier"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe($$"""{"uid":"{{response.ETagUid()}}"}""");
        response.Headers.GetValues(OpenEhrPrefer.AppliedHeaderName).ShouldBe(["return=identifier"]);
        response.Headers.Location.ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenPreferRepresentation_WhenTheStatusIsUpdated_Then200WithTheCommittedStatus()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string first = await LatestStatusAsync(client, ehrId);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put,
            $"{Base}/ehr/{ehrId}/ehr_status",
            EhrStatuses.WithSubject("ins07", uid: first),
            Header("If-Match", first),
            Header("Prefer", "return=representation"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument body = await response.ReadJsonAsync();
        body.RootElement.GetProperty("_type").GetString().ShouldBe("EHR_STATUS");
        body.RootElement.GetProperty("uid").GetProperty("value").GetString().ShouldBe(response.ETagUid());
        body.RootElement.GetProperty("subject").GetProperty("external_ref").GetProperty("id").GetProperty("value").GetString().ShouldBe("ins07");
    }

    [Fact]
    public async Task GivenAStaleIfMatch_WhenTheStatusIsUpdated_Then412WithTheLatestVersionAsETag()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string first = await LatestStatusAsync(client, ehrId);
        using HttpResponseMessage update = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/ehr_status", EhrStatuses.Anonymous(), Header("If-Match", $"\"{first}\""));

        using HttpResponseMessage stale = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/ehr_status", EhrStatuses.Anonymous(), Header("If-Match", $"\"{first}\""));

        (await stale.ShouldBeOpenEhrErrorAsync(412)).ShouldBe("The preceding version is not the latest version of the versioned object.");
        stale.ETagUid().ShouldBe(update.ETagUid());
    }

    [Theory]
    [InlineData(null, OpenEhrIfMatch.MissingMessage)]
    [InlineData("\"not-a-version\"", OpenEhrIfMatch.MalformedMessage)]
    public async Task GivenNoOrAMalformedIfMatch_WhenTheStatusIsUpdated_Then400(string? ifMatch, string error)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        (string, string)[] headers = ifMatch is null ? [] : [Header("If-Match", ifMatch)];

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Put, $"{Base}/ehr/{ehrId}/ehr_status", EhrStatuses.Anonymous(), headers);

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([error]);
    }

    [Fact]
    public async Task GivenAContentUidOfAnotherObject_WhenTheStatusIsUpdated_Then400()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string first = await LatestStatusAsync(client, ehrId);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put,
            $"{Base}/ehr/{ehrId}/ehr_status",
            EhrStatuses.Anonymous(uid: $"{Guid.NewGuid():D}::ignixa-openehr::1"),
            Header("If-Match", $"\"{first}\""));

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe(["EHR_STATUS.uid does not name the versioned object being updated."]);
    }

    [Fact]
    public async Task GivenASubjectThatAnotherEhrHas_WhenTheStatusIsUpdatedToIt_Then409()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage taken = await client.SendJsonAsync(HttpMethod.Post, $"{Base}/ehr", EhrStatuses.WithSubject("ins01"));
        string ehrId = await client.CreateEhrAsync();
        string first = await LatestStatusAsync(client, ehrId);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/ehr_status", EhrStatuses.WithSubject("ins01"), Header("If-Match", $"\"{first}\""));

        taken.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("The EHR_STATUS subject already has an EHR.");
        response.Headers.ETag.ShouldBeNull();
        (await LatestStatusAsync(client, ehrId)).ShouldBe(first);
    }

    // ehr_status_update lists 200, 204, 400, 404 and 412 (no 422), so content that breaks an RM rule is 400, still with
    // the content message and errors (ehr-validation.openapi.yaml at 9d25ea78).
    [Theory]
    [MemberData(nameof(EhrStatuses.BreakingAnRmRule), MemberType = typeof(EhrStatuses))]
    public async Task GivenAnEhrStatusThatBreaksAnRmRule_WhenTheStatusIsUpdated_Then400WithTheContentErrorsAndNoNewVersion(
        string status, string[] expectedErrors)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string first = await LatestStatusAsync(client, ehrId);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/ehr_status", status, Header("If-Match", $"\"{first}\""));

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.UnprocessableMessage);
        errors.ShouldBe(expectedErrors);
        response.Headers.ETag.ShouldBeNull();
        (await LatestStatusAsync(client, ehrId)).ShouldBe(first);
    }

    [Fact]
    public async Task GivenTwoVersions_WhenTheStatusIsReadAtTimes_ThenTheVersionCurrentAtEachTimeAndNoneBeforeTheFirst()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, string second) = await TwoVersionsAsync(client);

        using HttpResponseMessage between = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/ehr_status?version_at_time=2026-03-01T12:00:00Z");
        using HttpResponseMessage atSecond = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/ehr_status?version_at_time=2026-03-02T11:30:00.456Z");
        using HttpResponseMessage before = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/ehr_status?version_at_time=2026-03-01T09:00:00%2B00:00");
        using HttpResponseMessage versionBetween = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_ehr_status/version?version_at_time=2026-03-01T12:00:00Z");
        using HttpResponseMessage versionBefore = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_ehr_status/version?version_at_time=2026-03-01T09:00:00Z");

        between.ETagUid().ShouldBe(first);
        atSecond.ETagUid().ShouldBe(second);
        (await before.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR_STATUS has no version at the given time.");
        versionBetween.ETagUid().ShouldBe(first);
        (await versionBefore.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR_STATUS has no version at the given time.");
    }

    [Theory]
    [InlineData("ehr_status", "2026-03-01T12:00:00", false)]
    [InlineData("ehr_status", "2026-03-02T11:30:00.456", true)]
    [InlineData("ehr_status", "2026-03-02T11:30:00.4559999", false)]
    [InlineData("versioned_ehr_status/version", "2026-03-01T12:00", false)]
    [InlineData("versioned_ehr_status/version", "2026-03-02T11:30:00.45600001", true)]
    public async Task GivenTwoVersions_WhenReadAtATimeWithoutAnOffset_ThenTheVersionCurrentAtThatTimeInUtc(
        string path, string time, bool expectSecond)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, string second) = await TwoVersionsAsync(client);

        using HttpResponseMessage withoutOffset = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/{path}?version_at_time={time}");
        using HttpResponseMessage inUtc = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/{path}?version_at_time={time}Z");

        withoutOffset.StatusCode.ShouldBe(HttpStatusCode.OK);
        withoutOffset.ETagUid().ShouldBe(expectSecond ? second : first);
        inUtc.ETagUid().ShouldBe(withoutOffset.ETagUid());
    }

    [Theory]
    [InlineData("ehr_status?version_at_time=yesterday")]
    [InlineData("ehr_status?version_at_time=20260301T120000")]
    [InlineData("ehr_status?version_at_time=20260301T120000Z")]
    [InlineData("versioned_ehr_status/version?version_at_time=2026-03-01")]
    [InlineData("versioned_ehr_status/version?version_at_time=20260301T120000")]
    public async Task GivenAMalformedVersionAtTime_WhenRead_Then400(string path)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/{path}");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe(OpenEhrVersionAtTime.Invalid.Errors);
    }

    [Fact]
    public async Task GivenTwoVersions_WhenTheStatusIsReadByVersionUid_ThenThatVersion()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, _) = await TwoVersionsAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/ehr_status/{first}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.ETagUid().ShouldBe(first);
        response.Content.Headers.GetValues("Last-Modified").ShouldBe([FirstCommitHttpDate]);
        using JsonDocument body = await response.ReadJsonAsync();
        body.RootElement.GetProperty("uid").GetProperty("value").GetString().ShouldBe(first);
    }

    [Theory]
    [InlineData("ehr_status/{0}")]
    [InlineData("versioned_ehr_status/version/{0}")]
    public async Task GivenAVersionUidThatIsNotTheStatus_WhenRead_Then404(string path)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string other = $"{Guid.NewGuid():D}::ignixa-openehr::1";

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/{string.Format(CultureInfo.InvariantCulture, path, other)}");

        (await response.ShouldBeOpenEhrErrorAsync(404)).ShouldBe("The EHR_STATUS has no version with this uid.");
    }

    [Theory]
    [InlineData("ehr_status/not-a-version")]
    [InlineData("versioned_ehr_status/version/not-a-version")]
    [InlineData("versioned_ehr_status/version/8849182c-82ad-4088-a07f-48ead4180515::ignixa-openehr::-2")]
    [InlineData("versioned_ehr_status/version/8849182c-82ad-4088-a07f-48ead4180515::ignixa-openehr::2.0")]
    public async Task GivenAMalformedVersionUid_WhenRead_Then400(string path)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/{path}");

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items
            .ShouldBe(["version_uid is not a version uid (object_id::creating_system_id::version_tree_id)."]);
    }

    [Fact]
    public async Task GivenAVersionUidAndAVersionAtTime_WhenTheStatusIsRead_Then400()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string first = await LatestStatusAsync(client, ehrId);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/ehr_status/{first}?version_at_time=2026-03-01T12:00:00Z");

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe(["Give either a version uid or a time, not both."]);
    }

    [Theory]
    [InlineData("version_at_time=2026-03-03T00:00:00Z")]
    [InlineData("version_at_time=2026-02-01T00:00:00Z")]
    [InlineData("version_at_time=yesterday")]
    public async Task GivenAVersionUidAndAVersionAtTime_WhenAVersionedStatusVersionIsRead_ThenTheTimeIsNotReadAndTheUidSelects(string query)
    {
        // The spec declares no version_at_time on /versioned_ehr_status/version/{version_uid}: the uid alone selects.
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, _) = await TwoVersionsAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_ehr_status/version/{first}?{query}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.ETagUid().ShouldBe(first);
    }

    [Fact]
    public async Task GivenAnEhr_WhenTheVersionedStatusIsRead_ThenTheVersionedObjectOwnedByTheEhr()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string first = await LatestStatusAsync(client, ehrId);
        _clock.Now = At(SecondCommit);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_ehr_status");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument body = await response.ReadJsonAsync();
        JsonElement root = body.RootElement;
        root.EnumerateObject().Select(property => property.Name).ShouldBe(["_type", "uid", "owner_id", "time_created"]);
        root.GetProperty("_type").GetString().ShouldBe("VERSIONED_EHR_STATUS");
        root.GetProperty("uid").GetProperty("value").GetString().ShouldBe(ObjectIdOf(first));
        AssertEhrRef(root.GetProperty("owner_id"), ehrId);
        root.GetProperty("time_created").GetProperty("value").GetString().ShouldBe(FirstCommit);
    }

    [Fact]
    public async Task GivenTwoVersions_WhenTheRevisionHistoryIsRead_ThenOneItemPerVersionWithItsAudit()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, string second) = await TwoVersionsAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_ehr_status/revision_history");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument body = await response.ReadJsonAsync();
        JsonElement[] items = [.. body.RootElement.GetProperty("items").EnumerateArray()];
        items.Select(item => item.GetProperty("version_id").GetProperty("value").GetString()).ShouldBe([first, second]);
        items.Select(item => item.GetProperty("audits")[0].GetProperty("change_type").GetProperty("defining_code").GetProperty("code_string").GetString())
            .ShouldBe(["249", "251"]);
        items.Select(item => item.GetProperty("audits")[0].GetProperty("time_committed").GetProperty("value").GetString())
            .ShouldBe([FirstCommit, SecondCommit]);
    }

    [Fact]
    public async Task GivenTwoVersions_WhenTheLatestVersionIsRead_ThenTheOriginalVersionWithItsAuditAndData()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, string second) = await TwoVersionsAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_ehr_status/version");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.ETagUid().ShouldBe(second);
        response.Content.Headers.GetValues("Last-Modified").ShouldBe([SecondCommitHttpDate]);
        using JsonDocument body = await response.ReadJsonAsync();
        JsonElement root = body.RootElement;
        root.GetProperty("_type").GetString().ShouldBe("ORIGINAL_VERSION");
        root.GetProperty("uid").GetProperty("value").GetString().ShouldBe(second);
        root.GetProperty("preceding_version_uid").GetProperty("value").GetString().ShouldBe(first);
        JsonElement contribution = root.GetProperty("contribution");
        contribution.GetProperty("namespace").GetString().ShouldBe("local");
        contribution.GetProperty("type").GetString().ShouldBe("CONTRIBUTION");
        Guid.TryParseExact(contribution.GetProperty("id").GetProperty("value").GetString(), "D", out _).ShouldBeTrue();
        root.GetProperty("commit_audit").GetProperty("time_committed").GetProperty("value").GetString().ShouldBe(SecondCommit);
        JsonElement lifecycle = root.GetProperty("lifecycle_state");
        lifecycle.GetProperty("value").GetString().ShouldBe("complete");
        lifecycle.GetProperty("defining_code").GetProperty("code_string").GetString().ShouldBe("532");
        lifecycle.GetProperty("defining_code").GetProperty("terminology_id").GetProperty("value").GetString().ShouldBe("openehr");
        root.GetProperty("data").GetProperty("_type").GetString().ShouldBe("EHR_STATUS");
        root.GetProperty("data").GetProperty("uid").GetProperty("value").GetString().ShouldBe(second);
    }

    [Fact]
    public async Task GivenTwoVersions_WhenTheFirstVersionIsReadById_ThenThatOriginalVersionWithoutAPreceding()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        (string ehrId, string first, _) = await TwoVersionsAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_ehr_status/version/{first}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.ETagUid().ShouldBe(first);
        using JsonDocument body = await response.ReadJsonAsync();
        body.RootElement.GetProperty("uid").GetProperty("value").GetString().ShouldBe(first);
        body.RootElement.TryGetProperty("preceding_version_uid", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenAuditHeaders_WhenTheStatusIsUpdated_ThenTheCommittedVersionCarriesThem()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string first = await LatestStatusAsync(client, ehrId);

        using HttpResponseMessage update = await client.SendJsonAsync(
            HttpMethod.Put,
            $"{Base}/ehr/{ehrId}/ehr_status",
            EhrStatuses.Anonymous(),
            Header("If-Match", $"\"{first}\""),
            Header("openEHR-VERSION", "lifecycle_state.code_string=\"532\""),
            Header(
                "openEHR-AUDIT_DETAILS",
                "change_type.code_string=\"251\", description.value=\"Corrected\", committer.name=\"Dr. Who\", committer.external_ref.id=\"BC8132EA-8F4A-11E7-BB31-BE2E44B06B34\", committer.external_ref.namespace=\"demographic\", committer.external_ref.type=\"PERSON\""));
        using HttpResponseMessage version = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_ehr_status/version");

        update.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using JsonDocument body = await version.ReadJsonAsync();
        JsonElement audit = body.RootElement.GetProperty("commit_audit");
        audit.GetProperty("committer").GetProperty("name").GetString().ShouldBe("Dr. Who");
        audit.GetProperty("committer").GetProperty("external_ref").GetProperty("id").GetProperty("value").GetString()
            .ShouldBe("BC8132EA-8F4A-11E7-BB31-BE2E44B06B34");
        audit.GetProperty("committer").GetProperty("external_ref").GetProperty("namespace").GetString().ShouldBe("demographic");
        audit.GetProperty("description").GetProperty("value").GetString().ShouldBe("Corrected");
        audit.GetProperty("change_type").GetProperty("defining_code").GetProperty("code_string").GetString().ShouldBe("251");
        audit.GetProperty("system_id").GetString().ShouldBe("ignixa-openehr");
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task GivenAuditHeaders_WhenAnEhrIsCreated_ThenItsFirstStatusVersionCarriesThem(string method)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string uri = method == "POST" ? $"{Base}/ehr" : $"{Base}/ehr/{Guid.NewGuid():D}";
        using HttpResponseMessage create = await client.SendJsonAsync(
            new HttpMethod(method), uri, null, Header(OpenEhrAuditHeaders.AuditDetailsHeader, "committer.name=\"Registrar\", description.value=\"Admitted\""));
        create.StatusCode.ShouldBe(HttpStatusCode.Created);
        string ehrId = create.ETagUid();

        using HttpResponseMessage version = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_ehr_status/version");

        using JsonDocument body = await version.ReadJsonAsync();
        JsonElement audit = body.RootElement.GetProperty("commit_audit");
        audit.GetProperty("committer").GetProperty("name").GetString().ShouldBe("Registrar");
        audit.GetProperty("description").GetProperty("value").GetString().ShouldBe("Admitted");
    }

    [Fact]
    public async Task GivenAMalformedAuditHeader_WhenTheStatusIsUpdated_Then400AndNothingIsCommitted()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();
        string first = await LatestStatusAsync(client, ehrId);

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Put,
            $"{Base}/ehr/{ehrId}/ehr_status",
            EhrStatuses.Anonymous(),
            Header("If-Match", $"\"{first}\""),
            Header(OpenEhrAuditHeaders.VersionHeader, "lifecycle_state.code_string=532"));

        (await response.ShouldBeOpenEhrErrorWithItemsAsync(400)).Items.ShouldBe([OpenEhrAuditHeaders.InvalidVersionMessage]);
        (await LatestStatusAsync(client, ehrId)).ShouldBe(first);
    }

    internal static void AssertEhrRef(JsonElement reference, string ehrId)
    {
        reference.GetProperty("id").GetProperty("_type").GetString().ShouldBe("HIER_OBJECT_ID");
        reference.GetProperty("id").GetProperty("value").GetString().ShouldBe(ehrId);
        reference.GetProperty("namespace").GetString().ShouldBe("local");
        reference.GetProperty("type").GetString().ShouldBe("EHR");
    }

    private static DateTimeOffset At(string time) => DateTimeOffset.Parse(time, CultureInfo.InvariantCulture);

    private static (string Name, string Value)[] Prefer(string prefer, params (string Name, string Value)[] headers) =>
        prefer.Length == 0 ? headers : [.. headers, Header("Prefer", prefer)];

    private static async Task<string> LatestStatusAsync(HttpClient client, string ehrId)
    {
        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/ehr_status");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        return response.ETagUid();
    }

    // An EHR whose status has version 1 at FirstCommit and version 2 at SecondCommit; the clock is left at SecondCommit.
    private async Task<(string EhrId, string First, string Second)> TwoVersionsAsync(HttpClient client)
    {
        string ehrId = await client.CreateEhrAsync();
        string first = await LatestStatusAsync(client, ehrId);
        _clock.Now = At(SecondCommit);
        using HttpResponseMessage update = await client.SendJsonAsync(
            HttpMethod.Put, $"{Base}/ehr/{ehrId}/ehr_status", EhrStatuses.Anonymous(), Header("If-Match", $"\"{first}\""));
        update.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        return (ehrId, first, update.ETagUid());
    }

    private OpenEhrFactory Factory() => OpenEhrFactory.LocalDemo().WithContainer(_clock.Register);
}
