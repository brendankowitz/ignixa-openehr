// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class SystemAndTemplateEndpointTests
{
    private const string TemplateXml = """<?xml version="1.0" encoding="UTF-8"?><template xmlns="http://schemas.openehr.org/v1"><template_id><value>IDCR - Vital Signs.v1</value></template_id></template>""";

    private const string Latin1TemplateXml = """<?xml version="1.0" encoding="ISO-8859-1"?><template xmlns="http://schemas.openehr.org/v1"><concept>Résumé clinique</concept></template>""";

    [Fact]
    public async Task GivenServer_WhenGetSystemOptions_ThenSendsOptionsToBaseAndParsesSystemInfo()
    {
        var handler = new FakeHttpMessageHandler().Respond(
            HttpStatusCode.OK,
            """{"solution":"Ignixa openEHR","solution_version":"0.1.0","vendor":"Ignixa","restapi_specs_version":"1.1.0","conformance_profile":"CORE","endpoints":["/ehr","/query/aql"],"extra":1}""");

        OpenEhrResponse<OpenEhrSystemOptions> response = await TestClient.Create(handler).GetSystemOptionsAsync();

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("OPTIONS");
        request.Uri.ShouldBe("https://ehr.example.org/openehr/v1/");
        request.Header("Accept").ShouldBe("application/json");
        request.Body.ShouldBeNull();
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Value.Solution.ShouldBe("Ignixa openEHR");
        response.Value.SolutionVersion.ShouldBe("0.1.0");
        response.Value.Vendor.ShouldBe("Ignixa");
        response.Value.RestApiSpecsVersion.ShouldBe("1.1.0");
        response.Value.ConformanceProfile.ShouldBe("CORE");
        response.Value.Endpoints.ShouldBe(["/ehr", "/query/aql"]);
    }

    [Fact]
    public async Task GivenSparseSystemInfo_WhenGetSystemOptions_ThenAbsentFieldsAreNull()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "{}");

        OpenEhrResponse<OpenEhrSystemOptions> response = await TestClient.Create(handler).GetSystemOptionsAsync();

        response.Value.Solution.ShouldBeNull();
        response.Value.Endpoints.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTemplateXml_WhenUploadTemplateMinimal_ThenPostsRawXmlWithPreferMinimal()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, configure: r =>
        {
            r.Headers.TryAddWithoutValidation("ETag", "W/\"IDCR - Vital Signs.v1\"");
            r.Headers.Location = new Uri("https://ehr.example.org/openehr/v1/definition/template/adl1.4/IDCR%20-%20Vital%20Signs.v1");
        });

        OpenEhrWriteResponse<string> response = await TestClient.Create(handler).UploadTemplateAsync(TemplateXml);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("POST");
        request.Uri.ShouldBe("https://ehr.example.org/openehr/v1/definition/template/adl1.4");
        request.Header("Content-Type").ShouldBe("application/xml");
        request.Header("Prefer").ShouldBe("return=minimal");
        request.Header("Accept").ShouldBe("application/json");
        request.Body.ShouldBe(TemplateXml);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.ETag.ShouldBe("IDCR - Vital Signs.v1");
        response.Location.ShouldBe(new Uri("https://ehr.example.org/openehr/v1/definition/template/adl1.4/IDCR%20-%20Vital%20Signs.v1"));
        response.Representation.ShouldBeNull();
        response.Identifier.ShouldBeNull();
    }

    [Fact]
    public async Task GivenPreferIdentifier_WhenUploadTemplate_ThenReturnsTemplateId()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, """{"template_id":"IDCR - Vital Signs.v1"}""");

        OpenEhrWriteResponse<string> response = await TestClient.Create(handler).UploadTemplateAsync(TemplateXml, OpenEhrReturn.Identifier);

        handler.SingleRequest.Header("Prefer").ShouldBe("return=identifier");
        handler.SingleRequest.Header("Accept").ShouldBe("application/json");
        response.Identifier.ShouldBe("IDCR - Vital Signs.v1");
        response.Representation.ShouldBeNull();
    }

    [Fact]
    public async Task GivenPreferRepresentation_WhenUploadTemplate_ThenReturnsStoredXml()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, TemplateXml, "application/xml");

        OpenEhrWriteResponse<string> response = await TestClient.Create(handler).UploadTemplateAsync(TemplateXml, OpenEhrReturn.Representation);

        handler.SingleRequest.Header("Prefer").ShouldBe("return=representation");
        handler.SingleRequest.Header("Accept").ShouldBe("application/xml");
        response.Representation.ShouldBe(TemplateXml);
        response.Identifier.ShouldBeNull();
    }

    [Fact]
    public async Task GivenTemplates_WhenListTemplates_ThenParsesMetadata()
    {
        var handler = new FakeHttpMessageHandler().Respond(
            HttpStatusCode.OK,
            """[{"template_id":"IDCR - Vital Signs.v1","version":"1.0.0","concept":"IDCR - Vital Signs","archetype_id":"openEHR-EHR-COMPOSITION.encounter.v1","created_timestamp":"2024-01-15T10:30:00.000Z"},{"template_id":"t2","concept":"c2","archetype_id":"openEHR-EHR-COMPOSITION.report.v1","created_timestamp":"2024-02-01T00:00:00Z"}]""");

        OpenEhrResponse<IReadOnlyList<OpenEhrTemplateMetadata>> response = await TestClient.Create(handler).ListTemplatesAsync();

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe("https://ehr.example.org/openehr/v1/definition/template/adl1.4");
        request.Header("Accept").ShouldBe("application/json");
        response.Value.Count.ShouldBe(2);
        response.Value[0].TemplateId.ShouldBe("IDCR - Vital Signs.v1");
        response.Value[0].Version.ShouldBe("1.0.0");
        response.Value[0].Concept.ShouldBe("IDCR - Vital Signs");
        response.Value[0].ArchetypeId.ShouldBe("openEHR-EHR-COMPOSITION.encounter.v1");
        response.Value[0].CreatedTimestamp.ShouldBe("2024-01-15T10:30:00.000Z");
        response.Value[1].TemplateId.ShouldBe("t2");
        response.Value[1].Version.ShouldBeNull();
    }

    [Fact]
    public async Task GivenMetadataWithoutRequiredConcept_WhenListTemplates_ThenThrowsInvalidResponse()
    {
        var handler = new FakeHttpMessageHandler().Respond(
            HttpStatusCode.OK,
            """[{"template_id":"t1","archetype_id":"openEHR-EHR-COMPOSITION.report.v1","created_timestamp":"2024-02-01T00:00:00Z"}]""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).ListTemplatesAsync());

        exception.StatusCode.ShouldBe(HttpStatusCode.OK);
        exception.Message.ShouldBe("The openEHR server sent an invalid response to the GET request with status 200 (OK): the body could not be read as the expected representation.");
        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Fact]
    public async Task GivenTemplateIdWithSpaces_WhenGetTemplate_ThenEscapesSegmentAndAcceptsXml()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, TemplateXml, "application/xml");

        OpenEhrResponse<string> response = await TestClient.Create(handler).GetTemplateAsync("IDCR - Vital Signs.v1");

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe("https://ehr.example.org/openehr/v1/definition/template/adl1.4/IDCR%20-%20Vital%20Signs.v1");
        request.Header("Accept").ShouldBe("application/xml");
        response.Value.ShouldBe(TemplateXml);
    }

    [Fact]
    public async Task GivenTextXmlMediaType_WhenGetTemplate_ThenReturnsXml()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, TemplateXml, "text/xml");

        OpenEhrResponse<string> response = await TestClient.Create(handler).GetTemplateAsync("IDCR - Vital Signs.v1");

        response.Value.ShouldBe(TemplateXml);
    }

    [Fact]
    public async Task GivenUtf16BodyWithByteOrderMark_WhenGetTemplate_ThenDecodesIt()
    {
        byte[] bytes = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(TemplateXml)];
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, configure: WithBytes(bytes, "application/xml"));

        OpenEhrResponse<string> response = await TestClient.Create(handler).GetTemplateAsync("IDCR - Vital Signs.v1");

        response.Value.ShouldBe(TemplateXml);
    }

    [Fact]
    public async Task GivenDeclaredLatin1Charset_WhenGetTemplate_ThenDecodesWithIt()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, configure: WithBytes(Encoding.Latin1.GetBytes(Latin1TemplateXml), "application/xml; charset=iso-8859-1"));

        OpenEhrResponse<string> response = await TestClient.Create(handler).GetTemplateAsync("IDCR - Vital Signs.v1");

        response.Value.ShouldBe(Latin1TemplateXml);
    }

    [Theory]
    [InlineData("", "application/xml")]
    [InlineData("<html>Not found</html>", "text/html")]
    [InlineData("""{"template_id":"t1"}""", "application/json")]
    [InlineData(TemplateXml, null)]
    public async Task GivenEmptyOrNonXmlBody_WhenGetTemplate_ThenThrowsUnreadableBody(string body, string? contentType)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, body, contentType);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetTemplateAsync("IDCR - Vital Signs.v1"));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        exception.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("application/xml")]
    [InlineData("application/xml; charset=utf-8")]
    [InlineData("application/xml; charset=x-no-such-charset")]
    public async Task GivenBytesTheCharsetCannotDecode_WhenGetTemplate_ThenThrowsUnreadableBody(string contentType)
    {
        byte[] bytes = [.. Encoding.UTF8.GetBytes("<template>"), 0xFF, .. Encoding.UTF8.GetBytes("</template>")];
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, configure: WithBytes(bytes, contentType));

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetTemplateAsync("IDCR - Vital Signs.v1"));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Fact]
    public async Task GivenDeclaredLatin1Charset_WhenUploadTemplateWithRepresentation_ThenDecodesWithIt()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.Created, configure: WithBytes(Encoding.Latin1.GetBytes(Latin1TemplateXml), "text/xml; charset=ISO-8859-1"));

        OpenEhrWriteResponse<string> response = await TestClient.Create(handler).UploadTemplateAsync(TemplateXml, OpenEhrReturn.Representation);

        response.Representation.ShouldBe(Latin1TemplateXml);
    }

    [Fact]
    public async Task GivenInvalidUnicodeEscapeInEndpoint_WhenGetOptions_ThenThrowsUnreadableBody()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, """{"endpoints":["\uD800"]}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetSystemOptionsAsync());

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    private static Action<HttpResponseMessage> WithBytes(byte[] bytes, string contentType) => response =>
    {
        response.Content = new ByteArrayContent(bytes);
        response.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
    };
}
