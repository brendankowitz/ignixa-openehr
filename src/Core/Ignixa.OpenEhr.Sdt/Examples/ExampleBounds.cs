// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// A numeric range, each end (<see cref="ExampleEnd"/>) inclusive or exclusive or absent. A real end keeps the double the
/// template states and is compared with the double an RM real stores for a value (<see cref="Stored"/>); its decimal is
/// used only to find grid candidates, so an end with no decimal form does not make the range unusable.
/// </summary>
internal sealed record ExampleBounds(ExampleEnd? Lower, ExampleEnd? Upper)
{
    /// <summary>Gets the range with no bounds.</summary>
    public static ExampleBounds Unbounded { get; } = new(null, null);

    /// <summary>Gets the end nearest zero and direction into the range when zero is not admitted.</summary>
    public (ExampleEnd? End, bool Upward) SearchStart => Lower is { Sign: >= 0 } ? (Lower, true) : (Upper, false);

    /// <summary>
    /// Returns whether <paramref name="value"/> lies within the range: against a real end, the double stored for it, so a
    /// value inside the range may still round onto an excluded end, or past an end with more than fifteen digits.
    /// </summary>
    public bool Contains(decimal value) =>
        (Lower is null || Lower.Admits(value, lower: true)) && (Upper is null || Upper.Admits(value, lower: false));

    /// <summary>Whether a stored real is finite and within both ends.</summary>
    public bool ContainsReal(double value) =>
        double.IsFinite(value) && (Lower is null || Lower.AdmitsReal(value, lower: true)) && (Upper is null || Upper.AdmitsReal(value, lower: false));

    /// <summary>The double nearest <paramref name="value"/>, the one an RM real stores and its JSON reads back.</summary>
    public static double Stored(decimal value) =>
        double.Parse(value.ToString(CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>The bounds of a real interval, or <see langword="null"/> when an end is NaN.</summary>
    public static ExampleBounds? Of(Interval<double>? range) =>
        range is null
            ? Unbounded
            : TryReal(range.Lower, range.LowerIncluded, out ExampleEnd? lower) && TryReal(range.Upper, range.UpperIncluded, out ExampleEnd? upper)
                ? new ExampleBounds(lower, upper)
                : null;

    /// <summary>The shortest decimal form that reads back as <paramref name="value"/>, or <see langword="null"/> when it has none.</summary>
    public static decimal? Exact(double value) =>
        ExampleEnd.AnchorOf(value) is { } exact && Stored(exact) == value ? exact : null;

    /// <summary>The bounds of an integer interval.</summary>
    public static ExampleBounds Of(Interval<int>? range) =>
        range is null
            ? Unbounded
            : new ExampleBounds(
                range.Lower is { } lower ? ExampleEnd.Whole(lower, range.LowerIncluded) : null,
                range.Upper is { } upper ? ExampleEnd.Whole(upper, range.UpperIncluded) : null);

    /// <summary>The bounds of a web template range, or <see langword="null"/> when an end is not a number.</summary>
    public static ExampleBounds? Of(WebTemplateInterval? range)
    {
        if (range is null)
        {
            return Unbounded;
        }

        return TryScalar(range.Min, range.MinInclusive, out ExampleEnd? lower) && TryScalar(range.Max, range.MaxInclusive, out ExampleEnd? upper)
            ? new ExampleBounds(lower, upper)
            : null;
    }

    private static bool TryScalar(WebTemplateScalar? scalar, bool included, out ExampleEnd? end)
    {
        end = null;
        return scalar?.Kind switch
        {
            null => true,
            WebTemplateScalarKind.WholeNumber => Assign(ExampleEnd.Whole(scalar.IntegerValue, included), out end),
            WebTemplateScalarKind.RealNumber => TryReal(scalar.DecimalValue, included, out end),
            _ => false,
        };
    }

    private static bool Assign(ExampleEnd whole, out ExampleEnd? end)
    {
        end = whole;
        return true;
    }

    private static bool TryReal(double? number, bool included, out ExampleEnd? end)
    {
        end = number is { } real ? ExampleEnd.Real(real, included) : null;
        return number is null || end is not null;
    }
}