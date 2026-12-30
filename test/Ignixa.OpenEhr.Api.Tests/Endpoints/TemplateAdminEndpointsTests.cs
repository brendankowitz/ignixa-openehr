// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Autofac;
using Ignixa.OpenEhr.Api.Authorization;
using Ignixa.OpenEhr.Api.ContentNegotiation;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

public sealed class TemplateAdminEndpointsTests
{
    private const string Definition = "/tenant/1/openehr/v1";
    private const string Admin = "/tenant/1/admin/definition/template/adl1.4/";
    private const string Id = Templates.MinimalEvaluationId;
    private const string Evaluation = "minimal_evaluation.opt";

    [Fact]
    public async Task GivenAStoredTemplateInTwoTenants_WhenReplacedThenDeleted_ThenOnlyTheRouteTenantChanges()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 17, 9, 30, 0, TimeSpan.Zero));
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt().WithContainer(clock.Register);
        using HttpClient client = factory.CreateClient();
        string token1 = Token("1", "openehr.admin");
        string token2 = Token("2", "openehr.admin");
        const string otherDefinition = "/tenant/2/openehr/v1";
        await UploadAsync(client, token1);
        using HttpResponseMessage other = await client.UploadAsync(otherDefinition, Templates.Bytes(Evaluation), token: token2);
        other.StatusCode.ShouldBe(HttpStatusCode.Created);
        clock.Now = clock.Now.AddMinutes(5);
        byte[] replacement = ChangedOpt();

        using HttpResponseMessage put = await SendAsync(
            client, "PUT", Admin + Id, replacement, token: token1, accept: "application/json", prefer: "return=minimal");
        await AssertMetadataAsync(put, "2026-12-17T09:35:00.000Z");
        using HttpResponseMessage updated = await client.GetTemplateAsync(Definition, Id, token: token1);
        (await updated.Content.ReadAsByteArrayAsync()).ShouldBe(replacement);

        using HttpResponseMessage delete = await SendAsync(client, "DELETE", Admin + Id, token: token1, accept: "*/*", prefer: "return=minimal");
        await AssertMetadataAsync(delete, "2026-12-17T09:35:00.000Z");
        using HttpResponseMessage gone = await client.GetTemplateAsync(Definition, Id, token: token1);
        gone.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using HttpResponseMessage untouched = await client.GetTemplateAsync(otherDefinition, Id, token: token2);
        (await untouched.Content.ReadAsByteArrayAsync()).ShouldBe(Templates.Bytes(Evaluation));
    }

    [Theory]
    [InlineData("PUT", null, null, 401)]
    [InlineData("DELETE", null, null, 401)]
    [InlineData("PUT", "1", "reader", 403)]
    [InlineData("DELETE", "1", "reader", 403)]
    [InlineData("PUT", "2", "openehr.admin", 403)]
    [InlineData("DELETE", "2", "openehr.admin", 403)]
    public async Task GivenACallerWithoutBothPolicies_WhenMutating_ThenAccessIsDenied(string method, string? tenant, string? role, int status)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt()
            .WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendAsync(
            client, method, Admin + Id, method == "PUT" ? ChangedOpt() : null, token: tenant is null ? null : Token(tenant, role!));

        await response.ShouldBeOpenEhrErrorAsync(status);
        AssertNoTemplateMutation(requests);
    }

    [Theory]
    [InlineData("PUT", "/admin/definition/template/adl1.4/", 404)]
    [InlineData("DELETE", "/openehr/v1/admin/definition/template/adl1.4/", 404)]
    [InlineData("PUT", "/tenant/0/admin/definition/template/adl1.4/", 404)]
    [InlineData("DELETE", "/tenant/2/admin/definition/template/adl1.4/", 404)]
    [InlineData("PUT", Definition + "/definition/template/adl1.4/", 405)]
    [InlineData("DELETE", Definition + "/definition/template/adl1.4/", 405)]
    [InlineData("GET", Admin, 405)]
    public async Task GivenSingleTenantMode_WhenUsingAnUnsupportedPathOrMethod_ThenThereIsNoMutationRoute(string method, string prefix, int status)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendAsync(client, method, prefix + Id, method == "PUT" ? ChangedOpt() : null);

        ((int)response.StatusCode).ShouldBe(status);
        AssertNoTemplateMutation(requests);
    }

    [Fact]
    public async Task GivenTheWebHost_WhenEnumeratingTemplateAdminRoutes_ThenExactlyTwoGuardedRoutesAlwaysProduceJson()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        RouteEndpoint[] endpoints = factory.Services.GetRequiredService<EndpointDataSource>()
            .Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText!.Contains("/admin/definition/template", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        const string pattern = "/tenant/{tenantId:openEhrTenantId}/admin/definition/template/adl1.4/{template_id}";
        endpoints.Select(endpoint => $"{endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Single()} {endpoint.RoutePattern.RawText}")
            .ShouldBe([$"PUT {pattern}", $"DELETE {pattern}"], ignoreOrder: true);
        foreach (RouteEndpoint endpoint in endpoints)
        {
            endpoint.Metadata.GetMetadata<OpenEhrTenantScopeMetadata>().ShouldNotBeNull().RouteQualified.ShouldBeTrue();
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy)
                .ShouldContain(OpenEhrAuthorizationPolicies.Admin);
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy)
                .ShouldContain(OpenEhrAuthorizationPolicies.TenantAccess);
            endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
            OpenEhrMediaTypesMetadata mediaTypes = endpoint.Metadata.GetMetadata<OpenEhrMediaTypesMetadata>().ShouldNotBeNull();
            mediaTypes.Produces.ShouldBe(["application/json"]);
            mediaTypes.AcceptOnlyForReturnRepresentation.ShouldBeFalse();
        }
    }

    [Theory]
    [InlineData("PUT", false, 404, "The tenant has no template with this template id.")]
    [InlineData("DELETE", false, 404, "The tenant has no template with this template id.")]
    [InlineData("PUT", true, 501, "This server's storage cannot replace or delete templates.")]
    [InlineData("DELETE", true, 501, "This server's storage cannot replace or delete templates.")]
    public async Task GivenAnAbsentTemplateOrLifecyclePort_WhenMutating_ThenTheFixedErrorIsReturned(
        string method, bool missingPort, int status, string message)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        if (missingPort)
        {
            // Only remove the template lifecycle capability; leave the real mediator and Application handlers in place.
            factory.WithContainer(builder => builder.RegisterDecorator<StoreWithoutLifecycle, ITemplateStore>());
        }

        using HttpClient client = factory.CreateClient();
        if (missingPort)
        {
            await UploadAsync(client);
        }

        using HttpResponseMessage response = await SendAsync(client, method, Admin + Id, method == "PUT" ? ChangedOpt() : null);

        (await response.ShouldBeOpenEhrErrorAsync(status)).ShouldBe(message);
        if (missingPort)
        {
            using HttpResponseMessage untouched = await client.GetTemplateAsync(Definition, Id);
            (await untouched.Content.ReadAsByteArrayAsync()).ShouldBe(Templates.Bytes(Evaluation));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenAReferencedOrBootstrapProtectedTemplate_WhenMutating_ThenOnlyAnIdenticalPutSucceeds(bool bootstrapProtected)
    {
        using var bootstrap = new FhirConnect();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 17, 9, 30, 0, TimeSpan.Zero));
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(clock.Register);
        if (bootstrapProtected)
        {
            bootstrap.Configure(factory, 1);
        }

        using HttpClient client = factory.CreateClient();
        string id = bootstrapProtected ? FhirConnect.TemplateId : Id;
        if (!bootstrapProtected)
        {
            await UploadAsync(client);
            string ehr = await client.CreateEhrAsync(Definition);
            await client.CreateCompositionAsync(ehr, Compositions.Evaluation, Definition);
        }

        using HttpResponseMessage list = await client.ListTemplatesAsync(Definition);
        using var catalog = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        string originalTimestamp = catalog.RootElement.EnumerateArray()
            .Single(item => item.GetProperty("template_id").GetString() == id).GetProperty("created_timestamp").GetString().ShouldNotBeNull();
        using HttpResponseMessage original = await client.GetTemplateAsync(Definition, id);
        byte[] bytes = await original.Content.ReadAsByteArrayAsync();
        clock.Now = clock.Now.AddMinutes(5);
        string route = Admin + Uri.EscapeDataString(id);

        using HttpResponseMessage put = await SendAsync(client, "PUT", route, [.. bytes, (byte)'\n']);
        (await put.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("The template is used by stored compositions, so it cannot be replaced.");
        using HttpResponseMessage delete = await SendAsync(client, "DELETE", route);
        (await delete.ShouldBeOpenEhrErrorAsync(409)).ShouldBe("The template is used by stored compositions, so it cannot be deleted.");
        using HttpResponseMessage identical = await SendAsync(client, "PUT", route, bytes);
        identical.StatusCode.ShouldBe(HttpStatusCode.OK, await identical.Content.ReadAsStringAsync());
        using var metadata = JsonDocument.Parse(await identical.Content.ReadAsStringAsync());
        metadata.RootElement.GetProperty("created_timestamp").GetString().ShouldBe(originalTimestamp);
        using HttpResponseMessage untouched = await client.GetTemplateAsync(Definition, id);
        (await untouched.Content.ReadAsByteArrayAsync()).ShouldBe(bytes);
    }

    [Theory]
    [InlineData("PUT", "application/xml", "application/xml", 406, "The requested media type is not supported; this resource produces application/json.")]
    [InlineData("DELETE", "application/json;q=0, */*;q=1", null, 406, "The requested media type is not supported; this resource produces application/json.")]
    [InlineData("PUT", "application/json", "application/json", 415, "The request content type is not supported; this resource consumes application/xml.")]
    [InlineData("DELETE", "application/json", "application/xml", 415, "This resource accepts no request body.")]
    public async Task GivenIncompatibleMedia_WhenMutating_ThenTheFixedRejectionLeavesTheTemplateUntouched(
        string method, string accept, string? contentType, int status, string message)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        await UploadAsync(client);

        using HttpResponseMessage response = await SendAsync(
            client, method, Admin + Id, contentType is null ? null : ChangedOpt(), contentType, accept, prefer: status == 406 ? "return=minimal" : null);

        (await response.ShouldBeOpenEhrErrorAsync(status)).ShouldBe(message);
        AssertNoTemplateMutation(requests);
        using HttpResponseMessage untouched = await client.GetTemplateAsync(Definition, Id);
        (await untouched.Content.ReadAsByteArrayAsync()).ShouldBe(Templates.Bytes(Evaluation));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenTheXmlByteLimit_WhenReplacing_ThenExactLimitSucceedsAndOneByteMoreIsRejected(bool chunked)
    {
        ConcurrentQueue<object> requests = new();
        byte[] replacement = ChangedOpt();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithContainer(builder => RecordingMediator.Register(builder, requests))
            .WithSetting("OpenEhr:Api:MaxTemplateUploadBytes", replacement.Length.ToString(CultureInfo.InvariantCulture));
        using HttpClient client = factory.CreateClient();
        await UploadAsync(client);

        using HttpResponseMessage over = await SendAsync(client, "PUT", Admin + Id, [.. replacement, (byte)'\n'], chunked: chunked);
        (await over.ShouldBeOpenEhrErrorAsync(413)).ShouldBe($"The template is larger than the {replacement.Length} bytes this server accepts.");
        AssertNoTemplateMutation(requests);
        using HttpResponseMessage unchanged = await client.GetTemplateAsync(Definition, Id);
        (await unchanged.Content.ReadAsByteArrayAsync()).ShouldBe(Templates.Bytes(Evaluation));
        using HttpResponseMessage exact = await SendAsync(client, "PUT", Admin + Id, replacement, chunked: chunked);
        exact.StatusCode.ShouldBe(HttpStatusCode.OK);
        using HttpResponseMessage stored = await client.GetTemplateAsync(Definition, Id);
        (await stored.Content.ReadAsByteArrayAsync()).ShouldBe(replacement);
    }

    [Fact]
    public async Task GivenInvalidEncodingOrMismatchedOptId_WhenReplacing_Then400DoesNotChangeTheTemplate()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        await UploadAsync(client);

        using HttpResponseMessage invalidBytes = await SendAsync(client, "PUT", Admin + Id, [0xff], "application/xml; charset=utf-8");
        (string message, IReadOnlyList<string> errors) = await invalidBytes.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe("The request is not valid.");
        errors.ShouldBe(["The template's bytes are not valid in its character encoding."]);
        AssertNoTemplateMutation(requests);

        using HttpResponseMessage mismatch = await SendAsync(client, "PUT", Admin + Id, Templates.Bytes("minimal_observation.opt"));
        (message, errors) = await mismatch.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe("The request is not valid.");
        errors.ShouldBe(["The template's template id is not the template id of the request."]);
        requests.OfType<ReplaceTemplateCommand>().ShouldHaveSingleItem();
        using HttpResponseMessage stored = await client.GetTemplateAsync(Definition, Id);
        (await stored.Content.ReadAsByteArrayAsync()).ShouldBe(Templates.Bytes(Evaluation));
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task GivenATemplateIdOverTheUtf8ByteLimit_WhenMutating_Then400WithoutDispatch(string method)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithContainer(builder => RecordingMediator.Register(builder, requests))
            .WithSetting("OpenEhr:Application:TemplateIdMaxUtf8Bytes", "3");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendAsync(
            client, method, Admin + "%C3%A9%C3%A9", method == "PUT" ? ChangedOpt() : null);

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe("The request is not valid.");
        errors.ShouldBe(["template_id exceeds 3 UTF-8 bytes."]);
        AssertNoTemplateMutation(requests);
    }

    private static byte[] ChangedOpt() => Encoding.UTF8.GetBytes(Templates.Text(Evaluation) + "\n");

    private static void AssertNoTemplateMutation(ConcurrentQueue<object> requests) =>
        requests.ShouldNotContain(request => request is ReplaceTemplateCommand || request is DeleteTemplateCommand);

    private static string Token(string tenant, string role) =>
        TestTokens.Valid(TestTokens.Claim("tenant_id", tenant), TestTokens.Claim("roles", role));

    private static async Task UploadAsync(HttpClient client, string? token = null)
    {
        using HttpResponseMessage upload = await client.UploadAsync(Definition, Templates.Bytes(Evaluation), token: token);
        upload.StatusCode.ShouldBe(HttpStatusCode.Created, await upload.Content.ReadAsStringAsync());
    }

    private static async Task AssertMetadataAsync(HttpResponseMessage response, string timestamp)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        using var metadata = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        JsonElement item = metadata.RootElement;
        item.EnumerateObject().Select(property => property.Name)
            .ShouldBe(["template_id", "concept", "archetype_id", "created_timestamp"], ignoreOrder: true);
        item.GetProperty("template_id").GetString().ShouldBe(Id);
        item.GetProperty("concept").GetString().ShouldBe("Minimal evaluation");
        item.GetProperty("archetype_id").GetString().ShouldBe("openEHR-EHR-COMPOSITION.minimal.v1");
        item.GetProperty("created_timestamp").GetString().ShouldBe(timestamp);
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        string method,
        string route,
        byte[]? body = null,
        string? contentType = "application/xml",
        string? accept = null,
        string? token = null,
        bool chunked = false,
        string? prefer = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), route);
        if (body is not null)
        {
            request.Content = chunked ? new StreamContent(new UnknownLengthStream(body)) : new ByteArrayContent(body);
            request.Content.Headers.ContentType = contentType is null ? null : MediaTypeHeaderValue.Parse(contentType);
            if (chunked)
            {
                request.Headers.TransferEncodingChunked = true;
                request.Content.Headers.ContentLength.ShouldBeNull();
            }
        }

        if (accept is not null)
        {
            request.Headers.Accept.ParseAdd(accept);
        }

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (prefer is not null)
        {
            request.Headers.Add("Prefer", prefer);
        }

        return await client.SendAsync(request);
    }

    private sealed class UnknownLengthStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();
    }

    private sealed class StoreWithoutLifecycle(ITemplateStore inner) : ITemplateStore
    {
        public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
            inner.AddAsync(tenantId, templateRecord, cancellationToken);

        public Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
            inner.GetAsync(tenantId, templateId, cancellationToken);

        public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken) =>
            inner.ListSummariesAsync(tenantId, cancellationToken);
    }
}
