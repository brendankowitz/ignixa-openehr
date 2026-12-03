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
    private readonly HashSet<string> _keys = new(StringComparer.Ordinal);

    private YamlContainerFrame(JsonObject? obj, JsonArray? array, string pointer)
    {
        _object = obj;
        _array = array;
        Pointer = pointer;
    }

    public string Pointer { get; }

    /// <summary>Gets the key read for the value that comes next, and its position.</summary>
    public (string Name, TextPosition Position)? PendingKey { get; private set; }

    /// <summary>Gets a value indicating whether the next node of this frame is a mapping key.</summary>
    public bool AwaitingKey => _object is not null && PendingKey is null;

    /// <summary>Gets the pointer of the value that comes next.</summary>
    public string NextValuePointer =>
        _object is not null ? JsonPointerText.Append(Pointer, PendingKey!.Value.Name) : JsonPointerText.Append(Pointer, _array!.Count);

    public static YamlContainerFrame ForMapping(JsonObject obj, string pointer) => new(obj, null, pointer);

    public static YamlContainerFrame ForSequence(JsonArray array, string pointer) => new(null, array, pointer);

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

    public void Add(JsonNode? value)
    {
        if (_object is not null)
        {
            _object[PendingKey!.Value.Name] = value;
            PendingKey = null;
        }
        else
        {
            _array!.Add(value);
        }
    }
}
