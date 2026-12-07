// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// A parsed openEHR ISO 8601 date-time: a possibly partial date (<c>2020</c>, <c>2020-01</c>, <c>202001</c>, <c>2020-01-01</c>)
/// or a full date followed by <c>T</c> and a possibly partial time with an optional zone. Instances come only from
/// <see cref="Parse(string)"/> or <see cref="TryParse"/>.
/// </summary>
/// <remarks>
/// ISO 8601 requires a complete date when a time is present, so partial dates with a time (<c>2020-01T10</c>,
/// <c>202001T10</c>) are rejected. Date and time must both use the extended or both the compact form. The date follows
/// <see cref="Iso8601Date"/>, so year <c>0000</c> is valid. The time follows <see cref="Iso8601Time"/>, so
/// <c>T24:00:00</c> is rejected (BASE 1.2.0 <c>Iso8601_date_time</c>: "it would mean the date was really on the next day").
/// </remarks>
public readonly record struct Iso8601DateTime
{
    internal Iso8601DateTime(Iso8601Date date, Iso8601Time? time)
    {
        Date = date;
        Time = time;
    }

    /// <summary>Gets the date part.</summary>
    public Iso8601Date Date { get; }

    /// <summary>Gets the time part, or null when the value is date-only.</summary>
    public Iso8601Time? Time { get; }

    /// <summary>Gets the zone offset, or null when the value has none; a missing offset is never assumed.</summary>
    public TimeSpan? Offset => Time?.Offset;

    /// <summary>Gets the finest component specified.</summary>
    public TemporalPrecision Precision => Time?.Precision ?? Date.Precision;

    /// <summary>Parses <paramref name="s"/>, returning false when it is not a valid date-time.</summary>
    public static bool TryParse([NotNullWhen(true)] string? s, out Iso8601DateTime value)
    {
        value = default;
        return s is not null
            && Iso8601Patterns.DateTimeRegex().Match(s) is { Success: true } match
            && Iso8601Patterns.TryReadDateTime(match, out value);
    }

    /// <summary>Parses <paramref name="s"/>, throwing <see cref="FormatException"/> naming the input when invalid.</summary>
    public static Iso8601DateTime Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return TryParse(s, out Iso8601DateTime value)
            ? value
            : throw new FormatException($"'{s}' is not a valid ISO 8601 date-time (<date>[T<time>[zone]]).");
    }

    /// <summary>
    /// Converts to the earliest instant the value can denote: a missing month or day is 1, a missing time is 00:00:00, and
    /// a missing offset is <paramref name="assumedOffset"/>. <see cref="DateTimeOffset"/> has no leap seconds, so a leap
    /// second rolls over to the next second, keeping its fraction: <c>2016-12-31T23:59:60.5Z</c> converts to
    /// <c>2017-01-01T00:00:00.5Z</c>. The value itself (and <see cref="Iso8601Time.Second"/>) still says 60.
    /// </summary>
    /// <param name="assumedOffset">Offset applied when the value carries none; must be a whole number of minutes within ±14:00.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="assumedOffset"/> is invalid, or the instant falls outside the <see cref="DateTimeOffset"/> range, which
    /// includes every value in year <c>0000</c> (valid openEHR, but .NET dates start at year 1) and a leap second that rolls
    /// over past 9999-12-31.
    /// </exception>
    public DateTimeOffset ToDateTimeOffset(TimeSpan assumedOffset)
    {
        var local = new DateTime(Date.Year, Date.Month ?? 1, Date.Day ?? 1);
        if (Time is { } time)
        {
            local += time.ToTimeOfDay();
        }

        return new DateTimeOffset(local, Offset ?? assumedOffset);
    }
}
