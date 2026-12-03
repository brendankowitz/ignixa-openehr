// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// A parsed openEHR ISO 8601 duration: <c>[-]P[nY][nM][nW][nD][T[nH][nM][n[.,]nS]]</c> with at least one component.
/// Unlike strict ISO 8601, <c>W</c> may be combined with other designators (openEHR deviation). Only seconds may be
/// fractional. Instances come only from <see cref="Parse(string)"/> or <see cref="TryParse"/>.
/// </summary>
public readonly record struct Iso8601Duration
{
    internal Iso8601Duration(
        bool isNegative,
        int? years,
        int? months,
        int? weeks,
        int? days,
        int? hours,
        int? minutes,
        decimal? seconds)
    {
        IsNegative = isNegative;
        Years = years;
        Months = months;
        Weeks = weeks;
        Days = days;
        Hours = hours;
        Minutes = minutes;
        Seconds = seconds;
    }

    /// <summary>Gets a value indicating whether the duration has a leading minus sign.</summary>
    public bool IsNegative { get; }

    /// <summary>Gets the years component, or null when absent.</summary>
    public int? Years { get; }

    /// <summary>Gets the months component, or null when absent.</summary>
    public int? Months { get; }

    /// <summary>Gets the weeks component, or null when absent.</summary>
    public int? Weeks { get; }

    /// <summary>Gets the days component, or null when absent.</summary>
    public int? Days { get; }

    /// <summary>Gets the hours component, or null when absent.</summary>
    public int? Hours { get; }

    /// <summary>Gets the minutes component, or null when absent.</summary>
    public int? Minutes { get; }

    /// <summary>
    /// Gets the seconds component, or null when absent. The value is numerically exact, and its scale
    /// follows the written digits only up to <see cref="decimal"/>'s 28 decimal places (excess trailing
    /// zeros are dropped). The text exactly as written is retained only in <see cref="DvDuration.Value"/>.
    /// </summary>
    public decimal? Seconds { get; }

    /// <summary>Parses <paramref name="s"/>, returning false when it is not a valid duration.</summary>
    public static bool TryParse([NotNullWhen(true)] string? s, out Iso8601Duration value)
    {
        value = default;
        return s is not null
            && Iso8601Patterns.DurationRegex().Match(s) is { Success: true } match
            && Iso8601Patterns.TryReadDuration(match, out value);
    }

    /// <summary>Parses <paramref name="s"/>, throwing <see cref="FormatException"/> naming the input when invalid.</summary>
    public static Iso8601Duration Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return TryParse(s, out Iso8601Duration value)
            ? value
            : throw new FormatException($"'{s}' is not a valid ISO 8601 duration ([-]P[nY][nM][nW][nD][T[nH][nM][nS]]).");
    }
}
