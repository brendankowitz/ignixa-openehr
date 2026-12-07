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
/// <c>followedBy</c> parent or a slot has selected one occurrence, every path evaluated below it (absolute ones
/// included, such as the blood pressure slot's <c>$composition/content[...]</c>) sees only that occurrence among its
/// siblings with the same node id. This is what keeps the event a resource was split on bound through slots, so a
/// split under an iterated parent does not multiply (no N x N expansion). Immutable.
/// </summary>
internal sealed class OccurrenceBindings
{
    public static readonly OccurrenceBindings None = new(ImmutableDictionary.Create<BindingKey, object>(BindingKeyComparer.Instance));

    private readonly ImmutableDictionary<BindingKey, object> _bound;

    private OccurrenceBindings(ImmutableDictionary<BindingKey, object> bound) => _bound = bound;

    /// <summary>Returns these bindings plus every step from the root down to <paramref name="occurrence"/>.</summary>
    public OccurrenceBindings Bind(RmSelection occurrence)
    {
        var bound = _bound;
        for (var step = occurrence; step.Parent is { } parent; step = parent)
        {
            if (NodeIdOf(step.Node) is { } nodeId && step.Path.Segments[^1].Attribute is { } attribute)
            {
                bound = bound.SetItem(new BindingKey(parent.Node, attribute, nodeId), step.Node);
            }
        }

        return ReferenceEquals(bound, _bound) ? this : new OccurrenceBindings(bound);
    }

    /// <summary>Returns whether <paramref name="selection"/> is the bound occurrence among its siblings, or has no bound sibling.</summary>
    public bool Allows(RmSelection selection)
    {
        if (selection.Parent is not { } parent || NodeIdOf(selection.Node) is not { } nodeId || selection.Path.Segments[^1].Attribute is not { } attribute)
        {
            return true;
        }

        return !_bound.TryGetValue(new BindingKey(parent.Node, attribute, nodeId), out var bound) || ReferenceEquals(bound, selection.Node);
    }

    private static string? NodeIdOf(object node) => node is Locatable locatable ? locatable.ArchetypeNodeId : null;

    /// <summary>A container position: the parent RM object (by reference), its attribute and the children's node id.</summary>
    private readonly record struct BindingKey(object Parent, string Attribute, string NodeId);

    private sealed class BindingKeyComparer : IEqualityComparer<BindingKey>
    {
        public static readonly BindingKeyComparer Instance = new();

        public bool Equals(BindingKey x, BindingKey y) =>
            ReferenceEquals(x.Parent, y.Parent) && string.Equals(x.Attribute, y.Attribute, StringComparison.Ordinal) && string.Equals(x.NodeId, y.NodeId, StringComparison.Ordinal);

        public int GetHashCode(BindingKey obj) => HashCode.Combine(RuntimeHelpers.GetHashCode(obj.Parent), StringComparer.Ordinal.GetHashCode(obj.Attribute), StringComparer.Ordinal.GetHashCode(obj.NodeId));
    }
}
