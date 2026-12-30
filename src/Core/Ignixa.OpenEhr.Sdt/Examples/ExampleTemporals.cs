// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// The example dates, times and date times: the frozen clock in UTC, written to the components the template's pattern
/// allows (required and optional components are written, forbidden ones and everything finer are left out, fractional
/// seconds never), with <c>Z</c> where a zone is mandatory or a date time has a time, and moved into the template's range
/// when the clock lies outside it (an exclusive end moves one unit of the finest written component inward); a value so
/// chosen is returned only when the template validator admits it, else the candidates below are checked. A time and
/// its range bounds are compared as times of day on one fixed date, the bounds normalized to UTC; a bound whose
/// normalization crosses midnight is not compared (the template validator does not compare it either). A pattern this
/// cannot read refuses <c>unsatisfiable-constraint</c>. When no value of the written components is known to lie in the
/// range (none does, a step leaves the representable range, or a bound is finer than this compares: more fractional
/// digits than a <see cref="DateTime"/> tick, or a leap second), the clock's value, each inclusive bound as written and a
/// value just inside each exclusive bound (one fractional digit finer) are checked by the template validator, and when
/// none passes the refusal is <c>unsatisfiable-constraint</c> only where its own comparison shows the bounds admit
/// nothing between them, else <c>missing-evidence</c>; a bound longer than any this reads is refused
/// <c>missing-evidence</c> unscanned. A template default (template-level,
/// else the constraint's assumed value) is taken only where the template validator admits it against the constraint, or,
/// for an unconstrained value, reads it as ISO 8601 text of the type; otherwise the value is chosen as above.
/// </summary>
internal static class ExampleTemporals
{
    // The date every time of day is placed on, candidate and bounds alike, so that only their times are compared.
    private static readonly DateTime TimeBasis = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private const int Year = 0;
    private const int Month = 1;
    private const int Day = 2;
    private const int Hour = 3;
    private const int Minute = 4;
    private const int Second = 5;

    // The longest component patterns of a date and of a time; a date time joins them with T.
    private const string DatePattern = "YYYY-MM-DD";
    private const string TimePattern = "HH:MM:SS";

    // At least the longest range bound Bound can read; a longer one is unreadable.
    private const int MaxBoundLength = 64;

