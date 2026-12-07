// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// A constraint reached by descending an operational template, with ARCHETYPE_INTERNAL_REF followed.
/// The use site and the effective constraint are kept apart: occurrences and identity belong to the use
/// site, while the children to descend into and the RM type to construct belong to the effective constraint.
/// </summary>
internal sealed class TemplateNode
{
    private TemplateNode(CObject useSite, CObject effective, CArchetypeRoot archetype, string? nodeId)
    {
        UseSite = useSite;
        Effective = effective;
        Archetype = archetype;
        NodeId = nodeId;
    }

    /// <summary>The constraint in the template at this position, which may be an <see cref="ArchetypeInternalRef"/>.</summary>
    public CObject UseSite { get; }

    /// <summary>
    /// The constraint whose RM type and children apply here: <see cref="UseSite"/> itself, or the final target
    /// of its reference chain. Never an <see cref="ArchetypeInternalRef"/>.
    /// </summary>
    public CObject Effective { get; }

    /// <summary>
    /// The archetype instance this node belongs to, in whose definition references below it resolve: the
    /// enclosing <see cref="CArchetypeRoot"/>, or the node itself when it is one. Two uses of the same archetype
    /// id are different instances.
    /// </summary>
    public CArchetypeRoot Archetype { get; }

    /// <summary>
    /// The id a path predicate matches: the archetype id of a root; otherwise the use site's node id, or for
    /// an anonymous reference the id of the node it resolves to. Null when no id applies.
    /// </summary>
    public string? NodeId { get; }

    /// <summary>The use site's occurrences; a reference's target occurrences describe the target's own position.</summary>
    public Interval<int> Occurrences => UseSite.Occurrences;

    /// <summary>The template definition, the archetype instance at the root of every descent.</summary>
    public static TemplateNode Root(OperationalTemplate template) => Direct(template.Definition, template.Definition);

    /// <summary>A constraint that is not a reference, under the archetype instance <paramref name="enclosing"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="constraint"/> is a reference.</exception>
    internal static TemplateNode Direct(CObject constraint, CArchetypeRoot enclosing)
    {
        if (constraint is ArchetypeInternalRef)
        {
            throw new ArgumentException("A reference has to be resolved before it can be a direct node.", nameof(constraint));
        }

        return constraint is CArchetypeRoot root
            ? new TemplateNode(root, root, root, root.ArchetypeId)
            : new TemplateNode(constraint, constraint, enclosing, constraint.NodeId);
    }

    /// <summary>The reference <paramref name="reference"/>, resolved to <paramref name="target"/>.</summary>
    internal static TemplateNode Reference(ArchetypeInternalRef reference, TemplateNode target) =>
        new(reference, target.Effective, target.Archetype, reference.NodeId ?? target.NodeId);
}
