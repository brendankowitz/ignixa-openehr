// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// Intervals: IG mapping <c>dv-interval-to-range</c>, a <c>DV_INTERVAL</c> of quantities or counts as a
/// FHIR <c>Range</c> and one of dates or date-times as a FHIR <c>Period</c>.
/// </summary>
/// <remarks>
/// An unbounded side is the absence of that FHIR bound, which round-trips exactly. FHIR cannot say a
/// bound is inclusive or exclusive, so the <c>_included</c> flag of every bounded side is reported (an
/// excluded bound is kept, carried as inclusive), and every inbound bound is inclusive.
/// <para>
/// Fidelity choice: the IG rows <c>dv-interval-lower-included</c> and <c>dv-interval-upper-included</c> are
/// unmapped in both directions, and their prose treats an inclusive bound as FHIR's convention, which could be
/// read as nothing lost when the flag is <see langword="true"/>. This converter instead follows the reference
/// implementation (RI 048cb61), which reports the flag whenever it is present, so an interval with a bounded
/// side is lossy toward FHIR even when every bound is inclusive. The RM always carries the flag, so a caller
/// cannot tell a stated inclusive bound from a defaulted one; reporting keeps that visible. Reading FHIR sets
/// each present bound inclusive, as the lower-included row directs, and an absent bound not included, as the RM
/// invariant requires for an unbounded side.
/// </para>
/// Each bound converts under its own mapping (Range bounds as <c>SimpleQuantity</c>) with its issues
/// rooted at <c>DV_INTERVAL.lower</c> or <c>DV_INTERVAL.upper</c>.
/// </remarks>
public sealed partial class DataTypeConverter
{
    private const string FhirRange = "Range";
    private const string FhirPeriod = "Period";
    private const string RmDvInterval = "DV_INTERVAL";
    private const string IntervalRow = "dv-interval-to-range#dv-interval.";

    /// <summary>The members of FHIR Range and Period that an interval carries.</summary>
    private static readonly string[] RangeMembers = ["low", "high"];

    private static readonly string[] PeriodMembers = ["start", "end"];

    /// <summary>
    /// Views the closed generic <c>DvInterval&lt;T&gt;</c> types the RM produces as one shape, so a single
    /// conversion serves them all; <see langword="null"/> for anything else.
    /// </summary>
    private static IntervalView? AsInterval(object source) => source switch
    {
        DvInterval<DvOrdered> interval => IntervalView.Of(interval),
        DvInterval<DvQuantified> interval => IntervalView.Of(interval),
        DvInterval<DvAmount> interval => IntervalView.Of(interval),
        DvInterval<DvQuantity> interval => IntervalView.Of(interval),
        DvInterval<DvCount> interval => IntervalView.Of(interval),
        DvInterval<DvProportion> interval => IntervalView.Of(interval),
        DvInterval<DvDuration> interval => IntervalView.Of(interval),
        DvInterval<DvTemporal> interval => IntervalView.Of(interval),
        DvInterval<DvDateTime> interval => IntervalView.Of(interval),
        DvInterval<DvDate> interval => IntervalView.Of(interval),
        DvInterval<DvTime> interval => IntervalView.Of(interval),
        _ => null,
    };

    private static ConversionResult<FhirValue> IntervalToFhir(IntervalView source, string targetFhirType, ConversionOptions options)
    {
        const string path = RmDvInterval;
        List<ConversionIssue> issues = [];
        if (source.LowerUnbounded && source.UpperUnbounded && source.Lower is null && source.Upper is null)
        {
            AddFatal(issues, path, IntervalRow + "lower_unbounded", $"An interval unbounded on both sides has no FHIR {targetFhirType} bound to carry.");
            return new(null, Fidelity.Unmapped, issues);
        }

        var period = targetFhirType == FhirPeriod;
        var low = IntervalBound(source.Lower, source.LowerUnbounded, source.LowerIncluded, "lower", period, options, issues);
        var high = IntervalBound(source.Upper, source.UpperUnbounded, source.UpperIncluded, "upper", period, options, issues);
        return FhirOutcome(targetFhirType, options, issues, () =>
        {
            JsonObject json = new();
            if (low is not null)
            {
                json[period ? "start" : "low"] = low;
            }

            if (high is not null)
            {
                json[period ? "end" : "high"] = high;
            }

            return json;
        });
    }

    /// <summary>
    /// The FHIR form of one side of an interval; <see langword="null"/> when the side is unbounded or a
    /// fatal issue was added.
    /// </summary>
    private static JsonNode? IntervalBound(DvOrdered? bound, bool unbounded, bool included, string side, bool period, ConversionOptions options, List<ConversionIssue> issues)
    {
        var path = $"{RmDvInterval}.{side}";
        if (bound is null)
        {
            if (!unbounded)
            {
                AddFatal(issues, path, IntervalRow + side, $"{side} is absent but {side}_unbounded is false.");
            }

            return null;
        }

        if (unbounded)
        {
            AddFatal(issues, $"{path}_unbounded", IntervalRow + $"{side}_unbounded", $"{side} is present but {side}_unbounded is true.");
            return null;
        }

        var node = BoundJson(bound, path, side, period, options, issues);

        // The IG row is unmapped in both directions and the reference implementation reports the flag
        // whenever it is present, whatever its value: FHIR has no element that states it. The RM always
        // carries the flag for a bounded side, so it is reported for every bound that was carried.
        if (node is not null)
        {
            AddWarning(
                issues,
                $"{path}_included",
                IntervalRow + $"{side}_included",
                included
                    ? $"FHIR has no element for {side}_included; the {side} bound is inclusive only by FHIR's convention."
                    : $"FHIR cannot state an exclusive bound, so the {side} bound is carried as inclusive.");
        }

        return node;
    }

