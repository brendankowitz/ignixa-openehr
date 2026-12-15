// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// The validated authentication of one tenant's sync (see <see cref="FhirSyncAuthOptions"/>), as
/// <see cref="FhirSyncSettings"/> snapshots it. Immutable. A class rather than a record so no generated
/// <see cref="object.ToString"/> prints the credentials; never log or format its token or secret.
/// </summary>
public sealed class FhirSyncAuth
{
    // Called only for validated options: the fields the mode needs are set and well formed.
    internal FhirSyncAuth(FhirSyncAuthOptions options)
    {
        Mode = options.Mode;
        if (Mode == FhirSyncAuthMode.Bearer)
        {
            BearerToken = options.BearerToken;
        }
        else if (Mode == FhirSyncAuthMode.ClientCredentials)
        {
            TokenEndpoint = new Uri(options.TokenEndpoint!, UriKind.Absolute);
            ClientId = options.ClientId;
            ClientSecret = options.ClientSecret;
            Scope = options.Scope;
        }
    }

    /// <summary>Gets the authentication mode.</summary>
    public FhirSyncAuthMode Mode { get; }

    /// <summary>Gets the static bearer token; set exactly when <see cref="Mode"/> is <see cref="FhirSyncAuthMode.Bearer"/>.</summary>
    public string? BearerToken { get; }

    /// <summary>
    /// Gets the token endpoint; set exactly when <see cref="Mode"/> is <see cref="FhirSyncAuthMode.ClientCredentials"/>, as
    /// are <see cref="ClientId"/> and <see cref="ClientSecret"/>.
    /// </summary>
    public Uri? TokenEndpoint { get; }

    /// <summary>Gets the client id of <see cref="FhirSyncAuthMode.ClientCredentials"/>.</summary>
    public string? ClientId { get; }

    /// <summary>Gets the client secret of <see cref="FhirSyncAuthMode.ClientCredentials"/>.</summary>
    public string? ClientSecret { get; }

    /// <summary>Gets the scope requested with <see cref="FhirSyncAuthMode.ClientCredentials"/>, or null for none.</summary>
    public string? Scope { get; }
}
