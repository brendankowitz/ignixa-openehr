// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text.Json;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

public sealed class TemplateExampleEndpointTests
{
    [Fact]
    public async Task GivenATemplateOnlyInTenantOne_WhenReadingWebTemplateAndExampleInTenantTwo_ThenBothReturn404()
    {
        await using OpenEhrFactory factory = WithCategory(OpenEhrFactory.MultiTenantJwt());
        using HttpClient client = factory.CreateClient();
        const string tenantOne = "/tenant/1/openehr/v1";
        const string tenantTwo = "/tenant/2/openehr/v1";
        string token = TestTokens.Valid(TestTokens.Claim("tenant_id", "1 2"));
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        await client.UploadEvaluationTemplateAsync(tenantOne);
        string template = $"/definition/template/adl1.4/{Templates.MinimalEvaluationId}";

        using HttpResponseMessage webInOne = await client.SendJsonAsync(
            HttpMethod.Get, tenantOne + template, null, Header("Accept", "application/openehr.wt+json"));
        using HttpResponseMessage exampleInOne = await client.GetAsync($"{tenantOne}{template}/example");
        using HttpResponseMessage webInTwo = await client.SendJsonAsync(
            HttpMethod.Get, tenantTwo + template, null, Header("Accept", "application/openehr.wt+json"));
        using HttpResponseMessage exampleInTwo = await client.GetAsync($"{tenantTwo}{template}/example");

        webInOne.StatusCode.ShouldBe(HttpStatusCode.OK, await webInOne.Content.ReadAsStringAsync());
        exampleInOne.StatusCode.ShouldBe(HttpStatusCode.OK, await exampleInOne.Content.ReadAsStringAsync());
        await webInTwo.ShouldBeOpenEhrErrorAsync(404);
        await exampleInTwo.ShouldBeOpenEhrErrorAsync(404);
    }

    [Fact]
    public async Task GivenAProvisionedTemplate_WhenExampleOptionsAreOmitted_ThenAJsonCompositionIsNotCacheable()
    {
        await using OpenEhrFactory factory = FactoryWithCategory();
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();

        using HttpResponseMessage response = await client.GetAsync(ExamplePath());

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        response.Headers.Vary.ShouldContain("Accept");
        using JsonDocument document = await response.ReadJsonAsync();
        document.RootElement.GetProperty("_type").GetString().ShouldBe("COMPOSITION");
    }

    [Theory]
    [InlineData("?type=example-selector-marker", "The example type must be input or output, and the detail level required, medium or complete.")]
    [InlineData("?type=input&type=input", "type and detail_level must each occur at most once.")]
    [InlineData("?detail_level=required&detail_level=required", "type and detail_level must each occur at most once.")]
    public async Task GivenUnsupportedOrRepeatedExampleSelectors_WhenRead_Then400WithoutEcho(string query, string expectedError)
    {
        await using OpenEhrFactory factory = FactoryWithCategory();
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();

        using HttpResponseMessage response = await client.GetAsync(ExamplePath() + query);

        (_, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        errors.ShouldHaveSingleItem().ShouldBe(expectedError);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        response.Headers.Vary.ShouldContain("Accept");
    }

    [Theory]
    [InlineData(null, HttpStatusCode.NotFound)]
    [InlineData("text/plain", HttpStatusCode.NotAcceptable)]
    public async Task GivenARefusedExampleRequest_WhenRead_ThenTheProblemIsNotCacheable(string? accept, HttpStatusCode status)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Get, $"{SingleTenantBase}/definition/template/adl1.4/unknown/example");
        if (accept is not null)
        {
            request.Headers.Accept.ParseAdd(accept);
        }

        using HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(status);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        response.Headers.Vary.ShouldContain("Accept");
    }

    [Fact]
    public async Task GivenUnacceptableMediaAndRepeatedSelectors_WhenRead_Then406Precedes400()
    {
        await using OpenEhrFactory factory = FactoryWithCategory();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, ExamplePath() + "?type=input&type=input", null, Header("Accept", "text/plain"));

        response.StatusCode.ShouldBe(HttpStatusCode.NotAcceptable);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
    }

    [Theory]
    [InlineData("application/xml")]
    [InlineData("application/openehr.wt.flat+json")]
    [InlineData("application/openehr.wt.structured+json")]
    public async Task GivenExplicitRequiredInputSelectors_WhenExampleIsRead_ThenAcceptDeterminesTheRepresentation(string mediaType)
    {
        await using OpenEhrFactory factory = FactoryWithCategory();
        using HttpClient client = factory.CreateClient();
        await client.UploadEvaluationTemplateAsync();

        using HttpResponseMessage response = await client.SendJsonAsync(
            HttpMethod.Get, ExamplePath() + "?type=input&detail_level=required", null, Header("Accept", mediaType));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(mediaType);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        (await response.Content.ReadAsByteArrayAsync()).ShouldNotBeEmpty();
    }

    private static OpenEhrFactory FactoryWithCategory() => WithCategory(OpenEhrFactory.LocalDemo());

    private static OpenEhrFactory WithCategory(OpenEhrFactory factory)
    {
        const string row = "OpenEhr:Application:Sdt:TerminologyRows:0:";
        return factory
            .WithSetting(row + "Group", "composition category")
            .WithSetting(row + "Language", "en")
            .WithSetting(row + "Code", "433")
            .WithSetting(row + "Display", "Test event category");
    }

    private static string ExamplePath() => $"{SingleTenantBase}/definition/template/adl1.4/{Templates.MinimalEvaluationId}/example";
}
