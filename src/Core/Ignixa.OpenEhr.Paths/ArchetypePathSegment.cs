// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// One step of an <see cref="ArchetypePath"/>: either an RM attribute name with its predicates, or the parent
/// step <c>..</c>. A segment holds at most one predicate of each kind, and a position is always last.
/// </summary>
public sealed class ArchetypePathSegment
{
    internal ArchetypePathSegment(string? attribute, ImmutableArray<ArchetypePathPredicate> predicates, ArchetypePathSpan span)
    {
        Attribute = attribute;
        Predicates = predicates;
        Span = span;
        foreach (var predicate in predicates)
        {
            switch (predicate)
            {
                case NodeIdPredicate nodeId:
                    NodeId = nodeId;
                    break;
                case NameValuePredicate name:
                    Name = name;
                    break;
                case PositionPredicate position:
                    Position = position;
                    break;
            }
        }
    }

    /// <summary>The RM attribute name, or <see langword="null"/> for the parent step <c>..</c>.</summary>
    public string? Attribute { get; }

    [MemberNotNullWhen(false, nameof(Attribute))]
    public bool IsParent => Attribute is null;

    /// <summary>The predicates in source order; empty for the parent step.</summary>
    public ImmutableArray<ArchetypePathPredicate> Predicates { get; }

    public NodeIdPredicate? NodeId { get; }

    public NameValuePredicate? Name { get; }

    public PositionPredicate? Position { get; }

    /// <summary>The segment's text in the original input, from its first character to its last <c>]</c>.</summary>
    public ArchetypePathSpan Span { get; }
}
