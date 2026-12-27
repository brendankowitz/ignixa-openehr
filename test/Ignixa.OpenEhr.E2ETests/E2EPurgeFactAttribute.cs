// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// A fact that needs the purge overlay (<c>deploy/compose.purge.yaml</c>): its openEHR server, named by
/// <see cref="E2EEnvironment.PurgeBaseUrlVariable"/> (default <c>http://localhost:18083</c>), and its mock OIDC issuer,
/// named by <see cref="E2EEnvironment.OidcBaseUrlVariable"/> (default <c>http://localhost:18082</c>). Skipped, not failed,
/// only when no part of that gate fails and one of them cannot be reached (<see cref="E2EEnvironment.PurgeSkipReason"/>);
/// otherwise the test runs and fails with every reason, through <see cref="E2EEnvironment.RequireHealthyPurgeBaseUri"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class E2EPurgeFactAttribute : FactAttribute
{
    public E2EPurgeFactAttribute()
    {
        if (E2EEnvironment.PurgeSkipReason is { } reason)
        {
            Skip = reason;
        }
    }
}
