// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// One occurrence in a resource being written: a resource root, or one occurrence of an element. An occurrence is
/// <em>pending</em> until a value is written at or below it, and only populated occurrences are emitted, so handles
/// that never receive a value leave no trace. Every change is recorded in the writer's <see cref="WriteJournal"/>.
/// </summary>
/// <remarks>Owned by one <see cref="FhirTargetWriter"/>; not thread-safe.</remarks>
internal sealed class WriteNode
{
    private readonly Dictionary<string, List<WriteNode>> _children = new(StringComparer.Ordinal);
    private readonly WriteJournal _journal;
    private readonly string? _parentDefinitionPath;
    private WriteNode? _parent;
    private string? _type;
    private FhirWriteOrigin? _populationOrigin;
    private bool _discarded;
    private (JsonValue Content, FhirWriteOrigin Origin)? _value;
    private (JsonObject Content, FhirWriteOrigin Origin)? _primitiveElement;
    private ContainedRef? _link;
    private WriteNode? _forward;
    private int _rootContainers;

    private WriteNode(WriteJournal journal, WriteNode? parent, FhirElement? element, string? type, IReadOnlyList<Discriminator> discriminators, bool isReserved = false)
    {
        _journal = journal;
        _parent = parent;
        // Merges can change the parent occurrence, but not its schema position. Keep the definition here so
        // resolving the next field never has to recursively resolve the definitions of all its ancestors.
        _parentDefinitionPath = parent?.DefinitionPath;
        Element = element;
        _type = type;
        Discriminators = discriminators;
        IsReserved = isReserved;
    }

    /// <summary>Gets the occurrence that contains this one; null for a resource root.</summary>
    public WriteNode? Parent => _parent;

    /// <summary>Gets the element this is an occurrence of; null for a resource root.</summary>
    public FhirElement? Element { get; }

    /// <summary>Gets or sets the occurrence's type: the resource type for a root, null while a choice is unresolved.</summary>
    public string? Type
    {
        get => _type;
        set
        {
            var old = _type;
            _journal.Record(() => _type = old);
            _type = value;
        }
    }

    /// <summary>Gets the discriminators written when this occurrence becomes populated.</summary>
    public IReadOnlyList<Discriminator> Discriminators { get; }

    /// <summary>Gets whether this occurrence was explicitly reserved for a distinct source match.</summary>
    public bool IsReserved { get; }

    public bool Populated => PopulationOrigin is not null;

    /// <summary>
    /// Gets the JSON containers (objects and arrays) that enclose this occurrence's own value when its resource is
    /// published: those above the resource root (see <see cref="CreateRoot"/>), then per element step the parent's
    /// object, and the element's array when it repeats. The occurrence's own object, if it has one, is not counted.
    /// </summary>
    public int EnclosingContainers
    {
        get
        {
            var count = 0;
            var node = this;
            for (; node._parent is { } parent; node = parent)
            {
                count += node.Element!.ContainerCost;
            }

            return count + node._rootContainers;
        }
    }

    // R4 ext-1: exactly one of a value and child extensions. Pending handles do not count. A detached import contains
    // only normalized, populated children; the same test applies to a field-by-field write once the writer closes.
    public string? ExtensionBodyProblem => Type != "Extension" ? null
        : (ChildrenOf("value").Any(child => child.Populated), ChildrenOf("extension").Any(child => child.Populated)) switch
        {
            (false, false) => WriteFailure.MissingExtensionBody,
            (true, true) => WriteFailure.BothExtensionBodies,
            _ => null,
        };

    // Resource-root disposition, not a journaled content change. A successful retry cannot undo withholding.
    public bool IsWithheld { get; private set; }

    public bool TryWithholdResource()
    {
        var root = this;
        while (root.Parent is { } parent)
        {
            root = parent;
        }

        if (root.IsWithheld)
        {
            return false;
        }

        root.IsWithheld = true;
        return true;
    }

