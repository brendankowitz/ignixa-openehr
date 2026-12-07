// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Fhir.DataTypes.Tests.ConversionAssertions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>
/// DV_INTERVAL and FHIR Range / Period (IG mapping <c>dv-interval-to-range</c>). Literal pairs mirror the RI
/// fixtures <c>dv-interval-to-range/01..02</c>.
/// </summary>
public class DataTypeConverterIntervalTests
{
    private const string Row = "dv-interval-to-range#dv-interval.";
    private const string SimpleRow = "dv-quantity-to-simple-quantity#dv-quantity.simple.";
    private const string QuantityRow = "dv-quantity-to-quantity#dv-quantity.";
    private const string CountRow = "dv-count-to-count#";

    // FHIR states no bound's inclusivity, so every carried bound reports its _included flag (IG rows
    // dv-interval.lower_included / upper_included, unmapped/unmapped; RI fixture dv-interval-to-range/01).
    private static readonly (string, ConversionIssueSeverity, string?) LowerIncluded = Warning("DV_INTERVAL.lower_included", Row + "lower_included");
    private static readonly (string, ConversionIssueSeverity, string?) UpperIncluded = Warning("DV_INTERVAL.upper_included", Row + "upper_included");

    private readonly DataTypeConverter _converter = new();

    private static DvQuantity Mmol(double magnitude) =>
        new() { Magnitude = magnitude, Units = "mmol/L", UnitsSystem = Ucum, UnitsDisplayName = "mmol/L" };

    private static string MmolJson(string value) => $$$"""{"value":{{{value}}},"unit":"mmol/L","system":"{{{Ucum}}}","code":"mmol/L"}""";

    [Fact]
    public void GivenReferenceRangeFixture01_WhenToFhirRange_ThenBoundsCarriedAndInclusiveFlagsReported()
    {
        var source = new DvInterval<DvQuantity> { Lower = Mmol(3.5), Upper = Mmol(5.0), LowerIncluded = true, UpperIncluded = true };

        var result = _converter.ToFhir(source, "Range", ConversionOptions.Default);

        result.ShouldBeLossy("Range", $$$"""{"low":{{{MmolJson("3.5")}}},"high":{{{MmolJson("5")}}}}""");
        result.ShouldHaveIssues(LowerIncluded, UpperIncluded);
    }

    [Fact]
    public void GivenUpperUnboundedFixture02_WhenToFhirRange_ThenHighOmittedAndOnlyLowerFlagReported()
    {
        // The RI fixture omits both flags and is lossless there; the RM always holds lower_included for a bound.
        var source = new DvInterval<DvOrdered> { Lower = Mmol(140), LowerIncluded = true, UpperUnbounded = true };

        var result = _converter.ToFhir(source, "Range", ConversionOptions.Default);

        result.ShouldBeLossy("Range", $$$"""{"low":{{{MmolJson("140")}}}}""");
        result.ShouldHaveIssues(LowerIncluded);
    }

    [Fact]
    public void GivenExclusiveBound_WhenToFhirRange_ThenBoundKeptAndExclusivityDropReported()
    {
        var source = new DvInterval<DvQuantity> { Lower = Mmol(3.5), Upper = Mmol(5.0), LowerIncluded = false, UpperIncluded = true };

        var result = _converter.ToFhir(source, "Range", ConversionOptions.Default);

        result.ShouldBeLossy("Range", $$$"""{"low":{{{MmolJson("3.5")}}},"high":{{{MmolJson("5")}}}}""");
        result.ShouldHaveIssues(LowerIncluded, UpperIncluded);
    }

    [Fact]
    public void GivenCountBounds_WhenToFhirRange_ThenSimpleQuantityCountsProduced()
    {
        var source = new DvInterval<DvCount> { Lower = new DvCount { Magnitude = 1 }, Upper = new DvCount { Magnitude = 4 }, LowerIncluded = true, UpperIncluded = true };

        var result = _converter.ToFhir(source, "Range", ConversionOptions.Default);

        result.ShouldBeLossy(
            "Range",
            $$$"""{"low":{"value":1,"system":"{{{Ucum}}}","code":"1"},"high":{"value":4,"system":"{{{Ucum}}}","code":"1"}}""");
        result.ShouldHaveIssues(LowerIncluded, UpperIncluded);
    }

