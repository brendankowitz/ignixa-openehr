// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// The outcome of <see cref="ArchetypePath.Parse(string)"/>: either a path with no issues, or no path and at
/// least one issue. Every issue is an error.
/// </summary>
public sealed record ArchetypePathParseResult
{
    public ArchetypePathParseResult(ArchetypePath? path, ImmutableArray<ArchetypePathIssue> issues)
    {
        if (issues.IsDefault || (path is null) == issues.IsEmpty)
        {
            throw new ArgumentException("A parse result holds either a path or issues, never both or neither.", nameof(issues));
        }

        Path = path;
        Issues = issues;
    }

    public ArchetypePath? Path { get; }

    public ImmutableArray<ArchetypePathIssue> Issues { get; }

    [MemberNotNullWhen(true, nameof(Path))]
    public bool IsSuccess => Path is not null;
}
