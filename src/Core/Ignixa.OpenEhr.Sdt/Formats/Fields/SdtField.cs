// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Ast;

namespace Ignixa.OpenEhr.Sdt.Formats.Fields;

/// <summary>
/// One field of a FLAT or STRUCTURED document, the shared intermediate of both readers: a parsed key, the borrowed
/// JSON value it assigns and where it came from. The value is a primitive, or an object only for a <c>|raw</c> key;
/// it is not decoded here. The value borrows the caller's document and is valid only during the call.
/// </summary>
/// <remarks>
/// A FLAT field comes from one property, so every part of its key has <see cref="Ordinal"/> and spans in that
/// property's name. A STRUCTURED field is assembled from nested properties: <see cref="PartOrdinals"/> gives the
/// property each part came from (root, each segment, then the suffixes), spans lie in that property's name, and a
/// segment whose index came from an array position rather than <c>:i</c> is marked in <see cref="ImpliedIndexes"/>.
/// </remarks>
/// <param name="Key">The key: a composition or context key.</param>
/// <param name="Value">The borrowed value.</param>
/// <param name="Ordinal">The zero-based property visit that supplied the value.</param>
internal sealed record SdtField(FlatKeyExpression Key, JsonElement Value, int Ordinal)
{
    /// <summary>Gets the property visit of each key part (root or context field, each segment, then the suffixes), or empty when all are <see cref="Ordinal"/>.</summary>
    public ImmutableArray<int> PartOrdinals { get; init; } = [];

    /// <summary>
    /// Gets, per segment after the root (or for the context field), whether its index came from an array position;
    /// empty when none did.
    /// </summary>
    public ImmutableArray<bool> ImpliedIndexes { get; init; } = [];

    /// <summary>Gets a value indicating whether the value is a canonical fragment (<c>|raw</c>).</summary>
    public bool IsRaw => Value.ValueKind == JsonValueKind.Object;

    /// <summary>Returns the property visit of key part <paramref name="part"/>: 0 the root or context field, then segments, then suffixes.</summary>
    public int OrdinalOf(int part) => PartOrdinals.IsDefaultOrEmpty ? Ordinal : PartOrdinals[Math.Min(part, PartOrdinals.Length - 1)];

    /// <summary>Returns whether the index of segment <paramref name="segment"/> (zero-based, after the root) came from an array position.</summary>
    public bool IsIndexImplied(int segment) => !ImpliedIndexes.IsDefaultOrEmpty && ImpliedIndexes[segment];

    /// <summary>True when <paramref name="suffixes"/> is exactly <c>|raw</c>, the only key whose value is an object.</summary>
    public static bool IsRawKey(ImmutableArray<FlatSuffix> suffixes) => suffixes is [{ Name: RawSuffix, Index: null }];

    /// <summary>The suffix whose value is a canonical RM fragment.</summary>
    public const string RawSuffix = "raw";
}
