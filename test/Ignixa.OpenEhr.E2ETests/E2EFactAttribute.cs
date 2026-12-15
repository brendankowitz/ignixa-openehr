// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// A fact that needs the compose stack. It is skipped, not failed, when the stack named by
/// <see cref="E2EEnvironment.BaseUrlVariable"/> (default <c>http://localhost:18080</c>) cannot be reached. A stack that
/// answers but is not healthy does not skip: the test runs and fails with the URL and status.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class E2EFactAttribute : FactAttribute
{
    public E2EFactAttribute()
    {
        if (E2EEnvironment.SkipReason is { } reason)
        {
            Skip = reason;
        }
    }
}
