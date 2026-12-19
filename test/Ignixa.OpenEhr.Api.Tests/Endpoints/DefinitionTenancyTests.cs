// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>The definition endpoints are tenant-scoped: authenticated, tenant-authorized and isolated by tenant.</summary>
public sealed class DefinitionTenancyTests
{
    private const string Evaluation = "minimal_evaluation.opt";
    private static readonly string BothTenants = TestTokens.Valid(TestTokens.Claim("tenant_id", "1 2"));

    [Fact]
    public async Task GivenATemplateUploadedInTenantOne_WhenReadOrListedInTenantTwo_ThenItIsNotThere()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage upload = await client.UploadAsync("/tenant/1/openehr/v1", Templates.Bytes(Evaluation), token: BothTenants);

        using HttpResponseMessage readInTwo = await client.GetTemplateAsync("/tenant/2/openehr/v1", Templates.MinimalEvaluationId, token: BothTenants);
        using HttpResponseMessage listInTwo = await client.ListTemplatesAsync("/tenant/2/openehr/v1", token: BothTenants);
        using HttpResponseMessage readInOne = await client.GetTemplateAsync("/tenant/1/openehr/v1", Templates.MinimalEvaluationId, token: BothTenants);

        upload.StatusCode.ShouldBe(HttpStatusCode.Created);
        upload.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"/tenant/1/openehr/v1/definition/template/adl1.4/{Templates.MinimalEvaluationId}");
        await readInTwo.ShouldBeOpenEhrErrorAsync(404);
        (await listInTwo.Content.ReadAsStringAsync()).ShouldBe("[]");
        readInOne.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenTheSameTemplateIdInTwoTenants_WhenUploaded_ThenBothAreCreated()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage one = await client.UploadAsync("/tenant/1/openehr/v1", Templates.Bytes(Evaluation), token: BothTenants);
        using HttpResponseMessage two = await client.UploadAsync("/tenant/2/openehr/v1", Templates.Bytes(Evaluation), token: BothTenants);

        one.StatusCode.ShouldBe(HttpStatusCode.Created);
        two.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task GivenATokenForTenantsOneAndTwo_WhenEachDefinitionEndpointIsCalledOnTenantTwo_ThenMedinoReceivesTenantTwo()
    {
        // F58: the tenant every request carries is the authorised route tenant, never the first or another claimed one.
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage upload = await client.UploadAsync("/tenant/2/openehr/v1", Templates.Bytes(Evaluation), token: BothTenants);
        using HttpResponseMessage list = await client.ListTemplatesAsync("/tenant/2/openehr/v1", token: BothTenants);
        using HttpResponseMessage read = await client.GetTemplateAsync("/tenant/2/openehr/v1", Templates.MinimalEvaluationId, token: BothTenants);

        upload.StatusCode.ShouldBe(HttpStatusCode.Created);
        list.StatusCode.ShouldBe(HttpStatusCode.OK);
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        object[] sent = [.. requests];
        sent.Select(request => request.GetType()).ShouldBe([typeof(UploadTemplateCommand), typeof(ListTemplatesQuery), typeof(GetTemplateQuery)]);
        sent.Select(TenantOf).ShouldAllBe(tenant => tenant == new TenantId(2));
    }

    [Fact]
    public async Task GivenNoToken_WhenUploading_Then401AndNothingIsSent()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.UploadAsync("/tenant/1/openehr/v1", Templates.Bytes(Evaluation));

        await response.ShouldBeOpenEhrErrorAsync(401);
        requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATokenForAnotherTenant_WhenUploading_Then403AndNothingIsSent()
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.UploadAsync(
            "/tenant/2/openehr/v1", Templates.Bytes(Evaluation), token: TestTokens.Valid(TestTokens.Claim("tenant_id", "1")));

        await response.ShouldBeOpenEhrErrorAsync(403);
        requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/tenant/1/openehr/v1")]
    [InlineData("/tenant/2/openehr/v1")]
    [InlineData("/tenant/99/openehr/v1")]
    public async Task GivenDefinitionEndpointsAreMapped_WhenAnonymousOptionsOnAnyTenant_ThenTheSameDocumentListsDefinition(string basePath)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage reference = await client.SendOptionsAsync("/tenant/1/openehr/v1");

        using HttpResponseMessage response = await client.SendOptionsAsync(basePath);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string body = await response.Content.ReadAsStringAsync();
        body.ShouldBe(await reference.Content.ReadAsStringAsync());
        using JsonDocument document = JsonDocument.Parse(body);
        document.RootElement.GetProperty("endpoints").EnumerateArray().Select(endpoint => endpoint.GetString())
            .ShouldContain("/definition");
    }

    private static TenantId TenantOf(object request) => request switch
    {
        UploadTemplateCommand command => command.TenantId,
        ListTemplatesQuery query => query.TenantId,
        GetTemplateQuery query => query.TenantId,
        _ => throw new InvalidOperationException($"Unexpected request {request.GetType().Name}."),
    };
}
