// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// Date and time data: IG mappings <c>dv-date-to-date</c>, <c>dv-time-to-time</c> and
/// <c>dv-date-time-to-date-time</c>, between the RM's ISO 8601 strings and FHIR <c>date</c>, <c>time</c>,
/// <c>dateTime</c> and <c>instant</c>.
/// </summary>
/// <remarks>
/// Values travel lexically. A partial date keeps its precision and is never padded; the time zone is
/// copied as written (<c>Z</c> and <c>-00:00</c> stay distinct) and only respelled into FHIR's
/// <c>±hh:mm</c> form. FHIR needs seconds in every time and an offset in every <c>dateTime</c> with a
/// time; seconds are completed and reported, but an offset is never invented. Inbound values are kept
/// verbatim except that fractional seconds beyond milliseconds are truncated and reported.
/// </remarks>
public sealed partial class DataTypeConverter
{
    private const string FhirDate = "date";
    private const string FhirTime = "time";
    private const string FhirDateTime = "dateTime";
    private const string FhirInstant = "instant";
    private const string RmDvDate = "DV_DATE";
    private const string RmDvTime = "DV_TIME";
    private const string RmDvDateTime = "DV_DATE_TIME";
    private const string DateValueRow = "dv-date-to-date#dv-date.value";
    private const string TimeRow = "dv-time-to-time#dv-time.";
    private const string DateTimeRow = "dv-date-time-to-date-time#dv-date-time.";
    private const string DateTimeAccuracyRow = "dv-date-time-to-date-time#dv-temporal.accuracy";

    /// <summary>FHIR allows nanoseconds in its time types.</summary>
    private const int FhirFractionalDigits = 9;

    /// <summary>The RM's temporal values carry milliseconds at most.</summary>
    private const int RmFractionalDigits = 3;

    private static ConversionResult<FhirValue> DateToFhir(DvDate source, string targetFhirType, ConversionOptions options)
    {
        List<ConversionIssue> issues = [];
        var text = DateText(source, RmDvDate, issues);
        ReportTemporalDrops(source, RmDvDate, accuracyRow: null, issues);
        return FhirOutcome(targetFhirType, options, issues, () => JsonValue.Create(text)!);
    }

    private static ConversionResult<FhirValue> TimeToFhir(DvTime source, ConversionOptions options)
    {
        const string path = RmDvTime;
        List<ConversionIssue> issues = [];
        string? text = null;
        if (!Iso8601Time.TryParse(source.Value, out var time))
        {
            AddFatal(issues, $"{path}.value", TimeRow + "value", $"'{source.Value}' is not an ISO 8601 time.");
        }
        else
        {
            if (time.Offset is not null)
            {
                AddWarning(issues, $"{path}.value[timezone]", TimeRow + "timezone", "FHIR time has no time zone, so the offset was not carried.");
            }

            text = TimeOfDayText(time, path, TimeRow, issues);
        }

        ReportTemporalDrops(source, path, accuracyRow: null, issues);
        return FhirOutcome(FhirTime, options, issues, () => JsonValue.Create(text)!);
    }

    private static ConversionResult<FhirValue> DateTimeToFhir(DvDateTime source, string targetFhirType, ConversionOptions options)
    {
        List<ConversionIssue> issues = [];
        var text = DateTimeText(source, RmDvDateTime, targetFhirType == FhirInstant, issues);
        ReportTemporalDrops(source, RmDvDateTime, DateTimeAccuracyRow, issues);
        return FhirOutcome(targetFhirType, options, issues, () => JsonValue.Create(text)!);
    }

    /// <summary>The FHIR date for <paramref name="source"/> in extended form; <see langword="null"/> when a fatal issue was added.</summary>
    private static string? DateText(DvDate source, string path, List<ConversionIssue> issues)
    {
        if (!Iso8601Date.TryParse(ExtendedYearMonth(source.Value), out var date))
        {
            AddFatal(issues, $"{path}.value", DateValueRow, $"'{source.Value}' is not an ISO 8601 date.");
            return null;
        }

        return DateText(date);
    }

