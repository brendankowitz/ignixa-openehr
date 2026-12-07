// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// The lexical grammar of the openEHR ISO 8601 profile, plus the range checks the grammar cannot express.
/// Digits are ASCII-only ([0-9], never \d) and every pattern ends in \z so trailing newlines are rejected.
/// </summary>
internal static partial class Iso8601Patterns
{
    // Extended (YYYY, YYYY-MM, YYYY-MM-DD) or compact (YYYYMM, YYYYMMDD), as BASE 1.2.0 valid_iso8601_date allows (strict
    // ISO 8601 has no compact YYYYMM). m and d are shared names across the alternatives so one group holds the value in either form.
    private const string DateFragment =
        "(?<y>[0-9]{4})(?:-(?<m>[0-9]{2})(?:-(?<d>[0-9]{2}))?|(?<m>[0-9]{2})(?<d>[0-9]{2})?)?";

    // Extended (hh[:mm[:ss[.f+]]]) or basic (hh[mm[ss[.f+]]]), then an optional zone.
    private const string TimeFragment =
        "(?<h>[0-9]{2})(?::(?<n>[0-9]{2})(?::(?<s>[0-9]{2})(?<f>[.,][0-9]+)?)?"
        + "|(?<n>[0-9]{2})(?:(?<s>[0-9]{2})(?<f>[.,][0-9]+)?)?)?"
        + "(?<z>Z|[+-][0-9]{2}(?::?[0-9]{2})?)?";

    private const string DurationPattern =
        "^(?<neg>-)?P(?:(?<y>[0-9]+)Y)?(?:(?<mo>[0-9]+)M)?(?:(?<w>[0-9]+)W)?(?:(?<d>[0-9]+)D)?"
        + "(?:T(?:(?<h>[0-9]+)H)?(?:(?<mi>[0-9]+)M)?(?:(?<s>[0-9]+(?:[.,][0-9]+)?)S)?)?\\z";

    private static readonly TimeSpan MaxOffset = TimeSpan.FromHours(14);

    [GeneratedRegex("^" + DateFragment + "\\z", RegexOptions.CultureInvariant)]
    internal static partial Regex DateRegex();

    [GeneratedRegex("^" + TimeFragment + "\\z", RegexOptions.CultureInvariant)]
    internal static partial Regex TimeRegex();

    [GeneratedRegex("^" + DateFragment + "(?:T" + TimeFragment + ")?\\z", RegexOptions.CultureInvariant)]
    internal static partial Regex DateTimeRegex();

    [GeneratedRegex(DurationPattern, RegexOptions.CultureInvariant)]
    internal static partial Regex DurationRegex();

    internal static bool TryReadDate(Match match, out Iso8601Date date)
    {
        date = default;
        int year = ReadNumber(match.Groups["y"]);
        int? month = ReadOptionalNumber(match.Groups["m"]);
        int? day = ReadOptionalNumber(match.Groups["d"]);

        // BASE valid_year is y >= 0, so 0000 is a year (the four-digit pattern cannot go below it).
        if (month is < 1 or > 12 || day is < 1)
        {
            return false;
        }

        // A day is only ever captured together with its month.
        if (day.HasValue && day > DaysInMonth(year, month!.Value))
        {
            return false;
        }

        date = new Iso8601Date(year, month, day);
        return true;
    }

    internal static bool TryReadTime(Match match, out Iso8601Time time)
    {
        time = default;
        int hour = ReadNumber(match.Groups["h"]);
        int? minute = ReadOptionalNumber(match.Groups["n"]);
        int? second = ReadOptionalNumber(match.Groups["s"]);
        string? fraction = match.Groups["f"].Success ? match.Groups["f"].Value[1..] : null;

        // BASE 1.2.0 valid_iso8601_time: ss is 00 to 60 (a leap second); hh is 00 to 23, so 24:00:00 is rejected.
        if (hour > 23 || minute > 59 || second > 60)
        {
            return false;
        }

        TimeSpan? offset = null;
        if (match.Groups["z"].Success)
        {
            if (!TryReadOffset(match.Groups["z"].Value, out TimeSpan parsed))
            {
                return false;
            }

            offset = parsed;
        }

        time = new Iso8601Time(hour, minute, second, fraction, offset);
        return true;
    }

    internal static bool TryReadDateTime(Match match, out Iso8601DateTime dateTime)
    {
        dateTime = default;
        if (!TryReadDate(match, out Iso8601Date date))
        {
            return false;
        }

        if (!match.Groups["h"].Success)
        {
            dateTime = new Iso8601DateTime(date, null);
            return true;
        }

        if (date.Day is null || IsMixedForm(match) || !TryReadTime(match, out Iso8601Time time))
        {
            return false;
        }

        dateTime = new Iso8601DateTime(date, time);
        return true;
    }

