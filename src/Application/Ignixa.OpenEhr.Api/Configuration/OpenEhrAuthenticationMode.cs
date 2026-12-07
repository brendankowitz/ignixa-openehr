// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>How callers are authenticated.</summary>
public enum OpenEhrAuthenticationMode
{
    /// <summary>OIDC/JWT bearer tokens validated against <see cref="OpenEhrAuthenticationOptions.Authority"/>.</summary>
    JwtBearer,

    /// <summary>
    /// Every request is authenticated as a fixed local principal. Authentication is effectively disabled, so
    /// this mode is accepted only in the Development environment.
    /// </summary>
    LocalDemo,
}
