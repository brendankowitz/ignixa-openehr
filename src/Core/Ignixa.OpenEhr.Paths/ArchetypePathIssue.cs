// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths;

/// <summary>A problem found in a path, located by <paramref name="Span"/> in the original input.</summary>
public sealed record ArchetypePathIssue(ArchetypePathIssueKind Kind, string Message, ArchetypePathSpan Span)
{
    public override string ToString() => $"{Span.Start}: {Message}";
}
