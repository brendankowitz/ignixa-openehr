// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ignixa.OpenEhr.Api.Tests;

/// <summary>Mints bearer tokens signed with the symmetric key that <see cref="OpenEhrProbeHost"/> trusts.</summary>
internal static class TestTokens
{
    public const string Issuer = "https://issuer.test";
    public const string Audience = "ignixa-openehr-tests";
    public const string SigningSecret = "0123456789-0123456789-0123456789-secret";

    public static SymmetricSecurityKey SigningKey { get; } = new(Encoding.UTF8.GetBytes(SigningSecret));

    public static string Mint(
        string secret,
        DateTime expires,
        DateTime? notBefore = null,
        string issuer = Issuer,
        string audience = Audience,
        IEnumerable<Claim>? claims = null) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = notBefore,
            Expires = expires,
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)), SecurityAlgorithms.HmacSha256),
        });

    /// <summary>Mints a valid token that carries <paramref name="claims"/>.</summary>
    public static string Valid(params Claim[] claims) => Mint(SigningSecret, DateTime.UtcNow.AddHours(1), claims: claims);

    public static Claim Claim(string type, string value) => new(type, value);
}
