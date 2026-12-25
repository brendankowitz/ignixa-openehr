// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------


using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// Chooses the example number of a range: the representable value nearest to zero inside the bounds, on the grid of a
/// precision (decimal places). An exclusive end that falls on the grid steps one grid unit inward. Arithmetic is
/// decimal so that a bound such as <c>0.1</c> lands on its own grid point rather than one past it, and grid points are
/// found by directed rounding at the grid's places, never by scaling a bound, so no bound overflows. Decimal only finds
/// candidates: membership is decided by <see cref="ExampleBounds.Contains"/>, against a real end's own double, so a
/// grid point that rounds back onto an excluded end is replaced by the first grid point at or past the next double, and
/// a whole double beyond decimal's range lies on every grid.
/// </summary>
internal static class ExampleNumbers
{
    /// <summary>The most decimal places a precision may ask for; finer grids are not representable as a double anyway.</summary>
    public const int MaxPlaces = 15;

    /// <summary>The precisions a quantity row may be tried at: <c>0</c> to <see cref="MaxPlaces"/>, then <c>-1</c> (unlimited).</summary>
    public const int PrecisionCandidates = MaxPlaces + 2;

    /// <summary>The grid of a range without a precision: this many decimal places.</summary>
    private const int FinestPlaces = 6;

    /// <summary>
    /// Returns the real nearest to zero within <paramref name="bounds"/> at <see cref="FinestPlaces"/> decimal
    /// places (zero places for a fraction term), or <see langword="null"/> when no grid point is admitted.
    /// </summary>
    public static double? Nearest(ExampleBounds bounds, bool whole = false) => OnGrid(bounds, whole ? 0 : FinestPlaces);

    /// <summary>
    /// Solves a quantity row's magnitude and precision together: the value nearest to zero within
    /// <paramref name="bounds"/> on the grid of a precision <paramref name="precision"/> admits (its exclusive ends kept),
    /// and the fewest places that reach it; <c>-1</c> (unlimited) is taken only when no finite precision is as near.
    /// An unconstrained precision is not written (<see langword="null"/> places). <see langword="null"/> when no admitted
    /// precision has a grid point in the range.
    /// </summary>
    public static (double Value, int? Places)? Nearest(ExampleBounds bounds, Interval<int>? precision)
    {
        if (precision is null)
        {
            return Nearest(bounds) is { } free ? (free, null) : null;
        }

        ExampleBounds allowed = ExampleBounds.Of(precision);
        (double Value, int? Places)? best = null;
        for (int places = 0; places <= MaxPlaces; places++)
        {
            if (allowed.Contains(places) && OnGrid(bounds, places) is { } value && (best is null || Math.Abs(value) < Math.Abs(best.Value.Value)))
            {
                best = (value, places);
            }
        }

        if (allowed.Contains(-1) && Nearest(bounds) is { } unlimited && (best is null || Math.Abs(unlimited) < Math.Abs(best.Value.Value)))
        {
            best = (unlimited, -1);
        }

        return best;
    }

    /// <summary>
    /// Returns the precision a quantity's <paramref name="value"/> is written with when <paramref name="precision"/>
    /// constrains it: <paramref name="given"/> when the interval admits it and the value lies on its grid, else (none
    /// given) the fewest admitted places whose grid holds the value, then <c>-1</c>. <see langword="null"/> when none is legal.
    /// </summary>
    public static int? PrecisionOf(decimal value, int? given, Interval<int>? precision)
    {
        ExampleBounds allowed = precision is null ? ExampleBounds.Unbounded : ExampleBounds.Of(precision);
        if (given is { } places)
        {
            return places >= -1 && allowed.Contains(places) && OnGridAt(value, places) ? places : null;
        }

        if (precision is null)
        {
            return null;
        }

        for (int candidate = 0; candidate <= MaxPlaces; candidate++)
        {
            if (allowed.Contains(candidate) && OnGridAt(value, candidate))
            {
                return candidate;
            }
        }

        return allowed.Contains(-1) ? -1 : null;
    }

    /// <summary>Returns the whole number nearest to zero within <paramref name="bounds"/>, or <see langword="null"/> when there is none.</summary>
    public static long? NearestWhole(ExampleBounds bounds) =>
        DecimalOnGrid(bounds, 0) is { } value && value is >= long.MinValue and <= long.MaxValue ? (long)value : null;

    /// <summary>Whether <paramref name="value"/> has at most <paramref name="places"/> decimal places (any, for <c>-1</c>).</summary>
    private static bool OnGridAt(decimal value, int places) =>
        places < 0 || (places <= MaxPlaces && Math.Round(value, places, MidpointRounding.ToZero) == value);

    private static double? OnGrid(ExampleBounds bounds, int places)
    {
        if (DecimalOnGrid(bounds, places) is { } point)
        {
            return ExampleBounds.Stored(point);
        }

        // A decimal step can round back onto an excluded end, or the end can be outside decimal altogether.
        (ExampleEnd? end, bool upward) = bounds.SearchStart;
        if (end?.FirstReal(upward) is not { } first)
        {
            return null;
        }

        // Beyond decimal's range every finite double is integral, so it lies on every supported grid.
        if (double.IsInteger(first))
        {
            return bounds.ContainsReal(first) ? first : null;
        }

        return ExampleEnd.AnchorOf(first) is { } anchor && Toward(anchor, places, upward) is var next && bounds.Contains(next)
            ? ExampleBounds.Stored(next)
            : null;
    }

    /// <summary>Try the nearest decimal grid point and one step inward. Counts stay exact even beyond double's integer precision.</summary>
    private static decimal? DecimalOnGrid(ExampleBounds bounds, int places)
    {
        if (bounds.Contains(0m))
        {
            return 0m;
        }

        (ExampleEnd? end, bool upward) = bounds.SearchStart;
        if (end?.Anchor is not { } anchor)
        {
            return null;
        }

        decimal first = Toward(anchor, places, upward);
        if (bounds.Contains(first))
        {
            return first;
        }

        // A step is at most one, and decimal has no fractional places left at either limit.
        if (upward ? first == decimal.MaxValue : first == decimal.MinValue)
        {
            return null;
        }

        decimal second = first + (upward ? Step(places) : -Step(places));
        return bounds.Contains(second) ? second : null;
    }

    /// <summary>Rounds <paramref name="value"/> to <paramref name="places"/> away from the end it starts at: up, or down.</summary>
    private static decimal Toward(decimal value, int places, bool upward) =>
        Math.Round(value, places, upward ? MidpointRounding.ToPositiveInfinity : MidpointRounding.ToNegativeInfinity);

    private static decimal Step(int places)
    {
        decimal step = 1m;
        for (int place = 0; place < places; place++)
        {
            step /= 10m;
        }

        return step;
    }
}