    /// <summary>The first write at or below this occurrence, for reporting content omitted at build time.</summary>
    public FhirWriteOrigin? PopulationOrigin
    {
        get => _populationOrigin;
        set
        {
            var old = _populationOrigin;
            _journal.Record(() => _populationOrigin = old);
            _populationOrigin = value;
        }
    }

    /// <summary>Gets a primitive's JSON value; the value and its metadata may have different write origins.</summary>
    public JsonValue? Value => _value?.Content;

    public FhirWriteOrigin? ValueOrigin => _value?.Origin;

    public void SetValue(JsonValue value, FhirWriteOrigin origin)
    {
        if (Parent?.Type == "Reference" && Element?.Name == "reference" && value.TryGetValue<string>(out var text))
        {
            _journal.Observe(text);
        }

        var old = _value;
        _journal.Record(() => _value = old);
        _value = (value, origin);
    }

    /// <summary>
    /// Gets whether this occurrence, or one it lies below, was discarded (detached when a reference replaced the content of
    /// its Reference). Nothing below it is emitted, so writes through handles to it are refused.
    /// </summary>
    public bool IsDiscarded
    {
        get
        {
            for (var node = this; node is not null; node = node._parent)
            {
                if (node._discarded)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Marks this occurrence discarded (see <see cref="IsDiscarded"/>); undone with the write that discarded it.</summary>
    public void Discard()
    {
        var old = _discarded;
        _journal.Record(() => _discarded = old);
        _discarded = true;
    }

    /// <summary>Gets or sets a primitive's <c>_name</c> object (its <c>id</c> and <c>extension</c>).</summary>
    public (JsonObject Content, FhirWriteOrigin Origin)? PrimitiveElement
    {
        get => _primitiveElement;
        set
        {
            var old = _primitiveElement;
            _journal.Record(() => _primitiveElement = old);
            _primitiveElement = value;
        }
    }

    /// <summary>Gets or sets, for a <c>Reference.reference</c> slot, the contained resource it points at; its <c>#id</c> is emitted at build.</summary>
    public ContainedRef? Link
    {
        get => _link;
        set
        {
            var old = _link;
            _journal.Record(() => _link = old);
            _link = value;
        }
    }

    /// <summary>Gets the definition path of this occurrence's children; null for a primitive or an unresolved choice.</summary>
    public string? DefinitionPath => (Element, Type) switch
    {
        (_, null) => null,
        (null, { } resourceType) => resourceType,
        ({ } element, { } type) when R4Schema.IsPrimitive(type) => null,
        ({ } element, { } type) => R4Schema.ChildDefinitionPath(_parentDefinitionPath!, element, type),
    };

    /// <summary>Gets the profile the occurrence's type is constrained to (SimpleQuantity); null for none.</summary>
    public string? Profile => Element is { } element && Type is { } type ? element.TypeRef(type).Profile : null;

    /// <summary>Gets the types the schema allows here: the resource type for a root, the occurrence's type once fixed, else every type of its element.</summary>
    public IReadOnlyList<FhirElementType> AllowedTypes => (Element, Type) switch
    {
        (null, { } resourceType) => [new FhirElementType(resourceType, null, [])],
        ({ } element, { } type) => [element.TypeRef(type)],
        (var element, null) => element!.TypeRefs,
    };

    /// <summary>
    /// Gets the occurrence this one stands for: itself, or, once a merge bound this pending occurrence to an imported
    /// one, that occurrence (following the chain). Handles always address the resolved occurrence.
    /// </summary>
    public WriteNode Resolved
    {
        get
        {
            var node = this;
            while (node._forward is { } next)
            {
                node = next;
            }

            return node;
        }
    }

    /// <summary>Gets the names of the elements that have occurrences.</summary>
    public IEnumerable<string> ChildNames => _children.Where(pair => pair.Value.Count > 0).Select(pair => pair.Key);

    /// <summary>Creates a resource root; <paramref name="enclosingContainers"/> are the JSON objects and arrays it is published inside.</summary>
    public static WriteNode CreateRoot(WriteJournal journal, string resourceType, int enclosingContainers = 0) =>
        new(journal, null, null, resourceType, []) { _rootContainers = enclosingContainers };

    /// <summary>Creates an occurrence positioned under <paramref name="parent"/> but not yet one of its children (see <see cref="Attach"/>).</summary>
    public static WriteNode CreateDetached(WriteJournal journal, WriteNode? parent, FhirElement? element, string? type) => new(journal, parent, element, type, []);

    /// <summary>Creates an occurrence of <paramref name="element"/> positioned under this one but not yet one of its children.</summary>
    public WriteNode CreateDetachedChild(FhirElement element, string type) => new(_journal, this, element, type, []);

    /// <summary>Creates a detached, parentless occurrence of <paramref name="type"/> (a scratch tree used to validate a value).</summary>
    public WriteNode CreateDetachedRoot(string type) => new(_journal, null, null, type, []);

    // Freeze populated content, including the identity (not a provisional number) of every linked
    // Reference. Stored primitive values/metadata are owned clones and never mutated in place.
    public WriteNode SnapshotContent()
    {
        return Copy(this, null);

        static WriteNode Copy(WriteNode source, WriteNode? parent)
        {
            var copy = new WriteNode(source._journal, parent, parent is null ? null : source.Element, source.Type, [])
            {
                _populationOrigin = source._populationOrigin,
                _value = source._value,
                _primitiveElement = source._primitiveElement,
                _link = source._link,
            };
            foreach (var (name, children) in source._children)
            {
                copy._children[name] = [.. children.Where(n => n.Populated).Select(n => Copy(n, copy))];
            }

            return copy;
        }
    }

    /// <summary>Returns the occurrences of element <paramref name="name"/> in creation order.</summary>
    public IReadOnlyList<WriteNode> ChildrenOf(string name) => _children.TryGetValue(name, out var children) ? children : [];

    /// <summary>Appends a pending occurrence of <paramref name="element"/>.</summary>
    public WriteNode AddChild(FhirElement element, string? type, IReadOnlyList<Discriminator> discriminators, bool isReserved = false)
    {
        var child = new WriteNode(_journal, this, element, type, discriminators, isReserved);
        Attach(child);
        return child;
    }

    /// <summary>Appends <paramref name="child"/> (re-parenting it) as the last occurrence of its element.</summary>
    public void Attach(WriteNode child) => AttachAt(child, ChildrenOf(child.Element!.Name).Count);

    /// <summary>Inserts <paramref name="child"/> (re-parenting it) at position <paramref name="index"/> among the occurrences of its element.</summary>
    public void AttachAt(WriteNode child, int index)
    {
        var oldParent = child._parent;
        var name = child.Element!.Name;
        var newList = !_children.TryGetValue(name, out var children);
        children ??= [];
        _journal.Record(() =>
        {
            children.Remove(child);
            child._parent = oldParent;
            if (newList)
            {
                _children.Remove(name);
            }
        });

        if (newList)
        {
            _children.Add(name, children);
        }

        children.Insert(index, child);
        child._parent = this;
    }

    /// <summary>Removes <paramref name="child"/> from the occurrences of its element (it keeps its parent reference).</summary>
    public void Detach(WriteNode child)
    {
        var children = _children[child.Element!.Name];
        var index = children.IndexOf(child);
        _journal.Record(() => children.Insert(index, child));
        children.RemoveAt(index);
    }

    /// <summary>Makes this pending occurrence stand for <paramref name="occurrence"/> (see <see cref="Resolved"/>).</summary>
    public void ForwardTo(WriteNode occurrence)
    {
        var old = _forward;
        _journal.Record(() => _forward = old);
        _forward = occurrence;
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
