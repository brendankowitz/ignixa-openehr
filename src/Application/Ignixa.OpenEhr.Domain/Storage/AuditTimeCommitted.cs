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
/// and the instant the store orders and finds versions by (version at time) are one instant. Every store applies it, on
/// its own snapshot of the audit, before any precondition.
/// </summary>
public static class AuditTimeCommitted
{
    private const int MaxFractionalDigits = 3;

    /// <summary>
    /// Returns whether <paramref name="audit"/>'s <c>time_committed</c> names exactly <paramref name="timeCommitted"/>: it
    /// is present and is an ISO 8601 date-time (<see cref="Iso8601DateTime"/>) with a complete date, a time to at least
    /// the second with at most three fractional digits (milliseconds), and a zone offset, and the instant it denotes
    /// equals <paramref name="timeCommitted"/>. Instants are compared, not offsets or spellings, so
    /// <c>2026-01-01T23:00:00.001+13:00</c> names <c>2026-01-01T10:00:00.001Z</c>. Because the text names at most
    /// milliseconds, a <paramref name="timeCommitted"/> with sub-millisecond ticks never matches. A missing or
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
    // DateTimeOffset range (year 0000, or an offset or leap second carrying the instant past either end); such a value
    // yields ticks no DateTimeOffset has, so it simply does not match.
    private static long? UtcTicks(Iso8601DateTime value)
    {
        if (value is not
            {
                Date: { Year: >= 1, Month: { } month, Day: { } day } date,
                Time: { Minute: { } minute, Second: { } second, Offset: { } offset } time,
            }
            || time.FractionalDigits is { Length: > MaxFractionalDigits })
        {
            return null;
        }

        int milliseconds = time.FractionalDigits is { } digits
            ? int.Parse(digits.PadRight(MaxFractionalDigits, '0'), NumberStyles.None, CultureInfo.InvariantCulture)
            : 0;
        long dayTicks = new DateOnly(date.Year, month, day).DayNumber * TimeSpan.TicksPerDay;
        long timeTicks = (time.Hour * TimeSpan.TicksPerHour)
            + (minute * TimeSpan.TicksPerMinute)
            + (second * TimeSpan.TicksPerSecond)
            + (milliseconds * TimeSpan.TicksPerMillisecond);
        return dayTicks + timeTicks - offset.Ticks;
    }
}
