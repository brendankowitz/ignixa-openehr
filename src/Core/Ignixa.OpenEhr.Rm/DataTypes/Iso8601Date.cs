// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// A parsed openEHR ISO 8601 date: <c>YYYY</c>, <c>YYYY-MM</c>, <c>YYYY-MM-DD</c>, or compact <c>YYYYMM</c> / <c>YYYYMMDD</c>
/// (BASE 1.2.0 <c>valid_iso8601_date</c>, which unlike strict ISO 8601 allows compact <c>YYYYMM</c>). Days are checked
/// against the proleptic Gregorian calendar. Instances come only from <see cref="Parse(string)"/> or <see cref="TryParse"/>;
/// <c>default</c> is not a valid date.
/// </summary>
/// <remarks>
/// Year <c>0000</c> is valid (BASE <c>valid_year</c> is <c>y &gt;= 0</c>; it is a leap year), but .NET date types start at
/// year 1, so <see cref="Iso8601DateTime.ToDateTimeOffset"/> cannot convert it.
/// </remarks>
public readonly record struct Iso8601Date
{
    internal Iso8601Date(int year, int? month, int? day)
    {
        Year = year;
        Month = month;
        Day = day;
    }

    /// <summary>Gets the year, 0 to 9999.</summary>
    public int Year { get; }

    /// <summary>Gets the month, 1 to 12, or null when the value is year-only.</summary>
    public int? Month { get; }

    /// <summary>Gets the day of the month, or null when the value is year-only or year-month.</summary>
    public int? Day { get; }

    /// <summary>Gets the finest component specified.</summary>
    public TemporalPrecision Precision => Day.HasValue ? TemporalPrecision.Day
        : Month.HasValue ? TemporalPrecision.Month
        : TemporalPrecision.Year;

    /// <summary>Parses <paramref name="s"/>, returning false when it is not a valid date.</summary>
    public static bool TryParse([NotNullWhen(true)] string? s, out Iso8601Date value)
    {
        value = default;
        return s is not null
            && Iso8601Patterns.DateRegex().Match(s) is { Success: true } match
            && Iso8601Patterns.TryReadDate(match, out value);
    }

    /// <summary>Parses <paramref name="s"/>, throwing <see cref="FormatException"/> naming the input when invalid.</summary>
    public static Iso8601Date Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return TryParse(s, out Iso8601Date value)
            ? value
            : throw new FormatException($"'{s}' is not a valid ISO 8601 date (YYYY, YYYY-MM, YYYY-MM-DD, YYYYMM or YYYYMMDD).");
    }
}
