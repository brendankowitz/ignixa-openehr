// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt.Ast;

namespace Ignixa.OpenEhr.Sdt.Formats.Fields;

/// <summary>
/// The STRUCTURED path to the current property: an immutable list from the root (or the context field) to the innermost
/// segment, shared by every field below it. Each node records where its segment came from, whether its index came from an
/// array position, how many segments the path has and how long the equivalent FLAT key is.
/// </summary>
/// <param name="Parent">The path above, or <see langword="null"/> at the root or context field.</param>
/// <param name="Segment">The segment, with its explicit or positional index.</param>
/// <param name="Ordinal">The property visit the segment came from.</param>
/// <param name="IsIndexImplied">True when the index came from an array position.</param>
internal sealed record StructuredPath(StructuredPath? Parent, FlatSegment Segment, int Ordinal, bool IsIndexImplied)
{
    /// <summary>Gets the segments of the path, counting the root or <c>ctx</c> field.</summary>
    public int Count { get; } = (Parent?.Count ?? 0) + 1;

    /// <summary>
    /// Gets the UTF-16 length of the equivalent FLAT key prefix: names, separators and every index, an array position
    /// spelled as an explicit index.
    /// </summary>
    public int KeyLength { get; } = (Parent is null ? 0 : Parent.KeyLength + 1) + Length(Segment, IsIndexImplied);

    /// <summary>Returns the segments below the root, root first excluded, and their ordinals and implied flags.</summary>
    public (ImmutableArray<FlatSegment> Segments, ImmutableArray<int> Ordinals, ImmutableArray<bool> Implied) Below()
    {
        int count = Count - 1;
        var segments = new FlatSegment[count];
        var ordinals = new int[count];
        var implied = new bool[count];
        StructuredPath current = this;
        for (int index = count - 1; index >= 0; index--)
        {
            segments[index] = current.Segment;
            ordinals[index] = current.Ordinal;
            implied[index] = current.IsIndexImplied;
            current = current.Parent!;
        }

        return ([.. segments], [.. ordinals], [.. implied]);
    }

    /// <summary>Returns the root (or context field) at the top of the path.</summary>
    public StructuredPath Top()
    {
        StructuredPath current = this;
        while (current.Parent is not null)
        {
            current = current.Parent;
        }

        return current;
    }

    private static int Length(FlatSegment segment, bool implied) =>
        segment.Span.Length + (implied ? 1 + Digits(segment.Index!.Value) : 0);

    private static int Digits(int value)
    {
        int digits = 1;
        while (value >= 10)
        {
            value /= 10;
            digits++;
        }

        return digits;
    }
}
