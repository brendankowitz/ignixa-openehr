// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>An unfilled archetype slot (AOM <c>ARCHETYPE_SLOT</c>) with its include and exclude assertions.</summary>
public sealed class ArchetypeSlot : CObject
{
    internal ArchetypeSlot(string rmTypeName, string? nodeId, Interval<int> occurrences, IReadOnlyList<Assertion> includes, IReadOnlyList<Assertion> excludes)
        : base(rmTypeName, nodeId, occurrences, [])
    {
        Includes = includes;
        Excludes = excludes;
    }

    /// <summary>Gets the include assertions, in document order.</summary>
    public IReadOnlyList<Assertion> Includes { get; }

    /// <summary>Gets the exclude assertions, in document order.</summary>
    public IReadOnlyList<Assertion> Excludes { get; }
}