    /// <summary>
    /// The FHIR dateTime (or instant) for <paramref name="source"/>, reporting at <paramref name="path"/>;
    /// <see langword="null"/> when a fatal issue was added.
    /// </summary>
    private static string? DateTimeText(DvDateTime source, string path, bool instant, List<ConversionIssue> issues)
    {
        if (!Iso8601DateTime.TryParse(ExtendedYearMonth(source.Value), out var dateTime))
        {
            AddFatal(issues, $"{path}.value", DateTimeRow + "value", $"'{source.Value}' is not an ISO 8601 date-time.");
            return null;
        }

        if (dateTime.Time is not { } time)
        {
            if (instant)
            {
                AddFatal(issues, $"{path}.value", DateTimeRow + "value", "FHIR instant needs a time and an offset, which a date-only value does not have.");
                return null;
            }

            return DateText(dateTime.Date);
        }

        var timeOfDay = TimeOfDayText(time, path, DateTimeRow, issues);
        if (time.Offset is null)
        {
            AddFatal(issues, $"{path}.value[no-offset]", DateTimeRow + "value.no-offset", "FHIR requires an offset beside a time, and none is invented for a local date-time.");
            return null;
        }

        var value = source.Value!;
        return $"{DateText(dateTime.Date)}T{timeOfDay}{ZoneText(value[(value.IndexOf('T', StringComparison.Ordinal) + 1)..])}";
    }

    private static string DateText(Iso8601Date date)
    {
        var text = new StringBuilder(date.Year.ToString("D4", CultureInfo.InvariantCulture));
        if (date.Month is { } month)
        {
            text.Append(CultureInfo.InvariantCulture, $"-{month:D2}");
        }

        if (date.Day is { } day)
        {
            text.Append(CultureInfo.InvariantCulture, $"-{day:D2}");
        }

        return text.ToString();
    }

    /// <summary>
    /// <c>hh:mm:ss[.f]</c> without a zone. Missing minutes and seconds are completed with zeros and
    /// fractional seconds beyond FHIR's nanoseconds are truncated, each reported under <paramref name="rowPrefix"/>.
    /// </summary>
    private static string TimeOfDayText(Iso8601Time time, string path, string rowPrefix, List<ConversionIssue> issues)
    {
        if (time.Minute is null)
        {
            AddWarning(issues, $"{path}.value[hour-precision]", rowPrefix + "value.hour-precision", "FHIR needs minutes and seconds, so ':00:00' was added to an hour-precision time.");
        }
        else if (time.Second is null)
        {
            AddWarning(issues, $"{path}.value[minute-precision]", rowPrefix + "value.minute-precision", "FHIR needs seconds, so ':00' was added to a minute-precision time.");
        }

        var text = string.Create(CultureInfo.InvariantCulture, $"{time.Hour:D2}:{time.Minute ?? 0:D2}:{time.Second ?? 0:D2}");
        if (time.FractionalDigits is not { } fraction)
        {
            return text;
        }

        if (fraction.Length > FhirFractionalDigits)
        {
            AddWarning(issues, $"{path}.value[fractional-seconds]", rowPrefix + "value", $"FHIR carries at most {FhirFractionalDigits} fractional-second digits; the rest were truncated.");
            fraction = fraction[..FhirFractionalDigits];
        }

        return $"{text}.{fraction}";
    }

    /// <summary>
    /// The zone of an RM time as FHIR spells it, read lexically from the time part so <c>Z</c>,
    /// <c>+00:00</c> and <c>-00:00</c> survive: <c>±hh</c> and <c>±hhmm</c> become <c>±hh:mm</c>.
    /// </summary>
    /// <param name="timePart">The time, after any <c>T</c>, that the RM parser accepted with an offset.</param>
    private static string ZoneText(string timePart)
    {
        if (timePart.EndsWith('Z', StringComparison.Ordinal))
        {
            return "Z";
        }

        var zone = timePart[timePart.LastIndexOfAny(['+', '-'])..];
        return zone.Length switch
        {
            3 => $"{zone}:00",
            5 => $"{zone[..3]}:{zone[3..]}",
            _ => zone,
        };
    }

    private static void ReportTemporalDrops(DvTemporal source, string path, string? accuracyRow, List<ConversionIssue> issues)
    {
        ReportQuantifiedDrops(source, path, accuracyRow, issues);
        ReportOrderedDrops(source, path, normalRangeRow: null, otherReferenceRangesRow: null, normalStatusRow: null, issues);
    }

