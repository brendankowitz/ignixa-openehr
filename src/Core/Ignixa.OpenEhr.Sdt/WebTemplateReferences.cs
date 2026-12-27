// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Descends the template one attribute at a time through the Templates resolver, so internal references behave as
/// their target placed at the use site (design C.3). Resolver work is charged to the generation. A reference that
/// follows more than <see cref="TemplateConstraintResolver.MaxHops"/> references, a bound the resolver enforces itself,
/// refuses the generation with <c>reference-limit</c>; any other reference the resolver cannot resolve refuses it with
/// <c>unresolved-reference</c>.
/// </summary>
internal sealed class WebTemplateReferences(WebTemplateGenerationContext context)
{
    /// <summary>Maximum number of hops the template resolver permits.</summary>
    internal const int MaxReferenceHops = TemplateConstraintResolver.MaxHops;

    /// <summary>
    /// Returns the objects of <paramref name="attribute"/> on <paramref name="parent"/>'s effective constraint, references
    /// resolved. This is where the generator takes every object below the root from the template, so each object's RM type
    /// name (its use site's and its effective one's) is prepared here, charged by its length (<see cref="WebTemplateRmTypes.Prepare"/>).
    /// </summary>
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

        foreach (var node in descent.Nodes)
        {
            Prepare(node, context, path);
        }

        return descent.Nodes;
    }

    /// <summary>
    /// Prepares the RM type names of <paramref name="node"/>, its effective object's and, for an internal reference, its
    /// use site's, charged at <paramref name="path"/>.
    /// </summary>
    public static void Prepare(TemplateNode node, WebTemplateGenerationContext context, string path)
    {
        WebTemplateRmTypes.Prepare(node.Effective.RmTypeName, units => context.ChargeWork((int)Math.Min(units, int.MaxValue), path));
        if (!ReferenceEquals(node.UseSite, node.Effective))
        {
            WebTemplateRmTypes.Prepare(node.UseSite.RmTypeName, units => context.ChargeWork((int)Math.Min(units, int.MaxValue), path));
        }
    }

    /// <summary>Returns every object of the attributes named <paramref name="attribute"/>, each with its attribute constraint.</summary>
    public IReadOnlyList<(CAttribute Attribute, TemplateNode Node)> Alternatives(TemplateNode parent, string attribute, string path) =>
        [.. parent.Effective.FindAttributes(attribute).SelectMany(constraint => Children(parent, constraint, path).Select(node => (constraint, node)))];
}