    [Fact]
    public void GivenBoundWithStatus_WhenToFhirRange_ThenBoundIssueRerootedUnderInterval()
    {
        var upper = Mmol(5.0);
        upper.MagnitudeStatus = "<";
        upper.UnitsSystem = null;
        var source = new DvInterval<DvQuantity> { Lower = Mmol(3.5), Upper = upper, LowerIncluded = true, UpperIncluded = true };

        var result = _converter.ToFhir(source, "Range", ConversionOptions.Default);

        result.ShouldBeLossy("Range", $$$"""{"low":{{{MmolJson("3.5")}}},"high":{{{MmolJson("5")}}}}""");
        result.ShouldHaveIssues(
            Warning("DV_INTERVAL.upper.magnitude_status", SimpleRow + "magnitude_status"),
            Warning("DV_INTERVAL.upper.units_system", QuantityRow + "units_system"),
            LowerIncluded,
            UpperIncluded);
    }

    [Theory]
    [InlineData("<")]
    [InlineData("~")]
    public void GivenCountBoundWithStatus_WhenToFhirRange_ThenNoComparatorAndStatusDropReported(string status)
    {
        // Range bounds are SimpleQuantity, which forbids a comparator.
        var source = new DvInterval<DvCount>
        {
            Lower = new DvCount { Magnitude = 1 },
            Upper = new DvCount { Magnitude = 4, MagnitudeStatus = status },
            LowerIncluded = true,
            UpperIncluded = true,
        };

        var result = _converter.ToFhir(source, "Range", ConversionOptions.Default);

        result.ShouldBeLossy(
            "Range",
            $$$"""{"low":{"value":1,"system":"{{{Ucum}}}","code":"1"},"high":{"value":4,"system":"{{{Ucum}}}","code":"1"}}""");
        result.ShouldHaveIssues(Warning("DV_INTERVAL.upper.magnitude_status", SimpleRow + "magnitude_status"), LowerIncluded, UpperIncluded);
    }

    [Fact]
    public void GivenCountBoundWithEqualsStatus_WhenToFhirRange_ThenOnlyTheInclusiveFlagReported()
    {
        var source = new DvInterval<DvCount> { Lower = new DvCount { Magnitude = 1, MagnitudeStatus = "=" }, LowerIncluded = true, UpperUnbounded = true };

        var result = _converter.ToFhir(source, "Range", ConversionOptions.Default);

        result.ShouldBeLossy("Range", $$$"""{"low":{"value":1,"system":"{{{Ucum}}}","code":"1"}}""");
        result.ShouldHaveIssues(LowerIncluded);
    }

