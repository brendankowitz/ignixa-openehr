// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Xml.Linq;
using Ignixa.OpenEhr.Client.Tests.TestSupport;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client.Tests;

/// <summary>
/// What an XML-mode client puts on the wire: canonical XML RM bodies in the chosen namespace, and an Accept that prefers
/// XML but lets the server fall back to JSON for RM reads and representation writes. Each request is answered with 404 so
/// only the request is in question.
/// </summary>
public sealed class XmlFormatRequestTests
{
    private const string PreferXml = "application/xml, application/json;q=0.1";

    public static TheoryData<string> RmReads => new()
    {
        "GetEhr",
        "GetEhrBySubject",
        "GetEhrStatus",
        "GetEhrStatusByVersion",
        "GetVersionedEhrStatus",
        "GetEhrStatusRevisionHistory",
        "GetEhrStatusVersion",
        "GetEhrStatusVersionById",
        "GetComposition",
        "GetVersionedComposition",
        "GetCompositionRevisionHistory",
        "GetCompositionVersion",
        "GetCompositionVersionById",
        "GetContribution",
    };

    public static TheoryData<string> RmWrites => new()
    {
        "CreateEhr",
        "CreateEhrWithId",
        "UpdateEhrStatus",
        "CreateComposition",
        "UpdateComposition",
        "CreateContribution",
    };

