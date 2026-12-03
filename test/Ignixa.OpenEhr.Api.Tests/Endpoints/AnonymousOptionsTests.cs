// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>The OPTIONS system information endpoint is anonymous and tenant-agnostic (spec: <c>security: []</c>).</summary>
public sealed class AnonymousOptionsTests
{
    [Theory]
    [InlineData("/tenant/1/openehr/v1")]
    [InlineData("/tenant/1/openehr/v1/")]
    [InlineData("/openehr/v1")]
    public async Task GivenJwtBearerModeAndNoToken_WhenOptionsInSingleTenantMode_ThenOk(string path)
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendOptionsAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenJwtBearerModeAndNoToken_WhenOptionsOnKnownAndUnknownTenants_ThenTheBodiesAreIdentical()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage known = await client.SendOptionsAsync("/tenant/1/openehr/v1");
        using HttpResponseMessage unknown = await client.SendOptionsAsync("/tenant/99/openehr/v1");

        known.StatusCode.ShouldBe(HttpStatusCode.OK);
        unknown.StatusCode.ShouldBe(HttpStatusCode.OK);
        string knownBody = await known.Content.ReadAsStringAsync();
        knownBody.ShouldContain("Ignixa openEHR");
        (await unknown.Content.ReadAsStringAsync()).ShouldBe(knownBody);
    }

    [Fact]
    public async Task GivenJwtBearerModeAndAnInvalidToken_WhenOptions_ThenStillOk()
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();
        using HttpRequestMessage request = new(HttpMethod.Options, "/tenant/1/openehr/v1");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "not-a-token");

        using HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenJwtBearerModeAndNoToken_WhenMultiTenantOptionsOnTheUnqualifiedRoute_ThenUnauthorizedAsNoRouteMatches()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendOptionsAsync("/openehr/v1");

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerModeAndNoToken_WhenGetOnTheOptionsOnlyRoute_ThenUnauthorized()
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync("/tenant/1/openehr/v1");

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerModeAndNoToken_WhenGetOnAnUnknownRouteOrTheTenantProbe_ThenUnauthorized()
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage unknownRoute = await client.SendGetAsync("/tenant/1/openehr/v1/nope");
        using HttpResponseMessage probe = await client.SendGetAsync("/tenant/1/openehr/v1/probe");

        await unknownRoute.ShouldBeOpenEhrErrorAsync(401);
        await probe.ShouldBeOpenEhrErrorAsync(401);
    }
}
