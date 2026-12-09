// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// Validates the COMPOSITION of a planned create or update against the operational template it names
/// (<c>archetype_details.template_id</c>), as provisioned in the tenant (ADR 2612 decision 3). It runs on the plan's own
/// validated copy, after planning succeeded and before any check that needs the store. Every finding is a content error:
/// a missing template id, a template the tenant has not provisioned, and each <see cref="TemplateValidator"/> issue,
/// including <c>unsupported-constraint</c> (F27) and the template's own parser warnings. Other plans (an EHR_STATUS, a
/// delete) have nothing to check.
/// </summary>
/// <remarks>
/// A validator issue is reported as <c>{path}: {message} ({code})</c>. Its message is the validator's fixed text, or text
/// taken from the template or the RM type registry, never from the composition. Its path, however, locates a list member
/// by the member's own <c>archetype_node_id</c> whenever that reads as a node id, and that is client data; so the
/// reported path is the leading run of attribute names, list positions and predicates that occur in the template, cut
/// before anything else. Neither the template id the client sent nor any other submitted value is echoed.
/// </remarks>
internal sealed partial class TemplateGate(TemplateCatalog templates)
{
    private const string TemplateIdPath = "/archetype_details/template_id";

    private readonly TemplateCatalog _templates = templates ?? throw new ArgumentNullException(nameof(templates));

    /// <summary>Returns the content errors of <paramref name="plan"/>'s COMPOSITION; empty when it conforms or has none.</summary>
    public async Task<IReadOnlyList<string>> CheckAsync(TenantId tenantId, VersionPlan plan, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Data is not Composition composition)
        {
            return [];
        }

        string? templateId = composition.ArchetypeDetails?.TemplateId?.Value;
        if (string.IsNullOrWhiteSpace(templateId))
        {
            return [$"{TemplateIdPath}: The composition names no template."];
        }

        OperationalTemplate? template = await _templates.GetAsync(tenantId, templateId, cancellationToken);
        if (template is null)
        {
            return [$"{TemplateIdPath}: The composition's template is not known."];
        }

        IReadOnlyList<TemplateValidationIssue> issues = TemplateValidator.Validate(composition, template);
        if (issues.Count == 0)
        {
            return [];
        }

        HashSet<string> templateIds = TemplateIds(template);
        return [.. issues.Select(issue => $"{SafePath(issue.Path, templateIds)}: {issue.Message} ({issue.Code})")];
    }

    /// <summary>
    /// Returns the leading run of <paramref name="path"/> made of attribute names, list positions and predicates in
    /// <paramref name="templateIds"/>; <c>/</c> when there is none.
    /// </summary>
    private static string SafePath(string path, HashSet<string> templateIds)
    {
        int end = 0;
        for (Match segment = PathSegment().Match(path); segment.Success; segment = segment.NextMatch())
        {
            if (segment.Groups["id"] is { Success: true } id && !templateIds.Contains(id.Value))
            {
                break;
            }

            end = segment.Index + segment.Length;
        }

        return end == 0 ? "/" : path[..end];
    }

    // The node ids and archetype ids the template declares: what a validator path may name without naming client data.
    private static HashSet<string> TemplateIds(OperationalTemplate template)
    {
        HashSet<string> ids = new(StringComparer.Ordinal);
        Stack<CObject> pending = new([template.Definition]);
        while (pending.TryPop(out CObject? node))
        {
            if (node.NodeId is { } nodeId)
            {
                ids.Add(nodeId);
            }

            if (node is CArchetypeRoot root)
            {
                ids.Add(root.ArchetypeId);
            }

            foreach (CObject child in node.Children.SelectMany(attribute => attribute.Children))
            {
                pending.Push(child);
            }
        }

        return ids;
    }

    // \G keeps the segments contiguous from the start: matching stops at the first text that is not one.
    [GeneratedRegex(@"\G(?:/[a-z_][a-z0-9_]*|\[[0-9]+\]|\[(?<id>[^\[\]/]+)\])", RegexOptions.CultureInvariant)]
    private static partial Regex PathSegment();
}
