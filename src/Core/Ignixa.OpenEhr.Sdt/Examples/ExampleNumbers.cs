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
/// found by directed rounding at the grid's places, never by scaling a bound, so no bound overflows.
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
    /// Returns the value nearest to zero within <paramref name="bounds"/> on the grid of <see cref="FinestPlaces"/> decimal
    /// places, which holds every coarser grid's points, or <see langword="null"/> when the range holds no grid point.
    /// </summary>
    public static decimal? Nearest(ExampleBounds bounds) => OnGrid(bounds, FinestPlaces);

    /// <summary>
    /// Solves a quantity row's magnitude and precision together: the value nearest to zero within
    /// <paramref name="bounds"/> on the grid of a precision <paramref name="precision"/> admits (its exclusive ends kept),
    /// and the fewest places that reach it; <c>-1</c> (unlimited) is taken only when no finite precision is as near.
    /// An unconstrained precision is not written (<see langword="null"/> places). <see langword="null"/> when no admitted
    /// precision has a grid point in the range.
    /// </summary>
    public static (decimal Value, int? Places)? Nearest(ExampleBounds bounds, Interval<int>? precision)
    {
        if (precision is null)
        {
            return Nearest(bounds) is { } free ? (free, null) : null;
        }

        ExampleBounds allowed = ExampleBounds.Of(precision);
        (decimal Value, int? Places)? best = null;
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
    public static long? NearestWhole(ExampleBounds bounds) => OnGrid(bounds, 0) is { } value && value is >= long.MinValue and <= long.MaxValue ? (long)value : null;

    /// <summary>Whether <paramref name="value"/> has at most <paramref name="places"/> decimal places (any, for <c>-1</c>).</summary>
    private static bool OnGridAt(decimal value, int places) =>
        places < 0 || (places <= MaxPlaces && Math.Round(value, places, MidpointRounding.ToZero) == value);

    private static decimal? OnGrid(ExampleBounds bounds, int places)
    {
        decimal candidate;
        if (bounds.Contains(0m))
        {
            candidate = 0m;
        }
        else if (bounds.Lower is { } lower && lower >= 0m)
        {
            candidate = Math.Round(lower, places, MidpointRounding.ToPositiveInfinity);
            if (candidate == lower && !bounds.LowerIncluded)
            {
                candidate += Step(places);
            }
        }
        else if (bounds.Upper is { } upper)
        {
            candidate = Math.Round(upper, places, MidpointRounding.ToNegativeInfinity);
            if (candidate == upper && !bounds.UpperIncluded)
            {
                candidate -= Step(places);
            }
        }
        else
        {
            return null;
        }

        return bounds.Contains(candidate) ? candidate : null;
    }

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