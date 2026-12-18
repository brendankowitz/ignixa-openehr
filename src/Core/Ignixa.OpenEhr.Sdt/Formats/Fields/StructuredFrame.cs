// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Ast;

namespace Ignixa.OpenEhr.Sdt.Formats.Fields;

/// <summary>
/// One open JSON container of the STRUCTURED walk: an object being enumerated with the names it has shown so far, or an
/// array being enumerated with its segment. Call-local and mutable; the explicit stack of frames replaces recursion.
/// </summary>
internal sealed class StructuredFrame
{
    private JsonElement.ObjectEnumerator _properties;
    private JsonElement.ArrayEnumerator _items;
    private HashSet<string>? _names;
    private Dictionary<string, bool>? _encodings;

    private StructuredFrame(StructuredFrameKind kind, StructuredPath? path, FlatSegment? segment, int depth, int ordinal)
    {
        Kind = kind;
        Path = path;
        Segment = segment;
        Depth = depth;
        Ordinal = ordinal;
    }

    public StructuredFrameKind Kind { get; }

    /// <summary>Gets the path of an object's occurrence or context field; for an array, the path of the object holding it.</summary>
    public StructuredPath? Path { get; }

    /// <summary>Gets an array's segment as its property spells it, with an explicit index or none.</summary>
    public FlatSegment? Segment { get; }

    /// <summary>Gets the JSON nesting of the container; the document object is 1.</summary>
    public int Depth { get; }

    /// <summary>Gets the property visit whose value this container is, or -1 for the document object.</summary>
    public int Ordinal { get; }

    /// <summary>Gets a value indicating whether the frame is an array.</summary>
    public bool IsArray => Kind is StructuredFrameKind.SegmentItems or StructuredFrameKind.ContextItems;

    /// <summary>Gets the zero-based position of the item <see cref="TryNextItem"/> last returned.</summary>
    public int Position { get; private set; } = -1;

    public static StructuredFrame ForObject(JsonElement value, StructuredFrameKind kind, StructuredPath? path, int depth, int ordinal) =>
        new(kind, path, segment: null, depth, ordinal) { _properties = value.EnumerateObject() };

    public static StructuredFrame ForArray(JsonElement value, StructuredFrameKind kind, StructuredPath? path, FlatSegment segment, int depth, int ordinal) =>
        new(kind, path, segment, depth, ordinal) { _items = value.EnumerateArray() };

    public bool TryNextProperty(out JsonProperty property)
    {
        bool more = _properties.MoveNext();
        property = more ? _properties.Current : default;
        return more;
    }

    public bool TryNextItem(out JsonElement item)
    {
        bool more = _items.MoveNext();
        item = more ? _items.Current : default;
        Position++;
        return more;
    }

    /// <summary>Records a decoded member name; a name seen before in this object refuses the document (<c>invalid-shape</c>).</summary>
    public void AddName(string name, SdtContext context, int ordinal)
    {
        context.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(name.Length), ordinal);
        _names ??= new HashSet<string>(StringComparer.Ordinal);
        if (!_names.Add(name))
        {
            throw SdtRefusals.Shape(ordinal);
        }
    }

    /// <summary>
    /// Records whether a segment of this occurrence object, or a field of the context object, is indexed explicitly
    /// (<c>id:i</c>) or by array position (<c>id</c>); one name spelled both ways is a mixed encoding (<c>invalid-shape</c>).
    /// </summary>
    public void AddEncoding(FlatSegment segment, SdtContext context, int ordinal)
    {
        string name = segment.IsRmAttribute ? "_" + segment.Name : segment.Name;
        context.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(name.Length), ordinal);
        bool explicitIndex = segment.Index is not null;
        _encodings ??= new Dictionary<string, bool>(StringComparer.Ordinal);
        if (_encodings.TryGetValue(name, out bool seen) && seen != explicitIndex)
        {
            throw SdtRefusals.Shape(ordinal);
        }

        _encodings[name] = explicitIndex;
    }
}
