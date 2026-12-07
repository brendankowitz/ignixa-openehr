// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Authentication;

/// <summary>
/// Chooses the default authenticate and challenge scheme from <see cref="OpenEhrAuthenticationOptions.Mode"/>.
/// The mode is read when the authentication options are first built, so configuration overrides apply.
/// </summary>
public sealed class ConfigureOpenEhrAuthenticationOptions(IOptions<OpenEhrAuthenticationOptions> settings)
    : IConfigureOptions<AuthenticationOptions>
{
    /// <inheritdoc />
    public void Configure(AuthenticationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        string scheme = settings.Value.Mode == OpenEhrAuthenticationMode.LocalDemo
            ? OpenEhrAuthenticationSchemes.LocalDemo
            : OpenEhrAuthenticationSchemes.JwtBearer;

        options.DefaultAuthenticateScheme = scheme;
        options.DefaultChallengeScheme = scheme;
    }
}