    /// <summary>
    /// Returns the example value of a <c>DV_DATE</c>, <c>DV_TIME</c> or <c>DV_DATE_TIME</c> for <paramref name="constraint"/>
    /// at <paramref name="now"/>: <paramref name="preset"/> (the web template input's default: a template-level default, or
    /// else the assumed value) when admitted, then the constraint's own assumed value when that is another and admitted.
    /// </summary>
    public static string Point(string rmType, CTemporal? constraint, string? preset, DateTime now, SdtLedger ledger)
    {
        if (preset is { Length: > 0 } && Admits(rmType, constraint, preset, ledger))
        {
            return preset;
        }

        // The input's default is the assumed value itself (the same instance) unless a template-level default replaced it.
        if (constraint?.AssumedValue is { Length: > 0 } assumed && !ReferenceEquals(assumed, preset) && Admits(constraint, assumed, ledger))
        {
            return assumed;
        }

        (int first, int last) = rmType switch
        {
            "DV_DATE" => (Year, Day),
            "DV_TIME" => (Hour, Second),
            _ => (Year, Second),
        };
        bool[] written = Components(constraint?.Pattern, rmType, first, last);

        // Bound reads no bound longer than a date time with seven fractional digits and an offset (33 characters); the OPT
        // parser admits any number of fractional digits, so a longer bound is refused before it is scanned or copied. Unread,
        // it shows nothing about the range, so the refusal claims no emptiness.
        if (constraint?.Range is { } bounds && (bounds.Lower?.Length > MaxBoundLength || bounds.Upper?.Length > MaxBoundLength))
        {
            throw ExampleIssueCodes.Refuse(ExampleIssueCodes.MissingEvidence);
        }

        bool zoned = Zoned(rmType, constraint, written);
        string text = Format(now, written, zoned);
        if (constraint?.Range is not { } range)
        {
            return text;
        }

        DateTime? lower = Bound(range.Lower, rmType);
        DateTime? upper = Bound(range.Upper, rmType);

        // A bound finer than a DateTime tick (or a leap second) is beyond what this compares: only the validator decides.
        if ((range.Lower is null || lower is not null) && (range.Upper is null || upper is not null))
        {
            DateTime? candidate = Truncate(now, written);
            if (!Within(candidate.Value, lower, range.LowerIncluded, upper, range.UpperIncluded))
            {
                candidate = lower is { } start && candidate < start ? Truncate(start, written) : Truncate(upper ?? candidate.Value, written);
                if (!Within(candidate.Value, lower, range.LowerIncluded, upper, range.UpperIncluded))
                {
                    candidate = lower is { } from && candidate <= from ? Step(candidate.Value, written, 1) : Step(candidate.Value, written, -1);
                }
            }

            // The coarse comparison only proposes the value: the validator's charged check decides it (M1-F86). A range it does
            // not compare (one zoned and one unzoned bound) admits nothing, and the candidates below are tried instead.
            if (candidate is { } chosen && Within(chosen, lower, range.LowerIncluded, upper, range.UpperIncluded)
                && Format(chosen, written, zoned) is var proposed && Admits(constraint, proposed, ledger))
            {
                return proposed;
            }
        }

        // No value of the written components is known to lie in the range, which may still admit a finer one: each
        // inclusive end as written, then a value just inside each exclusive end, goes to the validator, and the range is
        // refused as empty only where the validator's own comparison proves it (Checked).
        return Checked(constraint, range,
            [text, range.LowerIncluded ? range.Lower : null, range.UpperIncluded ? range.Upper : null,
                range.LowerIncluded ? null : JustAbove(range.Lower), range.UpperIncluded ? null : JustBelow(range.Upper)],
            ledger);
    }

    /// <summary>
    /// <paramref name="bound"/> with one more fractional digit, 1: the nearest value above it one digit finer than it is
    /// written (<c>23:59:59</c> is <c>23:59:59.1</c>), its zone kept; <see langword="null"/> when it is absent or writes no
    /// seconds, as a pattern of coarser components admits no fraction.
    /// </summary>
    private static string? JustAbove(string? bound) =>
        bound is not null && Seconds(bound) is { } fraction
            ? string.Concat(bound.AsSpan(0, fraction.End), fraction.Start == fraction.End ? ".1" : "1", bound.AsSpan(fraction.End))
            : null;

    /// <summary>
    /// <paramref name="bound"/> with its last nonzero fractional digit lowered by one and a 9 after it: a value below it
    /// and above anything one digit coarser (<c>10:00:00.7</c> is <c>10:00:00.69</c>), its zone kept;
    /// <see langword="null"/> when it is absent, writes no seconds or has no nonzero fraction (a whole second's step
    /// inward is taken above).
    /// </summary>
    private static string? JustBelow(string? bound)
    {
        if (bound is null || Seconds(bound) is not { } fraction)
        {
            return null;
        }

        int last = bound.AsSpan(fraction.Start, fraction.End - fraction.Start).LastIndexOfAnyExcept('0');
        if (last < 0)
        {
            return null;
        }

        int digit = fraction.Start + last;
        return bound[..digit] + (char)(bound[digit] - 1) + "9" + bound[fraction.End..];
    }

