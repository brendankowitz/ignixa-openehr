// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text.Json;
using Ignixa.OpenEhr.Client.Tests.TestSupport;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client.Tests;

public sealed class WebTemplateEndpointTests
{
    private const string Templates = "https://ehr.example.org/openehr/v1/definition/template/adl1.4/";

    private const string WebTemplateType = "application/openehr.wt+json";

    private const string WebTemplateJson =
        """{"templateId":"Vital Signs.v1","version":"2.3","defaultLanguage":"en","languages":["en","de"],"tree":{"id":"vitals","rmType":"COMPOSITION","children":[{"id":"language","rmType":"CODE_PHRASE"}]}}""";

    [Fact]
    public async Task GivenATemplateId_WhenGetWebTemplate_ThenAsksForTheWebTemplateAndReturnsItDetached()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, WebTemplateJson, WebTemplateType, r =>
            r.Headers.TryAddWithoutValidation("OpenEhr-Sdt-Warnings", "unaddressable-children=2, no-template-language=1"));

        OpenEhrResponse<JsonElement> response = await TestClient.Create(handler).GetWebTemplateAsync("Vital Signs/v1");

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe(Templates + "Vital%20Signs%2Fv1");
        request.Header("Accept").ShouldBe(WebTemplateType);
        response.Value.ValueKind.ShouldBe(JsonValueKind.Object);
        response.Value.GetProperty("tree").GetProperty("children")[0].GetProperty("id").GetString().ShouldBe("language");
        response.Value.GetRawText().ShouldBe(WebTemplateJson);
        response.MediaType.ShouldBe(WebTemplateType);
        response.SdtWarnings.ShouldNotBeNull().Warnings.ShouldBe(
            [new OpenEhrSdtWarning("unaddressable-children", 2), new OpenEhrSdtWarning("no-template-language", 1)]);
    }

    [Theory]
    [InlineData("[]", WebTemplateType)]
    [InlineData("1", WebTemplateType)]
    [InlineData("{\"templateId\":", WebTemplateType)]
    [InlineData("{\"templateId\":\"\\udc00\"}", WebTemplateType)]
    [InlineData("{\"tree\":{\"\\ud800x\":1}}", WebTemplateType)]
    [InlineData(WebTemplateJson, "application/json")]
    [InlineData(WebTemplateJson, "application/openehr.wt.flat+json")]
    [InlineData(WebTemplateJson, "application/xml")]
    [InlineData(WebTemplateJson, null)]
    public async Task GivenABodyThatIsNotAWebTemplateObject_WhenGetWebTemplate_ThenUnreadableBody(string body, string? contentType)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, body, contentType);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetWebTemplateAsync("t"));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        exception.InnerException.ShouldBeNull();
    }

    [Fact]
    public async Task GivenAWebTemplateNested128Deep_WhenGetWebTemplate_ThenReadsIt()
    {
        string body = "{\"a\":" + new string('[', 127) + new string(']', 127) + "}";
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, body, WebTemplateType);

        OpenEhrResponse<JsonElement> response = await TestClient.Create(handler).GetWebTemplateAsync("t");

        response.Value.GetRawText().ShouldBe(body);
    }

    // The server's Web Template is 128 tree levels deep by default and at most 256, each tree level two JSON levels, plus at
    // most 8 more: up to 2 * 256 + 8 = 520 JSON levels. 264 is a default-depth template's.
    [Theory]
    [InlineData(264)]
    [InlineData(520)]
    public async Task GivenAWebTemplateWithinTheServersJsonDepth_WhenGetWebTemplate_ThenReadsItAndEveryStringIsChecked(int depth)
    {
        string body = TreeOfDepth(depth, "\"leaf\"");
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, body, WebTemplateType);

        OpenEhrResponse<JsonElement> response = await TestClient.Create(handler).GetWebTemplateAsync("t");

        response.Value.GetRawText().ShouldBe(body);
    }

    [Fact]
    public async Task GivenAWebTemplateDeeperThan520_WhenGetWebTemplate_ThenUnreadableBody()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, TreeOfDepth(521, "\"leaf\""), WebTemplateType);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetWebTemplateAsync("t"));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Fact]
    public async Task GivenAnUnpairedSurrogateAtTheDeepestLevel_WhenGetWebTemplate_ThenUnreadableBody()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, TreeOfDepth(520, "\"\\ud800\""), WebTemplateType);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetWebTemplateAsync("t"));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Fact]
    public async Task GivenAFlatExampleDeeperThan128_WhenGetTemplateExample_ThenTheSimplifiedLimitStillApplies()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, TreeOfDepth(129, "1"), SimplifiedCompositionEndpointTests.FlatType);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).GetTemplateExampleAsync("t", OpenEhrSimplifiedFormat.Flat));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    public async Task GivenATemplateIdThatIsNotAPathSegment_WhenGetWebTemplate_ThenRefusesWithoutSending(string templateId)
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => TestClient.Create(handler).GetWebTemplateAsync(templateId));

        exception.ParamName.ShouldBe("templateId");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATemplateIdWithAnUnpairedSurrogate_WhenGetWebTemplate_ThenRefusesWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(
            () => TestClient.Create(handler).GetWebTemplateAsync("t" + new string((char)0xD800, 1)));

        exception.ParamName.ShouldBe("templateId");
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "The tenant has no template with this template id.")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "The template cannot be expressed as a web template.")]
    public async Task GivenARefusal_WhenGetWebTemplate_ThenRejected(HttpStatusCode status, string message)
    {
        var handler = new FakeHttpMessageHandler().Respond(status, $$"""{"message":"{{message}}"}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetWebTemplateAsync("Vital Signs.v1"));

        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        exception.ServerMessage.ShouldBe(message);
        exception.Message.ShouldNotContain("Vital");
    }

    [Fact]
    public async Task GivenJsonFormat_WhenGetTemplateExample_ThenAsksForCanonicalJsonWithoutSelectors()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.CompositionJson, configure: r =>
        {
            r.Headers.TryAddWithoutValidation("Cache-Control", "no-store");
            r.Headers.TryAddWithoutValidation("OpenEhr-Sdt-Warnings", "missing-term=1");
        });

        OpenEhrResponse<Composition> response = await TestClient.Create(handler).GetTemplateExampleAsync("Vital Signs.v1");

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("GET");
        request.Uri.ShouldBe(Templates + "Vital%20Signs.v1/example");
        request.Header("Accept").ShouldBe("application/json");
        OpenEhrJson.Serialize(response.Value).ShouldBe(Fixtures.CompositionJson);
        response.SdtWarnings.ShouldNotBeNull().GetCount("missing-term").ShouldBe(1);
    }

    [Fact]
    public async Task GivenXmlFormat_WhenGetTemplateExample_ThenPrefersXmlAndReadsIt()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.CompositionXml("http://schemas.openehr.org/v1"), "application/xml");

        OpenEhrResponse<Composition> response = await TestClient.CreateXml(handler).GetTemplateExampleAsync("t");

        handler.SingleRequest.Header("Accept").ShouldBe("application/xml, application/json;q=0.1");
        OpenEhrJson.Serialize(response.Value).ShouldBe(Fixtures.CompositionJson);
        response.MediaType.ShouldBe("application/xml");
    }

    [Theory]
    [InlineData(OpenEhrSimplifiedFormat.Flat, SimplifiedCompositionEndpointTests.FlatType, SimplifiedCompositionEndpointTests.FlatJson)]
    [InlineData(OpenEhrSimplifiedFormat.Structured, SimplifiedCompositionEndpointTests.StructuredType, SimplifiedCompositionEndpointTests.StructuredJson)]
    public async Task GivenASimplifiedFormat_WhenGetTemplateExample_ThenAsksForItWithoutSelectorsAndReadsIt(OpenEhrSimplifiedFormat format, string mediaType, string json)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, json, mediaType, r =>
            r.Headers.TryAddWithoutValidation("OpenEhr-Sdt-Warnings", "defaulted-time=1"));

        OpenEhrResponse<OpenEhrSimplifiedComposition> response = await TestClient.CreateXml(handler).GetTemplateExampleAsync("t", format);

        handler.SingleRequest.Uri.ShouldBe(Templates + "t/example");
        handler.SingleRequest.Header("Accept").ShouldBe(mediaType);
        response.Value.Format.ShouldBe(format);
        response.Value.ToJsonString().ShouldBe(json);
        response.SdtWarnings.ShouldNotBeNull().GetCount("defaulted-time").ShouldBe(1);
    }

    [Theory]
    [InlineData(Fixtures.CompositionJson, "application/json")]
    [InlineData(SimplifiedCompositionEndpointTests.StructuredJson, SimplifiedCompositionEndpointTests.StructuredType)]
    [InlineData("[1]", SimplifiedCompositionEndpointTests.FlatType)]
    public async Task GivenAnotherRepresentation_WhenGetTemplateExampleAsFlat_ThenUnreadableBody(string body, string contentType)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, body, contentType);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).GetTemplateExampleAsync("t", OpenEhrSimplifiedFormat.Flat));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Fact]
    public async Task GivenAnUndefinedFormat_WhenGetTemplateExample_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();

        ArgumentOutOfRangeException exception = await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => TestClient.Create(handler).GetTemplateExampleAsync("t", (OpenEhrSimplifiedFormat)(-1)));

        exception.ParamName.ShouldBe("format");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenA204_WhenGetTemplateExample_ThenUnexpectedStatus()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.NoContent);

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(
            () => TestClient.Create(handler).GetTemplateExampleAsync("t", OpenEhrSimplifiedFormat.Structured));

        exception.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.NotAcceptable)]
    public async Task GivenARefusal_WhenGetTemplateExample_ThenRejected(HttpStatusCode status)
    {
        var handler = new FakeHttpMessageHandler().Respond(status, """{"message":"refused"}""");

        OpenEhrApiException exception = await Should.ThrowAsync<OpenEhrApiException>(() => TestClient.Create(handler).GetTemplateExampleAsync("t"));

        exception.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        exception.StatusCode.ShouldBe(status);
        exception.ServerMessage.ShouldBe("refused");
    }

    // A Web Template-like nesting of the given JSON depth: objects whose "children" array holds the next object, alternating
    // object and array as the server's tree does, with the leaf value innermost.
    private static string TreeOfDepth(int depth, string leaf)
    {
        var text = new System.Text.StringBuilder();
        for (int level = 1; level <= depth; level++)
        {
            text.Append(level % 2 == 1 ? "{\"id\":\"n\",\"children\":" : "[");
        }

        text.Append(leaf);
        for (int level = depth; level >= 1; level--)
        {
            text.Append(level % 2 == 1 ? '}' : ']');
        }

        return text.ToString();
    }
}
