// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>One step of a target's route from the composition: an RM attribute and the template node selected in it.</summary>
/// <param name="Segment">The path segment, as written (its node-id predicate selects <paramref name="Constraint"/>).</param>
/// <param name="Constraint">The template node; nodes are compared by reference, so two routes share a step only through the same node.</param>
/// <param name="Type">The concrete RM type the builder creates for the node (for an abstract <c>EVENT</c>, <c>POINT_EVENT</c>), with its storage closure.</param>
/// <param name="Member">The RM attribute of the owning node that holds this one.</param>
/// <param name="Declaration">The template attribute that declares <paramref name="Constraint"/>; its cardinality bounds the siblings it owns.</param>
/// <param name="Repeatable">
/// Whether the builder keys this step: the node may occur more than once and its attribute's cardinality allows it. A
/// repeatable step is always bound with an occurrence key; a singleton step never is.
/// </param>
/// <param name="Discriminator">
/// The node's position among the template children of its attribute, in document order: the stable part of its occurrence
/// key, so keys of unlike nodes in one list never collide, and the order of distinct siblings.
/// </param>
/// <param name="StructureHint">
/// The RM type hint that resolves an abstract template node (<c>POINT_EVENT</c> for an <c>EVENT</c>); null for a
/// concrete one. A write directly on the node that needs no hint of its own must carry it.
/// </param>
internal sealed record OpenEhrTargetStep(
    ArchetypePathSegment Segment,
    CObject Constraint,
    RmValueTypeResolution Type,
    RmAttributeInfo Member,
    CAttribute Declaration,
    bool Repeatable,
    int Discriminator,
    string? StructureHint)
{
    public string Attribute => Segment.Attribute!;

    /// <summary>Whether both steps select the same template node through the same attribute.</summary>
    public bool SameNode(OpenEhrTargetStep other) =>
        ReferenceEquals(Constraint, other.Constraint) && string.Equals(Attribute, other.Attribute, StringComparison.Ordinal);
}
