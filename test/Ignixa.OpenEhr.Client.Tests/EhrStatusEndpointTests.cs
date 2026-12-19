// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class EhrStatusEndpointTests
{
    private const string EhrPath = "https://ehr.example.org/openehr/v1/ehr/7d44b88c-4199-4bad-97dc-d78268e01398";

    private const string VersionedEhrStatusJson =
        """{"_type":"VERSIONED_EHR_STATUS","uid":{"_type":"HIER_OBJECT_ID","value":"6cb19121-4307-4648-9da0-d62e4d51f19b"},"owner_id":{"_type":"OBJECT_REF","namespace":"local","type":"EHR","id":{"_type":"HIER_OBJECT_ID","value":"7d44b88c-4199-4bad-97dc-d78268e01398"}},"time_created":{"_type":"DV_DATE_TIME","value":"2024-01-15T10:30:00Z"}}""";

    private const string RevisionHistoryJson =
        """{"_type":"REVISION_HISTORY","items":[{"_type":"REVISION_HISTORY_ITEM","version_id":{"_type":"OBJECT_VERSION_ID","value":"6cb19121-4307-4648-9da0-d62e4d51f19b::openEHRSys.example.com::1"},"audits":[{"_type":"AUDIT_DETAILS","system_id":"openEHRSys.example.com","time_committed":{"_type":"DV_DATE_TIME","value":"2024-01-15T10:30:00Z"},"change_type":{"_type":"DV_CODED_TEXT","value":"creation","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"249"}},"committer":{"_type":"PARTY_SELF"}}]}]}""";

    private const string OriginalVersionJson =
        """{"_type":"ORIGINAL_VERSION","uid":{"_type":"OBJECT_VERSION_ID","value":"6cb19121-4307-4648-9da0-d62e4d51f19b::openEHRSys.example.com::1"},"lifecycle_state":{"_type":"DV_CODED_TEXT","value":"complete","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"532"}},"data":"""
        + Fixtures.EhrStatusJson + "}";

    /// <summary>
    /// <see cref="OriginalVersionJson"/> as canonical XML, written by hand: the root and <c>data</c> carry <c>xsi:type</c>
    /// because their declared types (VERSION, and the generic parameter) do not name the concrete type.
    /// </summary>
    private static string OriginalVersionXml(string namespaceUri) =>
        $"""<?xml version="1.0" encoding="utf-8"?><version xmlns="{namespaceUri}" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:type="ORIGINAL_VERSION"><uid><value>6cb19121-4307-4648-9da0-d62e4d51f19b::openEHRSys.example.com::1</value></uid><data xsi:type="EHR_STATUS" archetype_node_id="openEHR-EHR-EHR_STATUS.generic.v1"><name><value>EHR Status</value></name><subject/><is_queryable>true</is_queryable><is_modifiable>true</is_modifiable></data><lifecycle_state><value>complete</value><defining_code><terminology_id><value>openehr</value></terminology_id><code_string>532</code_string></defining_code></lifecycle_state></version>""";

    [Fact]
    public async Task GivenEhrId_WhenGetEhrStatus_ThenGetsLatestAndReadsEtag()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrStatusJson, configure: r =>
            r.Headers.TryAddWithoutValidation("ETag", $"W/\"{Fixtures.EhrStatusVersionUid}\""));

        OpenEhrResponse<EhrStatus> response = await TestClient.Create(handler).GetEhrStatusAsync(Fixtures.EhrId);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe($"{EhrPath}/ehr_status");
        request.Header("Accept").ShouldBe("application/json");
        response.ETag.ShouldBe(Fixtures.EhrStatusVersionUid);
        response.Value.IsQueryable.ShouldBeTrue();
        response.Value.Subject.ShouldBeOfType<PartySelf>();
    }

    [Theory]
    [InlineData(2024, 1, 15, 10, 30, 0, 500, 1, "2024-01-15T10%3A30%3A00.5%2B01%3A00")]
    [InlineData(2024, 1, 15, 10, 30, 0, 0, 0, "2024-01-15T10%3A30%3A00%2B00%3A00")]
    [InlineData(2023, 12, 31, 23, 59, 59, 123, -5, "2023-12-31T23%3A59%3A59.123-05%3A00")]
    public async Task GivenVersionAtTime_WhenGetEhrStatus_ThenSendsExtendedIsoTimestamp(int year, int month, int day, int hour, int minute, int second, int millisecond, int offsetHours, string expectedQueryValue)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrStatusJson);
        var at = new DateTimeOffset(year, month, day, hour, minute, second, millisecond, TimeSpan.FromHours(offsetHours));

        await TestClient.Create(handler).GetEhrStatusAsync(Fixtures.EhrId, at);

        handler.SingleRequest.Uri.ShouldBe($"{EhrPath}/ehr_status?version_at_time={expectedQueryValue}");
    }

    [Fact]
    public async Task GivenVersionUid_WhenGetEhrStatusByVersion_ThenEscapesVersionUid()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrStatusJson);

        await TestClient.Create(handler).GetEhrStatusByVersionAsync(Fixtures.EhrId, Fixtures.EhrStatusVersionUid);

        handler.SingleRequest.Uri.ShouldBe($"{EhrPath}/ehr_status/{Fixtures.EhrStatusVersionUidEscaped}");
    }

    [Fact]
    public async Task GivenPrecedingVersion_WhenUpdateEhrStatus_ThenPutsWithIfMatchAndCanonicalBody()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent, configure: r =>
        {
            r.Headers.TryAddWithoutValidation("ETag", "W/\"6cb19121-4307-4648-9da0-d62e4d51f19b::openEHRSys.example.com::2\"");
            r.Headers.Location = new Uri($"{EhrPath}/ehr_status/6cb19121-4307-4648-9da0-d62e4d51f19b%3A%3AopenEHRSys.example.com%3A%3A2");
        });

        OpenEhrWriteResponse<EhrStatus> response = await TestClient.Create(handler).UpdateEhrStatusAsync(Fixtures.EhrId, Fixtures.EhrStatusVersionUid, Fixtures.EhrStatus());

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("PUT");
        request.Uri.ShouldBe($"{EhrPath}/ehr_status");
        request.Header("If-Match").ShouldBe($"\"{Fixtures.EhrStatusVersionUid}\"");
        request.Header("Prefer").ShouldBe("return=minimal");
        request.Header("Content-Type").ShouldBe("application/json");
        request.Body.ShouldBe(Fixtures.EhrStatusJson);
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.ETag.ShouldBe("6cb19121-4307-4648-9da0-d62e4d51f19b::openEHRSys.example.com::2");
        response.Location.ShouldBeNull();
        response.Representation.ShouldBeNull();
    }

    [Fact]
    public async Task GivenPreferRepresentation_WhenUpdateEhrStatus_ThenParsesReturnedStatus()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrStatusJson);

        OpenEhrWriteResponse<EhrStatus> response = await TestClient.Create(handler).UpdateEhrStatusAsync(
            Fixtures.EhrId, Fixtures.EhrStatusVersionUid, Fixtures.EhrStatus(), returnPreference: OpenEhrReturn.Representation);

        handler.SingleRequest.Header("Prefer").ShouldBe("return=representation");
        response.Representation.ShouldNotBeNull().ArchetypeNodeId.ShouldBe("openEHR-EHR-EHR_STATUS.generic.v1");
    }

    [Fact]
    public async Task GivenCommitMetadata_WhenUpdateEhrStatus_ThenSendsVersionAndAuditHeaders()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);
        var commit = new OpenEhrCommitMetadata { LifecycleStateCode = "532", ChangeTypeCode = "251", CommitterName = "Dr Example" };

        await TestClient.Create(handler).UpdateEhrStatusAsync(Fixtures.EhrId, Fixtures.EhrStatusVersionUid, Fixtures.EhrStatus(), commit);

        handler.SingleRequest.Header("openehr-version").ShouldBe("lifecycle_state.code_string=\"532\"");
        handler.SingleRequest.Header("openehr-audit-details").ShouldBe("change_type.code_string=\"251\",committer.name=\"Dr Example\"");
    }

    [Theory]
    [InlineData("not-a-version-uid")]
    [InlineData("6cb19121::sys::1\"")]
    [InlineData("6cb1\"9121::sys::1")]
    [InlineData("6cb19121::s\\ys::1")]
    [InlineData("6cb19121::sys\r\nX-Injected: 1::1")]
    public async Task GivenInvalidPrecedingVersionUid_WhenUpdateEhrStatus_ThenThrowsWithoutSending(string precedingVersionUid)
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(
            () => TestClient.Create(handler).UpdateEhrStatusAsync(Fixtures.EhrId, precedingVersionUid, Fixtures.EhrStatus()));

        exception.ParamName.ShouldBe("precedingVersionUid");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenEhrId_WhenGetVersionedEhrStatus_ThenParsesVersionedObject()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, VersionedEhrStatusJson);

        OpenEhrResponse<VersionedEhrStatus> response = await TestClient.Create(handler).GetVersionedEhrStatusAsync(Fixtures.EhrId);

        handler.SingleRequest.Method.ShouldBe("GET");
        handler.SingleRequest.Uri.ShouldBe($"{EhrPath}/versioned_ehr_status");
        response.Value.Uid.ShouldNotBeNull().Value.ShouldBe("6cb19121-4307-4648-9da0-d62e4d51f19b");
    }

    [Fact]
    public async Task GivenEhrId_WhenGetEhrStatusRevisionHistory_ThenParsesItems()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, RevisionHistoryJson);

        OpenEhrResponse<RevisionHistory> response = await TestClient.Create(handler).GetEhrStatusRevisionHistoryAsync(Fixtures.EhrId);

        handler.SingleRequest.Uri.ShouldBe($"{EhrPath}/versioned_ehr_status/revision_history");
        response.Value.Items.ShouldNotBeNull().ShouldHaveSingleItem().VersionId.ShouldNotBeNull().Value.ShouldBe(Fixtures.EhrStatusVersionUid);
    }

    [Fact]
    public async Task GivenVersionAtTime_WhenGetEhrStatusVersion_ThenParsesOriginalVersion()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, OriginalVersionJson);

        OpenEhrResponse<Version<EhrStatus>> response = await TestClient.Create(handler).GetEhrStatusVersionAsync(
            Fixtures.EhrId, new DateTimeOffset(2024, 1, 15, 10, 30, 0, TimeSpan.Zero));

        handler.SingleRequest.Uri.ShouldBe($"{EhrPath}/versioned_ehr_status/version?version_at_time=2024-01-15T10%3A30%3A00%2B00%3A00");
        OriginalVersion<EhrStatus> version = response.Value.ShouldBeOfType<OriginalVersion<EhrStatus>>();
        version.Uid.ShouldNotBeNull().Value.ShouldBe(Fixtures.EhrStatusVersionUid);
        version.Data.ShouldNotBeNull().IsModifiable.ShouldBeTrue();
    }

    [Theory]
    [InlineData(OpenEhrXml.V1NamespaceUri)]
    [InlineData(OpenEhrXml.V2NamespaceUri)]
    public async Task GivenCanonicalXml_WhenGetEhrStatusVersion_ThenDecodesOriginalVersion(string namespaceUri)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, OriginalVersionXml(namespaceUri), "application/xml");

        OpenEhrResponse<Version<EhrStatus>> response = await TestClient.CreateXml(handler).GetEhrStatusVersionAsync(Fixtures.EhrId);

        OriginalVersion<EhrStatus> version = response.Value.ShouldBeOfType<OriginalVersion<EhrStatus>>();
        version.Uid.ShouldNotBeNull().Value.ShouldBe("6cb19121-4307-4648-9da0-d62e4d51f19b::openEHRSys.example.com::1");
        version.LifecycleState.ShouldNotBeNull().DefiningCode.ShouldNotBeNull().CodeString.ShouldBe("532");
        version.Data.ShouldNotBeNull().Name.ShouldNotBeNull().Value.ShouldBe("EHR Status");
        OpenEhrJson.Serialize(response.Value).ShouldBe(OriginalVersionJson);
    }

    [Fact]
    public async Task GivenNoTime_WhenGetEhrStatusVersion_ThenOmitsQuery()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, OriginalVersionJson);

        await TestClient.Create(handler).GetEhrStatusVersionAsync(Fixtures.EhrId);

        handler.SingleRequest.Uri.ShouldBe($"{EhrPath}/versioned_ehr_status/version");
    }

    [Fact]
    public async Task GivenVersionUid_WhenGetEhrStatusVersionById_ThenEscapesVersionUid()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, OriginalVersionJson);

        await TestClient.Create(handler).GetEhrStatusVersionByIdAsync(Fixtures.EhrId, Fixtures.EhrStatusVersionUid);

        handler.SingleRequest.Uri.ShouldBe($"{EhrPath}/versioned_ehr_status/version/{Fixtures.EhrStatusVersionUidEscaped}");
    }
}
