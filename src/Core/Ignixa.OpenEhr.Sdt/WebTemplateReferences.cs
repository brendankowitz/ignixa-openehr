// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Descends the template one attribute at a time through the Templates resolver, so internal references behave as
/// their target placed at the use site (design C.3). Resolver work is charged to the generation; a reference that
/// cannot be resolved refuses the generation, and so does one that follows more references than allowed.
/// </summary>
internal sealed class WebTemplateReferences(WebTemplateGenerationContext context)
{
    /// <summary>The hop count of each reference resolved so far, by reference and the archetype instance it resolves in (reference identity).</summary>
    private readonly Dictionary<(ArchetypeInternalRef Reference, CArchetypeRoot Archetype), int> _hops = [];

    /// <summary>Returns the objects of <paramref name="attribute"/> on <paramref name="parent"/>'s effective constraint, references resolved.</summary>
    /// <param name="parent">The node whose attribute is descended.</param>
    /// <param name="attribute">The attribute constraint.</param>
    /// <param name="path">The attribute's path, where a refusal is reported.</param>
    public IReadOnlyList<TemplateNode> Children(TemplateNode parent, CAttribute attribute, string path)
    {
        var descent = TemplateConstraintResolver.Children(parent, attribute, SpendWork(path));
        if (descent.Issue is { } issue)
        {
            throw issue.Kind == TemplateReferenceIssueKind.HopLimitExceeded
                ? WebTemplateGenerationContext.Refusal(path, WebTemplateIssueCodes.ReferenceLimit, WebTemplateIssueCodes.ReferenceLimitMessage)
                : WebTemplateGenerationContext.Refusal(path, WebTemplateIssueCodes.UnresolvedReference, WebTemplateIssueCodes.UnresolvedReferenceMessage);
        }

        foreach (var node in descent.Nodes.Where(node => node.UseSite is ArchetypeInternalRef))
        {
            context.CountReferenceHops(Hops(node, path), path);
        }

        return descent.Nodes;
    }

    /// <summary>Returns every object of the attributes named <paramref name="attribute"/>, each with its attribute constraint.</summary>
    public IReadOnlyList<(CAttribute Attribute, TemplateNode Node)> Alternatives(TemplateNode parent, string attribute, string path) =>
        [.. parent.Effective.FindAttributes(attribute).SelectMany(constraint => Children(parent, constraint, path).Select(node => (constraint, node)))];

    /// <summary>
    /// Counts the references the resolver followed to resolve <paramref name="node"/>: its own reference plus, recursively,
    /// every reference its target path selects. The resolver does not report the count, so its walk of the target path is
    /// replayed, once per reference and archetype instance (the count depends on nothing else) and then cached. Each lookup
    /// and each replayed step is charged as work, and so is the resolver's own work inside a replayed step: a step
    /// descends each attribute of the step's name with the work callback, which resolves every reference in the
    /// attribute, and then keeps the objects whose node id is the step's.
    /// </summary>
    private int Hops(TemplateNode node, string path)
    {
        context.ChargeWork(1, path);
        var reference = (ArchetypeInternalRef)node.UseSite;
        if (!_hops.TryGetValue((reference, node.Archetype), out var hops))
        {
            _hops[(reference, node.Archetype)] = hops = Replay(reference, node.Archetype, path);
        }

        return hops;
    }

    private int Replay(ArchetypeInternalRef reference, CArchetypeRoot scope, string path)
    {
        var hops = 1;
        if (reference.TargetSegments is not { } segments)
        {
            return hops;
        }

        var current = TemplateNode.Direct(scope, scope);
        foreach (var (name, predicate, _) in segments)
        {
            context.ChargeWork(1, path);
            if (Step(current, name, predicate, path) is not { } next)
            {
                // The resolver already accepted this reference; a replay that cannot follow it counts no further.
                break;
            }

            current = next;
            if (current.UseSite is ArchetypeInternalRef)
            {
                hops += Hops(current, path);
            }
        }

        return hops;
    }

    /// <summary>
    /// Returns the single object of <paramref name="parent"/>'s attributes named <paramref name="attribute"/> whose node id
    /// is <paramref name="nodeId"/> (any when null), as the resolver's name-based descent selects it, or <see langword="null"/>
    /// when a descent fails or other than one object matches. The resolver's work is charged.
    /// </summary>
    private TemplateNode? Step(TemplateNode parent, string attribute, string? nodeId, string path)
    {
        TemplateNode? match = null;
        var matches = 0;
        foreach (var constraint in parent.Effective.FindAttributes(attribute))
        {
            var descent = TemplateConstraintResolver.Children(parent, constraint, SpendWork(path));
            if (descent.Issue is not null)
            {
                return null;
            }

            foreach (var node in descent.Nodes.Where(node => nodeId is null || string.Equals(node.NodeId, nodeId, StringComparison.Ordinal)))
            {
                match = node;
                matches++;
            }
        }

        return matches == 1 ? match : null;
    }

    private Action<long> SpendWork(string path) => units => context.ChargeWork((int)Math.Min(units, int.MaxValue), path);
}
