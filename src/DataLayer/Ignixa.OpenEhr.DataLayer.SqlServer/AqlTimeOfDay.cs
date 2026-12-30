// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// A string read as a time of day: the stretch of 100 ns ticks it names, counted from midnight in UTC when it has an
/// offset and in its own unknown zone otherwise. A time without seconds names its whole minute or hour.
/// </summary>
internal readonly record struct AqlTimeOfDay(long Start, long Length, bool HasOffset)
{
    private const int TickDigits = 7;

    /// <summary>Reads any openEHR spelling; null for text that is no time, or that names more than 100 ns can hold.</summary>
    public static AqlTimeOfDay? Read(string text)
    {
        if (!Iso8601Time.TryParse(text, out Iso8601Time time))
        {
            return null;
        }

        string digits = time.FractionalDigits ?? string.Empty;
        if (digits.Length > TickDigits && digits.AsSpan(TickDigits).ContainsAnyExcept('0'))
        {
            return null;
        }

        long fraction = long.Parse(digits.PadRight(TickDigits, '0').AsSpan(0, TickDigits), NumberStyles.None, CultureInfo.InvariantCulture);

        // The offset is not wrapped into one day: 01:00+02:00 is 23:00Z of the day before, so it is before 10:00Z.
        long start = new TimeSpan(time.Hour, time.Minute ?? 0, time.Second ?? 0).Ticks + fraction - (time.Offset ?? TimeSpan.Zero).Ticks;
        long length = time.Second is not null ? 1 : time.Minute is not null ? TimeSpan.TicksPerMinute : TimeSpan.TicksPerHour;
        return new(start, length, time.Offset is not null);
    }
}
