// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>A theory that runs a deploy script through <see cref="Bash"/>; skipped, with the reason, where there is no bash 4 or later.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class BashTheoryAttribute : TheoryAttribute
{
    public BashTheoryAttribute()
    {
        if (Bash.SkipReason is { } reason)
        {
            Skip = reason;
        }
    }
}
