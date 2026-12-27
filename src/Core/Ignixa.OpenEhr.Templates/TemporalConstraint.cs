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
    private static readonly ConditionalWeakTable<CPrimitive, ComponentPattern> ComponentPatterns = new();

    internal static void PreparePattern(CPrimitive constraint)
    {
        if (constraint is CTemporal { Pattern: { } temporal })
        {
            ComponentPatterns.Add(constraint, ReadPattern(temporal, constraint, null));
        }
        else if (constraint is CDuration { Pattern: { } duration })
        {
            ComponentPatterns.Add(constraint, ReadPattern(duration, constraint, null));
        }
    }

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
        if (!TryRead(value, constraint, out var point))
        {
            return null;
        }

        var fraction = point.Time?.FractionalDigits.AsMemory() ?? default;
        return point with { BoundFraction = fraction[..fraction.Span.TrimEnd('0').Length] };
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
        name is "ISO8601_DATE" or "ISO8601_DATE_TIME" or "ISO8601_TIME"
            or "ISO8601_DURATION" or "ISO8601_TIMEZONE" or "ISO8601_TYPE";

    public static (string Code, string Message)? CheckNamed(string name, string value, Action<long> spendWork)
    {
        var valid = name switch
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

        if (temporal.Pattern is { } pattern && CheckPattern(pattern, temporal, point, onBoundParse) is { } failure)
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

    private static ComponentPattern GetPattern(string pattern, CPrimitive constraint, Action<string>? observe) =>
        ComponentPatterns.TryGetValue(constraint, out var prepared) ? prepared : ReadPattern(pattern, constraint, observe);

    private static ComponentPattern ReadPattern(string pattern, CPrimitive constraint, Action<string>? observe)
    {
        observe?.Invoke(pattern);
        if (pattern == "*")
        {
            return new ComponentPattern(true, 0, 0);
        }

        if (constraint is CDuration)
        {
            if (pattern.Length > "PYMWDTHMS".Length || !DurationPattern().IsMatch(pattern))
            {
                return new ComponentPattern(false, 0, 0);
            }

            var split = pattern.IndexOf('T', StringComparison.Ordinal);
            var date = split < 0 ? pattern.AsSpan() : pattern.AsSpan(0, split);
            var time = split < 0 ? ReadOnlySpan<char>.Empty : pattern.AsSpan(split);
            var allowed = Bit(date.Contains('Y'), 0) | Bit(date.Contains('M'), 1) | Bit(date.Contains('W'), 2)
                | Bit(date.Contains('D'), 3) | Bit(time.Contains('H'), 4) | Bit(time.Contains('M'), 5) | Bit(time.Contains('S'), 6);
            return new ComponentPattern(true, 0, 127 ^ allowed);
        }

        var maxLength = constraint switch
        {
            CTime => "HH:MM:SS".Length,
            CDateTime => "YYYY-MM-DDTHH:MM:SS".Length,
            _ => "YYYY-MM-DD".Length,
        };
        if (pattern.Length > maxLength)
        {
            return new ComponentPattern(false, 0, 0);
        }

        var parts = pattern.ToUpperInvariant().Split('T');
        var datePart = constraint is CTime ? null : parts[0];
        var timePart = constraint is CTime ? parts[0] : parts.Length == 2 ? parts[1] : null;
        if (parts.Length > (constraint is CDateTime ? 2 : 1)
            || (datePart is not null && !DatePattern().IsMatch(datePart))
            || (timePart is not null && !TimePattern().IsMatch(timePart)))
        {
            return new ComponentPattern(false, 0, 0);
        }

        int required = 0, forbidden = 0;
        AddComponents(datePart, '-', 0);
        AddComponents(timePart, ':', 3);
        return new ComponentPattern(true, required, forbidden);

        void AddComponents(string? part, char delimiter, int start)
        {
            var components = part?.Split(delimiter) ?? [];
            for (var i = 0; i < 3; i++)
            {
                switch (i < components.Length ? components[i] : "XX")
                {
                    case "??":
                        break;
                    case "XX":
                        forbidden |= 1 << (start + i);
                        break;
                    default:
                        required |= 1 << (start + i);
                        break;
                }
            }
        }
    }

    private static (string Code, string Message)? CheckPattern(
        string pattern, CTemporal constraint, Point point, Action<string>? observe)
    {
        var rule = GetPattern(pattern, constraint, observe);
        if (!rule.Supported)
        {
            return Unsupported("The OPT uses an unsupported ISO 8601 component pattern.");
        }

        var present = Bit(point.Date is not null, 0) | Bit(point.Date?.Month is not null, 1) | Bit(point.Date?.Day is not null, 2)
            | Bit(point.Time is not null, 3) | Bit(point.Time?.Minute is not null, 4) | Bit(point.Time?.Second is not null, 5);
        return rule.Matches(present) ? null : ("temporal", "The ISO 8601 value does not have the required component precision.");
    }

    private static int Bit(bool present, int position) => present ? 1 << position : 0;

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

            // Year 0000 is valid ISO 8601 (BASE valid_year is y >= 0), but the comparison measures from year 1.
            if (point.Date?.Year == 0 || bound.Date?.Year == 0)
            {
                return Unsupported("A temporal range cannot be compared for a date in year 0000.");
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

        if (constraint.Pattern is { } pattern)
        {
            var rule = GetPattern(pattern, constraint, onBoundParse);
            if (!rule.Supported)
            {
                return Unsupported("The OPT uses an unsupported ISO 8601 duration pattern.");
            }

            var present = Bit(duration.Years.HasValue, 0) | Bit(duration.Months.HasValue, 1) | Bit(duration.Weeks.HasValue, 2)
                | Bit(duration.Days.HasValue, 3) | Bit(duration.Hours.HasValue, 4) | Bit(duration.Minutes.HasValue, 5)
                | Bit(duration.Seconds.HasValue, 6);
            if (!rule.Matches(present))
            {
                return ("temporal", "The duration contains components prohibited by the OPT pattern.");
            }
        }

        return CheckDurationRange(duration, constraint, onBoundParse);
    }

    private static (string Code, string Message)? CheckDurationRange(
        Iso8601Duration duration, CDuration constraint, Action<string>? onBoundParse)
    {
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

    private sealed record ComponentPattern(bool Supported, int Required, int Forbidden)
    {
        public bool Matches(int present) => (present & Required) == Required && (present & Forbidden) == 0;
    }

    private sealed record PreparedBounds<T>(T? Lower, T? Upper) where T : struct
    {
        // Keep parsed state out of public record equality and never reuse it for a caller's modified copy.
        public static readonly ConditionalWeakTable<CPrimitive, PreparedBounds<T>> ByConstraint = new();
    }

    private readonly record struct Point(Iso8601Date? Date, Iso8601Time? Time)
    {
        public ReadOnlyMemory<char> BoundFraction { get; init; }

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
            spendWork(2 * TextWork.Units(fraction));
            return fraction.AsSpan().TrimEnd('0').SequenceCompareTo(other.BoundFraction.Span);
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
