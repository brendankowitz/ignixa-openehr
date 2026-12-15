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

    /// <summary>
    /// Gets or sets the token claim type that lists the tenants the caller may access. The claim may repeat, and each value
    /// may hold several tenant ids separated by spaces. Required in <see cref="OpenEhrAuthenticationMode.JwtBearer"/> mode;
    /// ignored in single-tenant mode and in <see cref="OpenEhrAuthenticationMode.LocalDemo"/>.
    /// </summary>
    public string TenantClaim { get; set; } = "tenant_id";

    /// <summary>
    /// Gets or sets the token claim type that carries the caller's roles, read for the admin endpoints
    /// (<c>OpenEhrAdmin</c> policy). The claim may repeat, and each value may hold several roles separated by spaces.
    /// Required in <see cref="OpenEhrAuthenticationMode.JwtBearer"/> mode; ignored in
    /// <see cref="OpenEhrAuthenticationMode.LocalDemo"/>, which allows the admin endpoints in Development.
    /// </summary>
    public string AdminRoleClaim { get; set; } = "roles";

    /// <summary>
    /// Gets or sets the role (a value of <see cref="AdminRoleClaim"/>, compared ordinal) a caller needs for the admin
    /// endpoints, besides access to the route's tenant. One value without white space; required in
    /// <see cref="OpenEhrAuthenticationMode.JwtBearer"/> mode.
    /// </summary>
    public string AdminRole { get; set; } = "openehr.admin";
}
