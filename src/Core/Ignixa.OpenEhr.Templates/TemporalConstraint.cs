// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Templates;

internal static partial class TemporalConstraint
{
    internal static void PrepareRange(CPrimitive constraint)
    {
        switch (constraint)
        {
            case CTemporal { Range: { } range } temporal:
                PreparedBounds<Point>.ByConstraint.Add(constraint, new PreparedBounds<Point>(
                    ReadPoint(range.Lower, temporal), ReadPoint(range.Upper, temporal)));
                break;
            case CDuration { Range: { } range }:
                PreparedBounds<Iso8601Duration>.ByConstraint.Add(constraint, new PreparedBounds<Iso8601Duration>(
                    ReadDuration(range.Lower), ReadDuration(range.Upper)));
                break;
        }
    }

    internal static bool HasPreparedRange(CPrimitive constraint) => constraint is CDuration
        ? GetPreparedRange<Iso8601Duration>(constraint) is not null
        : GetPreparedRange<Point>(constraint) is not null;

    private static PreparedBounds<T>? GetPreparedRange<T>(CPrimitive constraint) where T : struct =>
        PreparedBounds<T>.ByConstraint.TryGetValue(constraint, out var bounds) ? bounds : null;

    private static Point? ReadPoint(string? value, CTemporal constraint, Action<string>? onBoundParse = null)
    {
        if (value is null)
        {
            return null;
        }

        onBoundParse?.Invoke(value);
        return TryRead(value, constraint, out var point) ? point : null;
    }

    private static Iso8601Duration? ReadDuration(string? value, Action<string>? onBoundParse = null)
    {
        if (value is null)
        {
            return null;
        }

        onBoundParse?.Invoke(value);
        return Iso8601Duration.TryParse(value, out var duration) ? duration : null;
    }

    public static bool IsNamedType(string name) =>
        name.ToUpperInvariant() is "ISO8601_DATE" or "ISO8601_DATE_TIME" or "ISO8601_TIME"
            or "ISO8601_DURATION" or "ISO8601_TIMEZONE" or "ISO8601_TYPE";

    public static (string Code, string Message)? CheckNamed(string name, string value, Action<long> spendWork)
    {
        var valid = name.ToUpperInvariant() switch
        {
            "ISO8601_DATE" => Read(static text => Iso8601Date.TryParse(text, out _)),
            "ISO8601_DATE_TIME" => Read(static text => Iso8601DateTime.TryParse(text, out _)),
            "ISO8601_TIME" => Read(static text => Iso8601Time.TryParse(text, out _)),
            "ISO8601_DURATION" => Read(static text => Iso8601Duration.TryParse(text, out _)),
            "ISO8601_TIMEZONE" => Read(IsTimezone),
            _ => Read(static text => Iso8601Date.TryParse(text, out _))
                || Read(static text => Iso8601DateTime.TryParse(text, out _))
                || Read(static text => Iso8601Time.TryParse(text, out _))
                || Read(static text => Iso8601Duration.TryParse(text, out _)) || Read(IsTimezone),
        };
        return valid ? null : InvalidLexical();

        bool Read(Func<string, bool> read)
        {
            spendWork(TextWork.Units(value));
            return read(value);
        }
    }

    public static (string Code, string Message)? Check(
        string value, CPrimitive constraint, Action<long> spendWork, Action<string>? onBoundParse = null)
    {
        spendWork(TextWork.Units(value));
        if (constraint is CDuration duration)
        {
            return CheckDuration(value, duration, onBoundParse);
        }

        var temporal = (CTemporal)constraint;
        if (!TryRead(value, temporal, out var point))
        {
            return InvalidLexical();
        }

        var hasZone = point.Time?.Offset is not null;
        if ((temporal.TimezoneValidity == TimezoneValidity.Mandatory && !hasZone)
            || (temporal.TimezoneValidity == TimezoneValidity.Prohibited && hasZone))
        {
            return ("temporal", "The ISO 8601 value does not satisfy the timezone constraint.");
        }

        if (temporal.Pattern is { } pattern && CheckPattern(pattern, temporal, point) is { } failure)
        {
            return failure;
        }

        return CheckRange(point, temporal, spendWork, onBoundParse);
    }

    private static bool IsTimezone(string value) =>
        value.Length != 0 && (value[0] is '+' or '-' or 'Z') && Iso8601Time.TryParse("00" + value, out var time) && time.Offset.HasValue;

    private static bool TryRead(string value, CTemporal constraint, out Point point)
    {
        point = default;
        switch (constraint)
        {
            case CDate when Iso8601Date.TryParse(value, out var date):
                point = new Point(date, null);
                return true;
            case CDateTime when Iso8601DateTime.TryParse(value, out var dateTime):
                point = new Point(dateTime.Date, dateTime.Time);
                return true;
            case CTime when Iso8601Time.TryParse(value, out var time):
                point = new Point(null, time);
                return true;
            default:
                return false;
        }
    }

