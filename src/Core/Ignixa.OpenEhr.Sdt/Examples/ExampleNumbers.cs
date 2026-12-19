// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// Chooses the example number of a range: the representable value nearest to zero inside the bounds, on the grid of a
/// precision (decimal places). An exclusive end that falls on the grid steps one grid unit inward. Arithmetic is
/// decimal so that a bound such as <c>0.1</c> lands on its own grid point rather than one past it.
/// </summary>
internal static class ExampleNumbers
{
    /// <summary>The finest grid used when a range has no precision: whole numbers, else this many decimal places.</summary>
    private const int FinestPlaces = 6;

    /// <summary>The most decimal places a precision may ask for; finer grids are not representable as a double anyway.</summary>
    private const int MaxPlaces = 15;

    /// <summary>
    /// Returns the value nearest to zero within <paramref name="bounds"/> on the grid of <paramref name="places"/> decimal
    /// places (<see langword="null"/>: whole numbers, else the finest grid the bounds need), or <see langword="null"/> when the
    /// range holds no grid point.
    /// </summary>
    public static decimal? Nearest(ExampleBounds bounds, int? places)
    {
        if (places is { } fixedPlaces)
        {
            return fixedPlaces is < 0 or > MaxPlaces ? null : OnGrid(bounds, fixedPlaces);
        }

        for (int grid = 0; grid <= FinestPlaces; grid++)
        {
            if (OnGrid(bounds, grid) is { } value)
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>Returns the whole number nearest to zero within <paramref name="bounds"/>, or <see langword="null"/> when there is none.</summary>
    public static long? NearestWhole(ExampleBounds bounds) => OnGrid(bounds, 0) is { } value && value is >= long.MinValue and <= long.MaxValue ? (long)value : null;

    private static decimal? OnGrid(ExampleBounds bounds, int places)
    {
        decimal step = Step(places);
        decimal candidate;
        if (bounds.Contains(0m))
        {
            candidate = 0m;
        }
        else if (bounds.Lower is { } lower && lower >= 0m)
        {
            candidate = Math.Ceiling(lower / step) * step;
            if (candidate == lower && !bounds.LowerIncluded)
            {
                candidate += step;
            }
        }
        else if (bounds.Upper is { } upper)
        {
            candidate = Math.Floor(upper / step) * step;
            if (candidate == upper && !bounds.UpperIncluded)
            {
                candidate -= step;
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
