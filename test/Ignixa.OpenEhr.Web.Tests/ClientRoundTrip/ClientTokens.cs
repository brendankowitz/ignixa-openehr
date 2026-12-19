// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>Mints bearer tokens signed with the symmetric key the multi-tenant host of <see cref="ClientHosts"/> trusts.</summary>
internal static class ClientTokens
{
    public const string Issuer = "https://issuer.test";
    public const string Audience = "ignixa-openehr-client-tests";

    public static SymmetricSecurityKey SigningKey { get; } = new(Encoding.UTF8.GetBytes("0123456789-0123456789-0123456789-secret"));

    /// <summary>A valid token for <paramref name="tenantId"/> that carries the <c>openehr.admin</c> role.</summary>
    public static string TenantAdmin(int tenantId) => Mint(tenantId, "openehr.admin");

    /// <summary>
    /// <see cref="TenantAdmin"/> with an <c>oid</c> claim, the stable identity the physical delete attributes a purge to. Without
    /// an <c>oid</c> or <c>sub</c> the server cannot attribute a purge and answers 403.
    /// </summary>
    public static string AttributableTenantAdmin(int tenantId) => Mint(tenantId, "openehr.admin", new Claim("oid", "client-test-admin"));

    private static string Mint(int tenantId, string role, params Claim[] extra) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Expires = DateTime.UtcNow.AddHours(1),
            Subject = new ClaimsIdentity([new Claim("tenant_id", tenantId.ToString(CultureInfo.InvariantCulture)), new Claim("roles", role), .. extra]),
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256),
        });
}