    private static (string Code, string Message)? CheckPattern(string pattern, CTemporal constraint, Point point)
    {
        if (pattern == "*")
        {
            return null;
        }

        var parts = pattern.ToUpperInvariant().Split('T');
        var datePart = constraint is CTime ? null : parts[0];
        var timePart = constraint is CTime ? parts[0] : parts.Length == 2 ? parts[1] : null;
        if (parts.Length > (constraint is CDateTime ? 2 : 1)
            || (datePart is not null && !DatePattern().IsMatch(datePart))
            || (timePart is not null && !TimePattern().IsMatch(timePart)))
        {
            return Unsupported("The OPT uses an unsupported ISO 8601 component pattern.");
        }

        bool[] datePresent = [point.Date is not null, point.Date?.Month is not null, point.Date?.Day is not null];
        bool[] timePresent = [point.Time is not null, point.Time?.Minute is not null, point.Time?.Second is not null];
        if (!ComponentsMatch(datePart, '-', datePresent) || !ComponentsMatch(timePart, ':', timePresent))
        {
            return ("temporal", "The ISO 8601 value does not have the required component precision.");
        }

        return null;
    }

    private static bool ComponentsMatch(string? pattern, char delimiter, bool[] present)
    {
        var components = pattern?.Split(delimiter) ?? [];
        for (var i = 0; i < present.Length; i++)
        {
            var component = i < components.Length ? components[i] : "XX";
            if (component != "??" && present[i] == (component == "XX"))
            {
                return false;
            }
        }

        return true;
    }

    private static (string Code, string Message)? CheckRange(
        Point point, CTemporal constraint, Action<long> spendWork, Action<string>? onBoundParse)
    {
        if (constraint.Range is not { } range)
        {
            return null;
        }

        var prepared = GetPreparedRange<Point>(constraint);
        var lowerFailure = CheckBound(range.Lower, range.LowerIncluded, lower: true);
        if (lowerFailure is not null && (constraint is not CTime || lowerFailure.Value.Code == "unsupported-constraint"))
        {
            return lowerFailure;
        }

        var upperFailure = CheckBound(range.Upper, range.UpperIncluded, lower: false);
        return upperFailure?.Code == "unsupported-constraint" ? upperFailure : lowerFailure ?? upperFailure;

        (string Code, string Message)? CheckBound(string? lexical, bool included, bool lower)
        {
            if (lexical is null)
            {
                return null;
            }

            var parsed = prepared is null
                ? ReadPoint(lexical, constraint, onBoundParse)
                : lower ? prepared.Lower : prepared.Upper;
            if (parsed is not { } bound)
            {
                return Unsupported("The OPT has an invalid ISO 8601 range bound.");
            }

            if ((point.Time?.Offset is null) != (bound.Time?.Offset is null))
            {
                return Unsupported("A temporal range cannot be compared between zoned and unzoned times.");
            }

            if (constraint is CTime && (point.CrossesMidnight || bound.CrossesMidnight))
            {
                return Unsupported("A time-only range cannot be compared when offset normalization crosses midnight.");
            }

            var comparison = point.CompareTo(bound, spendWork);
            return (lower ? comparison > 0 : comparison < 0) || (comparison == 0 && included)
                ? null : ("temporal", "The ISO 8601 value is outside the required range.");
        }
    }

