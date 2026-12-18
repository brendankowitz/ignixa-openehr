// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text;
using Ignixa.OpenEhr.Client.Tests.TestSupport;

namespace Ignixa.OpenEhr.Client.Tests;

/// <summary>
/// The tenant-admin template replace and delete routes, which sit beside the openEHR base
/// (<c>/tenant/{id}/admin/definition/template/adl1.4</c>), not under it.
/// </summary>
public sealed class TemplateAdminEndpointTests
{
    private const string Admin = "https://ehr.example.org/tenant/7/admin/definition/template/adl1.4";

    private const string TemplateXml = """<?xml version="1.0" encoding="UTF-8"?><template xmlns="http://schemas.openehr.org/v1"><template_id><value>IDCR - Vital Signs.v1</value></template_id></template>""";

    private const string MetadataJson =
        """{"template_id":"IDCR - Vital Signs.v1","concept":"IDCR - Vital Signs","archetype_id":"openEHR-EHR-COMPOSITION.encounter.v1","created_timestamp":"2024-01-15T10:30:00.000Z"}""";

    public static TheoryData<string> MalformedXml() => SystemAndTemplateEndpointTests.MalformedXml();

    [Fact]
    public async Task GivenTemplateXml_WhenReplaceTemplate_ThenPutsRawXmlToTheTenantAdminRouteAndAcceptsJson()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, MetadataJson);

        OpenEhrResponse<OpenEhrTemplateMetadata> response = await Tenant(handler).ReplaceTemplateAsync("t1", TemplateXml);

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("PUT");
        request.Uri.ShouldBe($"{Admin}/t1");
        request.Header("Content-Type").ShouldBe("application/xml; charset=utf-8");
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Prefer").ShouldBeNull();
        request.Header("If-Match").ShouldBeNull();
        request.Body.ShouldBe(TemplateXml);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Value.TemplateId.ShouldBe("IDCR - Vital Signs.v1");
        response.Value.Concept.ShouldBe("IDCR - Vital Signs");
        response.Value.ArchetypeId.ShouldBe("openEHR-EHR-COMPOSITION.encounter.v1");
        response.Value.CreatedTimestamp.ShouldBe("2024-01-15T10:30:00.000Z");
        response.Value.Version.ShouldBeNull();
    }

    [Fact]
    public async Task GivenTemplateTheStoreRecordedNoConceptOrArchetypeFor_WhenReplacingAndDeleting_ThenTheOmittedFieldsAreNull()
    {
        // The server omits a concept or archetype id it did not record, so the delete that already happened must not throw.
        const string Omitted = """{"template_id":"t1","created_timestamp":"2024-01-15T10:30:00.000Z"}""";
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Omitted).Respond(HttpStatusCode.OK, Omitted);
        OpenEhrClient client = Tenant(handler);

        OpenEhrResponse<OpenEhrTemplateMetadata> replaced = await client.ReplaceTemplateAsync("t1", TemplateXml);
        OpenEhrResponse<OpenEhrTemplateMetadata> deleted = await client.DeleteTemplateAsync("t1");

        foreach (OpenEhrTemplateMetadata metadata in new[] { replaced.Value, deleted.Value })
        {
            metadata.TemplateId.ShouldBe("t1");
            metadata.Concept.ShouldBeNull();
            metadata.ArchetypeId.ShouldBeNull();
            metadata.CreatedTimestamp.ShouldBe("2024-01-15T10:30:00.000Z");
        }
    }

    [Fact]
    public async Task GivenTemplateDeclaringLatin1WithNonAsciiText_WhenReplacing_ThenItIsSentAsUtf8LabelledUtf8()
    {
        // With no charset the server would decode these bytes by the Latin-1 declaration and store mojibake.
        const string Latin1Xml = """<?xml version="1.0" encoding="ISO-8859-1"?><template xmlns="http://schemas.openehr.org/v1"><concept>Résumé</concept></template>""";
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, MetadataJson);

        await Tenant(handler).ReplaceTemplateAsync("t1", Latin1Xml);

        RecordedRequest request = handler.SingleRequest;
        request.Header("Content-Type").ShouldBe("application/xml; charset=utf-8");
        request.BodyBytes.ShouldBe(Encoding.UTF8.GetBytes(Latin1Xml));
    }

    [Fact]
    public async Task GivenTemplateId_WhenDeleteTemplate_ThenDeletesWithoutBodyAndParsesTheDeletedMetadata()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, MetadataJson);

        OpenEhrResponse<OpenEhrTemplateMetadata> response = await Tenant(handler).DeleteTemplateAsync("t1");

        RecordedRequest request = handler.SingleRequest;
        request.Method.ShouldBe("DELETE");
        request.Uri.ShouldBe($"{Admin}/t1");
        request.Header("Accept").ShouldBe("application/json");
        request.Header("Content-Type").ShouldBeNull();
        request.Header("Prefer").ShouldBeNull();
        request.Body.ShouldBeNull();
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Value.TemplateId.ShouldBe("IDCR - Vital Signs.v1");
    }

    [Fact]
    public async Task GivenServerRootWithAPathPrefix_WhenReplaceTemplate_ThenTheAdminRouteIsUnderThePrefixAndTenant()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, MetadataJson);
        var client = new OpenEhrClient(new HttpClient(handler), OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org/api"), 12));

        await client.ReplaceTemplateAsync("t1", TemplateXml);

        handler.SingleRequest.Uri.ShouldBe("https://ehr.example.org/api/tenant/12/admin/definition/template/adl1.4/t1");
    }

    [Theory]
    [InlineData("IDCR - Vital Signs.v1", "IDCR%20-%20Vital%20Signs.v1")]
    [InlineData("a/b", "a%2Fb")]
    [InlineData("a%2Fb", "a%252Fb")]
    [InlineData("a?b#c", "a%3Fb%23c")]
    [InlineData("é", "%C3%A9")]
    public async Task GivenTemplateIdNeedingEscapes_WhenReplacingAndDeleting_ThenTheIdIsOneEscapedSegment(string templateId, string escaped)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, MetadataJson).Respond(HttpStatusCode.OK, MetadataJson);
        OpenEhrClient client = Tenant(handler);

        await client.ReplaceTemplateAsync(templateId, TemplateXml);
        await client.DeleteTemplateAsync(templateId);

        handler.Requests.Select(r => r.Uri).ShouldBe([$"{Admin}/{escaped}", $"{Admin}/{escaped}"]);
    }

    [Fact]
    public async Task GivenSingleTenantAddress_WhenReplacingOrDeleting_ThenThrowsWithoutSendingBecauseThereIsNoSingleTenantAdminRoute()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, MetadataJson);
        OpenEhrClient client = TestClient.Create(handler);

        InvalidOperationException replace = await Should.ThrowAsync<InvalidOperationException>(() => client.ReplaceTemplateAsync("t1", TemplateXml));
        InvalidOperationException delete = await Should.ThrowAsync<InvalidOperationException>(() => client.DeleteTemplateAsync("t1"));

        replace.Message.ShouldBe("Template replace and delete are tenant-qualified admin operations: create the address with OpenEhrServiceAddress.ForTenant.");
        delete.Message.ShouldBe(replace.Message);
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(MalformedXml))]
    public async Task GivenMalformedTemplate_WhenReplace_ThenThrowsArgumentExceptionBeforeSending(string templateXml)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, MetadataJson);

        ArgumentException exception = await Should.ThrowAsync<ArgumentException>(() => Tenant(handler).ReplaceTemplateAsync("t1", templateXml));

        exception.ParamName.ShouldBe("templateXml");
        exception.Message.ShouldStartWith("The template is not a well-formed XML document without a DTD.");
        exception.InnerException.ShouldBeNull();
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTemplateWithLoneSurrogate_WhenReplace_ThenThrowsArgumentExceptionBeforeSending()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, MetadataJson);

        await Should.ThrowAsync<ArgumentException>(() => Tenant(handler).ReplaceTemplateAsync("t1", "<template>\uD800</template>"));

        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNullTemplate_WhenReplace_ThenThrowsArgumentNullExceptionBeforeSending()
    {
        var handler = new FakeHttpMessageHandler();

        await Should.ThrowAsync<ArgumentNullException>(() => Tenant(handler).ReplaceTemplateAsync("t1", null!));

        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    public async Task GivenUnsafeTemplateId_WhenReplacingOrDeleting_ThenThrowsWithoutSending(string templateId)
    {
        var handler = new FakeHttpMessageHandler();
        OpenEhrClient client = Tenant(handler);

        (await Should.ThrowAsync<ArgumentException>(() => client.ReplaceTemplateAsync(templateId, TemplateXml))).ParamName.ShouldBe("templateId");
        (await Should.ThrowAsync<ArgumentException>(() => client.DeleteTemplateAsync(templateId))).ParamName.ShouldBe("templateId");
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNullTemplateId_WhenReplacingOrDeleting_ThenThrowsWithoutSending()
    {
        var handler = new FakeHttpMessageHandler();
        OpenEhrClient client = Tenant(handler);

        await Should.ThrowAsync<ArgumentNullException>(() => client.ReplaceTemplateAsync(null!, TemplateXml));
        await Should.ThrowAsync<ArgumentNullException>(() => client.DeleteTemplateAsync(null!));

        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.Created)]
    [InlineData(HttpStatusCode.Accepted)]
    public async Task GivenUnexpectedSuccessStatus_WhenReplacingOrDeleting_ThenThrowsUnexpectedStatus(HttpStatusCode status)
    {
        var handler = new FakeHttpMessageHandler().Respond(status, MetadataJson).Respond(status, MetadataJson);
        OpenEhrClient client = Tenant(handler);

        OpenEhrApiException replace = await Should.ThrowAsync<OpenEhrApiException>(() => client.ReplaceTemplateAsync("t1", TemplateXml));
        OpenEhrApiException delete = await Should.ThrowAsync<OpenEhrApiException>(() => client.DeleteTemplateAsync("t1"));

        replace.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
        delete.Reason.ShouldBe(OpenEhrFailureReason.UnexpectedStatus);
        replace.StatusCode.ShouldBe(status);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "The OPT does not name the template id of the route.")]
    [InlineData(HttpStatusCode.Unauthorized, "Unauthorized")]
    [InlineData(HttpStatusCode.Forbidden, "Forbidden")]
    [InlineData(HttpStatusCode.NotFound, "The tenant has no template with this template id.")]
    [InlineData(HttpStatusCode.NotAcceptable, "The requested media type is not supported; this resource produces application/json.")]
    [InlineData(HttpStatusCode.Conflict, "The template is used by stored compositions, so it cannot be replaced.")]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "The template is larger than the bytes this server accepts.")]
    [InlineData(HttpStatusCode.UnsupportedMediaType, "The request content type is not supported; this resource consumes application/xml.")]
    [InlineData(HttpStatusCode.NotImplemented, "This server's storage cannot replace or delete templates.")]
    public async Task GivenRejectedStatus_WhenReplacingOrDeleting_ThenThrowsRejectedWithTheServersMessage(HttpStatusCode status, string message)
    {
        string body = $$"""{"message":"{{message}}"}""";
        var handler = new FakeHttpMessageHandler().Respond(status, body).Respond(status, body);
        OpenEhrClient client = Tenant(handler);

        OpenEhrApiException replace = await Should.ThrowAsync<OpenEhrApiException>(() => client.ReplaceTemplateAsync("t1", TemplateXml));
        OpenEhrApiException delete = await Should.ThrowAsync<OpenEhrApiException>(() => client.DeleteTemplateAsync("t1"));

        replace.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        replace.StatusCode.ShouldBe(status);
        replace.ServerMessage.ShouldBe(message);
        replace.Message.ShouldBe($"The openEHR server rejected the PUT request with status {(int)status} ({status}).");
        delete.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        delete.Message.ShouldBe($"The openEHR server rejected the DELETE request with status {(int)status} ({status}).");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"template_id":"t1"}""")]
    [InlineData("""{"template_id":"t1","concept":"c","archetype_id":"a"}""")]
    [InlineData("""{"template_id":7,"concept":"c","archetype_id":"a","created_timestamp":"x"}""")]
    [InlineData("""{"template_id":"t1","concept":7,"archetype_id":"a","created_timestamp":"x"}""")]
    [InlineData("""{"template_id":"t1","concept":"c","archetype_id":["a"],"created_timestamp":"x"}""")]
    [InlineData("""{"template_id":"\uD800","concept":"c","archetype_id":"a","created_timestamp":"x"}""")]
    [InlineData("""{"template_id":"t1","concept":"\uD800","archetype_id":"a","created_timestamp":"x"}""")]
    [InlineData("[]")]
    [InlineData("null")]
    public async Task GivenMetadataThatBreaksTheShape_WhenReplacingOrDeleting_ThenThrowsUnreadableBody(string body)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, body).Respond(HttpStatusCode.OK, body);
        OpenEhrClient client = Tenant(handler);

        OpenEhrApiException replace = await Should.ThrowAsync<OpenEhrApiException>(() => client.ReplaceTemplateAsync("t1", TemplateXml));
        OpenEhrApiException delete = await Should.ThrowAsync<OpenEhrApiException>(() => client.DeleteTemplateAsync("t1"));

        replace.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        replace.InnerException.ShouldBeNull();
        delete.Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Theory]
    [InlineData("application/xml")]
    [InlineData("text/plain")]
    [InlineData(null)]
    public async Task GivenMetadataNotLabelledJson_WhenReplacingOrDeleting_ThenThrowsUnreadableBody(string? mediaType)
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, MetadataJson, mediaType).Respond(HttpStatusCode.OK, MetadataJson, mediaType);
        OpenEhrClient client = Tenant(handler);

        (await Should.ThrowAsync<OpenEhrApiException>(() => client.ReplaceTemplateAsync("t1", TemplateXml))).Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
        (await Should.ThrowAsync<OpenEhrApiException>(() => client.DeleteTemplateAsync("t1"))).Reason.ShouldBe(OpenEhrFailureReason.UnreadableBody);
    }

    [Fact]
    public async Task GivenXmlFormat_WhenReplacingAndDeleting_ThenAcceptStaysJsonAndTheBodyIsTheCallersXml()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, MetadataJson).Respond(HttpStatusCode.OK, MetadataJson);
        var client = new OpenEhrClient(
            new HttpClient(handler),
            OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org"), 7),
            options: new OpenEhrClientOptions { Format = OpenEhrContentFormat.Xml });

        await client.ReplaceTemplateAsync("t1", TemplateXml);
        await client.DeleteTemplateAsync("t1");

        handler.Requests.Select(r => r.Header("Accept")).ShouldBe(["application/json", "application/json"]);
        handler.Requests[0].Header("Content-Type").ShouldBe("application/xml; charset=utf-8");
        handler.Requests[0].Body.ShouldBe(TemplateXml);
    }

    [Fact]
    public async Task GivenATokenProvider_WhenReplacingAndDeleting_ThenTheCallersBearerTokenIsSent()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, MetadataJson).Respond(HttpStatusCode.OK, MetadataJson);
        var client = new OpenEhrClient(
            new HttpClient(handler),
            OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org"), 7),
            _ => ValueTask.FromResult<string?>("caller-token"));

        await client.ReplaceTemplateAsync("t1", TemplateXml);
        await client.DeleteTemplateAsync("t1");

        handler.Requests.Select(r => r.Header("Authorization")).ShouldBe(["Bearer caller-token", "Bearer caller-token"]);
    }

    [Fact]
    public async Task GivenATenantAddress_WhenUsingOtherCalls_ThenTheyStayUnderTheOpenEhrBase()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "[]");
        var client = new OpenEhrClient(new HttpClient(handler), OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org"), 7));

        await client.ListTemplatesAsync();

        handler.SingleRequest.Uri.ShouldBe("https://ehr.example.org/tenant/7/openehr/v1/definition/template/adl1.4");
    }

    private static OpenEhrClient Tenant(FakeHttpMessageHandler handler)
        => new(new HttpClient(handler), OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org"), 7));
}
