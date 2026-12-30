// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Formats.Context;

/// <summary>
/// The times of a history without explicit ones (design section 5, History): the earliest of its events' explicit
/// times, and an event's time from the history origin plus the minimum offset its template constraint declares. Times
/// are compared and computed from the RM's ISO 8601 readings, never through a culture or a rounded CLR value, and a
/// result keeps the origin's offset. Whatever cannot be compared or applied exactly is refused, never approximated.
/// </summary>
internal static class SdtHistoryTimes
{
    private const string OffsetAttribute = "offset";
    private const int MaxFractionDigits = 18;

    /// <summary>
    /// Returns the position of the earliest of <paramref name="times"/> (the first on a tie), or -1 when they cannot be
    /// compared: a time without seconds or full date, or some with an offset and some without. Identical strings and a
    /// single time need no comparison.
    /// </summary>
    public static int Earliest(IReadOnlyList<string> times, SdtLedger ledger)
    {
        ledger.ChargeWork(times.Count);
        if (times.All(time => string.Equals(time, times[0], StringComparison.Ordinal)))
        {
            ledger.ChargeWork(times.Sum(time => SdtLedger.ScanUnits(time.Length)));
            return 0;
        }

        var instants = new Instant[times.Count];
        for (int index = 0; index < times.Count; index++)
        {
            ledger.ChargeWork(1 + SdtLedger.ScanUnits(times[index].Length));
            if (Parse(times[index]) is not { } instant || (index > 0 && instant.HasOffset != instants[0].HasOffset))
            {
                return -1;
            }

            instants[index] = instant;
        }

        int earliest = 0;
        for (int index = 1; index < instants.Length; index++)
        {
            if (Compare(instants[index], instants[earliest]) < 0)
            {
                earliest = index;
            }
        }

        return earliest;
    }

    /// <summary>
    /// Returns the time of an event without one: <paramref name="origin"/> exactly when its constraint declares no offset
    /// or a zero or unbounded minimum, else origin plus that minimum. Refuses (<c>unsupported-offset</c> at
    /// <paramref name="path"/>) an offset that is calendar-dependent, excluded, unreadable or unrepresentable, an origin
    /// without full precision, and an event the template overrides with a constraint it does not apply.
    /// </summary>
    public static string EventTime(string origin, CObject? constraint, OperationalTemplate? source, string path, SdtLedger ledger)
    {
        ledger.ChargeWork(1 + (source?.Issues.Count ?? 0));
        if (source is not null && source.Issues.Any(issue => issue.Code == OperationalTemplateIssue.UnappliedTemplateConstraintCode && (issue.NodeId is null || issue.NodeId == constraint?.NodeId)))
        {
            throw Unsupported(path);
        }

        if (Minimum(constraint, path) is not { } seconds || seconds is { Whole: 0, Fraction: 0m })
        {
            return origin;
        }

        ledger.ChargeWork(1 + SdtLedger.ScanUnits(origin.Length));
        return Add(origin, seconds) ?? throw Unsupported(path);
    }

    /// <summary>The declared minimum offset in seconds, <see langword="null"/> for none or an unbounded minimum.</summary>
    private static Seconds? Minimum(CObject? constraint, string path)
    {
        IReadOnlyList<CAttribute> offsets = constraint?.FindAttributes(OffsetAttribute) ?? [];
        if (offsets.Count == 0)
        {
            return null;
        }

        if (offsets is not [{ Children: [var duration] }]
            || duration.FindAttributes("value") is not [{ Children: [CPrimitiveObject { Item: CDuration { Range: { } range } }] }])
        {
            throw Unsupported(path);
        }

        if (range.Lower is null)
        {
            return null;
        }

        if (!range.LowerIncluded
            || !Iso8601Duration.TryParse(range.Lower, out Iso8601Duration minimum)
            || minimum.Years is not (null or 0)
            || minimum.Months is not (null or 0))
        {
            throw Unsupported(path);
        }

        decimal secondsPart = minimum.Seconds ?? 0m;
        decimal fraction = secondsPart - decimal.Truncate(secondsPart);
        long whole;
        try
        {
            whole = checked(((((minimum.Weeks ?? 0) * 7L) + (minimum.Days ?? 0)) * 86_400L) + ((minimum.Hours ?? 0) * 3_600L) + ((minimum.Minutes ?? 0) * 60L) + (long)decimal.Truncate(secondsPart));
        }
        catch (OverflowException)
        {
            // More whole seconds than any representable date-time can be moved by.
            throw Unsupported(path);
        }

        return minimum.IsNegative ? new Seconds(-whole, -fraction, Scale(secondsPart)) : new Seconds(whole, fraction, Scale(secondsPart));
    }