    /// <summary>
    /// Where the fractional digits of an extended-format bound's seconds start and end (equal, after the seconds, when it
    /// has none), after the date and <c>T</c> of a date time; <see langword="null"/> when it writes no seconds.
    /// </summary>
    private static (int Start, int End)? Seconds(string bound)
    {
        int time = bound.IndexOf('T', StringComparison.Ordinal) + 1;
        int seconds = time + "HH:MM:".Length;
        if (bound.Length < seconds + 2 || bound[time + 2] != ':' || bound[seconds - 1] != ':'
            || !char.IsAsciiDigit(bound[seconds]) || !char.IsAsciiDigit(bound[seconds + 1]))
        {
            return null;
        }

        int start = seconds + 2;
        if (start == bound.Length || bound[start] is not ('.' or ','))
        {
            return (start, start);
        }

        int end = start + 1;
        while (end < bound.Length && char.IsAsciiDigit(bound[end]))
        {
            end++;
        }

        return (start + 1, end);
    }

    /// <summary>
    /// Returns the example duration: the first of a fixed list of candidates, built from the constraint in this order,
    /// that the template validator's check admits (each check charged): the assumed value; each inclusive range end; the
    /// value one step of the finest unit the pattern allows inside each exclusive end; each end re-expressed in that unit
    /// (rounded inward, so <c>PT1H</c> is <c>PT60M</c> under <c>PTM</c>); zero in that unit. A <c>C_DURATION</c> has no
    /// list. At most eight candidates are checked, so this is no solver: when none passes, the refusal is
    /// <c>missing-evidence</c>, unless the template validator's own comparison shows the range's ends admit no value between
    /// them (<c>unsatisfiable-constraint</c>), as for a pattern this cannot read. An unconstrained duration is zero seconds.
    /// </summary>
    public static string Duration(CDuration? constraint, SdtLedger ledger)
    {
        if (constraint is null)
        {
            return "PT0S";
        }

        if (constraint.AssumedValue is { Length: > 0 } assumed && Admits(constraint, assumed, ledger))
        {
            return assumed;
        }

        return Checked(constraint, constraint.Range, DurationCandidates(constraint, ledger), ledger);
    }

    /// <summary>
    /// The first of <paramref name="candidates"/> the template validator's check admits, each check charged. A range the
    /// validator's own comparison shows admits nothing (<see cref="AdmitsNothing"/>) refuses
    /// <c>unsatisfiable-constraint</c>; when no candidate passes otherwise, the refusal is <c>missing-evidence</c>, since a
    /// fixed list is no solver and shows nothing about the values it leaves out.
    /// </summary>
    private static string Checked(CPrimitive constraint, Iso8601Interval? range, IEnumerable<string?> candidates, SdtLedger ledger)
    {
        if (range is not null && AdmitsNothing(constraint, range, ledger))
        {
            throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
        }

        foreach (string? candidate in candidates)
        {
            if (candidate is not null && Admits(constraint, candidate, ledger))
            {
                return candidate;
            }
        }

        throw ExampleIssueCodes.Refuse(ExampleIssueCodes.MissingEvidence);
    }

    /// <summary>
    /// Whether the template validator's own comparison shows that no value lies between the range's ends: the upper end,
    /// read as a value of the type, fails a range of the lower end alone, included only when both ends are, so it lies
    /// below the lower end or equals it with an end excluded. Nothing is folded: the validator compares fractional
    /// seconds exactly. Any other outcome (an end it does not read, zoned against unzoned, a time crossing midnight, a
    /// missing end) shows nothing. Each check, and each end it reads, is charged.
    /// </summary>
    private static bool AdmitsNothing(CPrimitive constraint, Iso8601Interval range, SdtLedger ledger)
    {
        if (range is not { Lower: { } lower, Upper: { } upper })
        {
            return false;
        }

        var lowerOnly = new Iso8601Interval(lower, range.LowerIncluded && range.UpperIncluded, null, false);
        (CPrimitive Unconstrained, CPrimitive Bounded) synthetic = constraint switch
        {
            CDuration => (new CDuration(null, null, null), new CDuration(null, lowerOnly, null)),
            CDate => (new CDate(null, null, null, null), new CDate(null, null, lowerOnly, null)),
            CTime => (new CTime(null, null, null, null), new CTime(null, null, lowerOnly, null)),
            _ => (new CDateTime(null, null, null, null), new CDateTime(null, null, lowerOnly, null)),
        };

        // The upper end is first read with no constraint, so a later failure is the range comparison, not its lexical form.
        return Check(upper, synthetic.Unconstrained, ledger, ChargeRead) is null
            && Check(upper, synthetic.Bounded, ledger, ChargeRead)?.Code == "temporal";

        void ChargeRead(string text) => ledger.ChargeWork(SdtLedger.ScanUnits(text.Length));
    }

