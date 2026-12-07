// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Ignixa.OpenEhr.Paths;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// The openEHR occurrences an iteration has selected and keeps bound below it: once a hierarchy split, a
/// <c>followedBy</c> parent, a slot or a condition's match has selected one occurrence, every path evaluated below it
/// (absolute ones included, such as the blood pressure slot's <c>$composition/content[...]</c>) that crosses the RM
/// container position it was selected from (the parent RM object and the attribute) takes the bound item. This is what
/// keeps the event a resource was split on bound through slots, so a split under an iterated parent does not multiply
/// (no N x N expansion), and what keeps a condition read through <c>events</c> on the match's own event. Immutable.
/// </summary>
/// <remarks>
/// A step without a node id (<c>events/...</c>) crossing a bound position takes only the bound item, whatever node ids
/// the other items have. A step naming a node id takes the bound item when that is the bound item's node id; a
/// different node id names a different archetype node (a sibling field, <c>items[at0006]</c> next to a bound
/// <c>items[at0004]</c>), which stays readable.
/// </remarks>
internal sealed class OccurrenceBindings
{
    public static readonly OccurrenceBindings None = new(ImmutableDictionary.Create<Position, Item>(PositionComparer.Instance));

    // Frame invariant: one current item per (parent identity, RM container attribute). The mapping call stack
    // holds immutable snapshots: Bind shadows positions on descent; returning restores the caller's frame.
    private readonly ImmutableDictionary<Position, Item> _bound;

    private OccurrenceBindings(ImmutableDictionary<Position, Item> bound) => _bound = bound;

    /// <summary>Returns these bindings plus every step from the root down to <paramref name="occurrence"/>.</summary>
    public OccurrenceBindings Bind(RmSelection occurrence)
    {
        var bound = _bound;
        for (var step = occurrence; step.Parent is { } parent; step = parent)
        {
            var segment = step.Path.Segments[^1];
            if (segment.Position is { } ordinal)
            {
                bound = bound.SetItem(new Position(parent.Node, segment.Attribute!), new Item(segment.NodeId?.Value, ordinal.Value));
            }
        }

        return ReferenceEquals(bound, _bound) ? this : new OccurrenceBindings(bound);
    }

    /// <summary>
    /// Returns whether <paramref name="selection"/>, reached by a path step naming <paramref name="stepNodeId"/> (null for
    /// a step without a node id), may be selected: it is the current item, the position is unbound, or the step
    /// explicitly addresses another node id.
    /// </summary>
    public bool Allows(RmSelection selection, string? stepNodeId)
    {
        var segment = selection.Path.Segments[^1];
        if (segment.Position is not { } ordinal || !_bound.TryGetValue(new Position(selection.Parent!.Node, segment.Attribute!), out var current))
        {
            return true;
        }

        return (stepNodeId is not null && stepNodeId != current.NodeId)
            || current == new Item(segment.NodeId?.Value, ordinal.Value);
    }

    // PathReader emits an ordinal for every container element, counted among siblings with the same emitted id.
    // This identifies an occurrence even for a non-Locatable element or a primitive boxed anew on each read.
    private readonly record struct Item(string? NodeId, int Ordinal);

    /// <summary>A container position: the parent RM object (by reference) and its attribute.</summary>
    private readonly record struct Position(object Parent, string Attribute);

    private sealed class PositionComparer : IEqualityComparer<Position>
    {
        public static readonly PositionComparer Instance = new();

        public bool Equals(Position x, Position y) =>
            ReferenceEquals(x.Parent, y.Parent) && string.Equals(x.Attribute, y.Attribute, StringComparison.Ordinal);

        public int GetHashCode(Position obj) => HashCode.Combine(RuntimeHelpers.GetHashCode(obj.Parent), StringComparer.Ordinal.GetHashCode(obj.Attribute));
    }
}