    [Theory]
    [MemberData(nameof(RmReads))]
    public async Task GivenXmlFormat_WhenReadingRm_ThenAcceptPrefersXmlWithJsonFallback(string call)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NotFound);

        await Should.ThrowAsync<OpenEhrApiException>(() => Read(TestClient.CreateXml(handler), call));

        handler.SingleRequest.Header("Accept").ShouldBe(PreferXml);
    }

    [Theory]
    [MemberData(nameof(RmReads))]
    public async Task GivenJsonFormat_WhenReadingRm_ThenAcceptIsJson(string call)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NotFound);

        await Should.ThrowAsync<OpenEhrApiException>(() => Read(TestClient.Create(handler), call));

        handler.SingleRequest.Header("Accept").ShouldBe("application/json");
    }

    [Theory]
    [MemberData(nameof(RmWrites))]
    public async Task GivenXmlFormatAndRepresentation_WhenWritingRm_ThenAcceptPrefersXmlWithJsonFallback(string call)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NotFound);

        await Should.ThrowAsync<OpenEhrApiException>(() => Write(TestClient.CreateXml(handler), call, OpenEhrReturn.Representation));

        handler.SingleRequest.Header("Accept").ShouldBe(PreferXml);
        handler.SingleRequest.Header("Prefer").ShouldBe("return=representation");
    }

    [Theory]
    [MemberData(nameof(RmWrites))]
    public async Task GivenXmlFormatAndIdentifier_WhenWritingRm_ThenAcceptStaysJson(string call)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NotFound);

        await Should.ThrowAsync<OpenEhrApiException>(() => Write(TestClient.CreateXml(handler), call, OpenEhrReturn.Identifier));

        handler.SingleRequest.Header("Accept").ShouldBe("application/json");
    }

    [Theory]
    [MemberData(nameof(RmWrites))]
    public async Task GivenXmlFormatAndMinimal_WhenWritingRm_ThenAcceptStaysJson(string call)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NotFound);

        await Should.ThrowAsync<OpenEhrApiException>(() => Write(TestClient.CreateXml(handler), call, OpenEhrReturn.Minimal));

        handler.SingleRequest.Header("Accept").ShouldBe("application/json");
    }

    [Theory]
    [MemberData(nameof(RmWrites))]
    public async Task GivenJsonFormatAndRepresentation_WhenWritingRm_ThenAcceptIsJson(string call)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NotFound);

        await Should.ThrowAsync<OpenEhrApiException>(() => Write(TestClient.Create(handler), call, OpenEhrReturn.Representation));

        handler.SingleRequest.Header("Accept").ShouldBe("application/json");
    }

    [Theory]
    [InlineData("CreateEhr", OpenEhrXmlNamespace.V2, OpenEhrXml.V2NamespaceUri)]
    [InlineData("CreateEhr", OpenEhrXmlNamespace.V1, OpenEhrXml.V1NamespaceUri)]
    [InlineData("CreateEhrWithId", OpenEhrXmlNamespace.V2, OpenEhrXml.V2NamespaceUri)]
    [InlineData("CreateEhrWithId", OpenEhrXmlNamespace.V1, OpenEhrXml.V1NamespaceUri)]
    [InlineData("UpdateEhrStatus", OpenEhrXmlNamespace.V2, OpenEhrXml.V2NamespaceUri)]
    [InlineData("UpdateEhrStatus", OpenEhrXmlNamespace.V1, OpenEhrXml.V1NamespaceUri)]
    public async Task GivenXmlFormat_WhenSendingEhrStatus_ThenBodyIsCanonicalXmlInNamespace(string call, OpenEhrXmlNamespace ns, string namespaceUri)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NotFound);

        await Should.ThrowAsync<OpenEhrApiException>(() => Write(TestClient.CreateXml(handler, ns), call, OpenEhrReturn.Minimal));

        RecordedRequest request = handler.SingleRequest;
        request.Header("Content-Type").ShouldBe("application/xml");
        string body = request.Body.ShouldNotBeNull();
        XDocument.Parse(body).Root.ShouldNotBeNull().Name.ShouldBe(XName.Get("ehr_status", namespaceUri));
        OpenEhrJson.Serialize(OpenEhrXml.Deserialize<EhrStatus>(body)).ShouldBe(Fixtures.EhrStatusJson);
    }

    [Theory]
    [InlineData("CreateEhr")]
    [InlineData("UpdateEhrStatus")]
    [InlineData("CreateComposition")]
    [InlineData("UpdateComposition")]
    public async Task GivenXmlFormat_WhenSendingRm_ThenTheBytesAreUtf8WithoutAMarkAndDeclareUtf8(string call)
    {
        // The server reads an RM XML body by its declaration, so the declaration must agree with the bytes; no charset is needed.
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NotFound);

        await Should.ThrowAsync<OpenEhrApiException>(() => Write(TestClient.CreateXml(handler), call, OpenEhrReturn.Minimal));

        byte[] bytes = handler.SingleRequest.BodyBytes.ShouldNotBeNull();
        bytes.AsSpan(0, 3).SequenceEqual((byte[])[0xEF, 0xBB, 0xBF]).ShouldBeFalse();
        System.Text.Encoding.UTF8.GetString(bytes).ShouldStartWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
    }

    [Theory]
    [InlineData("CreateEhr")]
    [InlineData("CreateEhrWithId")]
    [InlineData("UpdateEhrStatus")]
    [InlineData("CreateComposition")]
    [InlineData("UpdateComposition")]
    public async Task GivenXmlFormatAndControlCharacter_WhenWritingRm_ThenThrowsOpenEhrXmlExceptionAndSendsNothing(string call)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);
        string unrepresentable = "a" + (char)1; // U+0001 is not a legal XML 1.0 character

        await Should.ThrowAsync<OpenEhrXmlException>(() => WriteUnrepresentable(TestClient.CreateXml(handler), call, unrepresentable));

        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("CreateComposition", OpenEhrXmlNamespace.V2, OpenEhrXml.V2NamespaceUri)]
    [InlineData("CreateComposition", OpenEhrXmlNamespace.V1, OpenEhrXml.V1NamespaceUri)]
    [InlineData("UpdateComposition", OpenEhrXmlNamespace.V2, OpenEhrXml.V2NamespaceUri)]
    [InlineData("UpdateComposition", OpenEhrXmlNamespace.V1, OpenEhrXml.V1NamespaceUri)]
    public async Task GivenXmlFormat_WhenSendingComposition_ThenBodyIsCanonicalXmlInNamespace(string call, OpenEhrXmlNamespace ns, string namespaceUri)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NotFound);

        await Should.ThrowAsync<OpenEhrApiException>(() => Write(TestClient.CreateXml(handler, ns), call, OpenEhrReturn.Minimal));

        RecordedRequest request = handler.SingleRequest;
        request.Header("Content-Type").ShouldBe("application/xml");
        string body = request.Body.ShouldNotBeNull();
        XDocument.Parse(body).Root.ShouldNotBeNull().Name.ShouldBe(XName.Get("composition", namespaceUri));
        OpenEhrJson.Serialize(OpenEhrXml.Deserialize<Composition>(body)).ShouldBe(Fixtures.CompositionJson);
    }

    [Fact]
    public async Task GivenXmlFormatAndNoStatus_WhenCreateEhr_ThenSendsNoBody()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);

        await TestClient.CreateXml(handler).CreateEhrAsync();

        handler.SingleRequest.Body.ShouldBeNull();
        handler.SingleRequest.Header("Content-Type").ShouldBeNull();
    }

    [Fact]
    public async Task GivenXmlFormat_WhenUpdatingEhrStatus_ThenKeepsOtherHeaders()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);
        var commit = new OpenEhrCommitMetadata { LifecycleStateCode = "532" };

        await TestClient.CreateXml(handler).UpdateEhrStatusAsync(Fixtures.EhrId, Fixtures.EhrStatusVersionUid, Fixtures.EhrStatus(), commit);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("PUT");
        request.Uri.ShouldBe($"{Fixtures.BaseUri}ehr/{Fixtures.EhrId}/ehr_status");
        request.Header("If-Match").ShouldBe($"\"{Fixtures.EhrStatusVersionUid}\"");
        request.Header("Prefer").ShouldBe("return=minimal");
        request.Header("openehr-version").ShouldBe("lifecycle_state.code_string=\"532\"");
    }

    [Fact]
    public async Task GivenXmlFormat_WhenJsonOnlyEndpointsAreCalled_ThenAcceptStaysJson()
    {
        var handler = new FakeHttpMessageHandler()
            .Respond(HttpStatusCode.NotFound)
            .Respond(HttpStatusCode.NotFound)
            .Respond(HttpStatusCode.NotFound)
            .Respond(HttpStatusCode.NotFound)
            .Respond(HttpStatusCode.NotFound);
        OpenEhrClient client = TestClient.CreateXml(handler);

        await Should.ThrowAsync<OpenEhrApiException>(() => client.GetSystemOptionsAsync());
        await Should.ThrowAsync<OpenEhrApiException>(() => client.ListTemplatesAsync());
        await Should.ThrowAsync<OpenEhrApiException>(() => client.ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e")));
        await Should.ThrowAsync<OpenEhrApiException>(() => client.ExecuteAqlWithGetAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e")));
        await Should.ThrowAsync<OpenEhrApiException>(() => client.DeleteCompositionAsync(Fixtures.EhrId, Fixtures.CompositionVersionUid));

        handler.Requests.Select(r => r.Header("Accept")).ShouldAllBe(accept => accept == "application/json");
        handler.Requests[2].Header("Content-Type").ShouldBe("application/json");
    }

    [Fact]
    public async Task GivenXmlFormat_WhenGetTemplate_ThenAcceptStaysXml()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NotFound);

        await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.CreateXml(handler).GetTemplateAsync("t1"));

        handler.SingleRequest.Header("Accept").ShouldBe("application/xml");
    }

    private static Task Read(OpenEhrClient client, string call)
    {
        return call switch
        {
            "GetEhr" => client.GetEhrAsync(Fixtures.EhrId),
            "GetEhrBySubject" => client.GetEhrBySubjectAsync("patient-1", "mrn"),
            "GetEhrStatus" => client.GetEhrStatusAsync(Fixtures.EhrId),
            "GetEhrStatusByVersion" => client.GetEhrStatusByVersionAsync(Fixtures.EhrId, Fixtures.EhrStatusVersionUid),
            "GetVersionedEhrStatus" => client.GetVersionedEhrStatusAsync(Fixtures.EhrId),
            "GetEhrStatusRevisionHistory" => client.GetEhrStatusRevisionHistoryAsync(Fixtures.EhrId),
            "GetEhrStatusVersion" => client.GetEhrStatusVersionAsync(Fixtures.EhrId),
            "GetEhrStatusVersionById" => client.GetEhrStatusVersionByIdAsync(Fixtures.EhrId, Fixtures.EhrStatusVersionUid),
            "GetComposition" => client.GetCompositionAsync(Fixtures.EhrId, Fixtures.CompositionVersionUid),
            "GetVersionedComposition" => client.GetVersionedCompositionAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid),
            "GetCompositionRevisionHistory" => client.GetCompositionRevisionHistoryAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid),
            "GetCompositionVersion" => client.GetCompositionVersionAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid),
            "GetCompositionVersionById" => client.GetCompositionVersionByIdAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, Fixtures.CompositionVersionUid),
            "GetContribution" => client.GetContributionAsync(Fixtures.EhrId, "0f9b1c6e-1d3a-4c55-9b2f-3a1f0c2d4e5f"),
            _ => throw new ArgumentOutOfRangeException(nameof(call)),
        };
    }

    private static Task Write(OpenEhrClient client, string call, OpenEhrReturn returnPreference) => call switch
    {
        "CreateEhr" => client.CreateEhrAsync(Fixtures.EhrStatus(), returnPreference),
        "CreateEhrWithId" => client.CreateEhrWithIdAsync(Fixtures.EhrId, Fixtures.EhrStatus(), returnPreference),
        "UpdateEhrStatus" => client.UpdateEhrStatusAsync(Fixtures.EhrId, Fixtures.EhrStatusVersionUid, Fixtures.EhrStatus(), returnPreference: returnPreference),
        "CreateComposition" => client.CreateCompositionAsync(Fixtures.EhrId, Fixtures.Composition(), returnPreference: returnPreference),
        "UpdateComposition" => client.UpdateCompositionAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, Fixtures.CompositionVersionUid, Fixtures.Composition(), returnPreference: returnPreference),
        "CreateContribution" => client.CreateContributionAsync(Fixtures.EhrId, NewContribution(), returnPreference),
        _ => throw new ArgumentOutOfRangeException(nameof(call)),
    };

    private static Task WriteUnrepresentable(OpenEhrClient client, string call, string text)
    {
        EhrStatus status = Fixtures.EhrStatus();
        status.Name = new DvText { Value = text };
        Composition composition = Fixtures.Composition();
        composition.Name = new DvText { Value = text };

        return call switch
        {
            "CreateEhr" => client.CreateEhrAsync(status),
            "CreateEhrWithId" => client.CreateEhrWithIdAsync(Fixtures.EhrId, status),
            "UpdateEhrStatus" => client.UpdateEhrStatusAsync(Fixtures.EhrId, Fixtures.EhrStatusVersionUid, status),
            "CreateComposition" => client.CreateCompositionAsync(Fixtures.EhrId, composition),
            "UpdateComposition" => client.UpdateCompositionAsync(Fixtures.EhrId, Fixtures.VersionedObjectUid, Fixtures.CompositionVersionUid, composition),
            _ => throw new ArgumentOutOfRangeException(nameof(call)),
        };
    }

    private static OpenEhrNewContribution NewContribution()
    {
        var audit = new OpenEhrUpdateAudit(new DvCodedText { Value = "creation", DefiningCode = Fixtures.Code("openehr", "249") }, new PartySelf());
        var complete = new DvCodedText { Value = "complete", DefiningCode = Fixtures.Code("openehr", "532") };
        return new OpenEhrNewContribution([new OpenEhrUpdateVersion(Fixtures.Composition(), complete, audit)], audit);
    }
}
