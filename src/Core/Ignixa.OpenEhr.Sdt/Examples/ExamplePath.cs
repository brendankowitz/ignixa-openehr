// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt.Ast;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// The immutable traversal context of example generation: the key segments from the composition root down to one
/// occurrence, as a persistent list so that every child shares its parent's prefix. <see langword="null"/> stands for the
/// composition root, which has no segment.
/// </summary>
/// <param name="Parent">The enclosing occurrence's path, or <see langword="null"/> at the composition root.</param>
/// <param name="Segment">The segment of this occurrence: its web template id and, where the node repeats, its index.</param>
internal sealed record ExamplePath(ExamplePath? Parent, FlatSegment Segment)
{
    /// <summary>Gets the number of segments below the root, which is also the nesting of the occurrence.</summary>
    public int Depth { get; } = (Parent?.Depth ?? 0) + 1;

    /// <summary>Returns the path of a child occurrence of node <paramref name="id"/> at <paramref name="index"/> (none for a single node).</summary>
    public static ExamplePath Child(ExamplePath? parent, string id, int? index) => new(parent, SegmentOf(id, index));

    /// <summary>Returns the segments of <paramref name="path"/> in key order; empty at the root.</summary>
    public static ImmutableArray<FlatSegment> Segments(ExamplePath? path)
    {
        if (path is null)
        {
            return [];
        }

        var segments = new FlatSegment[path.Depth];
        for (ExamplePath? current = path; current is not null; current = current.Parent)
        {
            segments[current.Depth - 1] = current.Segment;
        }

        return ImmutableArray.Create(segments);
    }

    /// <summary>A key segment as the parser would produce it; the span is the segment's own text, since no key string exists.</summary>
    public static FlatSegment SegmentOf(string id, int? index)
    {
        int digits = index is { } value ? value.ToString(System.Globalization.CultureInfo.InvariantCulture).Length : 0;
        return new FlatSegment(
            id,
            isRmAttribute: false,
            index,
            new SdtSpan(0, id.Length + (index is null ? 0 : digits + 1)),
            index is null ? null : new SdtSpan(id.Length + 1, digits));
    }
}
