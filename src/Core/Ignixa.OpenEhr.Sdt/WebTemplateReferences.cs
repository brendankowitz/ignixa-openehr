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
    /// <summary>Returns the objects of <paramref name="attribute"/> on <paramref name="parent"/>'s effective constraint, references resolved.</summary>
    /// <param name="parent">The node whose attribute is descended.</param>
    /// <param name="attribute">The attribute constraint.</param>
    /// <param name="path">The attribute's path, where a refusal is reported.</param>
    public IReadOnlyList<TemplateNode> Children(TemplateNode parent, CAttribute attribute, string path)
    {
        var descent = TemplateConstraintResolver.Children(parent, attribute, units => context.ChargeWork((int)Math.Min(units, int.MaxValue), path));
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
    /// replayed step by step; each step is charged as work.
    /// </summary>
    private int Hops(TemplateNode node, string path)
    {
        var hops = 1;
        if (((ArchetypeInternalRef)node.UseSite).TargetSegments is not { } segments)
        {
            return hops;
        }

        var current = TemplateNode.Direct(node.Archetype, node.Archetype);
        foreach (var (name, predicate, _) in segments)
        {
            context.ChargeWork(1, path);
            var step = TemplateConstraintResolver.Children(current, name, predicate);
            if (step.Issue is not null || step.Nodes.Count != 1)
            {
                // The resolver already accepted this reference; a replay that cannot follow it counts no further.
                break;
            }

            current = step.Nodes[0];
            if (current.UseSite is ArchetypeInternalRef)
            {
                hops += Hops(current, path);
            }
        }

        return hops;
    }
}
