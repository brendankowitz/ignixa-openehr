// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// The YAML position of one node and of its children, mirroring the JSON tree. Children are keyed by
/// the same key strings the JSON tree holds, so no pointer text is stored per node.
/// </summary>
internal sealed class PositionNode(NodePosition position)
{
    private Dictionary<string, PositionNode>? _properties;
    private List<PositionNode>? _items;

    public NodePosition Position { get; } = position;

    public void AddProperty(string key, PositionNode child) => (_properties ??= new(StringComparer.Ordinal))[key] = child;

    public void AddItem(PositionNode child) => (_items ??= []).Add(child);

    public PositionNode? Child(string segment)
    {
        if (_properties is not null)
        {
            return _properties.GetValueOrDefault(segment);
        }

        return _items is not null
            && int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            && index < _items.Count
            ? _items[index]
            : null;
    }
}
