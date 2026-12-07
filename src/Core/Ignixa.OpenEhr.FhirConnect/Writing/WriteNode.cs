// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// One occurrence in a resource being written: a resource root, or one occurrence of an element. An occurrence is
/// <em>pending</em> until a value is written at or below it, and only populated occurrences are emitted, so handles
/// that never receive a value leave no trace.
/// </summary>
/// <remarks>Owned by one <see cref="FhirTargetWriter"/>; not thread-safe.</remarks>
internal sealed class WriteNode
{
    private readonly Dictionary<string, List<WriteNode>> _children = new(StringComparer.Ordinal);

    private WriteNode(WriteNode? parent, FhirElement? element, string? type, IReadOnlyList<Discriminator> discriminators)
    {
        Parent = parent;
        Element = element;
        Type = type;
        Discriminators = discriminators;
    }

    /// <summary>Gets the occurrence that contains this one; null for a resource root.</summary>
    public WriteNode? Parent { get; private set; }

    /// <summary>Gets the element this is an occurrence of; null for a resource root.</summary>
    public FhirElement? Element { get; }

    /// <summary>Gets or sets the occurrence's type: the resource type for a root, null while a choice is unresolved.</summary>
    public string? Type { get; set; }

    /// <summary>Gets the discriminators written when this occurrence becomes populated.</summary>
    public IReadOnlyList<Discriminator> Discriminators { get; }

    /// <summary>Gets or sets a value indicating whether a value was written at or below this occurrence.</summary>
    public bool Populated { get; set; }

    /// <summary>Gets or sets a primitive's JSON value.</summary>
    public JsonValue? Value { get; set; }

    /// <summary>Gets or sets a primitive's <c>_name</c> object (its <c>id</c> and <c>extension</c>).</summary>
    public JsonObject? PrimitiveElement { get; set; }

    /// <summary>Gets or sets, for a <c>Reference.reference</c> slot, the contained resource it points at; its <c>#id</c> is emitted at build.</summary>
    public ContainedRef? Link { get; set; }

    /// <summary>Gets the definition path of this occurrence's children; null for a primitive or an unresolved choice.</summary>
    public string? DefinitionPath => (Element, Type) switch
    {
        (_, null) => null,
        (null, { } resourceType) => resourceType,
        ({ } element, { } type) when R4Schema.IsPrimitive(type) => null,
        ({ } element, { } type) => R4Schema.ChildDefinitionPath(Parent!.DefinitionPath!, element, type),
    };

    /// <summary>Gets the names of the elements that have occurrences.</summary>
    public IEnumerable<string> ChildNames => _children.Keys;

    public static WriteNode CreateRoot(string resourceType) => new(null, null, resourceType, []);

    /// <summary>Creates an occurrence positioned under <paramref name="parent"/> but not yet one of its children (see <see cref="Attach"/>).</summary>
    public static WriteNode CreateDetached(WriteNode? parent, FhirElement? element, string? type) => new(parent, element, type, []);

    /// <summary>Returns the occurrences of element <paramref name="name"/> in creation order.</summary>
    public IReadOnlyList<WriteNode> ChildrenOf(string name) => _children.TryGetValue(name, out var children) ? children : [];

    /// <summary>Appends a pending occurrence of <paramref name="element"/>.</summary>
    public WriteNode AddChild(FhirElement element, string? type, IReadOnlyList<Discriminator> discriminators)
    {
        var child = new WriteNode(this, element, type, discriminators);
        Attach(child);
        return child;
    }

    /// <summary>Appends <paramref name="child"/> (re-parenting it) as the last occurrence of its element.</summary>
    public void Attach(WriteNode child)
    {
        child.Parent = this;
        var name = child.Element!.Name;
        if (!_children.TryGetValue(name, out var children))
        {
            children = [];
            _children.Add(name, children);
        }

        children.Add(child);
    }

    /// <summary>Returns the first populated occurrence of <paramref name="element"/> matching <paramref name="accept"/>, else the first pending one.</summary>
    public WriteNode? FirstChild(FhirElement element, Func<WriteNode, bool> accept)
    {
        var candidates = ChildrenOf(element.Name).Where(accept).ToList();
        return candidates.Find(child => child.Populated) ?? candidates.FirstOrDefault();
    }

    /// <summary>Returns whether another occurrence of the same element as <paramref name="occurrence"/> is populated.</summary>
    public bool HasPopulatedSibling(WriteNode occurrence) =>
        ChildrenOf(occurrence.Element!.Name).Any(child => child != occurrence && child.Populated);
}
