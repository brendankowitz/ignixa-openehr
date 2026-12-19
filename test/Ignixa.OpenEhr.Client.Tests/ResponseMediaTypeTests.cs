// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text;
using Ignixa.OpenEhr.Client.Tests.TestSupport;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client.Tests;

/// <summary>
/// A success body is decoded by the media type the server labelled it with, whichever format the client prefers: JSON
/// (<c>application/json</c>, <c>+json</c>) or canonical XML (<c>application/xml</c>, <c>text/xml</c>, <c>+xml</c>).
/// Anything else is unreadable.
/// </summary>
public sealed class ResponseMediaTypeTests
{
    private const string V1 = OpenEhrXml.V1NamespaceUri;
    private const string V2 = OpenEhrXml.V2NamespaceUri;

    public static TheoryData<string> UnreadableXml => new()
    {
        string.Empty,
        "<ehr_status xmlns=\"http://schemas.openehr.org/v2\"><name>",
        "<?xml version=\"1.0\"?><!DOCTYPE ehr_status [<!ENTITY e \"x\">]><ehr_status xmlns=\"http://schemas.openehr.org/v2\"><name><value>&e;</value></name></ehr_status>",
        "<!DOCTYPE ehr_status SYSTEM \"http://attacker.example/s.dtd\"><ehr_status xmlns=\"http://schemas.openehr.org/v2\"/>",
        "<ehr_status xmlns=\"http://example.org/not-openehr\"/>",
        "<composition xmlns=\"http://schemas.openehr.org/v2\"/>",
        "<ehr_status xmlns=\"http://schemas.openehr.org/v2\"><unknown/></ehr_status>",
    };

