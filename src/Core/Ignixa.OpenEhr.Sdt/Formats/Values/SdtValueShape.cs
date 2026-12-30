// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The parts one descriptor reads at one level of a value: its own keys (<c>""</c> for the bare value, <c>|x</c> for a
/// suffix), its indexed suffixes (<c>|identifiers_id</c> read as <c>|identifiers_id:i</c>) and its sub-path segments as
/// spelled (<c>_normal_range</c>, <c>lower</c>). Anything else at that level is an unknown field, refused before any part
/// is decoded.
/// </summary>
internal sealed class SdtValueShape(IEnumerable<string> own, IEnumerable<string> children, IEnumerable<string>? indexedOwn = null)
{
    /// <summary>The key of the bare value.</summary>
    public const string Bare = "";

    public FrozenSet<string> Own { get; } = own.ToFrozenSet(StringComparer.Ordinal);

    public FrozenSet<string> Children { get; } = children.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Gets the suffixes read only with an index, without it: <c>|identifiers_id</c>.</summary>
    public FrozenSet<string> IndexedOwn { get; } = (indexedOwn ?? []).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Returns a shape that also reads <paramref name="own"/> and <paramref name="children"/>.</summary>
    public SdtValueShape With(IEnumerable<string> own, IEnumerable<string>? children = null) =>
        new(Own.Concat(own), Children.Concat(children ?? []), IndexedOwn);

    /// <summary>True when own key <paramref name="key"/> (<c>|x</c>, or <c>|x:i</c> for an indexed suffix) is one this shape reads.</summary>
    public bool ReadsOwn(string key) =>
        Own.Contains(key) || (IndexedOwn.Count > 0 && key.LastIndexOf(':', StringComparison.Ordinal) is var colon and > 0 && IndexedOwn.Contains(key[..colon]));
}