    [Fact]
    public void GivenCountBoundWithInvalidStatus_WhenToFhirRange_ThenUnmapped()
    {
        var source = new DvInterval<DvCount> { Lower = new DvCount { Magnitude = 1, MagnitudeStatus = "!" }, LowerIncluded = true, UpperUnbounded = true };

        var result = _converter.ToFhir(source, "Range", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_INTERVAL.lower.magnitude_status", "dv-count-to-count#dv-count.magnitude_status"));
    }

    [Fact]
    public void GivenFatalBound_WhenToFhirRange_ThenUnmappedWithRerootedPath()
    {
        var source = new DvInterval<DvQuantity> { Lower = new DvQuantity { Magnitude = 1 }, LowerIncluded = true, UpperUnbounded = true };

        var result = _converter.ToFhir(source, "Range", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_INTERVAL.lower.units", QuantityRow + "units"));
    }

    [Theory]
    [InlineData(false, true, "DV_INTERVAL.lower", "lower")]
    [InlineData(true, true, "DV_INTERVAL.upper_unbounded", "upper_unbounded")]
    public void GivenInconsistentBoundedness_WhenToFhirRange_ThenUnmapped(bool lowerPresent, bool upperUnbounded, string path, string row)
    {
        var source = new DvInterval<DvQuantity>
        {
            Lower = lowerPresent ? Mmol(1) : null,
            Upper = Mmol(2),
            LowerUnbounded = false,
            UpperUnbounded = upperUnbounded,
            LowerIncluded = lowerPresent,
            UpperIncluded = true,
        };

        var result = _converter.ToFhir(source, "Range", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.Issues.ShouldContain(i => i.Path == path && i.Severity == ConversionIssueSeverity.Fatal && i.LedgerRow == Row + row);
    }

    [Fact]
    public void GivenBothSidesUnbounded_WhenToFhirRange_ThenUnmapped()
    {
        var result = _converter.ToFhir(new DvInterval<DvQuantity> { LowerUnbounded = true, UpperUnbounded = true }, "Range", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_INTERVAL", Row + "lower_unbounded"));
    }

    [Fact]
    public void GivenTemporalBoundsTargetingRange_WhenToFhir_ThenUnmappedAtLowerRow()
    {
        var source = new DvInterval<DvDateTime> { Lower = new DvDateTime { Value = "2026-03-01T10:00:00Z" }, LowerIncluded = true, UpperUnbounded = true };

        var result = _converter.ToFhir(source, "Range", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_INTERVAL.lower", Row + "lower"));
    }

    [Fact]
    public void GivenQuantityBoundTargetingPeriod_WhenToFhir_ThenUnmappedAtLowerRow()
    {
        var source = new DvInterval<DvQuantity> { Lower = Mmol(1), LowerIncluded = true, UpperUnbounded = true };

        var result = _converter.ToFhir(source, "Period", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_INTERVAL.lower", Row + "lower"));
    }

    [Fact]
    public void GivenBoundPresentOnBothUnboundedSides_WhenToFhirRange_ThenEachContradictionReported()
    {
        var source = new DvInterval<DvQuantity> { Lower = Mmol(1), Upper = Mmol(2), LowerUnbounded = true, UpperUnbounded = true };

        var result = _converter.ToFhir(source, "Range", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(
            Fatal("DV_INTERVAL.lower_unbounded", Row + "lower_unbounded"),
            Fatal("DV_INTERVAL.upper_unbounded", Row + "upper_unbounded"));
    }

    [Fact]
    public void GivenNonIntervalSource_WhenToFhirRange_ThenNoMappingImplemented()
    {
        var result = _converter.ToFhir(new DvQuantity { Magnitude = 1, Units = "mg" }, "Range", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_QUANTITY", null));
    }

    [Fact]
    public void GivenDateTimeBounds_WhenToFhirPeriod_ThenPeriodAndInclusiveFlagsReported()
    {
        var source = new DvInterval<DvDateTime>
        {
            Lower = new DvDateTime { Value = "2026-03-01T10:00:00Z" },
            Upper = new DvDateTime { Value = "2026-03-01T11:30:00+01:00" },
            LowerIncluded = true,
            UpperIncluded = true,
        };

        var result = _converter.ToFhir(source, "Period", ConversionOptions.Default);

        result.ShouldBeLossy("Period", """{"start":"2026-03-01T10:00:00Z","end":"2026-03-01T11:30:00+01:00"}""");
        result.ShouldHaveIssues(LowerIncluded, UpperIncluded);
    }

    [Fact]
    public void GivenDateBoundAndOpenEnd_WhenToFhirPeriod_ThenStartOnly()
    {
        var source = new DvInterval<DvDate> { Lower = new DvDate { Value = "20260301" }, LowerIncluded = true, UpperUnbounded = true };

        var result = _converter.ToFhir(source, "Period", ConversionOptions.Default);

        result.ShouldBeLossy("Period", """{"start":"2026-03-01"}""");
        result.ShouldHaveIssues(LowerIncluded);
    }

    [Fact]
    public void GivenOffsetlessDateTimeBound_WhenToFhirPeriod_ThenUnmappedWithRerootedNoOffsetPath()
    {
        var source = new DvInterval<DvDateTime> { Lower = new DvDateTime { Value = "2026-03-01T10:00:00" }, LowerIncluded = true, UpperUnbounded = true };

        var result = _converter.ToFhir(source, "Period", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("DV_INTERVAL.lower.value[no-offset]", "dv-date-time-to-date-time#dv-date-time.value.no-offset"));
    }

    [Fact]
    public void GivenReferenceRangeFixture01_WhenRangeToOpenEhr_ThenClosedInclusiveQuantityInterval()
    {
        var result = _converter.ToOpenEhr(FhirOf("Range", $$$"""{"low":{{{MmolJson("3.5")}}},"high":{{{MmolJson("5.0")}}}}"""), "DV_INTERVAL<DV_QUANTITY>", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvInterval<DvQuantity>>();
        dv.Lower.ShouldNotBeNull().Magnitude.ShouldBe(3.5);
        dv.Upper.ShouldNotBeNull().Magnitude.ShouldBe(5.0);
        dv.Lower.UnitsDisplayName.ShouldBe("mmol/L");
        (dv.LowerIncluded, dv.UpperIncluded, dv.LowerUnbounded, dv.UpperUnbounded).ShouldBe((true, true, false, false));
    }

    [Fact]
    public void GivenUpperUnboundedFixture02_WhenRangeToOpenEhrDefaultInterval_ThenUpperUnbounded()
    {
        var result = _converter.ToOpenEhr(FhirOf("Range", $$$"""{"low":{{{MmolJson("140")}}}}"""), "DV_INTERVAL", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvInterval<DvQuantity>>();
        dv.Lower.ShouldNotBeNull().Magnitude.ShouldBe(140);
        dv.Upper.ShouldBeNull();
        (dv.LowerIncluded, dv.UpperIncluded, dv.LowerUnbounded, dv.UpperUnbounded).ShouldBe((true, false, false, true));
    }

    [Fact]
    public void GivenCountRange_WhenToOpenEhrCountInterval_ThenCountBoundsAndCnt3ConstantsReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("Range", $$$"""{"low":{"value":1,"system":"{{{Ucum}}}","code":"1"}}"""), "DV_INTERVAL<DV_COUNT>", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Range.low.system", CountRow + "fhir:count.system"), Warning("Range.low.code", CountRow + "fhir:count.code"));
        result.Value.ShouldBeOfType<DvInterval<DvCount>>().Lower.ShouldNotBeNull().Magnitude.ShouldBe(1);
    }

    [Fact]
    public void GivenInvalidBound_WhenRangeToOpenEhr_ThenUnmappedWithRerootedPath()
    {
        var result = _converter.ToOpenEhr(FhirOf("Range", """{"low":{"code":"mg"}}"""), "DV_INTERVAL<DV_QUANTITY>", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Range.low.value[absent]", SimpleRow + "value"));
    }

    [Theory]
    [InlineData("<")]
    [InlineData("ad")]
    public void GivenCountBoundWithComparator_WhenRangeToOpenEhr_ThenUnmappedAsSimpleQuantityViolation(string comparator)
    {
        var json = $$$"""{"low":{"value":1,"system":"{{{Ucum}}}","code":"1"},"high":{"value":4,"comparator":"{{{comparator}}}","system":"{{{Ucum}}}","code":"1"}}""";

        var result = _converter.ToOpenEhr(FhirOf("Range", json), "DV_INTERVAL<DV_COUNT>", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(
            Fatal("Range.high.comparator", SimpleRow + "magnitude_status"),
            Warning("Range.low.system", CountRow + "fhir:count.system"),
            Warning("Range.low.code", CountRow + "fhir:count.code"),
            Warning("Range.high.system", CountRow + "fhir:count.system"),
            Warning("Range.high.code", CountRow + "fhir:count.code"));
    }

    [Theory]
    [InlineData("DV_INTERVAL<DV_QUANTITY>", """{"low":null,"high":{"value":1,"system":"http://unitsofmeasure.org","code":"mg"}}""", "Range.low", "dv-quantity-to-simple-quantity#dv-quantity.simple.value")]
    [InlineData("DV_INTERVAL<DV_COUNT>", """{"low":{"value":1},"high":null}""", "Range.high", "dv-count-to-count#dv-count.magnitude")]
    public void GivenExplicitNullRangeBound_WhenToOpenEhr_ThenUnmappedRatherThanUnbounded(string target, string json, string path, string row)
    {
        var result = _converter.ToOpenEhr(FhirOf("Range", json), target, ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal(path, row));
    }

    [Fact]
    public void GivenExplicitNullPeriodBound_WhenToOpenEhr_ThenUnmappedRatherThanUnbounded()
    {
        var result = _converter.ToOpenEhr(FhirOf("Period", """{"start":"2026-03-01","end":null}"""), "DV_INTERVAL<DV_DATE>", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Period.end", "dv-date-to-date#dv-date.value"));
    }

    [Fact]
    public void GivenCompactYearMonthBounds_WhenToFhirPeriod_ThenExpandedToFhirYearMonth()
    {
        var dates = new DvInterval<DvDate> { Lower = new DvDate { Value = "202603" }, LowerIncluded = true, UpperUnbounded = true };
        var dateTimes = new DvInterval<DvDateTime> { Lower = new DvDateTime { Value = "202603" }, Upper = new DvDateTime { Value = "202604" }, LowerIncluded = true, UpperIncluded = true };

        var dateResult = _converter.ToFhir(dates, "Period", ConversionOptions.Default);
        var dateTimeResult = _converter.ToFhir(dateTimes, "Period", ConversionOptions.Default);

        dateResult.ShouldBeLossy("Period", """{"start":"2026-03"}""");
        dateResult.ShouldHaveIssues(LowerIncluded);
        dateTimeResult.ShouldBeLossy("Period", """{"start":"2026-03","end":"2026-04"}""");
        dateTimeResult.ShouldHaveIssues(LowerIncluded, UpperIncluded);
    }

    [Fact]
    public void GivenEmptyRange_WhenToOpenEhr_ThenUnmappedBecauseAnIntervalNeedsABound()
    {
        var result = _converter.ToOpenEhr(FhirOf("Range", "{}"), "DV_INTERVAL<DV_QUANTITY>", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Range", Row + "lower_unbounded"));
    }

    [Fact]
    public void GivenRangeWithUnknownMember_WhenToOpenEhr_ThenDropReported()
    {
        var result = _converter.ToOpenEhr(FhirOf("Range", $$$"""{"id":"r","low":{{{MmolJson("1")}}}}"""), "DV_INTERVAL<DV_QUANTITY>", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.ShouldHaveIssues(Warning("Range.id", null));
    }

    [Fact]
    public void GivenPeriod_WhenToOpenEhrDateTimeInterval_ThenLexicalBoundsKept()
    {
        var result = _converter.ToOpenEhr(FhirOf("Period", """{"start":"2026-03-01T10:00:00Z","end":"2026-03-01T11:30:00+01:00"}"""), "DV_INTERVAL<DV_DATE_TIME>", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvInterval<DvDateTime>>();
        dv.Lower.ShouldNotBeNull().Value.ShouldBe("2026-03-01T10:00:00Z");
        dv.Upper.ShouldNotBeNull().Value.ShouldBe("2026-03-01T11:30:00+01:00");
    }

    [Fact]
    public void GivenOpenEndedDatePeriod_WhenToOpenEhrDateInterval_ThenUpperUnbounded()
    {
        var result = _converter.ToOpenEhr(FhirOf("Period", """{"start":"2026-03"}"""), "DV_INTERVAL<DV_DATE>", ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Lossless);
        var dv = result.Value.ShouldBeOfType<DvInterval<DvDate>>();
        dv.Lower.ShouldNotBeNull().Value.ShouldBe("2026-03");
        dv.UpperUnbounded.ShouldBeTrue();
    }

    [Fact]
    public void GivenPeriodWithInvalidEnd_WhenToOpenEhr_ThenUnmappedWithRerootedPath()
    {
        var result = _converter.ToOpenEhr(FhirOf("Period", """{"start":"2026-03-01","end":42}"""), "DV_INTERVAL<DV_DATE_TIME>", ConversionOptions.Default);

        result.ShouldBeUnmapped();
        result.ShouldHaveIssues(Fatal("Period.end", "dv-date-time-to-date-time#dv-date-time.value"));
    }
}
