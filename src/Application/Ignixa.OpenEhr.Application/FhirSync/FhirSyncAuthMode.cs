// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>How the sync job authenticates to the tenant's FHIR source.</summary>
public enum FhirSyncAuthMode
{
    /// <summary>No credentials are sent.</summary>
    None = 0,

    /// <summary>A static bearer token is sent in the <c>Authorization</c> header.</summary>
    Bearer = 1,

    /// <summary>
    /// An OAuth 2.0 client-credentials token is fetched from the token endpoint, cached until shortly before it expires,
    /// and sent as a bearer token.
    /// </summary>
    ClientCredentials = 2,
}