    internal static bool TryReadDuration(Match match, out Iso8601Duration duration)
    {
        duration = default;
        Group seconds = match.Groups["s"];
        Group[] dateParts = [match.Groups["y"], match.Groups["mo"], match.Groups["w"], match.Groups["d"]];
        Group[] timeParts = [match.Groups["h"], match.Groups["mi"], seconds];

        bool hasDatePart = dateParts.Any(g => g.Success);
        bool hasTimePart = timeParts.Any(g => g.Success);
        bool hasTimeDesignator = match.Value.Contains('T', StringComparison.Ordinal);
        if (!(hasDatePart || hasTimePart) || (hasTimeDesignator && !hasTimePart))
        {
            return false;
        }

        if (!TryReadOptionalInt(match.Groups["y"], out int? years)
            || !TryReadOptionalInt(match.Groups["mo"], out int? months)
            || !TryReadOptionalInt(match.Groups["w"], out int? weeks)
            || !TryReadOptionalInt(match.Groups["d"], out int? days)
            || !TryReadOptionalInt(match.Groups["h"], out int? hours)
            || !TryReadOptionalInt(match.Groups["mi"], out int? minutes)
            || !TryReadOptionalDecimal(seconds, out decimal? secondsValue))
        {
            return false;
        }

        duration = new Iso8601Duration(
            match.Groups["neg"].Success, years, months, weeks, days, hours, minutes, secondsValue);
        return true;
    }

    // Proleptic Gregorian, so year 0000 (which DateTime.DaysInMonth rejects) is a leap year like every multiple of 400.
    private static int DaysInMonth(int year, int month) => month switch
    {
        2 => year % 4 == 0 && (year % 100 != 0 || year % 400 == 0) ? 29 : 28,
        4 or 6 or 9 or 11 => 30,
        _ => 31,
    };

    // A date and time of mixed form (for example 20200101T10:30) is not ISO 8601. Hour-only times have no form of their own.
    private static bool IsMixedForm(Match match)
    {
        Group minute = match.Groups["n"];
        if (!minute.Success)
        {
            return false;
        }

        bool basicDate = match.Groups["m"].Index == match.Groups["y"].Index + 4;
        bool extendedTime = match.Value[minute.Index - 1] == ':';
        return basicDate == extendedTime;
    }

    private static bool TryReadOffset(string zone, out TimeSpan offset)
    {
        offset = TimeSpan.Zero;
        if (zone == "Z")
        {
            return true;
        }

        int hours = int.Parse(zone.AsSpan(1, 2), NumberStyles.None, CultureInfo.InvariantCulture);
        int minutes = zone.Length > 3 ? int.Parse(zone.AsSpan(zone.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture) : 0;
        var magnitude = new TimeSpan(hours, minutes, 0);
        if (minutes > 59 || magnitude > MaxOffset)
        {
            return false;
        }

        offset = zone[0] == '-' ? -magnitude : magnitude;
        return true;
    }

    // The patterns admit only ASCII digits and at most four of them, so these cannot overflow.
    private static int ReadNumber(Group group) =>
        int.Parse(group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);

    private static int? ReadOptionalNumber(Group group) => group.Success ? ReadNumber(group) : null;

    // Duration components are unbounded digit runs, so overflow is a real rejection path.
    private static bool TryReadOptionalInt(Group group, out int? value)
    {
        value = null;
        if (!group.Success)
        {
            return true;
        }

        if (!int.TryParse(group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
        {
            return false;
        }

        value = number;
        return true;
    }

    // decimal.TryParse silently rounds past 28 decimals (a tiny nonzero fraction would become zero), so a value is
    // accepted only if the parsed decimal and the written digits are numerically equal once redundant leading and
    // trailing zeros are ignored. Excess trailing zeros alone are exact, so they must not cause a rejection.
    private static bool TryReadOptionalDecimal(Group group, out decimal? value)
    {
        value = null;
        if (!group.Success)
        {
            return true;
        }

        string text = group.Value.Replace(',', '.');
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal number)
            || Canonical(number.ToString(CultureInfo.InvariantCulture)) != Canonical(text))
        {
            return false;
        }

        value = number;
        return true;
    }

    // Digits only, '.' as the separator: drops leading integer zeros and trailing fractional zeros ("007.50" -> "7.5").
    private static string Canonical(string number)
    {
        int dot = number.IndexOf('.', StringComparison.Ordinal);
        string integer = (dot < 0 ? number : number[..dot]).TrimStart('0');
        string fraction = dot < 0 ? string.Empty : number[(dot + 1)..].TrimEnd('0');
        return (integer.Length == 0 ? "0" : integer) + (fraction.Length == 0 ? string.Empty : "." + fraction);
    }
}
