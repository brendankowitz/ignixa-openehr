// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// A reference to a constraint defined elsewhere in the same archetype (AOM <c>ARCHETYPE_INTERNAL_REF</c>).
/// The target is not resolved: <see cref="OperationalTemplate.FindByPath"/> returns this node itself.
/// </summary>
public sealed class ArchetypeInternalRef : CObject
{
    internal ArchetypeInternalRef(string rmTypeName, string? nodeId, Interval<int> occurrences, string targetPath,
        IReadOnlyList<(string Name, string? Predicate, int End)>? targetSegments)
        : base(rmTypeName, nodeId, occurrences, [])
    {
        TargetPath = targetPath;
        TargetSegments = targetSegments;
    }

    /// <summary>Gets the archetype path of the referenced constraint, as written.</summary>
    public string TargetPath { get; }

    internal IReadOnlyList<(string Name, string? Predicate, int End)>? TargetSegments { get; }
}