    /// <summary>
    /// The template validator's check of <paramref name="value"/> against <paramref name="constraint"/>, its work charged
    /// to the ledger. The validator reads a year-0000 date (proleptic Gregorian) but throws when it places one on a
    /// <see cref="DateTime"/> to compare it with a range bound; such a check decides nothing, so it is reported as
    /// unsupported: the candidate is not admitted and nothing is proven, rather than the example throwing.
    /// </summary>
    private static (string Code, string Message)? Check(string value, CPrimitive constraint, SdtLedger ledger, Action<string>? onBoundRead = null)
    {
        try
        {
            return TemporalConstraint.Check(value, constraint, units => ledger.ChargeWork(units), onBoundRead);
        }
        catch (ArgumentOutOfRangeException)
        {
            return ("unsupported-constraint", "The template validator cannot compare this value with the range.");
        }
    }

    /// <summary>
    /// The candidates after the assumed value, without repeats. Each range end is read once, charged by its length (the
    /// OPT parser admits any number of digits). The ends are folded into nominal seconds only to derive candidates, never
    /// to decide that the range is empty: a decimal cannot tell apart ends that differ beyond its precision.
    /// </summary>
    private static List<string> DurationCandidates(CDuration constraint, SdtLedger ledger)
    {
        (char unit, decimal step) = FinestDurationUnit(constraint.Pattern);
        Iso8601Interval? range = constraint.Range;
        decimal? lower = NominalSeconds(range?.Lower, ledger);
        decimal? upper = NominalSeconds(range?.Upper, ledger);
        var candidates = new List<string>(8);
        Add(range is { LowerIncluded: true } ? range.Lower : null);
        Add(range is { UpperIncluded: true } ? range.Upper : null);
        Add(range is { LowerIncluded: false } && lower is { } excludedLow ? InUnit(Above(decimal.Floor(excludedLow / step))) : null);
        Add(range is { UpperIncluded: false } && upper is { } excludedHigh ? InUnit(Below(decimal.Ceiling(excludedHigh / step))) : null);
        Add(lower is { } from ? InUnit(decimal.Ceiling(from / step)) : null);
        Add(upper is { } to ? InUnit(decimal.Floor(to / step)) : null);
        Add(InUnit(0));
        return candidates;

        void Add(string? candidate)
        {
            if (candidate is not null && !candidates.Contains(candidate, StringComparer.Ordinal))
            {
                candidates.Add(candidate);
            }
        }

        // One whole unit inside an exclusive end; none where that passes decimal's range (a step is at least a second, so
        // only the step itself can) or, below, falls under zero.
        static decimal? Above(decimal count) => count < decimal.MaxValue ? count + 1 : null;

        static decimal? Below(decimal count) => count >= 1 ? count - 1 : null;

        // A duration has no negative components here: a count below zero is no candidate.
        string? InUnit(decimal? count) =>
            count is not { } value || value < 0 ? null
            : unit is 'H' or 'm' or 'S' ? string.Create(CultureInfo.InvariantCulture, $"PT{value}{char.ToUpperInvariant(unit)}")
            : string.Create(CultureInfo.InvariantCulture, $"P{value}{unit}");
    }

