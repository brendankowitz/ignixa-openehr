// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>Authentication settings, bound from <c>OpenEhr:Authentication</c>.</summary>
public sealed class OpenEhrAuthenticationOptions
{
    /// <summary>The configuration section these options bind from.</summary>
    public const string SectionName = "OpenEhr:Authentication";

    /// <summary>Gets or sets the authentication mode.</summary>
    public OpenEhrAuthenticationMode Mode { get; set; } = OpenEhrAuthenticationMode.JwtBearer;

    /// <summary>Gets or sets the OIDC authority (issuer) used to discover signing keys. Null rejects every token.</summary>
    public string? Authority { get; set; }

    /// <summary>Gets or sets the expected token audience. Required when <see cref="Authority"/> is set; it is then validated.</summary>
    public string? Audience { get; set; }

    /// <summary>Gets or sets a value indicating whether the authority metadata must be fetched over HTTPS.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;
}
