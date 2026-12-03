// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ignixa.OpenEhr.Api.Tests.Authentication;

public sealed class AuthenticationTests
{
    private const string Issuer = "https://issuer.test";
    private const string Audience = "ignixa-openehr-tests";
    private const string SigningSecret = "0123456789-0123456789-0123456789-secret";
    private const string TenantPath = "/tenant/1/openehr/v1";

    [Fact]
    public async Task GivenJwtBearerMode_WhenNoToken_ThenUnauthorizedWithBearerChallengeAndOpenEhrBody()
    {
        await using OpenEhrFactory factory = JwtFactory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync(TenantPath);

        string message = await response.ShouldBeOpenEhrErrorAsync(401);
        message.ShouldBe("Authentication is required to access this resource.");
        response.Headers.WwwAuthenticate.Select(challenge => challenge.Scheme).ShouldContain("Bearer");
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenValidToken_ThenOk()
    {
        await using OpenEhrFactory factory = JwtFactory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await Send(client, MintToken(SigningSecret, DateTime.UtcNow.AddHours(1)));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenExpiredToken_ThenUnauthorized()
    {
        await using OpenEhrFactory factory = JwtFactory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await Send(client, MintToken(SigningSecret, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(-2)));

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenTokenSignedWithAnotherKey_ThenUnauthorized()
    {
        await using OpenEhrFactory factory = JwtFactory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await Send(client, MintToken("another-9876543210-9876543210-9876543210-key", DateTime.UtcNow.AddHours(1)));

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenTokenIssuedForAnotherAudience_ThenUnauthorized()
    {
        await using OpenEhrFactory factory = JwtFactory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await Send(client, MintToken(SigningSecret, DateTime.UtcNow.AddHours(1), audience: "another-application"));

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenTokenFromAnotherIssuer_ThenUnauthorized()
    {
        await using OpenEhrFactory factory = JwtFactory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await Send(client, MintToken(SigningSecret, DateTime.UtcNow.AddHours(1), issuer: "https://another-issuer.test"));

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenTokenIsRejected_ThenTheChallengeCarriesNoValidationDetail()
    {
        await using OpenEhrFactory factory = JwtFactory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await Send(client, MintToken(SigningSecret, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(-2)));

        response.Headers.WwwAuthenticate.ToString().ShouldBe("Bearer");
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenMethodIsNotMappedAndNoToken_ThenUnauthorizedBeforeMethodNotAllowed()
    {
        await using OpenEhrFactory factory = JwtFactory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(TenantPath);

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerModeWithoutAuthority_WhenNoTestKeyConfigured_ThenEveryTokenIsRejected()
    {
        await using OpenEhrFactory factory = new OpenEhrFactory().WithEnvironment("Production");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await Send(client, MintToken(SigningSecret, DateTime.UtcNow.AddHours(1)));

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenProductionJwtBearerWithoutAuthority_WhenFrameworkBearerSectionConfiguresASigningKey_ThenTokensSignedWithItAreStillRejected()
    {
        byte[] key = Encoding.UTF8.GetBytes(SigningSecret);
        await using OpenEhrFactory factory = new OpenEhrFactory()
            .WithEnvironment("Production")
            .WithSetting("Authentication:Schemes:Bearer:ValidIssuer", Issuer)
            .WithSetting("Authentication:Schemes:Bearer:SigningKeys:0:Issuer", Issuer)
            .WithSetting("Authentication:Schemes:Bearer:SigningKeys:0:Value", Convert.ToBase64String(key));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await Send(client, MintToken(SigningSecret, DateTime.UtcNow.AddHours(1)));

        await response.ShouldBeOpenEhrErrorAsync(401);
    }

    [Fact]
    public async Task GivenJwtBearerMode_WhenNoTokenOnAnUnknownTenant_ThenAuthenticationIsRequiredBeforeTenantResolution()
    {
        await using OpenEhrFactory factory = JwtFactory()
            .WithSetting("OpenEhr:Tenancy:Mode", "MultiTenant")
            .WithSetting("OpenEhr:Tenancy:Tenants:1:TenantId", "2");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync("/tenant/3/openehr/v1");

        string message = await response.ShouldBeOpenEhrErrorAsync(401);
        message.ShouldBe("Authentication is required to access this resource.");
    }

    [Fact]
    public async Task GivenLocalDemoMode_WhenNoToken_ThenOk()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync(TenantPath);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task GivenJwtBearerMode_WhenHealthProbedWithoutToken_ThenOk(string path)
    {
        await using OpenEhrFactory factory = JwtFactory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static OpenEhrFactory JwtFactory() => new OpenEhrFactory()
        .WithSetting("OpenEhr:Authentication:Mode", "JwtBearer")
        .WithSetting("OpenEhr:Authentication:Audience", Audience)
        .WithServices(services => services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            options.TokenValidationParameters.ValidIssuer = Issuer;
            options.TokenValidationParameters.IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningSecret));
        }));

    private static async Task<HttpResponseMessage> Send(HttpClient client, string token)
    {
        using HttpRequestMessage request = new(HttpMethod.Options, TenantPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return await client.SendAsync(request);
    }

    private static string MintToken(
        string secret,
        DateTime expires,
        DateTime? notBefore = null,
        string issuer = Issuer,
        string audience = Audience) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = notBefore,
            Expires = expires,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)), SecurityAlgorithms.HmacSha256),
        });
}