    private static (string Code, string Message)? CheckDuration(
        string value, CDuration constraint, Action<string>? onBoundParse)
    {
        if (!Iso8601Duration.TryParse(value, out var duration))
        {
            return InvalidLexical();
        }

        if (constraint.Pattern is { } pattern && pattern != "*")
        {
            if (!DurationPattern().IsMatch(pattern))
            {
                return Unsupported("The OPT uses an unsupported ISO 8601 duration pattern.");
            }

            var split = pattern.IndexOf('T', StringComparison.Ordinal);
            var allowedDate = split < 0 ? pattern.AsSpan() : pattern.AsSpan(0, split);
            var allowedTime = split < 0 ? ReadOnlySpan<char>.Empty : pattern.AsSpan(split);
            if ((duration.Years.HasValue && !allowedDate.Contains('Y'))
                || (duration.Months.HasValue && !allowedDate.Contains('M'))
                || (duration.Weeks.HasValue && !allowedDate.Contains('W'))
                || (duration.Days.HasValue && !allowedDate.Contains('D'))
                || (duration.Hours.HasValue && !allowedTime.Contains('H'))
                || (duration.Minutes.HasValue && !allowedTime.Contains('M'))
                || (duration.Seconds.HasValue && !allowedTime.Contains('S')))
            {
                return ("temporal", "The duration contains components prohibited by the OPT pattern.");
            }
        }

        var seconds = NominalSeconds(duration);
        var prepared = GetPreparedRange<Iso8601Duration>(constraint);
        return CheckBound(constraint.Range?.Lower, constraint.Range?.LowerIncluded is true, lower: true)
            ?? CheckBound(constraint.Range?.Upper, constraint.Range?.UpperIncluded is true, lower: false);

        (string Code, string Message)? CheckBound(string? lexical, bool included, bool lower)
        {
            if (lexical is null)
            {
                return null;
            }

            var parsed = prepared is null
                ? ReadDuration(lexical, onBoundParse)
                : lower ? prepared.Lower : prepared.Upper;
            if (parsed is not { } bound)
            {
                return Unsupported("The OPT has an invalid ISO 8601 duration range bound.");
            }

            var comparison = seconds.CompareTo(NominalSeconds(bound));
            return (lower ? comparison > 0 : comparison < 0) || (comparison == 0 && included)
                ? null : ("temporal", "The duration is outside the required range.");
        }
    }

    private static (BigInteger Whole, decimal Fraction) NominalSeconds(Iso8601Duration duration)
    {
        // openEHR duration magnitude uses nominal years and months, not calendar-relative arithmetic.
        // Keep whole and fractional seconds separate: adding components can overflow or round a decimal.
        var days = duration.Years.GetValueOrDefault() * 365.24m + duration.Months.GetValueOrDefault() * 30.42m
            + duration.Weeks.GetValueOrDefault() * 7m + duration.Days.GetValueOrDefault();
        var seconds = duration.Seconds.GetValueOrDefault();
        var wholeSeconds = decimal.Truncate(seconds);
        var whole = new BigInteger(days * 86400 + duration.Hours.GetValueOrDefault() * 3600m
            + duration.Minutes.GetValueOrDefault() * 60m) + new BigInteger(wholeSeconds);
        var fraction = seconds - wholeSeconds;
        return duration.IsNegative ? (-whole, -fraction) : (whole, fraction);
    }

    private static (string Code, string Message) InvalidLexical() => ("temporal", "The value is not valid ISO 8601 text.");

    private static (string Code, string Message) Unsupported(string message) => ("unsupported-constraint", message);

    [GeneratedRegex(@"\AYYYY(?:-(?:MM|\?\?|XX)(?:-(?:DD|\?\?|XX))?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"\A(?:HH|\?\?|XX)(?::(?:MM|\?\?|XX)(?::(?:SS|\?\?|XX))?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();

    [GeneratedRegex(@"\APY?M?W?D?(?:TH?M?S?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DurationPattern();

    private sealed record PreparedBounds<T>(T? Lower, T? Upper) where T : struct
    {
        // Keep parsed state out of public record equality and never reuse it for a caller's modified copy.
        public static readonly ConditionalWeakTable<CPrimitive, PreparedBounds<T>> ByConstraint = new();
    }

    private readonly record struct Point(Iso8601Date? Date, Iso8601Time? Time)
    {
        // Use the containing minute so 23:59:60Z stays on the same day as 23:59:59Z.
        public bool CrossesMidnight =>
            WholeSeconds - (Time?.Second ?? 0) is < 0 or >= (long)TimeSpan.SecondsPerDay;

        public int CompareTo(Point other, Action<long> spendWork)
        {
            var comparison = WholeSeconds.CompareTo(other.WholeSeconds);
            if (comparison != 0)
            {
                return comparison;
            }

            // Nominal seconds place :60 at the same boundary as the following :00.
            comparison = (other.Time?.Second == 60).CompareTo(Time?.Second == 60);
            if (comparison != 0)
            {
                return comparison;
            }

            var fraction = Time?.FractionalDigits;
            var otherFraction = other.Time?.FractionalDigits;
            spendWork(2 * (TextWork.Units(fraction) + TextWork.Units(otherFraction)));
            return fraction.AsSpan().TrimEnd('0').SequenceCompareTo(otherFraction.AsSpan().TrimEnd('0'));
        }

        private long WholeSeconds
        {
            get
            {
                var dateTicks = Date is { } date ? new DateTime(date.Year, date.Month ?? 1, date.Day ?? 1).Ticks : 0;
                var offset = Time?.Offset?.Ticks ?? 0;
                return (dateTicks - offset) / TimeSpan.TicksPerSecond + (Time?.Hour ?? 0) * 3600
                    + (Time?.Minute ?? 0) * 60 + (Time?.Second ?? 0);
            }
        }
    }
}
