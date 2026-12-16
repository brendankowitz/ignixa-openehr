// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// How the sync job authenticates to one tenant's FHIR source (see <see cref="FhirSyncTenantOptions.Auth"/>). The token
/// and the secret are credentials: they are never logged, and validation failures name the field, never its value.
/// </summary>
public sealed class FhirSyncAuthOptions
{
    /// <summary>Gets or sets the authentication mode (default <see cref="FhirSyncAuthMode.None"/>).</summary>
    public FhirSyncAuthMode Mode { get; set; } = FhirSyncAuthMode.None;

    /// <summary>
    /// Gets or sets the static bearer token, required for <see cref="FhirSyncAuthMode.Bearer"/>: an RFC 6750
    /// <c>b64token</c> (letters, digits and <c>-._~+/</c>, then any <c>=</c> padding).
    /// </summary>
    public string? BearerToken { get; set; }

    /// <summary>
    /// Gets or sets the OAuth 2.0 token endpoint, required for <see cref="FhirSyncAuthMode.ClientCredentials"/>: an absolute
    /// <c>https</c> URL (<c>http</c> only for a loopback host) without user information or fragment.
    /// </summary>
    public string? TokenEndpoint { get; set; }

    /// <summary>Gets or sets the client id, required for <see cref="FhirSyncAuthMode.ClientCredentials"/>; not blank.</summary>
    public string? ClientId { get; set; }

    /// <summary>Gets or sets the client secret, required for <see cref="FhirSyncAuthMode.ClientCredentials"/>; not blank.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>
    /// Gets or sets the scope requested with <see cref="FhirSyncAuthMode.ClientCredentials"/>, or null to request none;
    /// not blank when set.
    /// </summary>
    public string? Scope { get; set; }
}
