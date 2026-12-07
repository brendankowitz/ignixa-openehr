// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// A parsed openEHR ISO 8601 time: <c>hh</c>, <c>hh:mm</c> or <c>hh:mm:ss[.f+]</c> (basic forms without colons also accepted;
/// a comma may replace the decimal point), optionally followed by a zone designator (<c>Z</c>, <c>±hh</c>, <c>±hh:mm</c>
/// or <c>±hhmm</c>). Instances come only from <see cref="Parse(string)"/> or <see cref="TryParse"/>.
/// </summary>
/// <remarks>
/// Hour 24 (<c>24:00:00</c>) is rejected: BASE 1.2.0 narrows the generic <c>valid_hour</c> for ISO 8601 text
/// (<c>Iso8601_time</c>: "the time <c>24:00:00</c> is not allowed"; <c>valid_iso8601_time</c>: <c>hh</c> is 00 to 23).
/// Second 60, a leap second, is accepted (<c>valid_iso8601_time</c>: <c>ss</c> is 00 to 60) and kept as written in
/// <see cref="Second"/>; second 61 is rejected. Offsets beyond ±14:00 are rejected because <see cref="DateTimeOffset"/>
/// cannot represent them. A missing zone is never assumed: <see cref="Offset"/> is null.
/// </remarks>
public readonly record struct Iso8601Time
{
    private const int FractionTickDigits = 7;

    internal Iso8601Time(int hour, int? minute, int? second, string? fractionalDigits, TimeSpan? offset)
    {
        Hour = hour;
        Minute = minute;
        Second = second;
        FractionalDigits = fractionalDigits;
        Offset = offset;
    }

    /// <summary>Gets the hour, 0 to 23.</summary>
    public int Hour { get; }

    /// <summary>Gets the minute, 0 to 59, or null when absent.</summary>
    public int? Minute { get; }

    /// <summary>Gets the second, 0 to 60 (60 is a leap second), or null when absent.</summary>
    public int? Second { get; }

    /// <summary>Gets the digits after the decimal separator exactly as written (for example "500"), or null when absent.</summary>
    public string? FractionalDigits { get; }

    /// <summary>Gets the zone offset (<c>Z</c> is <see cref="TimeSpan.Zero"/>), or null when the value has no zone.</summary>
    public TimeSpan? Offset { get; }

    /// <summary>Gets the finest component specified.</summary>
    public TemporalPrecision Precision => FractionalDigits is not null ? TemporalPrecision.FractionalSecond
        : Second.HasValue ? TemporalPrecision.Second
        : Minute.HasValue ? TemporalPrecision.Minute
        : TemporalPrecision.Hour;

    /// <summary>Parses <paramref name="s"/>, returning false when it is not a valid time.</summary>
    public static bool TryParse([NotNullWhen(true)] string? s, out Iso8601Time value)
    {
        value = default;
        return s is not null
            && Iso8601Patterns.TimeRegex().Match(s) is { Success: true } match
            && Iso8601Patterns.TryReadTime(match, out value);
    }

    /// <summary>Parses <paramref name="s"/>, throwing <see cref="FormatException"/> naming the input when invalid.</summary>
    public static Iso8601Time Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return TryParse(s, out Iso8601Time value)
            ? value
            : throw new FormatException($"'{s}' is not a valid ISO 8601 time (hh[:mm[:ss[.f+]]] with optional Z or ±hh[:mm] zone).");
    }

    /// <summary>
    /// Gets the time since midnight. Fractional digits beyond tick resolution (seven digits) are truncated. A leap second
    /// (second 60) rolls over: <c>23:59:60.5</c> is 24:00:00.5 since midnight, i.e. half a second into the next day.
    /// </summary>
    internal TimeSpan ToTimeOfDay()
    {
        // TimeSpan normalises seconds past 59, which is exactly the rollover.
        var timeOfDay = new TimeSpan(Hour, Minute ?? 0, Second ?? 0);
        if (FractionalDigits is null)
        {
            return timeOfDay;
        }

        string ticks = FractionalDigits.Length > FractionTickDigits
            ? FractionalDigits[..FractionTickDigits]
            : FractionalDigits.PadRight(FractionTickDigits, '0');
        return timeOfDay + TimeSpan.FromTicks(long.Parse(ticks, NumberStyles.None, CultureInfo.InvariantCulture));
    }
}
