// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Paths;

/// <summary>The complete typed composition, or path-bearing issues and no composition.</summary>
public sealed class BuildResult
{
    internal BuildResult(Composition? composition, ImmutableArray<BuildIssue> issues)
    {
        Composition = composition;
        Issues = issues;
    }

    public Composition? Composition { get; }

    public ImmutableArray<BuildIssue> Issues { get; }
}
