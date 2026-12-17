// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// The effective inclusive bounds of an integer interval of the OPT (occurrences, existence, cardinality), read as the
/// template validator reads them: an excluded lower bound means one more, an excluded upper bound one less. An absent
/// lower bound is 0 and an absent upper bound is unbounded. Both bounds are at least 0, so an interval that admits no
/// non-negative count reads as at most 0. Every decision on min, max, existence or cardinality uses these bounds, never
/// the interval's raw ones.
/// </summary>
internal readonly struct WebTemplateBounds
{
    private WebTemplateBounds(int min, int? max)
    {
        Min = min;
        Max = max;
    }

    /// <summary>Gets the smallest count allowed.</summary>
    public int Min { get; }

    /// <summary>Gets the largest count allowed, or <see langword="null"/> when unbounded.</summary>
    public int? Max { get; }

    /// <summary>Gets <see cref="Max"/> as a web template writes it: <c>-1</c> when unbounded.</summary>
    public int WrittenMax => Max ?? -1;

    /// <summary>Returns the effective inclusive bounds of <paramref name="interval"/>.</summary>
    public static WebTemplateBounds Of(Interval<int> interval)
    {
        var min = interval.Lower is { } lower ? (interval.LowerIncluded ? lower : lower + 1L) : 0L;
        long? max = interval.Upper is { } upper ? (interval.UpperIncluded ? upper : upper - 1L) : null;
        return new WebTemplateBounds(Clamp(min), max is { } bounded ? Clamp(bounded) : null);
    }

    private static int Clamp(long value) => (int)Math.Clamp(value, 0L, int.MaxValue);
}
