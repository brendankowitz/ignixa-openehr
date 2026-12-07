// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Authentication;

/// <summary>The authentication scheme names used by the host.</summary>
public static class OpenEhrAuthenticationSchemes
{
    /// <summary>The OIDC/JWT bearer scheme (the production scheme).</summary>
    public const string JwtBearer = "Bearer";

    /// <summary>The Development-only scheme that authenticates every request as a fixed principal.</summary>
    public const string LocalDemo = "LocalDemo";
}