    /// <summary>Adds <paramref name="offset"/> to a full-precision <paramref name="origin"/> exactly, or returns <see langword="null"/>.</summary>
    private static string? Add(string origin, Seconds offset)
    {
        if (!Iso8601DateTime.TryParse(origin, out Iso8601DateTime value)
            || value is not { Date: { Month: { } month, Day: { } day } date, Time: { Minute: { } minute, Second: { } second } time })
        {
            return null;
        }

        string fraction = time.FractionalDigits ?? string.Empty;
        int digits = Math.Max(fraction.Length, offset.Scale);
        if (digits > MaxFractionDigits)
        {
            return null;
        }

        try
        {
            // Whole seconds stay a long and only the fractions are decimals: a fraction of 18 digits next to ~11 digits of
            // seconds since year 1 would exceed decimal's 28-29 significant digits after year 2500 and round.
            decimal originFraction = fraction.Length == 0 ? 0m : decimal.Parse("0." + fraction, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            decimal fractions = originFraction + offset.Fraction;
            long carry = (long)decimal.Floor(fractions);
            long whole = new DateTime(date.Year, month, day, time.Hour, minute, second, DateTimeKind.Unspecified).Ticks / TimeSpan.TicksPerSecond;
            long seconds = checked(whole + offset.Whole + carry);
            var result = new DateTime(checked(seconds * TimeSpan.TicksPerSecond), DateTimeKind.Unspecified);
            string text = result.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            if (digits > 0)
            {
                long scaled = (long)((fractions - carry) * Pow10(digits));
                text += "." + scaled.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
            }

            return text + Zone(origin, time.Offset);
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or OverflowException)
        {
            // The origin or the sum lies outside the years a date-time can represent.
            return null;
        }
    }

    private static string Zone(string origin, TimeSpan? offset)
    {
        if (offset is not { } zone)
        {
            return string.Empty;
        }

        if (origin.EndsWith('Z', StringComparison.Ordinal))
        {
            return "Z";
        }

        return (zone < TimeSpan.Zero ? "-" : "+") + zone.Duration().ToString(@"hh\:mm", CultureInfo.InvariantCulture);
    }

    private static Instant? Parse(string text)
    {
        if (!Iso8601DateTime.TryParse(text, out Iso8601DateTime value)
            || value is not { Date: { Month: { } month, Day: { } day } date, Time: { Minute: { } minute, Second: { } second } time })
        {
            return null;
        }

        try
        {
            long utc = new DateTimeOffset(date.Year, month, day, time.Hour, minute, second, time.Offset ?? TimeSpan.Zero).UtcTicks / TimeSpan.TicksPerSecond;
            return new Instant(utc, time.FractionalDigits ?? string.Empty, time.Offset is not null);
        }
        catch (ArgumentException)
        {
            // A leap second, hour 24 or an offset a CLR instant cannot hold: not comparable here.
            return null;
        }
    }

    /// <summary>Compares whole seconds, then fraction digits as written, the shorter padded with zeros: no rounding.</summary>
    private static int Compare(Instant left, Instant right)
    {
        int seconds = left.UtcSeconds.CompareTo(right.UtcSeconds);
        if (seconds != 0)
        {
            return seconds;
        }

        for (int index = 0; index < Math.Max(left.Fraction.Length, right.Fraction.Length); index++)
        {
            int digit = Digit(left.Fraction, index).CompareTo(Digit(right.Fraction, index));
            if (digit != 0)
            {
                return digit;
            }
        }

        return 0;
    }

    private static char Digit(string fraction, int index) => index < fraction.Length ? fraction[index] : '0';

    private static int Scale(decimal value) => (decimal.GetBits(value)[3] >> 16) & 0xFF;

    private static decimal Pow10(int digits)
    {
        decimal power = 1m;
        for (int index = 0; index < digits; index++)
        {
            power *= 10m;
        }

        return power;
    }

    private static SdtRefusalException Unsupported(string path) =>
        SdtRefusals.Refuse(SdtIssueCodes.UnsupportedOffset, SdtIssueCodes.UnsupportedOffsetMessage, ordinal: null, path);

    /// <summary>An instant to the second in UTC, the fraction digits as written, and whether it was written with an offset.</summary>
    private readonly record struct Instant(long UtcSeconds, string Fraction, bool HasOffset);

    /// <summary>An exact offset: whole seconds, the fraction of a second (of the same sign) and the fraction digits it was written with.</summary>
    private readonly record struct Seconds(long Whole, decimal Fraction, int Scale);
}
