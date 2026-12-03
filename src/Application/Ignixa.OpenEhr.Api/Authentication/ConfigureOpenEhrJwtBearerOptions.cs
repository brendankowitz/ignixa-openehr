// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Ignixa.OpenEhr.Api.Authentication;

/// <summary>Configures the JwtBearer scheme from <see cref="OpenEhrAuthenticationOptions"/>.</summary>
public sealed class ConfigureOpenEhrJwtBearerOptions(IOptions<OpenEhrAuthenticationOptions> settings)
    : IConfigureNamedOptions<JwtBearerOptions>
{
    /// <inheritdoc />
    public void Configure(string? name, JwtBearerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (name != OpenEhrAuthenticationSchemes.JwtBearer)
        {
            return;
        }

        OpenEhrAuthenticationOptions auth = settings.Value;
        string? authority = string.IsNullOrWhiteSpace(auth.Authority) ? null : auth.Authority;
        string? audience = string.IsNullOrWhiteSpace(auth.Audience) ? null : auth.Audience;

        // OpenEhr:Authentication is the only source for this scheme. AddJwtBearer also binds the framework's
        // Authentication:Schemes:Bearer:* section (signing keys, valid issuers/audiences, forwarding, metadata address),
        // so start from fresh validation parameters and clear every framework-bound value that could widen trust.
        options.Authority = authority;
        options.Audience = audience;
        options.MetadataAddress = null!; // The property is declared non-nullable but null means "derive from Authority".
        options.ForwardDefault = null;
        options.ForwardAuthenticate = null;
        options.ForwardChallenge = null;
        options.ForwardForbid = null;
        options.ForwardSignIn = null;
        options.ForwardSignOut = null;
        options.ForwardDefaultSelector = null;
        options.RequireHttpsMetadata = auth.RequireHttpsMetadata;
        options.MapInboundClaims = false;
        options.IncludeErrorDetails = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidateAudience = audience is not null,
            ValidAudience = audience,

            // IdentityModel ignores a trailing slash when comparing audiences by default; require an exact match so
            // "api://x/" is not accepted for the configured audience "api://x".
            IgnoreTrailingSlashWhenValidatingAudience = false,
        };
    }

    /// <inheritdoc />
    public void Configure(JwtBearerOptions options) => Configure(Options.DefaultName, options);
}