    /// <summary>
    /// The finest unit the pattern allows (<c>S</c>, minutes <c>m</c>, <c>H</c>, <c>D</c>, <c>W</c>, months <c>M</c>, <c>Y</c>)
    /// with its nominal length in seconds, as the template validator compares durations; a pattern this cannot read is
    /// <c>unsatisfiable-constraint</c>.
    /// </summary>
    private static (char Unit, decimal Seconds) FinestDurationUnit(string? pattern)
    {
        pattern ??= "PYMWDTHMS";
        if (pattern.Length > "PYMWDTHMS".Length || !pattern.StartsWith('P', StringComparison.Ordinal))
        {
            throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
        }

        int split = pattern.IndexOf('T', StringComparison.Ordinal);
        string date = split < 0 ? pattern : pattern[..split];
        string time = split < 0 ? string.Empty : pattern[split..];
        return time.Contains('S', StringComparison.Ordinal) ? ('S', 1m)
            : time.Contains('M', StringComparison.Ordinal) ? ('m', 60m)
            : time.Contains('H', StringComparison.Ordinal) ? ('H', 3_600m)
            : date.Contains('D', StringComparison.Ordinal) ? ('D', 86_400m)
            : date.Contains('W', StringComparison.Ordinal) ? ('W', 7m * 86_400m)
            : date.Contains('M', StringComparison.Ordinal) ? ('M', 30.42m * 86_400m)
            : date.Contains('Y', StringComparison.Ordinal) ? ('Y', 365.24m * 86_400m)
            : throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
    }

    /// <summary>
    /// The nominal length in seconds of a range end (years of 365.24 days and months of 30.42, as the template validator
    /// compares them), read once and charged by its length; <see langword="null"/> when absent, not a duration, or past
    /// <see cref="decimal"/>'s range.
    /// </summary>
    private static decimal? NominalSeconds(string? bound, SdtLedger ledger)
    {
        if (bound is null)
        {
            return null;
        }

        ledger.ChargeWork(SdtLedger.ScanUnits(bound.Length));
        if (!Iso8601Duration.TryParse(bound, out Iso8601Duration duration))
        {
            return null;
        }

        decimal days = (duration.Years.GetValueOrDefault() * 365.24m) + (duration.Months.GetValueOrDefault() * 30.42m)
            + (duration.Weeks.GetValueOrDefault() * 7m) + duration.Days.GetValueOrDefault();
        decimal whole = (days * 86_400m) + (duration.Hours.GetValueOrDefault() * 3_600m) + (duration.Minutes.GetValueOrDefault() * 60m);

        // Whole components are ints, so their sum stays far inside a decimal (under 10^17 seconds); the seconds component
        // alone may reach decimal.MaxValue, and then the sum has no decimal, so the end derives no candidate.
        decimal fraction = duration.Seconds.GetValueOrDefault();
        if (fraction > decimal.MaxValue - whole)
        {
            return null;
        }

        decimal seconds = whole + fraction;
        return duration.IsNegative ? -seconds : seconds;
    }

    /// <summary>
    /// Whether <paramref name="constraint"/> admits its own assumed value <paramref name="assumed"/>, decided by the
    /// template validator's check (its lexical form, pattern, timezone and range), whose work, by the length of the text
    /// it reads and the bounds it compares, is charged to the example's ledger before each step.
    /// </summary>
    private static bool Admits(CPrimitive constraint, string assumed, SdtLedger ledger) =>
        Check(assumed, constraint, ledger) is null;

    /// <summary>
    /// Whether a template default of a value of <paramref name="rmType"/> is admitted: by <paramref name="constraint"/> as
    /// above, or, when the value is unconstrained, as ISO 8601 text of the type, which the validator's lexical check
    /// decides and charges by the text's length.
    /// </summary>
    private static bool Admits(string rmType, CTemporal? constraint, string value, SdtLedger ledger) =>
        constraint is not null
            ? Admits(constraint, value, ledger)
            : TemporalConstraint.CheckNamed(
                rmType switch { "DV_DATE" => "ISO8601_DATE", "DV_TIME" => "ISO8601_TIME", _ => "ISO8601_DATE_TIME" },
                value,
                units => ledger.ChargeWork(units)) is null;

