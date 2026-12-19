// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// A numeric range in decimal, each end inclusive or exclusive or absent. A real end is the shortest decimal that reads
/// back as the same double, so comparing the decimal forms of doubles (<see cref="Stores"/>) compares the doubles.
/// </summary>
internal sealed record ExampleBounds(decimal? Lower, bool LowerIncluded, decimal? Upper, bool UpperIncluded)
{
    /// <summary>Gets the range with no bounds.</summary>
    public static ExampleBounds Unbounded { get; } = new(null, false, null, false);

    /// <summary>Returns whether <paramref name="value"/> lies within the range.</summary>
    public bool Contains(decimal value) =>
        (Lower is not { } lower || value > lower || (value == lower && LowerIncluded))
        && (Upper is not { } upper || value < upper || (value == upper && UpperIncluded));

    /// <summary>
    /// Returns whether the double an RM real stores for <paramref name="value"/> (<see cref="Stored"/>) lies within the
    /// range: a value inside it may still round onto an excluded end, or past an end with more than fifteen digits.
    /// </summary>
    public bool Stores(decimal value) => Exact(Stored(value)) is { } stored && Contains(stored);

    /// <summary>The double nearest <paramref name="value"/>, the one an RM real stores and its JSON reads back.</summary>
    public static double Stored(decimal value) =>
        double.Parse(value.ToString(CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>The bounds of a real interval, or <see langword="null"/> when an end has no decimal form.</summary>
    public static ExampleBounds? Of(Interval<double>? range) =>
        range is null
            ? Unbounded
            : TryDecimal(range.Lower, out decimal? lower) && TryDecimal(range.Upper, out decimal? upper)
                ? new ExampleBounds(lower, range.LowerIncluded, upper, range.UpperIncluded)
                : null;

    /// <summary>The shortest decimal form that reads back as <paramref name="value"/>, or <see langword="null"/> when it has none a range can be compared with.</summary>
    public static decimal? Exact(double value) => TryDecimal(value, out decimal? exact) ? exact : null;

    /// <summary>The bounds of an integer interval.</summary>
    public static ExampleBounds Of(Interval<int>? range) =>
        range is null ? Unbounded : new ExampleBounds(range.Lower, range.LowerIncluded, range.Upper, range.UpperIncluded);

    /// <summary>The bounds of a web template range, or <see langword="null"/> when an end is not a number with a decimal form.</summary>
    public static ExampleBounds? Of(WebTemplateInterval? range)
    {
        if (range is null)
        {
            return Unbounded;
        }

        return TryScalar(range.Min, out decimal? lower) && TryScalar(range.Max, out decimal? upper)
            ? new ExampleBounds(lower, range.MinInclusive, upper, range.MaxInclusive)
            : null;
    }

    private static bool TryScalar(WebTemplateScalar? scalar, out decimal? value)
    {
        value = null;
        return scalar?.Kind switch
        {
            null => true,
            WebTemplateScalarKind.WholeNumber => Assign(scalar.IntegerValue, out value),
            WebTemplateScalarKind.RealNumber => TryDecimal(scalar.DecimalValue, out value),
            _ => false,
        };
    }

    private static bool Assign(long number, out decimal? value)
    {
        value = number;
        return true;
    }

    private static bool TryDecimal(double? number, out decimal? value)
    {
        value = null;
        if (number is not { } real)
        {
            return true;
        }

        // Beyond decimal's range a bound cannot be compared exactly; such a range is not used.
        if (!double.IsFinite(real) || Math.Abs(real) >= 7.9e27)
        {
            return false;
        }

        // The shortest decimal that reads back as the same double; a double too fine for decimal's 28 places has none.
        if (!decimal.TryParse(real.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal exact)
            || Stored(exact) != real)
        {
            return false;
        }

        value = exact;
        return true;
    }
}
