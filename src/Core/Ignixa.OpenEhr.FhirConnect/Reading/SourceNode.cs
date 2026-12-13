// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;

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
            var (values, present) = Snapshot(name);
            work.Charge(1 + values);

            // An element the snapshot does not hold is not asked for: for an absent choice Ignixa would enumerate every
            // sibling to look for a typed name.
            children = present ? Wrap(element.Children(name)) : [];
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
    // element; and whether it holds any. Without a snapshot object (a primitive without metadata) the element is asked.
    private (long Values, bool Present) Snapshot(string? name)
    {
        if (!_jsonLocated)
        {
            _json = objectAt(element.Location);
            _jsonLocated = true;
        }

        if (_json is not { } json)
        {
            return (0, true);
        }

        long values = 0;
        var present = false;
        foreach (var (key, value) in json)
        {
            if (name is null || IsWireKey(key.AsSpan(key.StartsWith('_') ? 1 : 0), name))
            {
                values += value is JsonArray items ? items.Count : 1;
                present = true;
            }
        }

        return (values, present || name is null);
    }

    // The JSON names of an element: its name, or for a choice its name followed by a type (valueQuantity).
    private static bool IsWireKey(ReadOnlySpan<char> key, string name) =>
        key.StartsWith(name, StringComparison.Ordinal) && (key.Length == name.Length || char.IsAsciiLetterUpper(key[name.Length]));

    private IReadOnlyList<IElement> Wrap(IReadOnlyList<IElement> children) => children.Count == 0 ? [] : [.. children.Select(child => new SourceNode(child, work, objectAt))];
}