    /// <summary>
    /// Which components are written: every component of the type the pattern does not forbid (<c>XX</c> or absent), cut
    /// at the first left out, since ISO 8601 cannot skip one. A required component after a cut cannot be met.
    /// </summary>
    private static bool[] Components(string? pattern, string rmType, int first, int last)
    {
        bool[] written = new bool[Second + 1];
        bool[] required = new bool[Second + 1];
        if (pattern is null || pattern == "*")
        {
            for (int component = first; component <= last; component++)
            {
                written[component] = true;
            }

            return written;
        }

        // No accepted pattern is longer than its type's grammar (YYYY-MM-DD, HH:MM:SS, both joined by T), so a longer one
        // is refused before anything proportional to its length is copied or scanned.
        int longest = rmType switch
        {
            "DV_DATE" => DatePattern.Length,
            "DV_TIME" => TimePattern.Length,
            _ => DatePattern.Length + 1 + TimePattern.Length,
        };
        if (pattern.Length > longest)
        {
            throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
        }

        Span<char> upper = stackalloc char[DatePattern.Length + 1 + TimePattern.Length];
        ReadOnlySpan<char> normalized = upper[..pattern.AsSpan().ToUpperInvariant(upper)];
        int split = normalized.IndexOf('T');
        ReadOnlySpan<char> head = split < 0 ? normalized : normalized[..split];
        ReadOnlySpan<char> tail = split < 0 ? [] : normalized[(split + 1)..];
        int parts = split < 0 ? 1 : tail.Contains('T') ? 3 : 2;
        bool time = rmType == "DV_TIME";
        if (parts > (rmType == "DV_DATE_TIME" ? 2 : 1)
            || (!time && !Read(head, '-', Year, "YYYY", "MM", "DD", written, required))
            || ((time || parts == 2) && !Read(time ? head : tail, ':', Hour, "HH", "MM", "SS", written, required)))
        {
            throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
        }

        bool cut = false;
        for (int component = first; component <= last; component++)
        {
            cut |= !written[component];
            written[component] &= !cut;
            if (required[component] && !written[component])
            {
                throw ExampleIssueCodes.Refuse(ExampleIssueCodes.UnsatisfiableConstraint);
            }
        }

        return written;
    }

    private static bool Read(ReadOnlySpan<char> part, char delimiter, int start, string first, string second, string third, bool[] written, bool[] required)
    {
        if (part.Count(delimiter) > 2)
        {
            return false;
        }

        ReadOnlySpan<string> names = [first, second, third];
        for (int index = 0; ; index++)
        {
            int end = part.IndexOf(delimiter);
            ReadOnlySpan<char> component = end < 0 ? part : part[..end];
            if (component.Equals(names[index], StringComparison.Ordinal))
            {
                (written[start + index], required[start + index]) = (true, true);
            }
            else if (component is "??")
            {
                written[start + index] = true;
            }
            else if (component is not "XX" || (index == 0 && start == Year))
            {
                return false;
            }

            if (end < 0)
            {
                return true;
            }

            part = part[(end + 1)..];
        }
    }

    private static bool Zoned(string rmType, CTemporal? constraint, bool[] written)
    {
        if (rmType == "DV_DATE" || !written[Hour])
        {
            return false;
        }

        if (constraint?.TimezoneValidity is { } validity && validity != TimezoneValidity.Optional)
        {
            return validity == TimezoneValidity.Mandatory;
        }

        // A range compares only like with like: follow its bounds' zone.
        if (constraint?.Range is { } range && (range.Lower ?? range.Upper) is { } bound)
        {
            return bound.EndsWith('Z', StringComparison.Ordinal) || HasOffset(bound, rmType == "DV_DATE_TIME");
        }

        return rmType == "DV_DATE_TIME";
    }

