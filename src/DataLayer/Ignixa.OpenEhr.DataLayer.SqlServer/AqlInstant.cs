// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>What a string operand is as a date-time.</summary>
/// <param name="IsDateTime">Whether it is a valid ISO 8601 date with a time, though not always an exact instant.</param>
/// <param name="Value">The exact instant SQL Server compares, at 100 ns, or null when the operand names none.</param>
/// <param name="Refusal">Why there is no <paramref name="Value"/>; it never holds the operand, which may be patient data.</param>
internal readonly record struct AqlInstant(bool IsDateTime, DateTimeOffset? Value, string? Refusal)
{
    private const int TickDigits = 7;

    /// <summary>
    /// Reads any openEHR ISO 8601 spelling of a complete instant: extended or compact, a dot or comma fraction, and a
    /// <c>Z</c>, <c>±hh</c>, <c>±hhmm</c> or <c>±hh:mm</c> offset. A leap second is the next second, as it is for a stored value.
    /// </summary>
    public static AqlInstant Read(string text)
    {
        if (!Iso8601DateTime.TryParse(text, out Iso8601DateTime value) || value.Time is not { } time)
        {
            return new(false, null, "A string compared with a DV_DATE_TIME is not a valid ISO 8601 date with a time: "
                + "a date has no instant to compare, and neither has a time of day; use a date-time with an offset.");
        }

        if (time is not { Second: not null, Offset: { } offset })
        {
            return Inexact("A string compared with a DV_DATE_TIME is not a complete instant: it needs a time with seconds and an offset such as Z or +01:00.");
        }

        // Zeros past the seventh digit name the same instant; any other digit there would be lost.
        if (time.FractionalDigits is { Length: > TickDigits } digits && digits.AsSpan(TickDigits).ContainsAnyExcept('0'))
        {
            return Inexact("A string compared with a DV_DATE_TIME exceeds SQL's fractional-second precision of 100 nanoseconds.");
        }

        try
        {
            return new(true, value.ToDateTimeOffset(offset), null);
        }
        catch (ArgumentOutOfRangeException)
        {
            return Inexact("A string compared with a DV_DATE_TIME names an instant outside the supported range.");
        }
    }

    private static AqlInstant Inexact(string refusal) => new(true, null, refusal);
}
