// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// A web template node before its sibling-unique id and its <c>dependsOn</c> are known: both depend on the final
/// siblings, which are only settled once level removal has spliced collapsed levels into the retained parent.
/// </summary>
/// <param name="Serial">A number unique within the generation, identifying the draft across copies.</param>
/// <param name="IdSource">The id before sibling de-duplication (Simplified Formats 4.2.1 steps 1-6 applied).</param>
/// <param name="RmType">The RM type as written.</param>
/// <param name="AqlPath">The archetype path.</param>
/// <param name="Min">The minimum occurrences.</param>
/// <param name="Max">The maximum occurrences, <c>-1</c> when unbounded.</param>
/// <param name="Kind">Where the node came from.</param>
internal sealed record WebTemplateDraft(int Serial, string IdSource, string RmType, string AqlPath, int Min, int Max, WebTemplateNodeKind Kind)
{
    public string? Name { get; init; }

    public string? LocalizedName { get; init; }

    public string? NodeId { get; init; }

    /// <summary>Gets the local at-code of a name listed by a coded name constraint (see <see cref="WebTemplateName.Code"/>).</summary>
    public string? NameCode { get; init; }

    public IReadOnlyDictionary<string, string> LocalizedNames { get; init; } = WebTemplateCollections.EmptyMap<string>();

    public IReadOnlyDictionary<string, string> LocalizedDescriptions { get; init; } = WebTemplateCollections.EmptyMap<string>();

    public IReadOnlyDictionary<string, string> Annotations { get; init; } = WebTemplateCollections.EmptyMap<string>();

    public IReadOnlyList<WebTemplateNode> Children { get; init; } = WebTemplateCollections.EmptyList<WebTemplateNode>();

    public IReadOnlyList<WebTemplateInput> Inputs { get; init; } = WebTemplateCollections.EmptyList<WebTemplateInput>();

    public bool InContext { get; init; }

    public IReadOnlyDictionary<string, WebTemplateTermBinding> TermBindings { get; init; } = WebTemplateCollections.EmptyMap<WebTemplateTermBinding>();

    public IReadOnlyList<string> ProportionTypes { get; init; } = WebTemplateCollections.EmptyList<string>();

    public IReadOnlyList<WebTemplateCardinality> Cardinalities { get; init; } = WebTemplateCollections.EmptyList<WebTemplateCardinality>();

    public IReadOnlyList<WebTemplateRouteStep> ValueBranches { get; init; } = WebTemplateCollections.EmptyList<WebTemplateRouteStep>();

    /// <summary>Gets the route from the nearest retained ancestor; the last step is the node's own.</summary>
    public required IReadOnlyList<WebTemplateRouteStep> Route { get; init; }

    /// <summary>Returns this draft spliced into its grandparent through the collapsed level <paramref name="collapsed"/>.</summary>
    public WebTemplateDraft Through(WebTemplateRouteStep collapsed) => this with { Route = [collapsed, .. Route] };

    public WebTemplateNode ToNode(string id, IReadOnlyList<string> dependsOn) =>
        new(id, RmType, AqlPath, Min, Max)
        {
            Name = Name,
            LocalizedName = LocalizedName,
            NodeId = NodeId,
            NameCode = NameCode,
            DependsOn = dependsOn,
            LocalizedNames = LocalizedNames,
            LocalizedDescriptions = LocalizedDescriptions,
            Annotations = Annotations,
            Children = Children,
            Inputs = Inputs,
            InContext = InContext,
            TermBindings = TermBindings,
            ProportionTypes = ProportionTypes,
            Cardinalities = Cardinalities,
            Kind = Kind,
            ValueBranches = ValueBranches,
            Route = Route,
        };
}
