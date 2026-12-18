// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The parts one descriptor reads at one level of a value: its own keys (<c>""</c> for the bare value, <c>|x</c> for a
/// suffix) and its sub-path segments as spelled (<c>_normal_range</c>, <c>lower</c>). Anything else at that level is an
/// unknown field, refused before any part is decoded.
/// </summary>
internal sealed class SdtValueShape(IEnumerable<string> own, IEnumerable<string> children)
{
    /// <summary>The key of the bare value.</summary>
    public const string Bare = "";

    public FrozenSet<string> Own { get; } = own.ToFrozenSet(StringComparer.Ordinal);

    public FrozenSet<string> Children { get; } = children.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Returns a shape that also reads <paramref name="own"/> and <paramref name="children"/>.</summary>
    public SdtValueShape With(IEnumerable<string> own, IEnumerable<string>? children = null) =>
        new(Own.Concat(own), Children.Concat(children ?? []));
}
