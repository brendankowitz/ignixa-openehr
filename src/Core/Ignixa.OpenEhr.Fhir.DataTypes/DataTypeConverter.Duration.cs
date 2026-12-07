// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// Durations: IG mapping <c>dv-duration-to-duration</c>, an ISO 8601 duration of one component as a
/// FHIR <c>Duration</c> in the matching UCUM unit.
/// </summary>
/// <remarks>
/// A FHIR Duration is one number in one unit, so only single-component durations map; <c>P1Y6M</c> has
/// no exact single-unit form (a month is not a fixed number of days) and is refused, not normalised.
/// Inbound, milliseconds are rescaled to seconds because ISO 8601 has no millisecond designator.
/// </remarks>
public sealed partial class DataTypeConverter
{
    private const string FhirDuration = "Duration";
    private const string RmDvDuration = "DV_DURATION";
    private const string DurationRow = "dv-duration-to-duration#dv-duration.";

    /// <summary>The FHIR Duration members a DV_DURATION carries; <c>unit</c> is display text it has no place for.</summary>
    private static readonly string[] DurationMembers = ["value", "comparator", "system", "code", "extension"];

    private static readonly string[] DurationExtensions = [AccuracyUrl];

    private static ConversionResult<FhirValue> DurationToFhir(DvDuration source, ConversionOptions options)
    {
        const string path = RmDvDuration;
        List<ConversionIssue> issues = [];
        (decimal Value, string Code)? amount = null;
        if (!Iso8601Duration.TryParse(source.Value, out var duration))
        {
            AddFatal(issues, $"{path}.value", DurationRow + "value", $"'{source.Value}' is not an ISO 8601 duration.");
        }
        else if (SingleComponent(duration) is { } component)
        {
            amount = (duration.IsNegative ? -component.Value : component.Value, component.Code);
        }
        else
        {
            AddFatal(issues, $"{path}.value[multi-component]", DurationRow + "value.multi-component", $"'{source.Value}' has more than one component, and a FHIR Duration holds one value in one unit.");
        }

        string? comparator = null;
        if (!IsKnownStatus(source.MagnitudeStatus))
        {
            AddFatal(issues, $"{path}.magnitude_status", ledgerRow: null, $"magnitude_status '{source.MagnitudeStatus}' is not one of =, <, <=, >, >=, ~.");
        }
        else if (source.MagnitudeStatus == "~")
        {
            AddWarning(issues, $"{path}.magnitude_status[~]", ledgerRow: null, "An approximate magnitude has no FHIR comparator and was not carried.");
        }
        else if (IsBoundStatus(source.MagnitudeStatus))
        {
            comparator = source.MagnitudeStatus;
        }

        double? accuracy = null;
        if (source.Accuracy is not null)
        {
            if (TryReal(source.Accuracy, out var real))
            {
                accuracy = real;
            }
            else
            {
                AddFatal(issues, $"{path}.accuracy", ledgerRow: null, $"accuracy must be a finite real number but was '{source.Accuracy}'.");
            }
        }
        else if (source.AccuracyIsPercent is not null)
        {
            AddWarning(issues, $"{path}.accuracy_is_percent", ledgerRow: null, "accuracy_is_percent without an accuracy has nothing to qualify and was not carried.");
        }

        ReportOrderedDrops(source, path, normalRangeRow: null, otherReferenceRangesRow: null, normalStatusRow: null, issues);
        return FhirOutcome(FhirDuration, options, issues, () =>
        {
            var (value, code) = amount!.Value;
            JsonObject json = new() { ["value"] = value };
            if (comparator is not null)
            {
                json["comparator"] = comparator;
            }

            json["system"] = Ucum;
            json["code"] = code;
            if (accuracy is { } accuracyValue)
            {
                json["extension"] = new JsonArray(AccuracyExtension(accuracyValue, Ucum, source.AccuracyIsPercent == true ? "%" : code));
            }

            return json;
        });
    }

    /// <summary>The magnitude and UCUM code of a duration with exactly one component; otherwise <see langword="null"/>.</summary>
    private static (decimal Value, string Code)? SingleComponent(Iso8601Duration duration)
    {
        (decimal? Value, string Code)[] components =
        [
            (duration.Years, "a"),
            (duration.Months, "mo"),
            (duration.Weeks, "wk"),
            (duration.Days, "d"),
            (duration.Hours, "h"),
            (duration.Minutes, "min"),
            (duration.Seconds, "s"),
        ];

        var present = Array.FindAll(components, component => component.Value is not null);
        return present is [var only] ? (only.Value!.Value, only.Code) : null;
    }