    [Theory]
    [InlineData("application/json", "application/json")]
    [InlineData("application/json; charset=utf-8", "application/json")]
    [InlineData("Application/JSON", "application/json")]
    [InlineData("application/vnd.example+json", "application/vnd.example+json")]
    public async Task GivenJsonMediaType_WhenGetEhrStatus_ThenDecodesJson(string contentType, string mediaType)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrStatusJson, contentType);

        OpenEhrResponse<EhrStatus> response = await TestClient.Create(handler).GetEhrStatusAsync(Fixtures.EhrId);

        response.MediaType.ShouldBe(mediaType);
        OpenEhrJson.Serialize(response.Value).ShouldBe(Fixtures.EhrStatusJson);
    }

    [Theory]
    [InlineData("application/xml", V2, "application/xml")]
    [InlineData("application/xml", V1, "application/xml")]
    [InlineData("text/xml", V1, "text/xml")]
    [InlineData("application/openehr+xml", V2, "application/openehr+xml")]
    [InlineData("Application/XML; charset=utf-8", V2, "application/xml")]
    public async Task GivenXmlMediaType_WhenGetEhrStatus_ThenDecodesCanonicalXml(string contentType, string namespaceUri, string mediaType)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrStatusXml(namespaceUri), contentType);

        OpenEhrResponse<EhrStatus> response = await TestClient.CreateXml(handler).GetEhrStatusAsync(Fixtures.EhrId);

        response.MediaType.ShouldBe(mediaType);
        OpenEhrJson.Serialize(response.Value).ShouldBe(Fixtures.EhrStatusJson);
    }

    [Fact]
    public async Task GivenXmlFormatAndJsonAnswer_WhenGetComposition_ThenFallsBackToJson()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.CompositionJson);

        OpenEhrResponse<Composition?> response = await TestClient.CreateXml(handler).GetCompositionAsync(Fixtures.EhrId, Fixtures.CompositionVersionUid);

        response.MediaType.ShouldBe("application/json");
        OpenEhrJson.Serialize(response.Value.ShouldNotBeNull()).ShouldBe(Fixtures.CompositionJson);
    }

    [Fact]
    public async Task GivenJsonFormatAndXmlAnswer_WhenGetComposition_ThenDecodesXml()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.CompositionXml(V1), "application/xml");

        OpenEhrResponse<Composition?> response = await TestClient.Create(handler).GetCompositionAsync(Fixtures.EhrId, Fixtures.CompositionVersionUid);

        response.MediaType.ShouldBe("application/xml");
        OpenEhrJson.Serialize(response.Value.ShouldNotBeNull()).ShouldBe(Fixtures.CompositionJson);
    }

    [Fact]
    public async Task GivenXmlFormatAndXmlRepresentation_WhenUpdateComposition_ThenParsesRepresentation()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.CompositionXml(V2), "application/xml");

        OpenEhrWriteResponse<Composition> response = await TestClient.CreateXml(handler).UpdateCompositionAsync(
            Fixtures.EhrId, Fixtures.VersionedObjectUid, Fixtures.CompositionVersionUid, Fixtures.Composition(), returnPreference: OpenEhrReturn.Representation);

        response.Identifier.ShouldBeNull();
        OpenEhrJson.Serialize(response.Representation.ShouldNotBeNull()).ShouldBe(Fixtures.CompositionJson);
    }

    [Fact]
    public async Task GivenXmlFormatAndJsonRepresentation_WhenCreateEhr_ThenSendsXmlAndParsesJsonFallback()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, Fixtures.EhrJson);

        OpenEhrWriteResponse<Ehr> response = await TestClient.CreateXml(handler).CreateEhrAsync(Fixtures.EhrStatus(), OpenEhrReturn.Representation);

        handler.SingleRequest.Header("Content-Type").ShouldBe("application/xml");
        OpenEhrJson.Serialize(response.Representation.ShouldNotBeNull()).ShouldBe(Fixtures.EhrJson);
    }

    [Fact]
    public async Task GivenXmlFormatAndIdentifier_WhenCreateComposition_ThenReadsJsonIdentifier()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, $$"""{"uid":"{{Fixtures.CompositionVersionUid}}"}""");

        OpenEhrWriteResponse<Composition> response = await TestClient.CreateXml(handler).CreateCompositionAsync(
            Fixtures.EhrId, Fixtures.Composition(), returnPreference: OpenEhrReturn.Identifier);

        response.Identifier.ShouldBe(Fixtures.CompositionVersionUid);
        response.Representation.ShouldBeNull();
    }

    [Fact]
    public async Task GivenIdentifierNotLabelledJson_WhenCreateComposition_ThenThrowsUnreadableBody()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, $$"""{"uid":"{{Fixtures.CompositionVersionUid}}"}""", "text/plain");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).CreateCompositionAsync(
            Fixtures.EhrId, Fixtures.Composition(), returnPreference: OpenEhrReturn.Identifier));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        exception.StatusCode.ShouldBe(HttpStatusCode.Created);
        exception.InnerException.ShouldBeNull();
    }

    [Fact]
    public async Task GivenUtf16XmlWithByteOrderMark_WhenGetEhrStatus_ThenDecodesIt()
    {
        byte[] bytes = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(Fixtures.EhrStatusXml(V2))];
        var handler = new FakeHttpMessageHandler().RespondBytes(HttpStatusCode.OK, bytes, "application/xml");

        OpenEhrResponse<EhrStatus> response = await TestClient.CreateXml(handler).GetEhrStatusAsync(Fixtures.EhrId);

        OpenEhrJson.Serialize(response.Value).ShouldBe(Fixtures.EhrStatusJson);
    }

    [Fact]
    public async Task GivenDeclaredLatin1Charset_WhenGetEhrStatus_ThenDecodesWithIt()
    {
        string xml = Fixtures.EhrStatusXml(V2).Replace("encoding=\"utf-8\"", "encoding=\"iso-8859-1\"", StringComparison.Ordinal)
            .Replace("EHR Status", "Statut \u00e9t\u00e9", StringComparison.Ordinal);
        var handler = new FakeHttpMessageHandler().RespondBytes(HttpStatusCode.OK, Encoding.Latin1.GetBytes(xml), "text/xml; charset=iso-8859-1");

        OpenEhrResponse<EhrStatus> response = await TestClient.CreateXml(handler).GetEhrStatusAsync(Fixtures.EhrId);

        response.Value.Name.ShouldNotBeNull().Value.ShouldBe("Statut \u00e9t\u00e9");
    }

    [Fact]
    public async Task GivenXmlNotValidUtf8WithoutCharset_WhenGetEhrStatus_ThenThrowsUnreadableBody()
    {
        byte[] bytes = Encoding.Latin1.GetBytes(Fixtures.EhrStatusXml(V2).Replace("EHR Status", "Statut \u00e9t\u00e9", StringComparison.Ordinal));
        var handler = new FakeHttpMessageHandler().RespondBytes(HttpStatusCode.OK, bytes, "application/xml");

        await ShouldBeUnreadable(() => TestClient.CreateXml(handler).GetEhrStatusAsync(Fixtures.EhrId));
    }

    // .NET knows UTF-7 but refuses it with NotSupportedException rather than ArgumentException.
    [Fact]
    public async Task GivenUtf7Charset_WhenGetEhrStatus_ThenThrowsUnreadableBody()
    {
        var handler = new FakeHttpMessageHandler().RespondBytes(HttpStatusCode.OK, Encoding.UTF8.GetBytes(Fixtures.EhrStatusXml(V2)), "application/xml; charset=utf-7");

        await ShouldBeUnreadable(() => TestClient.Create(handler).GetEhrStatusAsync(Fixtures.EhrId));
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("text/html")]
    [InlineData("application/octet-stream")]
    [InlineData(null)]
    public async Task GivenUnknownOrMissingMediaType_WhenGetEhrStatus_ThenThrowsUnreadableBody(string? contentType)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrStatusJson, contentType);

        await ShouldBeUnreadable(() => TestClient.Create(handler).GetEhrStatusAsync(Fixtures.EhrId));
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData(null)]
    public async Task GivenUnknownOrMissingMediaTypeOnRepresentation_WhenUpdateEhrStatus_ThenThrowsUnreadableBody(string? contentType)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrStatusXml(V2), contentType);

        await ShouldBeUnreadable(() => TestClient.CreateXml(handler).UpdateEhrStatusAsync(
            Fixtures.EhrId, Fixtures.EhrStatusVersionUid, Fixtures.EhrStatus(), returnPreference: OpenEhrReturn.Representation));
    }

    [Theory]
    [MemberData(nameof(UnreadableXml))]
    public async Task GivenXmlThatIsNotCanonicalEhrStatus_WhenGetEhrStatus_ThenThrowsUnreadableBody(string xml)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, xml, "application/xml");

        await ShouldBeUnreadable(() => TestClient.CreateXml(handler).GetEhrStatusAsync(Fixtures.EhrId));
    }

    [Fact]
    public async Task GivenXmlMediaTypeOnJsonOnlyShape_WhenExecuteAql_ThenThrowsUnreadableBody()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, """{"q":"SELECT e FROM EHR e","columns":[],"rows":[]}""", "application/xml");

        await ShouldBeUnreadable(() => TestClient.Create(handler).ExecuteAqlAsync(new OpenEhrAqlQuery("SELECT e FROM EHR e")));
    }

    [Fact]
    public async Task GivenMissingMediaTypeOnJsonOnlyShape_WhenGetSystemOptions_ThenThrowsUnreadableBody()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, """{"solution":"x"}""", null);

        await ShouldBeUnreadable(() => TestClient.Create(handler).GetSystemOptionsAsync());
    }

    // The byte limit trips before any XML is read; the XML reader's own budget is only a backstop behind it.
    [Fact]
    public async Task GivenXmlBodyOverByteLimit_WhenGetEhrStatus_ThenThrowsBodyTooLarge()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrStatusXml(V2), "application/xml");
        var httpClient = new HttpClient(handler) { MaxResponseContentBufferSize = 64 };
        var client = new OpenEhrClient(httpClient, OpenEhrServiceAddress.SingleTenant(new Uri("https://ehr.example.org")), options: new OpenEhrClientOptions { Format = OpenEhrContentFormat.Xml });

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => client.GetEhrStatusAsync(Fixtures.EhrId));

        exception.Reason.ShouldBe(OpenEhrFailureReason.BodyTooLarge);
        exception.InnerException.ShouldBeNull();
    }

    [Fact]
    public async Task GivenBodylessWrite_WhenCreateEhr_ThenMediaTypeIsNull()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created);

        OpenEhrWriteResponse<Ehr> response = await TestClient.Create(handler).CreateEhrAsync();

        response.MediaType.ShouldBeNull();
    }

    [Fact]
    public async Task GivenContentTypeOnEmptyBody_WhenCreateEhr_ThenMediaTypeIsNull()
    {
        var handler = new FakeHttpMessageHandler().RespondBytes(HttpStatusCode.Created, [], "application/json");

        OpenEhrWriteResponse<Ehr> response = await TestClient.Create(handler).CreateEhrAsync();

        response.MediaType.ShouldBeNull();
        response.Representation.ShouldBeNull();
        response.Identifier.ShouldBeNull();
    }

    [Fact]
    public async Task GivenDeletedComposition_WhenGetCompositionReturns204_ThenMediaTypeIsNull()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        OpenEhrResponse<Composition?> response = await TestClient.CreateXml(handler).GetCompositionAsync(Fixtures.EhrId, Fixtures.CompositionVersionUid);

        response.MediaType.ShouldBeNull();
        response.Value.ShouldBeNull();
    }

    private static async Task ShouldBeUnreadable(Func<Task> call)
    {
        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(call);

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        exception.StatusCode.ShouldBe(HttpStatusCode.OK);
        exception.InnerException.ShouldBeNull();
        exception.Message.ShouldEndWith(": the body could not be read as the expected representation.");
    }
}
