// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// The rule tying an AUDIT_DETAILS <c>time_committed</c> to the <c>TimeCommitted</c> a store records and indexes with it
/// (<see cref="VersionWrite.TimeCommitted"/>, <see cref="ContributionWrite.TimeCommitted"/>), so the audit a reader sees
/// and the instant the store orders and finds versions by (version at time) are one instant. Every
/// <see cref="IOpenEhrUnitOfWork"/> implementation must apply it, on its own snapshot of each audit, before any
/// precondition: a requirement of <see cref="IOpenEhrUnitOfWork.CommitAsync"/>, pinned by the shared unit-of-work
/// contract tests.
/// </summary>
public static class AuditTimeCommitted
{
    private const int MaxFractionalDigits = 3;

    // The proleptic Gregorian calendar repeats every 400 years, which are exactly this many days.
    private const int GregorianCycleYears = 400;
    private const int DaysPerGregorianCycle = 146_097;

    /// <summary>
    /// Returns whether <paramref name="audit"/>'s <c>time_committed</c> names exactly <paramref name="timeCommitted"/>: it
    /// is present and is an ISO 8601 date-time (<see cref="Iso8601DateTime"/>) with a complete date, a time to at least
    /// the second with at most three fractional digits (milliseconds), and a zone offset, and the instant it denotes
    /// equals <paramref name="timeCommitted"/>. Instants are compared, not offsets or spellings, so
    /// <c>2026-01-01T23:00:00.001+13:00</c> names <c>2026-01-01T10:00:00.001Z</c>; the offset is applied before the
    /// instant is compared, so a year-0000 text it carries into range matches too (<c>0000-12-31T23:00:00-01:00</c>
    /// names <c>0001-01-01T00:00:00Z</c>). A leap second (second <c>60</c>) is normalised as the RM's ISO 8601 types
    /// normalise it before the instant is compared: <see cref="DateTimeOffset"/> has no leap seconds, so it rolls over
    /// into the next minute, keeping its fraction (<c>2016-12-31T23:59:60.500Z</c> names <c>2017-01-01T00:00:00.500Z</c>,
    /// the same instant as that minute's own second 0 and fraction). The SQL stores (task 16) must apply this same helper
    /// to the audits they capture, before any precondition, as every <see cref="IOpenEhrUnitOfWork"/> implementation must,
    /// so that every store agrees on which <c>time_committed</c> names which <c>TimeCommitted</c>. Because the text names
    /// at most milliseconds, a <paramref name="timeCommitted"/> with sub-millisecond ticks never matches. A missing or
    /// unparsable value, a partial date or time, a fraction finer than milliseconds (even <c>.0010</c>) and a value with
    /// no offset (whose instant would have to be assumed) do not match. Never throws for any text.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="audit"/> is null.</exception>
    public static bool Matches(AuditDetails audit, DateTimeOffset timeCommitted)
    {
        ArgumentNullException.ThrowIfNull(audit);
        return Iso8601DateTime.TryParse(audit.TimeCommitted?.Value, out Iso8601DateTime parsed)
            && UtcTicks(parsed) is { } ticks
            && ticks == timeCommitted.UtcTicks;
    }

    // The instant in UTC ticks, or null when the value does not name one instant to the millisecond. Computed with
    // integer arithmetic rather than Iso8601DateTime.ToDateTimeOffset, which throws for instants outside the
    // DateTimeOffset range (year 0000, or an offset or leap second carrying the instant past either end). The offset is
    // applied before any range question arises, so a year-0000 local time whose offset carries it into year 1
    // (0000-12-31T23:00:00-01:00 is 0001-01-01T00:00:00Z) matches; one that stays out of range yields ticks no
    // DateTimeOffset has, so it simply does not match.
    private static long? UtcTicks(Iso8601DateTime value)
    {
        if (value is not
            {
                Date: { Month: { } month, Day: { } day } date,
                Time: { Minute: { } minute, Second: { } second, Offset: { } offset } time,
            }
            || time.FractionalDigits is { Length: > MaxFractionalDigits })
        {
            return null;
        }

        int milliseconds = time.FractionalDigits is { } digits
            ? int.Parse(digits.PadRight(MaxFractionalDigits, '0'), NumberStyles.None, CultureInfo.InvariantCulture)
            : 0;
        long dayTicks = DayNumber(date.Year, month, day) * TimeSpan.TicksPerDay;
        long timeTicks = (time.Hour * TimeSpan.TicksPerHour)
            + (minute * TimeSpan.TicksPerMinute)
            + (second * TimeSpan.TicksPerSecond)
            + (milliseconds * TimeSpan.TicksPerMillisecond);
        return dayTicks + timeTicks - offset.Ticks;
    }

    // Days since 0001-01-01 (negative in year 0000). DateOnly starts at year 1, so year 0000 (a leap year, as year 400
    // is) is counted one Gregorian cycle later and moved back by the cycle's length. The parser has checked the day
    // against the proleptic Gregorian calendar, so DateOnly does not throw.
    private static long DayNumber(int year, int month, int day) =>
        year == 0
            ? new DateOnly(GregorianCycleYears, month, day).DayNumber - DaysPerGregorianCycle
            : new DateOnly(year, month, day).DayNumber;
}
