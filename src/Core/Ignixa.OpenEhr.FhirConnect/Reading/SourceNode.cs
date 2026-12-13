// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// An element of the source view as FHIRPath sees it: the typed R4 element (<c>ResourceJsonNode.ToElement</c>) with its
/// children indexed once per name, so reading or locating an element never wraps its siblings again. Every call for
/// children is charged to the conversion's <see cref="SourceWork"/> before the evaluator gets them: one step and one
/// per child. The first call for a name is charged before the typed element enumerates or wraps anything, by the
/// values its snapshot JSON holds under that name (an upper bound of the children), so a wide element is refused
/// before it is materialized. That meters what the evaluator does without evaluating an expression node, such as
/// comparing complex operands child by child.
/// </summary>
/// <remarks>Owned by one conversion; not thread-safe. The underlying JSON never changes, so the index stays valid.</remarks>
/// <param name="element">The typed element.</param>
/// <param name="work">The conversion's work meter.</param>
/// <param name="objectAt">The snapshot object holding the children of the element at a location (its value or its <c>_</c> sibling).</param>
internal sealed class SourceNode(IElement element, SourceWork work, Func<string?, JsonObject?> objectAt) : IElement
{
    private const int CharsPerKiB = 1024 / sizeof(char);
    private readonly Dictionary<string, IReadOnlyList<IElement>> _children = new(StringComparer.Ordinal);
    private IReadOnlyList<IElement>? _all;
    private JsonObject? _json;
    private bool _jsonLocated;
    private (object? Value, bool Read) _value;

    public string Name => element.Name;

    /// <summary>Gets the typed value, read under the invariant culture whoever asks (see <see cref="CultureNeutral"/>).</summary>
    public object? Value
    {
        get
        {
            if (!_value.Read)
            {
                _value = (CultureNeutral.Run(() => element.Value), true);
            }

            // Fetching the node already pays for a short scalar. Comparing or slicing a longer string is linear
            // even on a cache hit: charge each additional started KiB before the evaluator receives the operand.
            if (_value.Value is string { Length: > CharsPerKiB } text)
            {
                work.Charge((text.Length - 1) / CharsPerKiB);
            }

            return _value.Value;
        }
    }

    public string InstanceType => element.InstanceType;

    public string Location => element.Location;

    public IType? Type => element.Type;

    public bool HasPrimitiveValue => element.HasPrimitiveValue;

    public IReadOnlyList<IElement> Children(string? name = null)
    {
        var children = name is null ? _all : _children.GetValueOrDefault(name);
        if (children is null)
        {
            var (values, wireName) = Snapshot(name);
            work.Charge(1 + values);

            // Asking Ignixa for a logical choice name would enumerate every sibling, even for a present choice.
            children = name is null || wireName is not null ? Wrap(element.Children(wireName)) : [];
            if (name is null)
            {
                _all = children;
            }
            else
            {
                _children[name] = children;
            }
        }
        else
        {
            work.Charge(1 + children.Count);
        }

        return children;
    }

    public T? Meta<T>()
        where T : class => element.Meta<T>();

    // How many values the snapshot holds under the name (its wire keys: the name, a choice's typed names, the _
    // sibling), or under every name: at least as many as the typed children, counted without enumerating the typed
    // element; and the admitted wire name to request. Without a snapshot object (a primitive without metadata) ask as is.
    private (long Values, string? WireName) Snapshot(string? name)
    {
        if (!_jsonLocated)
        {
            _json = objectAt(element.Location);
            _jsonLocated = true;
        }

        if (_json is not { } json)
        {
            return (0, name);
        }

        long values = 0;
        string? wireName = null;
        foreach (var (key, value) in json)
        {
            var wire = key.StartsWith('_') ? key[1..] : key;
            if (name is null || wire == name || (wire.StartsWith(name, StringComparison.Ordinal)
                && R4Schema.ElementForJsonKey(InstanceType, wire)?.Element is { IsChoice: true } choice && choice.Name == name))
            {
                values += value is JsonArray items ? items.Count : 1;
                wireName = name is null ? null : wire;
            }
        }

        return (values, wireName);
    }

    private IReadOnlyList<IElement> Wrap(IReadOnlyList<IElement> children) => children.Count == 0 ? [] : [.. children.Select(child => new SourceNode(child, work, objectAt))];
}