    private static ConversionResult<object> DurationToOpenEhr(FhirValue source)
    {
        const string path = FhirDuration;
        if (source.Value is not JsonObject json)
        {
            return Malformed(source, DurationRow + "value", "a JSON object");
        }

        var issues = UncarriedPrimitiveElement(source, RmDvDuration);
        decimal? value = null;
        if (!json.TryGetPropertyValue("value", out var valueNode))
        {
            AddFatal(issues, $"{path}.value[absent]", DurationRow + "value", "Duration.value is required by DV_DURATION.value.");
        }
        else if (NumberText(valueNode) is not { } number)
        {
            AddFatal(issues, $"{path}.value", DurationRow + "value", "Duration.value must be a JSON number.");
        }
        else
        {
            value = ReadDecimal(number, $"{path}.value", DurationRow + "value", issues);
        }

        var designatorRow = DurationRow + "units";
        if (!TryReadString(json["system"], out var system) || system != Ucum)
        {
            AddFatal(issues, $"{path}.system", designatorRow, $"Duration.system must be {Ucum}, whose codes name the ISO 8601 designators.");
        }

        string? code = null;
        if (!json.TryGetPropertyValue("code", out var codeNode))
        {
            AddFatal(issues, $"{path}.code[absent]", designatorRow, "Duration.code is required to choose the ISO 8601 designator.");
        }
        else if (!TryReadString(codeNode, out var text) || DurationDesignator(text) is null)
        {
            AddFatal(issues, $"{path}.code", designatorRow, "Duration.code must be one of the UCUM time units a, mo, wk, d, h, min, s or ms.");
        }
        else
        {
            code = text;
        }

        string? iso = null;
        if (value is { } magnitude && code is not null)
        {
            var held = true;
            if (code == "ms")
            {
                const string msRow = "dv-duration-to-duration#fhir:duration.value.ms";
                var milliseconds = magnitude;
                magnitude /= 1000m;
                code = "s";
                AddWarning(issues, $"{path}.value[ms]", msRow, "ISO 8601 has no millisecond designator, so the value was divided by 1000.");
                AddWarning(issues, $"{path}.code[ms]", msRow, "ISO 8601 has no millisecond designator, so the unit became seconds.");

                // Dividing can push digits past the decimal's 28 places; that rounding is reported like a read's.
                var exactSeconds = milliseconds.ToString(CultureInfo.InvariantCulture) + "e-3";
                held = ReportRounding(exactSeconds, magnitude.ToString(CultureInfo.InvariantCulture), $"{path}.value", msRow, issues);
            }

            iso = held ? DurationText(magnitude, code) : null;
            if (held && iso is null)
            {
                AddFatal(issues, $"{path}.value", DurationRow + "value", $"{magnitude} {code} has no ISO 8601 form; only seconds may be fractional.");
            }
        }

        DvDuration duration = new();
        if (json.TryGetPropertyValue("comparator", out var comparatorNode))
        {
            if (!TryReadString(comparatorNode, out var comparator) || !(IsBoundStatus(comparator) || comparator == "ad"))
            {
                AddFatal(issues, $"{path}.comparator", ledgerRow: null, "Duration.comparator must be one of <, <=, >=, >, ad.");
            }
            else if (comparator == "ad")
            {
                AddWarning(
                    issues,
                    $"{path}.comparator[ad]",
                    ledgerRow: null,
                    "Comparator 'ad' (sufficient to achieve this total) has no DV_DURATION form; the value alone was carried.");
            }
            else
            {
                duration.MagnitudeStatus = comparator;
            }
        }

        foreach (var (_, extension) in ReadExtensions(json, path, DurationExtensions, issues))
        {
            ReadDurationAccuracy(extension, $"{path}.extension[quantity-accuracy]", code, duration, issues);
        }

        ReportUnknownMembers(json, path, DurationMembers, issues);
        return Outcome<object>(issues, () =>
        {
            duration.Value = iso;
            return duration;
        });
    }

    /// <summary>
    /// The ISO 8601 duration for a whole <paramref name="value"/> in a UCUM time unit, or any value in
    /// seconds; <see langword="null"/> when no RM duration can hold it.
    /// </summary>
    private static string? DurationText(decimal value, string code)
    {
        var (letter, timePart) = DurationDesignator(code)!.Value;
        var magnitude = Math.Abs(value);
        if (code != "s" && (magnitude != decimal.Truncate(magnitude) || magnitude > int.MaxValue))
        {
            return null;
        }

        var number = code == "s" ? magnitude.ToString(CultureInfo.InvariantCulture) : ((int)magnitude).ToString(CultureInfo.InvariantCulture);
        var text = $"{(value < 0 ? "-" : string.Empty)}P{(timePart ? "T" : string.Empty)}{number}{letter}";
        return Iso8601Duration.TryParse(text, out _) ? text : null;
    }

    private static (char Letter, bool TimePart)? DurationDesignator(string code) => code switch
    {
        "a" => ('Y', false),
        "mo" => ('M', false),
        "wk" => ('W', false),
        "d" => ('D', false),
        "h" => ('H', true),
        "min" => ('M', true),
        "s" or "ms" => ('S', true),
        _ => null,
    };

    /// <summary>
    /// Restores <c>accuracy</c> from a <c>quantity-accuracy</c> extension in percent or in the duration's
    /// own unit; any other unit is reported and not carried.
    /// </summary>
    private static void ReadDurationAccuracy(JsonObject extension, string path, string? durationCode, DvDuration duration, List<ConversionIssue> issues)
    {
        if (extension["valueQuantity"] is not JsonObject accuracy || NumberText(accuracy["value"]) is not { } number)
        {
            AddWarning(issues, path, ledgerRow: null, "The quantity-accuracy extension has no numeric value with a code and was not carried.");
            return;
        }

        // Read before the code is judged, so a number no reader accepts is fatal even in an accuracy not carried.
        if (ReadDouble(number, $"{path}.value", ledgerRow: null, issues) is not { } value)
        {
            return;
        }

        if (!TryReadString(accuracy["code"], out var code))
        {
            AddWarning(issues, path, ledgerRow: null, "The quantity-accuracy extension has no numeric value with a code and was not carried.");
            return;
        }

        if (code != "%" && code != durationCode)
        {
            AddWarning(issues, $"{path}.code", ledgerRow: null, $"An accuracy in '{code}' is neither a percentage nor in the duration's unit and was not carried.");
            return;
        }

        // The duration's own system was validated as UCUM, so both a percentage and an absolute accuracy need UCUM.
        if (!TryReadString(accuracy["system"], out var system) || system != Ucum)
        {
            AddWarning(issues, $"{path}.system", ledgerRow: null, "The accuracy's system is not UCUM, which both a percentage and a duration-unit accuracy require; it was not carried.");
            return;
        }

        duration.Accuracy = value;
        duration.AccuracyIsPercent = code == "%";
    }
}
