// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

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
    public static readonly OccurrenceBindings None = new(ImmutableDictionary.Create<Position, ImmutableList<object>>(PositionComparer.Instance));

    private readonly ImmutableDictionary<Position, ImmutableList<object>> _bound;

    private OccurrenceBindings(ImmutableDictionary<Position, ImmutableList<object>> bound) => _bound = bound;

    /// <summary>Returns these bindings plus every step from the root down to <paramref name="occurrence"/>.</summary>
    public OccurrenceBindings Bind(RmSelection occurrence)
    {
        var bound = _bound;
        for (var step = occurrence; step.Parent is { } parent; step = parent)
        {
            if (NodeIdOf(step.Node) is { } nodeId && step.Path.Segments[^1].Attribute is { } attribute)
            {
                var position = new Position(parent.Node, attribute);
                var items = bound.TryGetValue(position, out var existing) ? existing : [];
                if (!items.Contains(step.Node, ReferenceEqualityComparer.Instance))
                {
                    // An item bound earlier at this position with the same node id is replaced: the deeper iteration wins.
                    bound = bound.SetItem(position, items.RemoveAll(item => NodeIdOf(item) == nodeId).Add(step.Node));
                }
            }
        }

        return ReferenceEquals(bound, _bound) ? this : new OccurrenceBindings(bound);
    }

    /// <summary>
    /// Returns whether <paramref name="selection"/>, reached by a path step naming <paramref name="stepNodeId"/> (null for
    /// a step without a node id), may be selected: it is a bound item of its container position, or nothing is bound
    /// there, or the step names a node id no bound item there has.
    /// </summary>
    public bool Allows(RmSelection selection, string? stepNodeId)
    {
        if (selection.Parent is not { } parent || NodeIdOf(selection.Node) is null || selection.Path.Segments[^1].Attribute is not { } attribute
            || !_bound.TryGetValue(new Position(parent.Node, attribute), out var items))
        {
            return true;
        }

        return items.Contains(selection.Node, ReferenceEqualityComparer.Instance)
            || (stepNodeId is not null && !items.Exists(item => NodeIdOf(item) == stepNodeId));
    }

    private static string? NodeIdOf(object node) => node is Locatable locatable ? locatable.ArchetypeNodeId : null;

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