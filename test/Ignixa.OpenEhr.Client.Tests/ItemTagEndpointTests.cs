// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

/// <summary>
/// The standalone ITEM_TAG routes of COMPOSITION and EHR_STATUS: JSON only, no <c>If-Match</c>, and a whole-list PUT.
/// </summary>
public sealed class ItemTagEndpointTests
{
    private const string Ehr = "https://ehr.example.org/openehr/v1/ehr/" + Fixtures.EhrId;

    private const string TagsJson =
        """[{"key":"flag","value":"follow-up","target_path":"/name/value","target":{"id":{"_type":"HIER_OBJECT_ID","value":"8849182c-82ad-4088-a07f-48ead4180515"},"type":"COMPOSITION","namespace":"local"},"owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"7d44b88c-4199-4bad-97dc-d78268e01398"},"type":"EHR","namespace":"local"}},{"key":"bare","target":{"id":{"_type":"OBJECT_VERSION_ID","value":"8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::1"},"type":"COMPOSITION","namespace":"local"},"owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"7d44b88c-4199-4bad-97dc-d78268e01398"},"type":"EHR","namespace":"local"}}]""";

    public static TheoryData<string> Targets => new() { "composition", "ehr_status" };

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task GivenVersionedObjectUid_WhenGetTags_ThenGetsTheTargetsTagsAsJson(string target)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, TagsJson);

        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> response = await Get(TestClient.Create(handler), target, Fixtures.VersionedObjectUid);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe($"{Ehr}/{target}/{Fixtures.VersionedObjectUid}/tags");
        request.Header("Accept").ShouldBe("application/json");
        request.Header("If-Match").ShouldBeNull();
        request.Header("Prefer").ShouldBeNull();
        request.Body.ShouldBeNull();
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Value.Count.ShouldBe(2);
    }

    [Fact]
    public async Task GivenVersionUid_WhenGetCompositionTags_ThenTheUidIsOneEscapedSegment()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "[]");

        await TestClient.Create(handler).GetCompositionTagsAsync(Fixtures.EhrId, Fixtures.CompositionVersionUid);

        handler.SingleRequest.Uri.ShouldBe($"{Ehr}/composition/{Fixtures.CompositionVersionUidEscaped}/tags");
    }

    [Fact]
    public async Task GivenVersionUid_WhenGetEhrStatusTags_ThenTheUidIsOneEscapedSegment()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "[]");

        await TestClient.Create(handler).GetEhrStatusTagsAsync(Fixtures.EhrId, Fixtures.EhrStatusVersionUid);

        handler.SingleRequest.Uri.ShouldBe($"{Ehr}/ehr_status/{Fixtures.EhrStatusVersionUidEscaped}/tags");
    }

    [Fact]
    public async Task GivenTags_WhenGetTags_ThenEveryFieldIsDecoded()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, TagsJson);

        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> response = await TestClient.Create(handler).GetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid);

        OpenEhrItemTag full = response.Value[0];
        full.Key.ShouldBe("flag");
        full.Value.ShouldBe("follow-up");
        full.TargetPath.ShouldBe("/name/value");
        full.Target.Id.ShouldBe(Fixtures.VersionedObjectUid);
        full.Target.IdType.ShouldBe("HIER_OBJECT_ID");
        full.Target.Type.ShouldBe("COMPOSITION");
        full.Target.Namespace.ShouldBe("local");
        full.OwnerId.Id.ShouldBe(Fixtures.EhrId);
        full.OwnerId.IdType.ShouldBe("HIER_OBJECT_ID");
        full.OwnerId.Type.ShouldBe("EHR");
        full.OwnerId.Namespace.ShouldBe("local");

        OpenEhrItemTag bare = response.Value[1];
        bare.Key.ShouldBe("bare");
        bare.Value.ShouldBeNull();
        bare.TargetPath.ShouldBeNull();
        bare.Target.Id.ShouldBe(Fixtures.CompositionVersionUid);
        bare.Target.IdType.ShouldBe("OBJECT_VERSION_ID");
    }

    [Fact]
    public async Task GivenNoTags_WhenGetTags_ThenTheListIsEmpty()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "[]");

        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> response = await TestClient.Create(handler).GetEhrStatusTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid);

        response.Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAServerValueOfNull_WhenGetTags_ThenValueAndTargetPathAreNull()
    {
        var handler = new FakeHttpMessageHandler().Respond(
            HttpStatusCode.OK,
            """[{"key":"k","value":null,"target_path":null,"target":{"id":{"_type":"HIER_OBJECT_ID","value":"t"},"type":"EHR_STATUS","namespace":"local"},"owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"o"},"type":"EHR","namespace":"local"}}]""");

        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> response = await TestClient.Create(handler).GetEhrStatusTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid);

        response.Value[0].Value.ShouldBeNull();
        response.Value[0].TargetPath.ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"key":"k"}""")]
    [InlineData("null")]
    [InlineData("""[null]""")]
    [InlineData("""[{}]""")]
    [InlineData("""[{"value":"v","target":{"id":{"_type":"HIER_OBJECT_ID","value":"t"},"type":"EHR_STATUS","namespace":"local"},"owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"o"},"type":"EHR","namespace":"local"}}]""")]
    [InlineData("""[{"key":7,"target":{"id":{"_type":"HIER_OBJECT_ID","value":"t"},"type":"EHR_STATUS","namespace":"local"},"owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"o"},"type":"EHR","namespace":"local"}}]""")]
    [InlineData("""[{"key":"k","value":7,"target":{"id":{"_type":"HIER_OBJECT_ID","value":"t"},"type":"EHR_STATUS","namespace":"local"},"owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"o"},"type":"EHR","namespace":"local"}}]""")]
    [InlineData("""[{"key":"k","owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"o"},"type":"EHR","namespace":"local"}}]""")]
    [InlineData("""[{"key":"k","target":{"id":{"_type":"HIER_OBJECT_ID","value":"t"},"type":"EHR_STATUS","namespace":"local"}}]""")]
    [InlineData("""[{"key":"k","target":"t","owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"o"},"type":"EHR","namespace":"local"}}]""")]
    [InlineData("""[{"key":"k","target":{"type":"EHR_STATUS","namespace":"local"},"owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"o"},"type":"EHR","namespace":"local"}}]""")]
    [InlineData("""[{"key":"k","target":{"id":{"value":"t"},"type":"EHR_STATUS","namespace":"local"},"owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"o"},"type":"EHR","namespace":"local"}}]""")]
    [InlineData("""[{"key":"k","target":{"id":{"_type":"HIER_OBJECT_ID"},"type":"EHR_STATUS","namespace":"local"},"owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"o"},"type":"EHR","namespace":"local"}}]""")]
    [InlineData("""[{"key":"k","target":{"id":{"_type":"HIER_OBJECT_ID","value":"t"},"namespace":"local"},"owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"o"},"type":"EHR","namespace":"local"}}]""")]
    [InlineData("""[{"key":"k","target":{"id":{"_type":"HIER_OBJECT_ID","value":"t"},"type":"EHR_STATUS"},"owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"o"},"type":"EHR","namespace":"local"}}]""")]
    [InlineData("""[{"key":"\uD800","target":{"id":{"_type":"HIER_OBJECT_ID","value":"t"},"type":"EHR_STATUS","namespace":"local"},"owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"o"},"type":"EHR","namespace":"local"}}]""")]
    [InlineData("""[{"key":"k","target":{"id":{"_type":"HIER_OBJECT_ID","value":"\uD800"},"type":"EHR_STATUS","namespace":"local"},"owner_id":{"id":{"_type":"HIER_OBJECT_ID","value":"o"},"type":"EHR","namespace":"local"}}]""")]
    public async Task GivenTagsThatBreakTheShape_WhenGetTags_ThenThrowsUnreadableBodyWithoutParseText(string body)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, body);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        exception.StatusCode.ShouldBe(HttpStatusCode.OK);
        exception.InnerException.ShouldBeNull();
    }

    [Fact]
    public async Task GivenOneBadTagInAList_WhenGetTags_ThenTheWholeBodyIsUnreadable()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, $$"""[{{TagsJson[1..^1]}},{"key":"broken"}]""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Theory]
    [InlineData("application/xml")]
    [InlineData("text/plain")]
    [InlineData(null)]
    public async Task GivenTagsNotLabelledJson_WhenReading_ThenThrowsUnreadableBody(string? mediaType)
    {
        var handler = new FakeHttpMessageHandler()
            .Respond(HttpStatusCode.OK, "[]", mediaType)
            .Respond(HttpStatusCode.OK, "[]", mediaType);
        OpenEhrClient client = TestClient.Create(handler);

        (await Should.ThrowAsync<OpenEhrApiException>(() => client.GetEhrStatusTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid))).Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        (await Should.ThrowAsync<OpenEhrApiException>(() => client.ListEhrTagsAsync(Fixtures.EhrId))).Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Theory]
    [InlineData("application/vnd.example+json")]
    [InlineData("Application/JSON; charset=utf-8")]
    public async Task GivenPlusJsonOrCharsetParameter_WhenGetTags_ThenIsRead(string mediaType)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "[]", mediaType);

        (await TestClient.Create(handler).GetEhrStatusTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid)).Value.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.Created)]
    [InlineData(HttpStatusCode.Accepted)]
    public async Task GivenUnexpectedSuccessStatus_WhenReadingTags_ThenThrowsUnexpectedStatus(HttpStatusCode status)
    {
        var handler = new FakeHttpMessageHandler().Respond(status).Respond(status);
        OpenEhrClient client = TestClient.Create(handler);

        (await Should.ThrowAsync<OpenEhrApiException>(() => client.GetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid))).Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
        (await Should.ThrowAsync<OpenEhrApiException>(() => client.ListEhrTagsAsync(Fixtures.EhrId))).Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.NotAcceptable)]
    [InlineData(HttpStatusCode.NotImplemented)]
    public async Task GivenRejectedStatus_WhenGetTags_ThenThrowsRejectedWithTheServersMessage(HttpStatusCode status)
    {
        var handler = new FakeHttpMessageHandler().Respond(status, """{"message":"No such target.","code":1}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid));

        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        exception.StatusCode.ShouldBe(status);
        exception.ServerMessage.ShouldBe("No such target.");
    }

    [Fact]
    public async Task GivenNoFilters_WhenListEhrTags_ThenGetsTheEhrsTagsWithoutAQuery()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, TagsJson);

        OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> response = await TestClient.Create(handler).ListEhrTagsAsync(Fixtures.EhrId);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe($"{Ehr}/tags");
        request.Header("Accept").ShouldBe("application/json");
        response.Value.Count.ShouldBe(2);
    }

    [Fact]
    public async Task GivenEveryFilter_WhenListEhrTags_ThenEachIsOneEscapedQueryField()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "[]");

        await TestClient.Create(handler).ListEhrTagsAsync(Fixtures.EhrId, key: "a b&c", value: "x=y%41", targetPath: "/name/value");

        handler.SingleRequest.Uri.ShouldBe($"{Ehr}/tags?tag_key=a%20b%26c&tag_value=x%3Dy%2541&tag_target_path=%2Fname%2Fvalue");
    }

    [Fact]
    public async Task GivenOnlyTheKeyFilter_WhenListEhrTags_ThenOnlyTagKeyIsSent()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "[]");

        await TestClient.Create(handler).ListEhrTagsAsync(Fixtures.EhrId, key: "flag");

        handler.SingleRequest.Uri.ShouldBe($"{Ehr}/tags?tag_key=flag");
    }

    [Theory]
    [InlineData("", "v", "/p", "?tag_value=v&tag_target_path=%2Fp")]
    [InlineData("k", "", "/p", "?tag_key=k&tag_target_path=%2Fp")]
    [InlineData("k", "v", "", "?tag_key=k&tag_value=v")]
    [InlineData("", "", "", "")]
    public async Task GivenAnEmptyFilter_WhenListEhrTags_ThenItIsOmittedLikeANullOne(string key, string value, string targetPath, string query)
    {
        // The server treats an empty filter as absent, so it is not sent.
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "[]");

        await TestClient.Create(handler).ListEhrTagsAsync(Fixtures.EhrId, key, value, targetPath);

        handler.SingleRequest.Uri.ShouldBe($"{Ehr}/tags{query}");
    }

    [Theory]
    [InlineData("key")]
    [InlineData("value")]
    [InlineData("targetPath")]
    public async Task GivenInvalidUnicodeFilter_WhenListEhrTags_ThenThrowsWithoutQuotingTheTextAndNothingIsSent(string filter)
    {
        // Built at run time: an attribute argument cannot carry an unpaired surrogate. Escaping would send U+FFFD, a different filter.
        string bad = "secret" + '\uD800';
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "[]");
        OpenEhrClient client = TestClient.Create(handler);

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => client.ListEhrTagsAsync(
            Fixtures.EhrId,
            key: filter == "key" ? bad : null,
            value: filter == "value" ? bad : null,
            targetPath: filter == "targetPath" ? bad : null));

        exception.ParamName.ShouldBe(filter);
        exception.Message.ShouldNotContain("secret");
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task GivenInvalidUnicodeKey_WhenDeleteTags_ThenThrowsWithoutQuotingTheTextAndNothingIsSent(string target)
    {
        // Escaping would turn the lone surrogate into U+FFFD and could delete a different tag.
        string bad = "secret" + '\uD800';
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => Delete(TestClient.Create(handler), target, Fixtures.VersionedObjectUid, bad));

        exception.ParamName.ShouldBe("key");
        exception.Message.ShouldNotContain("secret");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAValidSurrogatePairKey_WhenDeleteTags_ThenItIsEscapedAsItsUtf8Bytes()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        await TestClient.Create(handler).DeleteEhrStatusTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, "\uD83D\uDE00");

        handler.SingleRequest.Uri.ShouldBe($"{Ehr}/ehr_status/{Fixtures.VersionedObjectUid}/tags/%F0%9F%98%80");
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task GivenTags_WhenSetTags_ThenPutsTheWholeListAsJsonWithPreferMinimal(string target)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent, configure: r => r.Headers.TryAddWithoutValidation("Preference-Applied", "return=minimal"));

        OpenEhrWriteResponse<IReadOnlyList<OpenEhrItemTag>> response = await Set(
            TestClient.Create(handler),
            target,
            Fixtures.VersionedObjectUid,
            [new OpenEhrItemTagUpdate("flag", "follow-up", "/name/value"), new OpenEhrItemTagUpdate("bare")]);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("PUT");
        request.Uri.ShouldBe($"{Ehr}/{target}/{Fixtures.VersionedObjectUid}/tags");
        request.Header("Content-Type").ShouldBe("application/json");
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Prefer").ShouldBe("return=minimal");
        request.Header("If-Match").ShouldBeNull();
        request.Body.ShouldBe("""[{"key":"flag","value":"follow-up","target_path":"/name/value"},{"key":"bare"}]""");
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.PreferenceApplied.ShouldBe("return=minimal");
        response.Representation.ShouldBeNull();
        response.Identifier.ShouldBeNull();
    }

    [Fact]
    public async Task GivenNoTags_WhenSetTags_ThenSendsAnEmptyArrayToClearTheList()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        await TestClient.Create(handler).SetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, []);

        handler.SingleRequest.Body.ShouldBe("[]");
    }

    [Fact]
    public async Task GivenNonAsciiAndQuotes_WhenSetTags_ThenTheBodyIsUnescapedUtf8Json()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        await TestClient.Create(handler).SetEhrStatusTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, [new OpenEhrItemTagUpdate("é\"k", "日本\n")]);

        handler.SingleRequest.Body.ShouldBe("""[{"key":"é\"k","value":"日本\n"}]""");
    }

    [Fact]
    public async Task GivenAnEmptyKeyAndValue_WhenSetTags_ThenTheyAreSentAsGiven()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        await TestClient.Create(handler).SetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, [new OpenEhrItemTagUpdate(string.Empty, string.Empty, string.Empty)]);

        handler.SingleRequest.Body.ShouldBe("""[{"key":"","value":"","target_path":""}]""");
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task GivenRepresentation_WhenSetTags_ThenPreferRepresentationAndTheStoredTagsAreReturned(string target)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, TagsJson, configure: r => r.Headers.TryAddWithoutValidation("Preference-Applied", "return=representation"));

        OpenEhrWriteResponse<IReadOnlyList<OpenEhrItemTag>> response = await Set(TestClient.Create(handler), target, Fixtures.VersionedObjectUid, [new OpenEhrItemTagUpdate("flag")], OpenEhrReturn.Representation);

        RecordedRequest request = handler.SingleRequest;
        request.Header("Prefer").ShouldBe("return=representation");
        request.Header("Accept").ShouldBe("application/json");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.PreferenceApplied.ShouldBe("return=representation");
        response.Representation.ShouldNotBeNull().Count.ShouldBe(2);
        response.Representation[0].Key.ShouldBe("flag");
        response.Identifier.ShouldBeNull();
    }

    [Fact]
    public async Task GivenRepresentationAnsweredWith204_WhenSetTags_ThenThereIsNoRepresentation()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        OpenEhrWriteResponse<IReadOnlyList<OpenEhrItemTag>> response = await TestClient.Create(handler)
            .SetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, [], OpenEhrReturn.Representation);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Representation.ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnEmptyRepresentation_WhenSetTags_ThenItIsAnEmptyList()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "[]");

        OpenEhrWriteResponse<IReadOnlyList<OpenEhrItemTag>> response = await TestClient.Create(handler)
            .SetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, [], OpenEhrReturn.Representation);

        response.Representation.ShouldNotBeNull().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""[{"key":"k"}]""", "application/json")]
    [InlineData("[]", "application/xml")]
    [InlineData("[]", "text/plain")]
    [InlineData("[]", null)]
    [InlineData("""{"key":"k"}""", "application/json")]
    public async Task GivenAnUnreadableRepresentation_WhenSetTags_ThenThrowsUnreadableBody(string body, string? mediaType)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, body, mediaType);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).SetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, [], OpenEhrReturn.Representation));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Theory]
    [InlineData(HttpStatusCode.Created)]
    [InlineData(HttpStatusCode.Accepted)]
    [InlineData(HttpStatusCode.NonAuthoritativeInformation)]
    public async Task GivenUnexpectedSuccessStatus_WhenSetTags_ThenThrowsUnexpectedStatus(HttpStatusCode status)
    {
        var handler = new FakeHttpMessageHandler().Respond(status);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).SetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, []));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
        exception.StatusCode.ShouldBe(status);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "The request body must be an array of UPDATE_ITEM_TAG objects.")]
    [InlineData(HttpStatusCode.NotFound, "The target does not exist.")]
    [InlineData(HttpStatusCode.NotAcceptable, "The requested media type is not supported.")]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "Payload Too Large")]
    [InlineData(HttpStatusCode.UnsupportedMediaType, "The request content type is not supported.")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "Unprocessable")]
    [InlineData(HttpStatusCode.NotImplemented, "This server's storage does not support item tags.")]
    public async Task GivenRejectedStatus_WhenSetTags_ThenThrowsRejectedWithTheServersMessage(HttpStatusCode status, string message)
    {
        var handler = new FakeHttpMessageHandler().Respond(status, $$"""{"message":"{{message}}"}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).SetEhrStatusTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, [new OpenEhrItemTagUpdate("k")]));

        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        exception.StatusCode.ShouldBe(status);
        exception.ServerMessage.ShouldBe(message);
        exception.Message.ShouldBe($"The openEHR server rejected the PUT request with status {(int)status} ({status}).");
    }

    [Fact]
    public async Task GivenIdentifierPreference_WhenSetTags_ThenThrowsWithoutSendingBecauseTagsHaveNoIdentifier()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(
            () => TestClient.Create(handler).SetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, [], OpenEhrReturn.Identifier));

        exception.ParamName.ShouldBe("returnPreference");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnUndefinedPreference_WhenSetTags_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => TestClient.Create(handler).SetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, [], (OpenEhrReturn)99));

        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNullTagsOrNullKeyOrNullElement_WhenSetTags_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);
        OpenEhrClient client = TestClient.Create(handler);

        await Should.ThrowAsync<ArgumentNullException>(() => client.SetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, null!));
        Should.Throw<ArgumentNullException>(() => new OpenEhrItemTagUpdate(null!));
        ArgumentException element = await Should.ThrowAsync<ArgumentException>(() => client.SetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, [null!]));

        element.ParamName.ShouldBe("tags");
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("key")]
    [InlineData("value")]
    [InlineData("targetPath")]
    public async Task GivenInvalidUnicode_WhenCreatingATagUpdate_ThenThrowsWithoutQuotingTheTextAndNothingIsSent(string member)
    {
        // Built at run time: an attribute argument cannot carry an unpaired surrogate.
        string bad = "secret" + '\uD800';
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);
        OpenEhrClient client = TestClient.Create(handler);

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => client.SetCompositionTagsAsync(
            Fixtures.EhrId,
            Fixtures.VersionedObjectUid,
            [member switch
            {
                "key" => new OpenEhrItemTagUpdate(bad),
                "value" => new OpenEhrItemTagUpdate("k", bad),
                _ => new OpenEhrItemTagUpdate("k", null, bad),
            }]));

        exception.ParamName.ShouldBe(member);
        exception.Message.ShouldNotContain("secret");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnUnpairedLowSurrogateAndAValidPair_WhenCreatingTagUpdates_ThenOnlyTheUnpairedOneIsRefused()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        Should.Throw<ArgumentException>(() => new OpenEhrItemTagUpdate("a" + '\uDC00' + "b"));
        await TestClient.Create(handler).SetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, [new OpenEhrItemTagUpdate("\uD83D\uDE00")]);

        handler.SingleRequest.Body.ShouldBe("""[{"key":"\uD83D\uDE00"}]""");
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task GivenKey_WhenDeleteTags_ThenDeletesByKeyWithoutBodyOrPrefer(string target)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        OpenEhrResponse response = await Delete(TestClient.Create(handler), target, Fixtures.VersionedObjectUid, "flag");

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("DELETE");
        request.Uri.ShouldBe($"{Ehr}/{target}/{Fixtures.VersionedObjectUid}/tags/flag");
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Prefer").ShouldBeNull();
        request.Header("If-Match").ShouldBeNull();
        request.Header("Content-Type").ShouldBeNull();
        request.Body.ShouldBeNull();
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData("a b", "a%20b")]
    [InlineData("a/b", "a%2Fb")]
    [InlineData("%41", "%2541")]
    [InlineData("literal%2Fkey", "literal%252Fkey")]
    [InlineData("a?b#c", "a%3Fb%23c")]
    [InlineData("é", "%C3%A9")]
    [InlineData("::", "%3A%3A")]
    [InlineData(" ", "%20")]
    [InlineData("...", "...")]
    public async Task GivenKeyNeedingEscapes_WhenDeleteTags_ThenTheKeyIsOneEscapedSegment(string key, string escaped)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        await TestClient.Create(handler).DeleteEhrStatusTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, key);

        handler.SingleRequest.Uri.ShouldBe($"{Ehr}/ehr_status/{Fixtures.VersionedObjectUid}/tags/{escaped}");
    }

    [Theory]
    [InlineData("", "key")]
    [InlineData(".", "key")]
    [InlineData("..", "key")]
    public async Task GivenUnsafeKey_WhenDeleteTags_ThenThrowsWithoutSending(string key, string paramName)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);
        OpenEhrClient client = TestClient.Create(handler);

        (await Should.ThrowAsync<ArgumentException>(() => client.DeleteCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, key))).ParamName.ShouldBe(paramName);
        (await Should.ThrowAsync<ArgumentException>(() => client.DeleteEhrStatusTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, key))).ParamName.ShouldBe(paramName);
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNullKey_WhenDeleteTags_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();

        await Should.ThrowAsync<ArgumentNullException>(() => TestClient.Create(handler).DeleteCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, null!));

        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Created)]
    [InlineData(HttpStatusCode.Accepted)]
    public async Task GivenUnexpectedSuccessStatus_WhenDeleteTags_ThenThrowsUnexpectedStatus(HttpStatusCode status)
    {
        var handler = new FakeHttpMessageHandler().Respond(status, "[]");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).DeleteCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, "k"));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
        exception.StatusCode.ShouldBe(status);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "The tag key cannot be addressed as a single URL path segment.")]
    [InlineData(HttpStatusCode.NotFound, "The target has no tag with this key.")]
    [InlineData(HttpStatusCode.NotImplemented, "This server's storage does not support item tags.")]
    public async Task GivenRejectedStatus_WhenDeleteTags_ThenThrowsRejectedWithTheServersMessage(HttpStatusCode status, string message)
    {
        var handler = new FakeHttpMessageHandler().Respond(status, $$"""{"message":"{{message}}"}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).DeleteCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, "a/b"));

        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        exception.StatusCode.ShouldBe(status);
        exception.ServerMessage.ShouldBe(message);
    }

    [Theory]
    [InlineData("", "ehrId")]
    [InlineData(".", "ehrId")]
    [InlineData("..", "ehrId")]
    public async Task GivenUnsafeEhrId_WhenUsingTags_ThenThrowsWithoutSending(string ehrId, string paramName)
    {
        var handler = new FakeHttpMessageHandler();
        OpenEhrClient client = TestClient.Create(handler);

        (await Should.ThrowAsync<ArgumentException>(() => client.GetCompositionTagsAsync(ehrId, Fixtures.VersionedObjectUid))).ParamName.ShouldBe(paramName);
        (await Should.ThrowAsync<ArgumentException>(() => client.GetEhrStatusTagsAsync(ehrId, Fixtures.VersionedObjectUid))).ParamName.ShouldBe(paramName);
        (await Should.ThrowAsync<ArgumentException>(() => client.SetCompositionTagsAsync(ehrId, Fixtures.VersionedObjectUid, []))).ParamName.ShouldBe(paramName);
        (await Should.ThrowAsync<ArgumentException>(() => client.SetEhrStatusTagsAsync(ehrId, Fixtures.VersionedObjectUid, []))).ParamName.ShouldBe(paramName);
        (await Should.ThrowAsync<ArgumentException>(() => client.DeleteCompositionTagsAsync(ehrId, Fixtures.VersionedObjectUid, "k"))).ParamName.ShouldBe(paramName);
        (await Should.ThrowAsync<ArgumentException>(() => client.DeleteEhrStatusTagsAsync(ehrId, Fixtures.VersionedObjectUid, "k"))).ParamName.ShouldBe(paramName);
        (await Should.ThrowAsync<ArgumentException>(() => client.ListEhrTagsAsync(ehrId))).ParamName.ShouldBe(paramName);
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    public async Task GivenUnsafeUid_WhenUsingTags_ThenThrowsWithoutSending(string uid)
    {
        var handler = new FakeHttpMessageHandler();
        OpenEhrClient client = TestClient.Create(handler);

        (await Should.ThrowAsync<ArgumentException>(() => client.GetCompositionTagsAsync(Fixtures.EhrId, uid))).ParamName.ShouldBe("uidBasedId");
        (await Should.ThrowAsync<ArgumentException>(() => client.GetEhrStatusTagsAsync(Fixtures.EhrId, uid))).ParamName.ShouldBe("uidBasedId");
        (await Should.ThrowAsync<ArgumentException>(() => client.SetCompositionTagsAsync(Fixtures.EhrId, uid, []))).ParamName.ShouldBe("uidBasedId");
        (await Should.ThrowAsync<ArgumentException>(() => client.SetEhrStatusTagsAsync(Fixtures.EhrId, uid, []))).ParamName.ShouldBe("uidBasedId");
        (await Should.ThrowAsync<ArgumentException>(() => client.DeleteCompositionTagsAsync(Fixtures.EhrId, uid, "k"))).ParamName.ShouldBe("uidBasedId");
        (await Should.ThrowAsync<ArgumentException>(() => client.DeleteEhrStatusTagsAsync(Fixtures.EhrId, uid, "k"))).ParamName.ShouldBe("uidBasedId");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenXmlFormat_WhenUsingTags_ThenEverythingStaysJson()
    {
        var handler = new FakeHttpMessageHandler()
            .Respond(HttpStatusCode.OK, TagsJson)
            .Respond(HttpStatusCode.OK, TagsJson)
            .Respond(HttpStatusCode.NoContent)
            .Respond(HttpStatusCode.OK, TagsJson)
            .Respond(HttpStatusCode.NoContent);
        OpenEhrClient client = TestClient.CreateXml(handler);

        await client.GetCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid);
        await client.ListEhrTagsAsync(Fixtures.EhrId);
        await client.SetEhrStatusTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, [new OpenEhrItemTagUpdate("k")]);
        await client.SetEhrStatusTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, [new OpenEhrItemTagUpdate("k")], OpenEhrReturn.Representation);
        await client.DeleteEhrStatusTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, "k");

        handler.Requests.Select(r => r.Header("Accept")).ShouldBe(["application/json", "application/json", "application/json", "application/json", "application/json"]);
        handler.Requests[2].Header("Content-Type").ShouldBe("application/json");
        handler.Requests[2].Body.ShouldBe("""[{"key":"k"}]""");
        handler.Requests[3].Header("Content-Type").ShouldBe("application/json");
    }

    [Fact]
    public async Task GivenATokenProvider_WhenUsingTags_ThenTheCallersBearerTokenIsSent()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);
        OpenEhrClient client = TestClient.Create(handler, _ => ValueTask.FromResult<string?>("caller-token"));

        await client.DeleteCompositionTagsAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, "k");

        handler.SingleRequest.Header("Authorization").ShouldBe("Bearer caller-token");
    }

    private static Task<OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>>> Get(OpenEhrClient client, string target, string uid)
        => target == "composition" ? client.GetCompositionTagsAsync(Fixtures.EhrId, uid) : client.GetEhrStatusTagsAsync(Fixtures.EhrId, uid);

    private static Task<OpenEhrWriteResponse<IReadOnlyList<OpenEhrItemTag>>> Set(OpenEhrClient client, string target, string uid, IReadOnlyList<OpenEhrItemTagUpdate> tags, OpenEhrReturn returnPreference = OpenEhrReturn.Minimal)
        => target == "composition" ? client.SetCompositionTagsAsync(Fixtures.EhrId, uid, tags, returnPreference) : client.SetEhrStatusTagsAsync(Fixtures.EhrId, uid, tags, returnPreference);

    private static Task<OpenEhrResponse> Delete(OpenEhrClient client, string target, string uid, string key)
        => target == "composition" ? client.DeleteCompositionTagsAsync(Fixtures.EhrId, uid, key) : client.DeleteEhrStatusTagsAsync(Fixtures.EhrId, uid, key);
}
