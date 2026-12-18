// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>One node of a web template tree.</summary>
public sealed class WebTemplateNode
{
    internal WebTemplateNode(string id, string rmType, string aqlPath, int min, int max)
    {
        Id = id;
        RmType = rmType;
        AqlPath = aqlPath;
        Min = min;
        Max = max;
    }

    /// <summary>Gets the node id, unique among its siblings.</summary>
    public string Id { get; }

    /// <summary>Gets the display name, or <see langword="null"/> for a node that has none.</summary>
    public string? Name { get; internal init; }

    /// <summary>Gets the display name in the default language, or <see langword="null"/>.</summary>
    public string? LocalizedName { get; internal init; }

    /// <summary>Gets the RM type of the node's value, such as <c>DV_QUANTITY</c>.</summary>
    public string RmType { get; }

    /// <summary>
    /// Gets the archetype node id (<c>at0004</c> or an archetype id). It is the empty string for a node the template
    /// constrains that has no node id, and <see langword="null"/> for a synthetic RM attribute node.
    /// </summary>
    public string? NodeId { get; internal init; }

    /// <summary>Gets the minimum occurrences.</summary>
    public int Min { get; }

    /// <summary>Gets the maximum occurrences, or <c>-1</c> when unbounded.</summary>
    public int Max { get; }

    /// <summary>Gets the ids of the sibling nodes this node is only meaningful with.</summary>
    public IReadOnlyList<string> DependsOn
    {
        get;
        internal init => field = value.ToReadOnlyList();
    } = WebTemplateCollections.EmptyList<string>();

    /// <summary>Gets the names per language: the default language first, then the others in ordinal order.</summary>
    public IReadOnlyDictionary<string, string> LocalizedNames
    {
        get;
        internal init => field = value.ToReadOnlyMap();
    } = WebTemplateCollections.EmptyMap<string>();

    /// <summary>Gets the descriptions per language, ordered like <see cref="LocalizedNames"/>.</summary>
    public IReadOnlyDictionary<string, string> LocalizedDescriptions
    {
        get;
        internal init => field = value.ToReadOnlyMap();
    } = WebTemplateCollections.EmptyMap<string>();

    /// <summary>
    /// Gets the annotations by key. The only key written is <c>comment</c>: the <c>comment</c> item of the term the node
    /// is named from, in the default language.
    /// </summary>
    public IReadOnlyDictionary<string, string> Annotations
    {
        get;
        internal init => field = value.ToReadOnlyMap();
    } = WebTemplateCollections.EmptyMap<string>();

    /// <summary>Gets the archetype path of the node from the template root (empty for the root).</summary>
    public string AqlPath { get; }

    /// <summary>Gets the child nodes.</summary>
    public IReadOnlyList<WebTemplateNode> Children
    {
        get;
        internal init => field = value.ToReadOnlyList();
    } = WebTemplateCollections.EmptyList<WebTemplateNode>();

    /// <summary>Gets the inputs that fill the node's value.</summary>
    public IReadOnlyList<WebTemplateInput> Inputs
    {
        get;
        internal init => field = value.ToReadOnlyList();
    } = WebTemplateCollections.EmptyList<WebTemplateInput>();

    /// <summary>Gets a value indicating whether the node holds context that a client usually fills from its session, not from the user.</summary>
    public bool InContext { get; internal init; }

    /// <summary>Gets the term bindings by terminology name, in document order.</summary>
    public IReadOnlyDictionary<string, WebTemplateTermBinding> TermBindings
    {
        get;
        internal init => field = value.ToReadOnlyMap();
    } = WebTemplateCollections.EmptyMap<WebTemplateTermBinding>();

    /// <summary>Gets the allowed proportion kinds of a proportion node.</summary>
    public IReadOnlyList<string> ProportionTypes
    {
        get;
        internal init => field = value.ToReadOnlyList();
    } = WebTemplateCollections.EmptyList<string>();

    /// <summary>Gets the cardinalities that limit how many of the children an instance may hold.</summary>
    public IReadOnlyList<WebTemplateCardinality> Cardinalities
    {
        get;
        internal init => field = value.ToReadOnlyList();
    } = WebTemplateCollections.EmptyList<WebTemplateCardinality>();

    internal WebTemplateNodeKind Kind { get; init; }

    /// <summary>
    /// The local at-code of the node's name when a coded name constraint lists it (an instance is then named with a
    /// <c>DV_CODED_TEXT</c>, <c>local::code</c>), else <see langword="null"/>. Not part of the JSON.
    /// </summary>
    internal string? NameCode { get; init; }

    /// <summary>
    /// The value alternatives a node represents, in template order, each with its own RM type and use-site/effective
    /// constraint: one for an element with a single value, several for a node that merges alternatives (coded text and
    /// text, or an <c>ism_transition</c> part united over the transitions that constrain it). Empty for nodes that come
    /// neither from an element nor from a constrained <c>ism_transition</c> part.
    /// </summary>
    internal IReadOnlyList<WebTemplateRouteStep> ValueBranches
    {
        get;
        init => field = value.ToReadOnlyList();
    } = WebTemplateCollections.EmptyList<WebTemplateRouteStep>();

    /// <summary>
    /// The route from the nearest retained ancestor to this node, collapsed levels included. For a node that merges
    /// alternatives, the last step is only the first alternative; <see cref="ValueBranches"/> is authoritative for which
    /// constraints the node represents.
    /// </summary>
    internal IReadOnlyList<WebTemplateRouteStep> Route
    {
        get;
        init => field = value.ToReadOnlyList();
    } = WebTemplateCollections.EmptyList<WebTemplateRouteStep>();
}
