// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// Hosts and clients for the round trips. The host is the real Web entry point in memory; the client is the real
/// <see cref="OpenEhrClient"/> over the test server's handler, the pattern of <c>Api.Tests</c>' <c>ClientRoundTripTests</c>.
/// </summary>
internal static class ClientHosts
{
    /// <summary>The shipped single tenant with the <c>LocalDemo</c> authentication, so no token is needed.</summary>
    public static WebFactory LocalDemo() => new WebFactory().WithSetting("OpenEhr:Authentication:Mode", "LocalDemo");

    /// <summary><see cref="LocalDemo"/> with the AQL endpoints on and every query answered by <paramref name="executor"/>.</summary>
    public static WebFactory WithAql(FixedAqlExecutor executor) =>
        LocalDemo().WithSetting("OpenEhr:Api:Aql:Enabled", "true").WithContainer(executor.Register);

    /// <summary>
    /// Tenants 1 and 2 in <c>MultiTenant</c> mode with JwtBearer authentication that trusts <see cref="ClientTokens"/>, so tenant
    /// and admin authorization run as in production.
    /// </summary>
    public static WebFactory MultiTenantJwt() => new WebFactory()
        .WithSetting("OpenEhr:Authentication:Mode", "JwtBearer")
        .WithSetting("OpenEhr:Authentication:Audience", ClientTokens.Audience)
        .WithSetting("OpenEhr:Tenancy:Mode", "MultiTenant")
        .WithSetting("OpenEhr:Tenancy:Tenants:1:TenantId", "2")
        .WithServices(services => services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            options.TokenValidationParameters.ValidIssuer = ClientTokens.Issuer;
            options.TokenValidationParameters.IssuerSigningKey = ClientTokens.SigningKey;
        }));

    /// <summary>A client for the single-tenant address, sending canonical JSON.</summary>
    public static OpenEhrClient Client(HttpClient http, WebFactory factory) =>
        new(http, OpenEhrServiceAddress.SingleTenant(factory.Server.BaseAddress));

    /// <summary>A client for the single-tenant address, sending canonical XML in <paramref name="xmlNamespace"/>.</summary>
    public static OpenEhrClient XmlClient(HttpClient http, WebFactory factory, OpenEhrXmlNamespace xmlNamespace) =>
        new(
            http,
            OpenEhrServiceAddress.SingleTenant(factory.Server.BaseAddress),
            options: new OpenEhrClientOptions { Format = OpenEhrContentFormat.Xml, XmlNamespace = xmlNamespace });

    /// <summary>A client for tenant <paramref name="tenantId"/> that sends its admin token (over http, as the test server has no TLS).</summary>
    public static OpenEhrClient TenantAdminClient(HttpClient http, WebFactory factory, int tenantId)
    {
        string token = ClientTokens.TenantAdmin(tenantId);

        return new OpenEhrClient(
            http,
            OpenEhrServiceAddress.ForTenant(factory.Server.BaseAddress, tenantId),
            _ => ValueTask.FromResult<string?>(token),
            allowInsecureCredentialTransport: true);
    }
}