    private static ConversionResult<object> DateToOpenEhr(FhirValue source) => TemporalToOpenEhr(source, RmDvDate, text => new DvDate { Value = text });

    private static ConversionResult<object> TimeToOpenEhr(FhirValue source) => TemporalToOpenEhr(source, RmDvTime, text => new DvTime { Value = text });

    private static ConversionResult<object> DateTimeToOpenEhr(FhirValue source) => TemporalToOpenEhr(source, RmDvDateTime, text => new DvDateTime { Value = text });

    private static ConversionResult<object> TemporalToOpenEhr(FhirValue source, string targetRmType, Func<string, object> create)
    {
        var issues = UncarriedPrimitiveElement(source, targetRmType);
        var text = ReadTemporal(source.Value, source.FhirType, source.FhirType, targetRmType, issues);
        return Outcome(issues, () => create(text!));
    }

    /// <summary>
    /// The RM value of a FHIR <paramref name="fhirType"/> at <paramref name="path"/>, valid both as FHIR and
    /// as <paramref name="targetRmType"/>; <see langword="null"/> when a fatal issue was added.
    /// </summary>
    private static string? ReadTemporal(JsonNode? node, string path, string fhirType, string targetRmType, List<ConversionIssue> issues)
    {
        var row = targetRmType switch
        {
            RmDvDate => DateValueRow,
            RmDvTime => TimeRow + "value",
            _ => DateTimeRow + "value",
        };

        if (!TryReadString(node, out var text))
        {
            AddFatal(issues, path, row, $"FHIR {fhirType} must be a JSON string.");
            return null;
        }

        var lexicallyValid = fhirType switch
        {
            FhirDate => FhirDatePattern().IsMatch(text),
            FhirDateTime => FhirDateTimePattern().IsMatch(text),
            FhirInstant => FhirInstantPattern().IsMatch(text),
            _ => FhirTimePattern().IsMatch(text),
        };

        if (!lexicallyValid)
        {
            AddFatal(issues, path, row, $"'{text}' is not a valid FHIR {fhirType}.");
            return null;
        }

        var carried = targetRmType switch
        {
            RmDvDate => !text.Contains('T', StringComparison.Ordinal) && Iso8601Date.TryParse(text, out _),
            RmDvTime => Iso8601Time.TryParse(text, out _),
            _ => Iso8601DateTime.TryParse(text, out _),
        };

        if (!carried)
        {
            AddFatal(issues, path, row, $"'{text}' is not a valid {targetRmType} value.");
            return null;
        }

        var dot = text.IndexOf('.', StringComparison.Ordinal);
        if (dot < 0)
        {
            return text;
        }

        var end = dot + 1;
        while (end < text.Length && char.IsAsciiDigit(text[end]))
        {
            end++;
        }

        if (end - dot - 1 <= RmFractionalDigits)
        {
            return text;
        }

        AddWarning(issues, $"{path}[fractional-seconds]", row, $"{targetRmType} carries fractional seconds to milliseconds; the further digits were truncated.");
        return text[..(dot + 1 + RmFractionalDigits)] + text[end..];
    }

    /// <summary>
    /// <paramref name="value"/> with a compact year-month (<c>YYYYMM</c>), which the IG's dv-date rows accept
    /// as an RM partial date, respelled in extended form (<c>YYYY-MM</c>) so the ISO 8601 parsers read it;
    /// any other value is returned unchanged. The month itself is validated by the parser.
    /// </summary>
    private static string? ExtendedYearMonth(string? value) =>
        value is not null && CompactYearMonth().Match(value) is { Success: true } match
            ? $"{match.Groups[1].Value}-{match.Groups[2].Value}"
            : value;

    [GeneratedRegex(@"^([0-9]{4})([0-9]{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex CompactYearMonth();

    [GeneratedRegex(@"^[0-9]{4}(-[0-9]{2}(-[0-9]{2})?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex FhirDatePattern();

    [GeneratedRegex(@"^[0-9]{4}(-[0-9]{2}(-[0-9]{2}(T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]+)?(Z|[+-][0-9]{2}:[0-9]{2}))?)?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex FhirDateTimePattern();

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]+)?(Z|[+-][0-9]{2}:[0-9]{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex FhirInstantPattern();

    [GeneratedRegex(@"^[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex FhirTimePattern();
}
