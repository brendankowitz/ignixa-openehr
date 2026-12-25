// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// One end of a numeric range, inclusive or exclusive. A whole end (a count's, a precision's) is an exact decimal. A real
/// end is the double the template states, and a value is compared with that double as the double an RM real stores for
/// it (<see cref="ExampleBounds.Stored"/>), so an end with no decimal form (<c>-1e-30</c>, <c>1e300</c>) still bounds
/// exactly. Its <see cref="Anchor"/> only says where a grid search starts.
/// </summary>
internal sealed record ExampleEnd
{
    private readonly double? _real;

    private ExampleEnd(decimal? anchor, double? real, bool included)
    {
        Anchor = anchor;
        _real = real;
        Included = included;
        Sign = real is { } stated ? Math.Sign(stated) : Math.Sign(anchor.GetValueOrDefault());
    }

    /// <summary>Gets the end that excludes zero.</summary>
    public static ExampleEnd ExcludedZero { get; } = Whole(0m, included: false);

    /// <summary>
    /// Gets where a grid search starts from this end: a whole end itself; for a real end, the shortest decimal that reads
    /// back as its double, else the nearest decimal (an end finer than decimal's 28 places), else <see langword="null"/>
    /// (an end beyond decimal's range).
    /// </summary>
    public decimal? Anchor { get; }

    /// <summary>Gets whether the end itself lies within the range.</summary>
    public bool Included { get; }

    /// <summary>Gets the sign of the end: -1, 0 or 1.</summary>
    public int Sign { get; }

    /// <summary>A whole end, compared exactly.</summary>
    public static ExampleEnd Whole(decimal value, bool included) => new(value, null, included);

    /// <summary>A real end, compared as the double it is, or <see langword="null"/> for NaN, which has no order.</summary>
    public static ExampleEnd? Real(double value, bool included) =>
        double.IsNaN(value) ? null : new ExampleEnd(AnchorOf(value), value, included);

    /// <summary>The first double on the inner side of a real end, including the end itself only when permitted.</summary>
    public double? FirstReal(bool upward)
    {
        if (Included || _real is not { } real)
        {
            return _real;
        }

        return upward ? Math.BitIncrement(real) : Math.BitDecrement(real);
    }

    /// <summary>Whether <paramref name="value"/> lies on this end's inner side, as a <paramref name="lower"/> end or an upper one.</summary>
    public bool Admits(decimal value, bool lower)
    {
        int order = _real is { } real ? ExampleBounds.Stored(value).CompareTo(real) : value.CompareTo(Anchor.GetValueOrDefault());
        return AdmitsOrder(order, lower);
    }

    /// <summary>Checks a stored real directly, including when it has no decimal form.</summary>
    public bool AdmitsReal(double value, bool lower) =>
        AdmitsOrder(value.CompareTo(_real ?? ExampleBounds.Stored(Anchor.GetValueOrDefault())), lower);

    private bool AdmitsOrder(int order, bool lower) => order == 0 ? Included : (order > 0) == lower;

    /// <summary>Let the decimal parser decide whether the round-trip spelling fits, without reserving space for a step.</summary>
    public static decimal? AnchorOf(double value) =>
        double.IsFinite(value)
            && decimal.TryParse(value.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal anchor)
                ? anchor
                : null;
}
