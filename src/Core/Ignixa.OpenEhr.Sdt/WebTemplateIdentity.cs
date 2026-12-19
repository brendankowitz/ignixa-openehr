// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// How a constraint object is identified in the web template (design C.4, C.5): its path predicate, its written node
/// id and the names it is generated under, one web template node each.
/// </summary>
/// <param name="Predicate">The node id or archetype id of the path predicate, or <see langword="null"/> for none.</param>
/// <param name="NodeId">The node id written to JSON: empty for a node without one.</param>
/// <param name="Names">The names, one node each; a single <see langword="null"/> for a node without a name.</param>
internal sealed record WebTemplateIdentity(string? Predicate, string NodeId, IReadOnlyList<WebTemplateName?> Names)
{
    public WebTemplateOrderedMap<string> Descriptions { get; init; } = WebTemplateCollections.EmptyMap<string>();

    /// <summary>The annotations of every node generated under a name: the term's comment, if any.</summary>
    public WebTemplateOrderedMap<string> Annotations { get; init; } = WebTemplateCollections.EmptyMap<string>();

    public WebTemplateOrderedMap<WebTemplateTermBinding> TermBindings { get; init; } = WebTemplateCollections.EmptyMap<WebTemplateTermBinding>();

    /// <summary>A node generated once and without a name: a non-locatable node, or a level that collapses.</summary>
    public static WebTemplateIdentity Unnamed(string? predicate) => new(predicate, predicate ?? string.Empty, [null]);
}