    private static bool HasOffset(string bound, bool dateTime)
    {
        int time = bound.IndexOf('T', StringComparison.Ordinal);
        if (dateTime && time < 0)
        {
            return false;
        }

        string tail = bound[(time + 1)..];
        return tail.Contains('+', StringComparison.Ordinal) || tail.Contains('-', StringComparison.Ordinal);
    }

    private static string Format(DateTime value, bool[] written, bool zoned)
    {
        var text = new StringBuilder();
        if (written[Year])
        {
            text.Append(value.Year.ToString("D4", CultureInfo.InvariantCulture));
            Append(text, written[Month], '-', value.Month);
            Append(text, written[Day] && written[Month], '-', value.Day);
        }

        if (written[Hour])
        {
            if (written[Year])
            {
                text.Append('T');
            }

            text.Append(value.Hour.ToString("D2", CultureInfo.InvariantCulture));
            Append(text, written[Minute], ':', value.Minute);
            Append(text, written[Second] && written[Minute], ':', value.Second);
            if (zoned)
            {
                text.Append('Z');
            }
        }

        return text.ToString();
    }

    private static void Append(StringBuilder text, bool written, char delimiter, int value)
    {
        if (written)
        {
            text.Append(delimiter).Append(value.ToString("D2", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>The value cut to its written components; a time (no date written) is placed on <see cref="TimeBasis"/>.</summary>
    private static DateTime Truncate(DateTime value, bool[] written) => new(
        written[Year] ? value.Year : TimeBasis.Year,
        written[Month] ? value.Month : 1,
        written[Day] ? value.Day : 1,
        written[Hour] ? value.Hour : 0,
        written[Minute] ? value.Minute : 0,
        written[Second] ? value.Second : 0,
        DateTimeKind.Utc);

    /// <summary>One unit of the finest written component away; <see langword="null"/> when that leaves the representable range (a time its day).</summary>
    private static DateTime? Step(DateTime value, bool[] written, int direction)
    {
        int finest = Array.LastIndexOf(written, true);
        DateTime stepped;
        try
        {
            stepped = finest switch
            {
                Year => value.AddYears(direction),
                Month => value.AddMonths(direction),
                Day => value.AddDays(direction),
                Hour => value.AddHours(direction),
                Minute => value.AddMinutes(direction),
                _ => value.AddSeconds(direction),
            };
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }

        return written[Year] || stepped.Date == TimeBasis ? stepped : null;
    }

    private static bool Within(DateTime value, DateTime? lower, bool lowerIncluded, DateTime? upper, bool upperIncluded) =>
        (lower is not { } start || value > start || (value == start && lowerIncluded))
        && (upper is not { } end || value < end || (value == end && upperIncluded));

    /// <summary>
    /// Reads a range bound as a UTC instant, a time as a time of day on <see cref="TimeBasis"/>; <see langword="null"/>
    /// when it is not ISO 8601 text of the type, or is a time whose normalization to UTC leaves its day.
    /// </summary>
    private static DateTime? Bound(string? text, string rmType)
    {
        if (text is null)
        {
            return null;
        }

        string[] dateTimes = ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mmK", "yyyy-MM-dd'T'HHK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH"];
        (string lexical, string[] formats) = rmType switch
        {
            "DV_DATE" => (text, ["yyyy-MM-dd", "yyyy-MM", "yyyy"]),
            "DV_TIME" => (TimeBasis.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T" + text, dateTimes),
            _ => (text, [.. dateTimes, "yyyy-MM-dd", "yyyy-MM", "yyyy"]),
        };
        if (!DateTimeOffset.TryParseExact(lexical, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed))
        {
            return null;
        }

        DateTime instant = parsed.UtcDateTime;
        return rmType == "DV_TIME" && instant.Date != TimeBasis ? null : instant;
    }
}
