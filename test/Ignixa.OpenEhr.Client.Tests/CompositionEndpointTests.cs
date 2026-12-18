// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class CompositionEndpointTests
{
    private const string EhrPath = "https://ehr.example.org/openehr/v1/ehr/7d44b88c-4199-4bad-97dc-d78268e01398";

    private const string VersionedCompositionJson =
        """{"_type":"VERSIONED_COMPOSITION","uid":{"_type":"HIER_OBJECT_ID","value":"8849182c-82ad-4088-a07f-48ead4180515"},"owner_id":{"_type":"OBJECT_REF","namespace":"local","type":"EHR","id":{"_type":"HIER_OBJECT_ID","value":"7d44b88c-4199-4bad-97dc-d78268e01398"}},"time_created":{"_type":"DV_DATE_TIME","value":"2024-01-15T10:30:00Z"}}""";

    private const string RevisionHistoryJson =
        """{"_type":"REVISION_HISTORY","items":[{"_type":"REVISION_HISTORY_ITEM","version_id":{"_type":"OBJECT_VERSION_ID","value":"8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::1"}},{"_type":"REVISION_HISTORY_ITEM","version_id":{"_type":"OBJECT_VERSION_ID","value":"8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::2"}}]}""";

    /// <summary><see cref="RevisionHistoryJson"/> as canonical XML, written by hand: one <c>items</c> element per item, in order.</summary>
    private static string RevisionHistoryXml(string namespaceUri) =>
        $"""<?xml version="1.0" encoding="utf-8"?><revision_history xmlns="{namespaceUri}" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:type="REVISION_HISTORY"><items><version_id><value>8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::1</value></version_id></items><items><version_id><value>8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::2</value></version_id></items></revision_history>""";

    private const string OriginalVersionJson =
        """{"_type":"ORIGINAL_VERSION","uid":{"_type":"OBJECT_VERSION_ID","value":"8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::1"},"lifecycle_state":{"_type":"DV_CODED_TEXT","value":"complete","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"532"}},"data":"""
        + Fixtures.CompositionJson + "}";

    [Fact]
    public async Task GivenComposition_WhenCreateComposition_ThenPostsCanonicalJsonAndReadsLocation()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, configure: r =>
        {
            r.Headers.TryAddWithoutValidation("ETag", $"W/\"{Fixtures.CompositionVersionUid}\"");
            r.Headers.Location = new Uri($"{EhrPath}/composition/{Fixtures.CompositionVersionUidEscaped}");
        });

        OpenEhrWriteResponse<Composition> response = await TestClient.Create(handler).CreateCompositionAsync(Fixtures.EhrId, Fixtures.Composition());

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("POST");
        request.Uri.ShouldBe($"{EhrPath}/composition");
        request.Header("Content-Type").ShouldBe("application/json");
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Prefer").ShouldBe("return=minimal");
        request.Header("openehr-version").ShouldBeNull();
        request.Header("openehr-audit-details").ShouldBeNull();
        request.Body.ShouldBe(Fixtures.CompositionJson);
        response.ETag.ShouldBe(Fixtures.CompositionVersionUid);
        response.Location.ShouldBe(new Uri($"{EhrPath}/composition/{Fixtures.CompositionVersionUidEscaped}"));
    }

    [Fact]
    public async Task GivenPreferIdentifier_WhenCreateComposition_ThenReturnsVersionUid()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, $$"""{"uid":"{{Fixtures.CompositionVersionUid}}"}""");

        OpenEhrWriteResponse<Composition> response = await TestClient.Create(handler).CreateCompositionAsync(
            Fixtures.EhrId, Fixtures.Composition(), returnPreference: OpenEhrReturn.Identifier);

        handler.SingleRequest.Header("Prefer").ShouldBe("return=identifier");
        response.Identifier.ShouldBe(Fixtures.CompositionVersionUid);
        response.Representation.ShouldBeNull();
    }

    [Fact]
    public async Task GivenPreferRepresentation_WhenCreateComposition_ThenParsesComposition()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, Fixtures.CompositionJson);

        OpenEhrWriteResponse<Composition> response = await TestClient.Create(handler).CreateCompositionAsync(
            Fixtures.EhrId, Fixtures.Composition(), returnPreference: OpenEhrReturn.Representation);

        Composition composition = response.Representation.ShouldNotBeNull();
        composition.Category.ShouldNotBeNull().DefiningCode.ShouldNotBeNull().CodeString.ShouldBe("433");
        response.Identifier.ShouldBeNull();
    }

    [Fact]
    public async Task GivenServerIgnoresPrefer_WhenCreateCompositionWithUnexpectedBody_ThenThrowsInvalidResponse()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, "<html>created</html>", "text/html");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).CreateCompositionAsync(Fixtures.EhrId, Fixtures.Composition()));

        exception.StatusCode.ShouldBe(HttpStatusCode.Created);
        exception.Message.ShouldBe("The openEHR server sent an invalid response to the POST request with status 201 (Created): the body could not be read as the expected representation.");
        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenVersionUid_WhenGetComposition_ThenEscapesUidAndParsesComposition()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.CompositionJson, configure: r =>
            r.Headers.TryAddWithoutValidation("ETag", $"\"{Fixtures.CompositionVersionUid}\""));

        OpenEhrResponse<Composition?> response = await TestClient.Create(handler).GetCompositionAsync(Fixtures.EhrId, Fixtures.CompositionVersionUid);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe($"{EhrPath}/composition/{Fixtures.CompositionVersionUidEscaped}");
        request.Header("Accept").ShouldBe("application/json");
        response.ETag.ShouldBe(Fixtures.CompositionVersionUid);
        response.Value.ShouldNotBeNull().ArchetypeNodeId.ShouldBe("openEHR-EHR-COMPOSITION.encounter.v1");
    }

    [Fact]
    public async Task GivenVersionedObjectUidAndTime_WhenGetComposition_ThenSendsVersionAtTime()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.CompositionJson);

        await TestClient.Create(handler).GetCompositionAsync(
            Fixtures.EhrId, Fixtures.VersionedObjectUid, new DateTimeOffset(2024, 1, 15, 10, 30, 0, TimeSpan.Zero));

        handler.SingleRequest.Uri.ShouldBe($"{EhrPath}/composition/{Fixtures.VersionedObjectUid}?version_at_time=2024-01-15T10%3A30%3A00%2B00%3A00");
    }

    [Fact]
    public async Task GivenDeletedComposition_WhenGetCompositionReturns204_ThenValueIsNull()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        OpenEhrResponse<Composition?> response = await TestClient.Create(handler).GetCompositionAsync(Fixtures.EhrId, Fixtures.CompositionVersionUid);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Value.ShouldBeNull();
    }

    [Fact]
    public async Task GivenPrecedingVersion_WhenUpdateComposition_ThenPutsToVersionedObjectWithIfMatch()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.CompositionJson, configure: r =>
            r.Headers.TryAddWithoutValidation("ETag", $"W/\"{Fixtures.NextCompositionVersionUid}\""));

        OpenEhrWriteResponse<Composition> response = await TestClient.Create(handler).UpdateCompositionAsync(
            Fixtures.EhrId, Fixtures.VersionedObjectUid, Fixtures.CompositionVersionUid, Fixtures.Composition(), returnPreference: OpenEhrReturn.Representation);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("PUT");
        request.Uri.ShouldBe($"{EhrPath}/composition/{Fixtures.VersionedObjectUid}");
        request.Header("If-Match").ShouldBe($"\"{Fixtures.CompositionVersionUid}\"");
        request.Header("Prefer").ShouldBe("return=representation");
        request.Body.ShouldBe(Fixtures.CompositionJson);
        response.ETag.ShouldBe(Fixtures.NextCompositionVersionUid);
        response.Representation.ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenInvalidPrecedingVersionUid_WhenUpdateComposition_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).UpdateCompositionAsync(
            Fixtures.EhrId, Fixtures.VersionedObjectUid, Fixtures.VersionedObjectUid, Fixtures.Composition()));

        exception.ParamName.ShouldBe("precedingVersionUid");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenCommitMetadata_WhenDeleteComposition_ThenDeletesPrecedingVersionWithAuditHeaders()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent, configure: r =>
            r.Headers.TryAddWithoutValidation("ETag", $"W/\"{Fixtures.NextCompositionVersionUid}\""));
        var commit = new OpenEhrCommitMetadata { ChangeTypeCode = "523", Description = "Entered in error" };

        OpenEhrResponse response = await TestClient.Create(handler).DeleteCompositionAsync(Fixtures.EhrId, Fixtures.CompositionVersionUid, commit);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("DELETE");
        request.Uri.ShouldBe($"{EhrPath}/composition/{Fixtures.CompositionVersionUidEscaped}");
        request.Header("openehr-audit-details").ShouldBe("change_type.code_string=\"523\",description.value=\"Entered in error\"");
        request.Header("openehr-version").ShouldBeNull();
        request.Body.ShouldBeNull();
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.ETag.ShouldBe(Fixtures.NextCompositionVersionUid);
    }

    [Fact]
    public async Task GivenVersionedObjectUid_WhenGetVersionedComposition_ThenParsesVersionedObject()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, VersionedCompositionJson);

        OpenEhrResponse<VersionedComposition> response = await TestClient.Create(handler).GetVersionedCompositionAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid);

        handler.SingleRequest.Method.ShouldBe("GET");
        handler.SingleRequest.Uri.ShouldBe($"{EhrPath}/versioned_composition/{Fixtures.VersionedObjectUid}");
        response.Value.Uid.ShouldNotBeNull().Value.ShouldBe(Fixtures.VersionedObjectUid);
        response.Value.OwnerId.ShouldNotBeNull().Id.ShouldNotBeNull().Value.ShouldBe(Fixtures.EhrId);
    }

    [Fact]
    public async Task GivenVersionedObjectUid_WhenGetCompositionRevisionHistory_ThenParsesItemsInOrder()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, RevisionHistoryJson);

        OpenEhrResponse<RevisionHistory> response = await TestClient.Create(handler).GetCompositionRevisionHistoryAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid);

        handler.SingleRequest.Uri.ShouldBe($"{EhrPath}/versioned_composition/{Fixtures.VersionedObjectUid}/revision_history");
        response.Value.Items.ShouldNotBeNull().Select(i => i.VersionId!.Value)
            .ShouldBe([Fixtures.CompositionVersionUid, Fixtures.NextCompositionVersionUid]);
    }

    [Theory]
    [InlineData(OpenEhrXml.V1NamespaceUri)]
    [InlineData(OpenEhrXml.V2NamespaceUri)]
    public async Task GivenCanonicalXml_WhenGetCompositionRevisionHistory_ThenDecodesItemsInOrder(string namespaceUri)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, RevisionHistoryXml(namespaceUri), "application/xml");

        OpenEhrResponse<RevisionHistory> response = await TestClient.CreateXml(handler).GetCompositionRevisionHistoryAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid);

        // The same values RevisionHistoryJson decodes to. The JSON itself is not compared: XML cannot tell an absent
        // repeated element from an empty one, so each item's (required) audits decode as an empty list, not as absent.
        response.Value.Items.ShouldNotBeNull().Select(i => i.VersionId!.Value).ShouldBe(
            ["8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::1", "8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::2"]);
    }

    [Fact]
    public async Task GivenVersionAtTime_WhenGetCompositionVersion_ThenParsesOriginalVersion()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, OriginalVersionJson);

        OpenEhrResponse<Version<Composition>> response = await TestClient.Create(handler).GetCompositionVersionAsync(
            Fixtures.EhrId, Fixtures.VersionedObjectUid, new DateTimeOffset(2024, 1, 15, 10, 30, 0, TimeSpan.Zero));

        handler.SingleRequest.Uri.ShouldBe($"{EhrPath}/versioned_composition/{Fixtures.VersionedObjectUid}/version?version_at_time=2024-01-15T10%3A30%3A00%2B00%3A00");
        OriginalVersion<Composition> version = response.Value.ShouldBeOfType<OriginalVersion<Composition>>();
        version.Data.ShouldNotBeNull().ArchetypeNodeId.ShouldBe("openEHR-EHR-COMPOSITION.encounter.v1");
    }

    [Fact]
    public async Task GivenVersionUid_WhenGetCompositionVersionById_ThenEscapesVersionUid()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, OriginalVersionJson);

        await TestClient.Create(handler).GetCompositionVersionByIdAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, Fixtures.CompositionVersionUid);

        handler.SingleRequest.Uri.ShouldBe(
            $"{EhrPath}/versioned_composition/{Fixtures.VersionedObjectUid}/version/{Fixtures.CompositionVersionUidEscaped}");
    }
}
