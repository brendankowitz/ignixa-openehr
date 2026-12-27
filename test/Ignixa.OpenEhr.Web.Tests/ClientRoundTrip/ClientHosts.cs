// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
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
    internal const string PurgeKeyId = "test:purge-v1";
    internal const string PurgeSecret = "q47-printable-test-marker-not-a-production-key";
    internal static readonly string PurgeMaterial = Convert.ToBase64String(Encoding.UTF8.GetBytes(PurgeSecret));

    /// <summary>The shipped single tenant with the <c>LocalDemo</c> authentication, so no token is needed.</summary>
    public static WebFactory LocalDemo() => new WebFactory().WithSetting("OpenEhr:Authentication:Mode", "LocalDemo");

    /// <summary>
    /// <see cref="LocalDemo"/> with the one terminology row a template example of the minimal templates needs: the server bundles
    /// no terminology, so without a display for the composition category 433 it cannot construct an example (400,
    /// <c>unresolved-term</c>). FLAT and STRUCTURED writes and reads do not need it.
    /// </summary>
    public static WebFactory SimplifiedFormats()
    {
        const string row = "OpenEhr:Application:Sdt:TerminologyRows:0:";
        return LocalDemo()
            .WithSetting(row + "Group", "composition category")
            .WithSetting(row + "Language", "en")
            .WithSetting(row + "Code", "433")
            .WithSetting(row + "Display", "event");
    }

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
    public static OpenEhrClient TenantAdminClient(HttpClient http, WebFactory factory, int tenantId) =>
        TenantClient(http, factory, tenantId, ClientTokens.TenantAdmin(tenantId));

    /// <summary>A client for tenant <paramref name="tenantId"/> that sends <paramref name="token"/> (over http, as the test server has no TLS).</summary>
    public static OpenEhrClient TenantClient(HttpClient http, WebFactory factory, int tenantId, string token) =>
        new(
            http,
            OpenEhrServiceAddress.ForTenant(factory.Server.BaseAddress, tenantId),
            _ => ValueTask.FromResult<string?>(token),
            allowInsecureCredentialTransport: true);

    /// <summary>
    /// <see cref="MultiTenantJwt"/> with the shipped purge key configuration (without it the server answers 501).
    /// </summary>
    public static WebFactory MultiTenantJwtWithPurgeKey() => MultiTenantJwt()
        .WithAppSetting("OpenEhr:PurgeKeys:CurrentKeyId", PurgeKeyId)
        .WithAppSetting("OpenEhr:PurgeKeys:Keys:0:Id", PurgeKeyId)
        .WithAppSetting("OpenEhr:PurgeKeys:Keys:0:Material", PurgeMaterial);
}
