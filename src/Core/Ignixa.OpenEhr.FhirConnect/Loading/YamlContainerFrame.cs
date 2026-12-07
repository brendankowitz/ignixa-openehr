// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>An open YAML mapping or sequence while its events are being consumed.</summary>
internal sealed class YamlContainerFrame
{
    private readonly JsonObject? _object;
    private readonly JsonArray? _array;
    private readonly PositionNode _positions;
    private readonly HashSet<string> _keys = new(StringComparer.Ordinal);

    private YamlContainerFrame(JsonObject? obj, JsonArray? array, PointerPath path, PositionNode positions)
    {
        _object = obj;
        _array = array;
        _positions = positions;
        Path = path;
    }

    public PointerPath Path { get; }

    /// <summary>Gets the key read for the value that comes next, and its position.</summary>
    public (string Name, TextPosition Position)? PendingKey { get; private set; }

    /// <summary>Gets a value indicating whether the next node of this frame is a mapping key.</summary>
    public bool AwaitingKey => _object is not null && PendingKey is null;

    /// <summary>Gets the path of the value that comes next (allocated on demand, O(1)).</summary>
    public PointerPath NextValuePath => _object is not null ? Path.Property(PendingKey!.Value.Name) : Path.Item(_array!.Count);

    public static YamlContainerFrame ForMapping(JsonObject obj, PointerPath path, PositionNode positions) => new(obj, null, path, positions);

    public static YamlContainerFrame ForSequence(JsonArray array, PointerPath path, PositionNode positions) => new(null, array, path, positions);

    /// <summary>Records the key for the next value; false when the mapping already has it.</summary>
    public bool TryBeginEntry(string key, TextPosition position)
    {
        if (!_keys.Add(key))
        {
            return false;
        }

        PendingKey = (key, position);
        return true;
    }

    public void Add(JsonNode? value, PositionNode position)
    {
        if (_object is not null)
        {
            var key = PendingKey!.Value.Name;
            _object[key] = value;
            _positions.AddProperty(key, position);
            PendingKey = null;
        }
        else
        {
            _array!.Add(value);
            _positions.AddItem(position);
        }
    }
}
