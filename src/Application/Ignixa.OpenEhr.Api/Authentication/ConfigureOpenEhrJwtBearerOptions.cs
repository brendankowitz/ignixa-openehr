// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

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

        options.Authority = authority;
        options.Audience = audience;
        options.RequireHttpsMetadata = auth.RequireHttpsMetadata;
        options.MapInboundClaims = false;
        options.IncludeErrorDetails = false;
        options.TokenValidationParameters.ValidateIssuer = true;
        options.TokenValidationParameters.ValidateLifetime = true;
        options.TokenValidationParameters.ValidateIssuerSigningKey = true;
        options.TokenValidationParameters.ValidateAudience = audience is not null;
    }

    /// <inheritdoc />
    public void Configure(JwtBearerOptions options) => Configure(Options.DefaultName, options);
}
