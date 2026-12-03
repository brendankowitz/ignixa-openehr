// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text;

namespace Ignixa.OpenEhr.Api.Tests.Authentication;

public sealed class AuthenticationTests
{
    private const string TenantPath = "/tenant/1/openehr/v1";
    private const string ProbePath = TenantPath + "/probe";

    [Fact]
    public async Task GivenJwtBearerMode_WhenNoToken_ThenUnauthorizedWithBearerChallengeAndOpenEhrBody()
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(ProbePath);

        string message = await response.ShouldBeOpenEhrErrorAsync(401);
        message.ShouldBe("Authentication is required to access this resource.");
        response.Headers.WwwAuthenticate.Select(challenge => challenge.Scheme).ShouldContain("Bearer");
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenValidToken_ThenOk()
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(ProbePath, TestTokens.Valid());

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenExpiredToken_ThenUnauthorized()
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();
        string token = TestTokens.Mint(TestTokens.SigningSecret, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(-2));

        using HttpResponseMessage response = await client.SendGetAsync(ProbePath, token);

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenTokenSignedWithAnotherKey_ThenUnauthorized()
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();
        string token = TestTokens.Mint("another-9876543210-9876543210-9876543210-key", DateTime.UtcNow.AddHours(1));

        using HttpResponseMessage response = await client.SendGetAsync(ProbePath, token);

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenTokenIssuedForAnotherAudience_ThenUnauthorized()
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();
        string token = TestTokens.Mint(TestTokens.SigningSecret, DateTime.UtcNow.AddHours(1), audience: "another-application");

        using HttpResponseMessage response = await client.SendGetAsync(ProbePath, token);

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenTokenAudienceDiffersOnlyByATrailingSlash_ThenUnauthorized()
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();
        string token = TestTokens.Mint(TestTokens.SigningSecret, DateTime.UtcNow.AddHours(1), audience: TestTokens.Audience + "/");

        using HttpResponseMessage response = await client.SendGetAsync(ProbePath, token);

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenTokenFromAnotherIssuer_ThenUnauthorized()
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();
        string token = TestTokens.Mint(TestTokens.SigningSecret, DateTime.UtcNow.AddHours(1), issuer: "https://another-issuer.test");

        using HttpResponseMessage response = await client.SendGetAsync(ProbePath, token);

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenTokenIsRejected_ThenTheChallengeCarriesNoValidationDetail()
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();
        string token = TestTokens.Mint(TestTokens.SigningSecret, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(-2));

        using HttpResponseMessage response = await client.SendGetAsync(ProbePath, token);

        response.Headers.WwwAuthenticate.ToString().ShouldBe("Bearer");
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenMethodIsNotMappedAndNoToken_ThenUnauthorizedBeforeMethodNotAllowed()
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(TenantPath);

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenUnknownRouteAndNoToken_ThenUnauthorized()
    {
        await using OpenEhrProbeHost host = new();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync("/nope");

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerModeWithoutAuthority_WhenNoTestKeyConfigured_ThenEveryTokenIsRejected()
    {
        await using OpenEhrProbeHost host = new OpenEhrProbeHost().WithEnvironment("Production").WithoutTestSigningKey();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(ProbePath, TestTokens.Valid());

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenProductionJwtBearerWithoutAuthority_WhenFrameworkBearerSectionConfiguresASigningKey_ThenTokensSignedWithItAreStillRejected()
    {
        byte[] key = Encoding.UTF8.GetBytes(TestTokens.SigningSecret);
        await using OpenEhrProbeHost host = new OpenEhrProbeHost()
            .WithEnvironment("Production")
            .WithoutTestSigningKey()
            .WithSetting("Authentication:Schemes:Bearer:ValidIssuer", TestTokens.Issuer)
            .WithSetting("Authentication:Schemes:Bearer:SigningKeys:0:Issuer", TestTokens.Issuer)
            .WithSetting("Authentication:Schemes:Bearer:SigningKeys:0:Value", Convert.ToBase64String(key));
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(ProbePath, TestTokens.Valid());

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenNoTokenOnAnUnknownTenant_ThenAuthenticationIsRequiredBeforeTenantResolution()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync("/tenant/3/openehr/v1/probe");

        string message = await response.ShouldBeOpenEhrErrorAsync(401);
        message.ShouldBe("Authentication is required to access this resource.");
    }

    [Fact]
    public async Task GivenLocalDemoMode_WhenNoToken_ThenOk()
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.LocalDemo();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(ProbePath);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task GivenJwtBearerMode_WhenHealthProbedWithoutToken_ThenOk(string path)
    {
        await using OpenEhrFactory factory = new OpenEhrFactory().WithSetting("OpenEhr:Authentication:Mode", "JwtBearer");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