    private static JsonNode? BoundJson(DvOrdered bound, string path, string side, bool period, ConversionOptions options, List<ConversionIssue> issues)
    {
        switch (bound, period)
        {
            case (DvQuantity quantity, false):
                return QuantityJson(quantity, path, SimpleQuantity, options.QuantityUnit, issues);
            case (DvCount count, false):
                return CountJson(count, path, rangeBound: true, issues);
            case (DvDateTime dateTime, true):
                var dateTimeText = DateTimeText(dateTime, path, instant: false, issues);
                ReportTemporalDrops(dateTime, path, DateTimeAccuracyRow, issues);
                return dateTimeText is null ? null : JsonValue.Create(dateTimeText);
            case (DvDate date, true):
                var dateText = DateText(date, path, issues);
                ReportTemporalDrops(date, path, accuracyRow: null, issues);
                return dateText is null ? null : JsonValue.Create(dateText);
            default:
                var expected = period ? "DV_DATE or DV_DATE_TIME" : "DV_QUANTITY or DV_COUNT";
                AddFatal(issues, path, IntervalRow + side, $"A FHIR {(period ? FhirPeriod : FhirRange)} bound must come from {expected}, not {bound.GetType().Name}.");
                return null;
        }
    }

    private static ConversionResult<object> RangeToOpenEhr(FhirValue source, string targetRmType)
    {
        if (source.Value is not JsonObject json)
        {
            return Malformed(source, IntervalRow + "lower", "a JSON object");
        }

        var issues = UncarriedPrimitiveElement(source, targetRmType);
        ReportUnknownMembers(json, FhirRange, RangeMembers, issues);
        return targetRmType == "DV_INTERVAL<DV_COUNT>"
            ? Outcome<object>(issues, ReadInterval(json, FhirRange, RangeMembers, (node, path) => ReadCount(node, path, rangeBound: true, issues), issues))
            : Outcome<object>(issues, ReadInterval(json, FhirRange, RangeMembers, (node, path) => ReadQuantity(node, path, SimpleQuantity, issues), issues));
    }

    private static ConversionResult<object> PeriodToOpenEhr(FhirValue source, string targetRmType)
    {
        if (source.Value is not JsonObject json)
        {
            return Malformed(source, IntervalRow + "lower", "a JSON object");
        }

        var issues = UncarriedPrimitiveElement(source, targetRmType);
        ReportUnknownMembers(json, FhirPeriod, PeriodMembers, issues);
        return targetRmType == "DV_INTERVAL<DV_DATE>"
            ? Outcome<object>(issues, ReadInterval(json, FhirPeriod, PeriodMembers, (node, path) => ReadTemporal(node, path, FhirDateTime, RmDvDate, issues) is { } text ? new DvDate { Value = text } : null, issues))
            : Outcome<object>(issues, ReadInterval(json, FhirPeriod, PeriodMembers, (node, path) => ReadTemporal(node, path, FhirDateTime, RmDvDateTime, issues) is { } text ? new DvDateTime { Value = text } : null, issues));
    }

    /// <summary>
    /// Reads the two bounds named by <paramref name="members"/> (lower, then upper). Every present bound is
    /// inclusive and every absent one unbounded; an object with neither has no interval to describe. A bound
    /// written as JSON <c>null</c> is present but malformed, and is refused by <paramref name="read"/>.
    /// </summary>
    /// <returns>Builds the interval; call it only when no fatal issue was added.</returns>
    private static Func<DvInterval<T>> ReadInterval<T>(JsonObject json, string path, string[] members, Func<JsonNode?, string, T?> read, List<ConversionIssue> issues)
        where T : DvOrdered
    {
        var hasLower = json.ContainsKey(members[0]);
        var hasUpper = json.ContainsKey(members[1]);
        if (!hasLower && !hasUpper)
        {
            AddFatal(issues, path, IntervalRow + "lower_unbounded", $"FHIR {path} has neither {members[0]} nor {members[1]}, so there is no interval to carry.");
        }

        var lower = hasLower ? read(json[members[0]], $"{path}.{members[0]}") : null;
        var upper = hasUpper ? read(json[members[1]], $"{path}.{members[1]}") : null;
        return () => new DvInterval<T>
        {
            Lower = lower,
            Upper = upper,
            LowerUnbounded = !hasLower,
            UpperUnbounded = !hasUpper,
            LowerIncluded = hasLower,
            UpperIncluded = hasUpper,
        };
    }

    /// <summary>One shape for every closed <c>DvInterval&lt;T&gt;</c>, which share no non-generic base beyond DATA_VALUE.</summary>
    private sealed record IntervalView(DvOrdered? Lower, DvOrdered? Upper, bool LowerUnbounded, bool UpperUnbounded, bool LowerIncluded, bool UpperIncluded)
    {
        public static IntervalView Of<T>(DvInterval<T> interval)
            where T : DvOrdered =>
            new(interval.Lower, interval.Upper, interval.LowerUnbounded, interval.UpperUnbounded, interval.LowerIncluded, interval.UpperIncluded);
    }
}
