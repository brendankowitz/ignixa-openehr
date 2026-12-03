// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Security.Claims;

namespace Ignixa.OpenEhr.Api.Tests.Authorization;

/// <summary>Tenant authorization: a caller reaches a tenant only when the tenant claim names that tenant.</summary>
public sealed class TenantAuthorizationTests
{
    private const string Tenant1 = "/tenant/1/openehr/v1/probe";
    private const string Tenant2 = "/tenant/2/openehr/v1/probe";
    private const string Tenant3 = "/tenant/3/openehr/v1/probe";

    [Fact]
    public async Task GivenClaimForTenantOne_WhenProbingTenantOne_ThenOkAndBoundToTenantOne()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(Tenant1, TestTokens.Valid(Tenant("1")));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe("1");
    }

    [Fact]
    public async Task GivenClaimForTenantOne_WhenProbingTenantTwo_ThenForbiddenWithAGenericOpenEhrBody()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(Tenant2, TestTokens.Valid(Tenant("1")));

        string message = await response.ShouldBeOpenEhrErrorAsync(403);
        message.ShouldBe("You are not authorized to access this resource.");
    }

    [Fact]
    public async Task GivenNoTenantClaim_WhenProbingAKnownTenant_ThenForbidden()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(Tenant1, TestTokens.Valid(TestTokens.Claim("sub", "someone")));

        await response.ShouldBeOpenEhrErrorAsync(403);
    }

    [Fact]
    public async Task GivenRepeatedTenantClaims_WhenProbingEitherTenant_ThenOk()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();
        string token = TestTokens.Valid(Tenant("1"), Tenant("2"));

        using HttpResponseMessage first = await client.SendGetAsync(Tenant1, token);
        using HttpResponseMessage second = await client.SendGetAsync(Tenant2, token);

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenOneSpaceSeparatedTenantClaim_WhenProbingEitherTenant_ThenOk()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();
        string token = TestTokens.Valid(Tenant("1 2"));

        using HttpResponseMessage first = await client.SendGetAsync(Tenant1, token);
        using HttpResponseMessage second = await client.SendGetAsync(Tenant2, token);

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenClaimWithExtraSpaces_WhenProbingTheNamedTenant_ThenOk()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(Tenant2, TestTokens.Valid(Tenant("  7   2 ")));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(Tenant1)]
    [InlineData(Tenant2)]
    public async Task GivenClaimTwelve_WhenProbingTenantOneOrTwo_ThenForbiddenBecauseThereIsNoSubstringMatch(string path)
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(path, TestTokens.Valid(Tenant("12")));

        await response.ShouldBeOpenEhrErrorAsync(403);
    }

    [Theory]
    [InlineData("01")]
    [InlineData("+1")]
    [InlineData("1,2")]
    public async Task GivenNonCanonicalClaimValue_WhenProbingTenantOne_ThenForbidden(string claim)
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(Tenant1, TestTokens.Valid(Tenant(claim)));

        await response.ShouldBeOpenEhrErrorAsync(403);
    }

    [Fact]
    public async Task GivenAClaimForAnotherTenant_WhenProbingUnknownAndKnownTenants_ThenBothAreForbiddenAlikeSoTenantExistenceIsNotRevealed()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage unknown = await client.SendGetAsync(Tenant3, TestTokens.Valid(Tenant("1")));
        using HttpResponseMessage known = await client.SendGetAsync(Tenant2, TestTokens.Valid(Tenant("1")));

        string unknownMessage = await unknown.ShouldBeOpenEhrErrorAsync(403);
        string knownMessage = await known.ShouldBeOpenEhrErrorAsync(403);
        unknownMessage.ShouldBe(knownMessage);
    }

    [Fact]
    public async Task GivenATokenWithNoTenantClaim_WhenProbingUnknownAndKnownTenants_ThenBothAreForbiddenAlike()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();
        string token = TestTokens.Valid(TestTokens.Claim("sub", "someone"));

        using HttpResponseMessage unknown = await client.SendGetAsync(Tenant3, token);
        using HttpResponseMessage known = await client.SendGetAsync(Tenant2, token);

        string unknownMessage = await unknown.ShouldBeOpenEhrErrorAsync(403);
        string knownMessage = await known.ShouldBeOpenEhrErrorAsync(403);
        unknownMessage.ShouldBe(knownMessage);
    }

    [Fact]
    public async Task GivenUnknownTenantWithItsClaim_WhenProbing_ThenNotFoundNamingTheTenant()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(Tenant3, TestTokens.Valid(Tenant("3")));

        string message = await response.ShouldBeOpenEhrErrorAsync(404);
        message.ShouldBe("Tenant 3 was not found.");
    }

    [Fact]
    public async Task GivenNoToken_WhenProbingATenant_ThenUnauthorizedNotForbidden()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(Tenant1);

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Theory]
    [InlineData("/openehr/v1/probe")]
    [InlineData("/tenant/1/openehr/v1/probe")]
    public async Task GivenSingleTenantMode_WhenProbingWithoutTheClaim_ThenOkBecauseTheClaimIsIgnored(string path)
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(path, TestTokens.Valid());

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenLocalDemoMode_WhenProbingTenantTwoWithoutAClaim_ThenOkBecauseTheClaimIsIgnored()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant().WithSetting("OpenEhr:Authentication:Mode", "LocalDemo");
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(Tenant2);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenCustomTenantClaimName_WhenProbing_ThenOnlyTheConfiguredClaimAuthorizes()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant().WithSetting("OpenEhr:Authentication:TenantClaim", "tenants");
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage custom = await client.SendGetAsync(Tenant2, TestTokens.Valid(TestTokens.Claim("tenants", "2")));
        using HttpResponseMessage defaultName = await client.SendGetAsync(Tenant2, TestTokens.Valid(Tenant("2")));

        custom.StatusCode.ShouldBe(HttpStatusCode.OK);
        await defaultName.ShouldBeOpenEhrErrorAsync(403);
    }

    private static Claim Tenant(string value) => TestTokens.Claim("tenant_id", value);
}
