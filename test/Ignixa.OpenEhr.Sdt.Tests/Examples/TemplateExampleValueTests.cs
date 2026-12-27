// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;
using static Ignixa.OpenEhr.Sdt.Tests.Examples.ExampleOpt;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Examples;

/// <summary>
/// The values an example chooses, each from the template alone: the frozen clock at the pattern's precision and inside the
/// range, the representable number nearest to zero inside a range (an exclusive end stepping inward), the first feasible
/// quantity row on its precision's grid, a listed code with its own label, and synthetic text only where the pattern admits it.
/// </summary>
public class TemplateExampleValueTests
{
    private static readonly string Terms = Term("at0000", "Cluster") + Term("at0001", "First") + Term("at0002", "Second");

    [Theory]
    [InlineData(null, "2026-12-19T02:43:17Z")]
    [InlineData("YYYY-MM-DDTHH:MM:XX", "2026-12-19T02:43Z")]
    [InlineData("yyyy-mm-ddTHH:??:??", "2026-12-19T02:43:17Z")]
    [InlineData("YYYY-MM-DD", "2026-12-19")]
    [InlineData("YYYY-MM-XX", "2026-12")]
    public void GivenADateTimePattern_WhenGenerated_ThenTheFrozenClockIsWrittenAtThePatternsPrecision(string? pattern, string expected)
    {
        SdtReadResult result = Generate(Item("at0001", DateTime(pattern)));

        Value(result).ShouldBe($$"""{"_type":"DV_DATE_TIME","value":"{{expected}}"}""");
    }

    [Theory]
    [InlineData("DV_DATE", "YYYY-MM-DD", "2026-12-19")]
    [InlineData("DV_DATE", "yyyy-??-??", "2026-12-19")]
    [InlineData("DV_TIME", "HH:MM:SS", "02:43:17")]
    [InlineData("DV_DATE_TIME", "YYYY-MM-DDTHH:MM:SS", "2026-12-19T02:43:17Z")]
    public void GivenATemporalPatternOfItsGrammarsGreatestLength_WhenGenerated_ThenItIsReadAsBefore(string rmType, string pattern, string expected)
    {
        string item = Item("at0001", TemporalOf(rmType, pattern));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe($$"""{"_type":"{{rmType}}","value":"{{expected}}"}""");
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData("DV_DATE", "YYYY-MM-DD-")]
    [InlineData("DV_TIME", "HH:MM:SS:")]
    [InlineData("DV_DATE_TIME", "YYYY-MM-DDTHH:MM:SS:")]
    public void GivenATemporalPatternOneLongerThanItsGrammar_WhenGenerated_ThenUnsatisfiableConstraint(string rmType, string pattern) =>
        Generate(Item("at0001", TemporalOf(rmType, pattern))).Refusal().Code.ShouldBe("unsatisfiable-constraint");

    [Theory]
    [InlineData("DV_TIME", "00:00:00.1234567+00:00", "02:43:17Z")]
    [InlineData("DV_DATE_TIME", "2020-01-01T00:00:00.1234567+00:00", "2026-12-19T02:43:17Z")]
    public void GivenTheLongestRangeBoundTheExampleReads_WhenGenerated_ThenItIsReadAsBefore(string rmType, string lower, string expected)
    {
        string item = Item("at0001", TemporalOf(rmType, null, Range("range", lower, true, null, false)));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe($$"""{"_type":"{{rmType}}","value":"{{expected}}"}""");
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData("DV_DATE_TIME", "<range><lower_included>true</lower_included><upper_included>true</upper_included><lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded><lower>2020-01-01T00:00:00Z</lower><upper>2025-01-01T00:00:00Z</upper></range><assumed_value>2030-01-01T00:00:00Z</assumed_value>", "2025-01-01T00:00:00Z")]
    [InlineData("DV_DATE", "<pattern>YYYY-MM-XX</pattern><assumed_value>2020-01-15</assumed_value>", "2026-12")]
    [InlineData("DV_TIME", "<timezone_validity>mandatory</timezone_validity><assumed_value>10:00:00</assumed_value>", "02:43:17Z")]
    public void GivenATemporalDefaultItsConstraintForbids_WhenGenerated_ThenTheClocksOwnChoiceIsTakenInstead(string rmType, string constraint, string expected)
    {
        string item = Item("at0001", TemporalItem(rmType, constraint));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe($$"""{"_type":"{{rmType}}","value":"{{expected}}"}""");
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData("DV_DATE_TIME", "<pattern>YYYY-MM-DDTHH:MM:SS</pattern><assumed_value>2001-02-03T04:05:06Z</assumed_value>", "2001-02-03T04:05:06Z")]
    [InlineData("DV_DATE", "<assumed_value>2001-02-03</assumed_value>", "2001-02-03")]
    [InlineData("DV_TIME", "<timezone_validity>mandatory</timezone_validity><assumed_value>04:05:06Z</assumed_value>", "04:05:06Z")]
    public void GivenATemporalDefaultItsConstraintAdmits_WhenGenerated_ThenTheDefaultIsTaken(string rmType, string constraint, string expected)
    {
        string item = Item("at0001", TemporalItem(rmType, constraint));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe($$"""{"_type":"{{rmType}}","value":"{{expected}}"}""");
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData("2020-01-01T00:00:00", true, "2025-01-01T00:00:00", false, "2024-12-31T23:59:59")]
    [InlineData("2020-01-01T00:00:00", true, "2025-01-01T00:00:00", true, "2025-01-01T00:00:00")]
    [InlineData("2030-06-01T10:00:00Z", false, null, false, "2030-06-01T10:00:01Z")]
    [InlineData("2020-01-01T00:00:00Z", true, "2030-01-01T00:00:00Z", true, "2026-12-19T02:43:17Z")]
    public void GivenADateTimeRangeTheClockIsOutside_WhenGenerated_ThenTheNearestEndInsideIsTaken(string? lower, bool lowerIncluded, string? upper, bool upperIncluded, string expected)
    {
        SdtReadResult result = Generate(Item("at0001", DateTime(null, Range("range", lower, lowerIncluded, upper, upperIncluded))));

        Value(result).ShouldBe($$"""{"_type":"DV_DATE_TIME","value":"{{expected}}"}""");
    }

    [Theory]
    [InlineData("10:00:00", true, null, false, "10:00:00")]
    [InlineData("10:00:00", false, null, false, "10:00:01")]
    [InlineData(null, false, "01:00:00", true, "01:00:00")]
    [InlineData(null, false, "01:00:00", false, "00:59:59")]
    [InlineData("01:00:00", true, "05:00:00", true, "02:43:17")]
    public void GivenATimeRange_WhenGenerated_ThenTheClocksTimeOfDayIsComparedWithTheBoundsOnOneBasis(string? lower, bool lowerIncluded, string? upper, bool upperIncluded, string expected)
    {
        string item = Item("at0001", Time(null, Range("range", lower, lowerIncluded, upper, upperIncluded)));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe($$"""{"_type":"DV_TIME","value":"{{expected}}"}""");
        TemplateValid(result, item);
    }

    // M1-F86: with one zoned and one unzoned bound the template validator compares nothing and refuses every value
    // (unsupported-constraint); the coarse comparison here placed the clock inside such a range and returned it unchecked,
    // so the generator claimed an example the validator rejects. Each value now goes through the validator first.
    [Theory]
    [InlineData("DV_TIME", "01:00:00Z", "05:00:00")]
    [InlineData("DV_TIME", "01:00:00", "05:00:00Z")]
    [InlineData("DV_DATE_TIME", "2020-01-01T00:00:00Z", "2030-01-01T00:00:00")]
    [InlineData("DV_DATE_TIME", "2020-01-01T00:00:00", "2030-01-01T00:00:00Z")]
    public void GivenARangeWithOneZonedAndOneUnzonedBound_WhenGenerated_ThenNoExampleTheValidatorRejectsIsClaimed(string rmType, string lower, string upper)
    {
        string item = Item("at0001", TemporalOf(rmType, null, Range("range", lower, true, upper, true)));

        SdtReadResult result = Generate(item);

        if (result.IsSuccess)
        {
            TemplateValid(result, item);
        }
        else
        {
            result.Refusal().ShouldBe(new SdtIssue("/", "missing-evidence", "No admissible example value is known.", SdtIssueSeverity.Error));
        }
    }

    [Fact]
    public void GivenATimeRangeBelowMidnightExclusive_WhenGenerated_ThenSteppingOutOfTheDayIsMissingEvidenceAsNothingProvesItEmpty()
    {
        // No time of day lies below 00:00:00, but with one end the validator's comparison proves nothing, so the refusal
        // claims no emptiness.
        SdtReadResult result = Generate(Item("at0001", Time(null, Range("range", null, false, "00:00:00", false))));

        result.Refusal().ShouldBe(new SdtIssue("/", "missing-evidence", "No admissible example value is known.", SdtIssueSeverity.Error));
    }

    [Fact]
    public void GivenADateRangeBelowTheFirstRepresentableDay_WhenGenerated_ThenSteppingIsMissingEvidenceNotAnException()
    {
        // ISO 8601 has dates below 0001-01-01 (year 0000), which a DateTime cannot step to; the range is not shown empty.
        SdtReadResult result = Generate(Item("at0001", Date(null, Range("range", null, false, "0001-01-01", false))));

        result.Refusal().Code.ShouldBe("missing-evidence");
    }

    [Theory]
    [InlineData("DV_TIME", "10:00:00.5", true, "10:00:00.7", true, "10:00:00.5")]
    [InlineData("DV_DATE_TIME", "2020-01-01T10:00:00.5", true, "2020-01-01T10:00:00.7", true, "2020-01-01T10:00:00.5")]
    [InlineData("DV_TIME", "10:00:00.5", false, "10:00:00.7", false, "10:00:00.51")]
    [InlineData("DV_TIME", "10:00:00.5", false, "10:00:00.51", false, "10:00:00.509")]
    [InlineData("DV_TIME", "23:59:59", false, null, false, "23:59:59.1")]
    [InlineData("DV_DATE_TIME", "2020-01-01T23:59:59Z", false, "2020-01-02T00:00:00Z", false, "2020-01-01T23:59:59.1Z")]
    public void GivenARangeOnlyAFractionOfASecondAdmits_WhenGenerated_ThenAnInclusiveEndOrAValueJustInsideAnExclusiveOneIsTheExample(string rmType, string lower, bool lowerIncluded, string? upper, bool upperIncluded, string expected)
    {
        // No whole second lies in these ranges. An inclusive end as written, else one fractional digit past an exclusive
        // lower end (or just under an exclusive upper end), is checked by the validator instead.
        string item = Item("at0001", Ranged(rmType, Range("range", lower, lowerIncluded, upper, upperIncluded)));

        SdtReadResult result = Generate(item);

        Outcome(result, item, rmType, expected);
    }

    [Theory]
    [InlineData("DV_TIME", "10:00:00.7", true, "10:00:00.5", true)]
    [InlineData("DV_TIME", "10:00:01", true, "10:00:00", true)]
    [InlineData("DV_TIME", "10:00:00.5", true, "10:00:00.5", false)]
    [InlineData("DV_DATE", "2020-01-02", true, "2020-01-01", true)]
    [InlineData("DV_DATE_TIME", "2020-01-01T10:00:00.5Z", false, "2020-01-01T10:00:00.5Z", true)]
    public void GivenAReadableRangeWhoseUpperEndTheValidatorPlacesBelowItsLowerEnd_WhenGenerated_ThenUnsatisfiableConstraint(string rmType, string lower, bool lowerIncluded, string upper, bool upperIncluded)
    {
        string item = Item("at0001", Ranged(rmType, Range("range", lower, lowerIncluded, upper, upperIncluded)));

        Generate(item).Refusal().ShouldBe(new SdtIssue("/", "unsatisfiable-constraint", "The template constraint cannot be satisfied.", SdtIssueSeverity.Error));
    }

    [Theory]
    [InlineData("-5", true, "5", true, 0)]
    [InlineData("0", false, "10", false, 1)]
    [InlineData("3", true, null, true, 3)]
    [InlineData("-10", true, "-2", false, -3)]
    [InlineData(null, true, "-7", true, -7)]
    public void GivenACountRange_WhenGenerated_ThenItIsTheWholeNumberNearestToZeroInside(string? lower, bool lowerIncluded, string? upper, bool upperIncluded, long expected)
    {
        SdtReadResult result = Generate(Item("at0001", Count(Range("range", lower, lowerIncluded, upper, upperIncluded))));

        Value(result).ShouldBe($$"""{"_type":"DV_COUNT","magnitude":{{expected}}}""");
    }

    [Fact]
    public void GivenAnEmptyCountRange_WhenGenerated_ThenUnsatisfiableConstraint()
    {
        SdtReadResult result = Generate(Item("at0001", Count(Range("range", "4", false, "5", false))));

        result.Refusal().ShouldBe(new SdtIssue("/", "unsatisfiable-constraint", "The template constraint cannot be satisfied.", SdtIssueSeverity.Error));
    }

    [Fact]
    public void GivenQuantityRowsTheFirstOfWhichIsEmpty_WhenGenerated_ThenTheNextRowsNearestValueOnItsPrecisionGridIsTaken()
    {
        string empty = Row("cm", Range("magnitude", "5.0", false, "5.0", false));
        string exclusive = Row("mm", Range("magnitude", "0.1", false, "10.0", true), Range("precision", "2", true, "2", true));

        string item = Item("at0001", Quantity(empty, exclusive));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":0.11,"precision":2,"units":"mm"}""");
        TemplateValid(result, item);
    }

    [Fact]
    public void GivenANegativeQuantityRangeWithAnExclusiveUpperEnd_WhenGenerated_ThenItStepsOneGridUnitInward()
    {
        SdtReadResult result = Generate(Item("at0001", Quantity(Row("kg", Range("magnitude", "-50.0", true, "-1.5", false), Range("precision", "1", true, "1", true)))));

        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":-1.6,"precision":1,"units":"kg"}""");
    }

    [Fact]
    public void GivenAPrecisionRangeWhoseLowestPrecisionHasNoGridPointInTheMagnitudeRange_WhenGenerated_ThenAFinerAllowedPrecisionIsTaken()
    {
        string item = Item("at0001", Quantity(Row("mm", Range("magnitude", "0.11", true, "0.12", true), Range("precision", "0", true, "2", true))));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":0.11,"precision":2,"units":"mm"}""");
        TemplateValid(result, item);
    }

    [Fact]
    public void GivenAPrecisionRangeWithAnExclusiveLowerEndAtZero_WhenGenerated_ThenThatPrecisionIsNotWritten()
    {
        string item = Item("at0001", Quantity(Row("mm", Range("magnitude", "0.0", true, "10.0", true), Range("precision", "0", false, "2", true))));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":0,"precision":1,"units":"mm"}""");
        TemplateValid(result, item);
    }

    [Fact]
    public void GivenAQuantityRowWithoutPrecision_WhenGenerated_ThenTheMagnitudeIsTheNearestToZeroNotTheFirstWholeNumber()
    {
        SdtReadResult result = Generate(Item("at0001", Quantity(Row("mm", Range("magnitude", "0.5", true, "2.0", true)))));

        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":0.5,"units":"mm"}""");
    }

    [Fact]
    public void GivenALargeMagnitudeBoundAtTheFinestPrecision_WhenGenerated_ThenItIsTakenWithoutOverflow()
    {
        string item = Item("at0001", Quantity(Row("mm", Range("magnitude", "1.0E20", true, "1.0E21", true), Range("precision", "15", true, "15", true))));

        SdtReadResult result = Generate(item);

        DvQuantity quantity = QuantityOf(result);
        (quantity.Magnitude, quantity.Precision, quantity.Units).ShouldBe((1e20, (int?)15, "mm"));
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData("1.0E28", true, "2.0E28", 1e28)]
    [InlineData("7.922816251426433E28", false, "7.922816251426434E28", 7.922816251426434e28)]
    [InlineData("7.922816251426434E28", false, "8.0E28", 7.922816251426436e28)]
    [InlineData("1.0E30", true, "2.0E30", 1e30)]
    [InlineData("-2.0E30", true, "-1.0E30", -1e30)]
    public void GivenAMagnitudeNearOrBeyondTheDecimalLimit_WhenGenerated_ThenTheNearestAdmittedDoubleIsTaken(
        string lower, bool lowerIncluded, string upper, double expected)
    {
        string item = Item("at0001", Quantity(Row("mm", Range("magnitude", lower, lowerIncluded, upper, true), Range("precision", "0", true, "15", true))));

        SdtReadResult result = Generate(item);

        DvQuantity quantity = QuantityOf(result);
        (quantity.Magnitude, quantity.Precision).ShouldBe((expected, (int?)0));
        TemplateValid(result, item);
    }

    [Fact]
    public void GivenAdjacentExcludedDoublesBeyondDecimal_WhenGenerated_ThenTheNextQuantityRowIsTaken()
    {
        string empty = Row("kg", Range("magnitude", "1.0E30", false, "1.0000000000000002E30", false));
        string item = Item("at0001", Quantity(empty, Row("g", Range("magnitude", "1.0E30", false, "2.0E30", true))));

        SdtReadResult result = Generate(item);

        DvQuantity quantity = QuantityOf(result);
        (quantity.Magnitude, quantity.Units).ShouldBe((1.0000000000000002e30, "g"));
        TemplateValid(result, item);
    }

    [Fact]
    public void GivenALargeExclusiveLowerEndAtTheFinestPrecision_WhenGenerated_ThenTheMagnitudeIsTheNextDoubleNotTheEndItRoundsBackOnto()
    {
        // One grid step of 1e-15 above 1e12 is not a double of its own: it would be stored as the excluded end itself.
        string item = Item("at0001", Quantity(Row("mm", Range("magnitude", "1.0E12", false, null, false), Range("precision", "15", true, "15", true))));

        SdtReadResult result = Generate(item);

        DvQuantity quantity = QuantityOf(result);
        (quantity.Magnitude, quantity.Precision, quantity.Units).ShouldBe((Math.BitIncrement(1e12), (int?)15, "mm"));
        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":1000000000000.0001,"precision":15,"units":"mm"}""");
        double.Parse("1000000000000.0001", System.Globalization.CultureInfo.InvariantCulture).ShouldBe(quantity.Magnitude);
        TemplateValid(result, item);
    }

    [Fact]
    public void GivenARowWithNoDoubleBetweenItsExclusiveEnds_WhenGenerated_ThenTheNextRowIsTakenAtItsNextDouble()
    {
        // 1000000000000.0001 reads as the double after 1e12: the first row holds decimals but no double.
        string empty = Row("kg", Range("magnitude", "1.0E12", false, "1000000000000.0001", false));
        string wider = Row("g", Range("magnitude", "1.0E12", false, null, false));
        string item = Item("at0001", Quantity(empty, wider));

        SdtReadResult result = Generate(item);

        DvQuantity quantity = QuantityOf(result);
        (quantity.Magnitude, quantity.Precision, quantity.Units).ShouldBe((Math.BitIncrement(1e12), (int?)null, "g"));
        TemplateValid(result, item);
    }

    [Fact]
    public void GivenOnlyARowWithNoDoubleBetweenItsExclusiveEnds_WhenGenerated_ThenUnsatisfiableConstraint()
    {
        SdtReadResult result = Generate(Item("at0001", Quantity(Row("kg", Range("magnitude", "1.0E12", false, "1000000000000.0001", false)))));

        result.Refusal().ShouldBe(new SdtIssue("/", "unsatisfiable-constraint", "The template constraint cannot be satisfied.", SdtIssueSeverity.Error));
    }

    [Fact]
    public void GivenAnInclusiveLowerEndWithMoreDigitsThanFifteen_WhenGenerated_ThenTheMagnitudeIsNotBelowTheStoredEnd()
    {
        // 0.30000000000000004 is the double above 0.3; a bound rounded to fifteen digits would admit 0.3, below it.
        string item = Item("at0001", Quantity(Row("mm", Range("magnitude", "0.30000000000000004", true, "1.0", true), Range("precision", "1", true, "1", true))));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":0.4,"precision":1,"units":"mm"}""");
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData("-1.0E-30", "1.0")]
    [InlineData("-1.0E300", "1.0E300")]
    public void GivenAMagnitudeRangeAdmittingZeroWithAnEndThatHasNoDecimalForm_WhenGenerated_ThenTheMagnitudeIsZero(string lower, string upper)
    {
        // -1e-30 is finer than decimal's 28 places and 1e300 beyond its range: neither end is a decimal, yet zero is inside.
        string item = Item("at0001", Quantity(Row("mm", Range("magnitude", lower, true, upper, true))));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":0,"units":"mm"}""");
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData("-1.0E-30", "1.0")]
    [InlineData("-1.0E300", "1.0E300")]
    public void GivenARatioNumeratorRangeAdmittingZeroWithAnEndThatHasNoDecimalForm_WhenGenerated_ThenTheNumeratorIsZero(string lower, string upper)
    {
        string item = Item("at0001", Proportion("numerator", Range("range", lower, true, upper, true), 0));

        SdtReadResult result = Generate(item);

        DvProportion proportion = ProportionOf(result);
        (proportion.Numerator, proportion.Type).ShouldBe((0d, 0));
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData(0, "-2", true, -2d)]
    [InlineData(3, "-2", true, -2d)]
    [InlineData(0, "0", true, -0.000001)]
    [InlineData(3, "0", true, -1d)]
    [InlineData(0, "-2", false, -2.000001)]
    [InlineData(3, "-2", false, -3d)]
    [InlineData(0, "0.0000001", true, -0.000001)]
    [InlineData(3, "0.5", true, -1d)]
    public void GivenNoPositiveDenominatorOnTheGrid_WhenGenerated_ThenTheNearestAdmittedNegativeIsTaken(
        int type, string upper, bool included, double expected)
    {
        string item = Item("at0001", Proportion("denominator", Range("range", "-10", included, upper, included), type));

        SdtReadResult result = Generate(item);

        DvProportion proportion = ProportionOf(result);
        proportion.Type.ShouldBe(type);
        proportion.Denominator.ShouldNotBe(0d);
        proportion.Denominator.ShouldBe(expected);
        TemplateValid(result, item);
    }

    [Fact]
    public void GivenAnExclusiveLowerEndFinerThanADecimal_WhenGenerated_ThenTheMagnitudeIsTheFirstGridPointAboveIt()
    {
        // 1e-30 has no decimal form: the search starts from the nearest decimal (0) and keeps only a double above the end.
        string item = Item("at0001", Quantity(Row("mm", Range("magnitude", "1.0E-30", false, "1.0", true), Range("precision", "2", true, "2", true))));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":0.01,"precision":2,"units":"mm"}""");
        TemplateValid(result, item);
    }

    [Fact]
    public void GivenAnAssumedQuantityOffTheRowsPrecisionGrid_WhenGenerated_ThenTheRowsOwnValueIsTakenInstead()
    {
        string row = Row("kg", Range("magnitude", "0.0", true, "10.0", true), Range("precision", "0", true, "0", true));

        SdtReadResult result = Generate(Item("at0001", QuantityWithDefault("<magnitude>1.25</magnitude><units>kg</units>", row)));

        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":0,"precision":0,"units":"kg"}""");
    }

    [Fact]
    public void GivenAnAssumedQuantityWhosePrecisionTheRowForbids_WhenGenerated_ThenTheRowsOwnValueIsTakenInstead()
    {
        string row = Row("kg", Range("magnitude", "0.0", true, "10.0", true), Range("precision", "0", true, "1", true));

        SdtReadResult result = Generate(Item("at0001", QuantityWithDefault("<magnitude>2.0</magnitude><units>kg</units><precision>3</precision>", row)));

        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":0,"precision":0,"units":"kg"}""");
    }

    [Fact]
    public void GivenAnAssumedQuantityOfALaterRow_WhenGenerated_ThenTheLegalDefaultIsPreferredToTheFirstRowsValue()
    {
        string first = Row("cm", Range("magnitude", "0.0", true, "10.0", true));
        string second = Row("kg", Range("magnitude", "0.0", true, "10.0", true));

        SdtReadResult result = Generate(Item("at0001", QuantityWithDefault("<magnitude>4.0</magnitude><units>kg</units>", first, second)));

        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":4,"units":"kg"}""");
    }

    [Fact]
    public void GivenALegalAssumedQuantity_WhenGenerated_ThenItIsTakenWithItsOwnPrecision()
    {
        string row = Row("kg", Range("magnitude", "0.0", true, "10.0", true), Range("precision", "0", true, "2", true));

        string item = Item("at0001", QuantityWithDefault("<magnitude>2.5</magnitude><units>kg</units><precision>2</precision>", row));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":2.5,"precision":2,"units":"kg"}""");
        TemplateValid(result, item);
    }

    [Fact]
    public void GivenAQuantityWithoutUnitRows_WhenGenerated_ThenMissingEvidence()
    {
        SdtReadResult result = Generate(Item("at0001", UnitlessQuantity()));

        result.Refusal().ShouldBe(new SdtIssue("/", "missing-evidence", "No admissible example value is known.", SdtIssueSeverity.Error));
    }

    [Fact]
    public void GivenLocalCodes_WhenGenerated_ThenTheFirstCodeIsTakenWithItsOwnLabelAndTerminology()
    {
        string terms = Terms + Term("at0010", "Low") + Term("at0011", "High");

        SdtReadResult result = Generate(Item("at0001", CodedText("local", "at0010", "at0011")), terms);

        Value(result).ShouldBe("""{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"at0010","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"}},"value":"Low"}""");
    }

    [Fact]
    public void GivenALocalCodedDefaultOnALaterCode_WhenGenerated_ThenThatCodeIsTakenWithItsOwnLabelAndTerminology()
    {
        string terms = Terms + Term("at0010", "Low") + Term("at0011", "High");
        string item = Item("at0001", CodedTextWithDefault("at0011", "at0010", "at0011"));

        SdtReadResult result = Generate(item, terms);

        Value(result).ShouldBe("""{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"at0011","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"}},"value":"High"}""");
    }

    [Fact]
    public void GivenALocalCodedDefaultTheListDoesNotHold_WhenGenerated_ThenTheFirstListedCodeIsTaken()
    {
        string terms = Terms + Term("at0010", "Low") + Term("at0011", "High") + Term("at0012", "Other");
        string item = Item("at0001", CodedTextWithDefault("at0012", "at0010", "at0011"));

        SdtReadResult result = Generate(item, terms);

        Value(result).ShouldBe("""{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"at0010","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"}},"value":"Low"}""");
    }

    [Fact]
    public void GivenAnOrdinalDefaultNoRowHolds_WhenGenerated_ThenTheFirstRowsCompleteTupleIsTaken()
    {
        string terms = Terms + Term("at0010", "One") + Term("at0011", "Two") + Term("at0012", "Three");
        string item = Item("at0001", Ordinal([(1, "at0010"), (2, "at0011")], assumed: (3, "at0012")));

        DvOrdinal ordinal = OrdinalOf(Generate(item, terms));

        (ordinal.Value, ordinal.Symbol!.Value, ordinal.Symbol.DefiningCode!.CodeString).ShouldBe((1, "One", "at0010"));
    }

    [Fact]
    public void GivenOrdinalRowsOutOfOrdinalOrder_WhenGenerated_ThenTheFirstRowInTemplateOrderIsTakenAsOneTuple()
    {
        string terms = Terms + Term("at0010", "One") + Term("at0011", "Two");
        string item = Item("at0001", Ordinal([(2, "at0011"), (1, "at0010")]));

        DvOrdinal ordinal = OrdinalOf(Generate(item, terms));

        (ordinal.Value, ordinal.Symbol!.Value, ordinal.Symbol.DefiningCode!.CodeString, ordinal.Symbol.DefiningCode.TerminologyId!.Value).ShouldBe((2, "Two", "at0011", "local"));
    }

    [Fact]
    public void GivenAnOrdinalDefaultOnALaterRow_WhenGenerated_ThenThatRowsCompleteTupleIsTaken()
    {
        string terms = Terms + Term("at0010", "One") + Term("at0011", "Two") + Term("at0012", "Three");
        string item = Item("at0001", Ordinal([(1, "at0010"), (2, "at0011"), (3, "at0012")], assumed: (3, "at0012")));

        DvOrdinal ordinal = OrdinalOf(Generate(item, terms));

        (ordinal.Value, ordinal.Symbol!.Value, ordinal.Symbol.DefiningCode!.CodeString, ordinal.Symbol.DefiningCode.TerminologyId!.Value).ShouldBe((3, "Three", "at0012", "local"));
    }

    [Fact]
    public void GivenACountDefaultAwayFromZero_WhenGenerated_ThenTheDefaultIsTakenRatherThanTheNearestToZero()
    {
        SdtReadResult result = Generate(Item("at0001", ExampleOpt.Value("DV_COUNT", "magnitude", "INTEGER", $"""<item xsi:type="C_INTEGER">{Range("range", "-5", true, "5", true)}<assumed_value>3</assumed_value></item>""")));

        Value(result).ShouldBe("""{"_type":"DV_COUNT","magnitude":3}""");
    }

    [Theory]
    [InlineData("""<range><lower_included>true</lower_included><upper_included>true</upper_included><lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded><lower>-5</lower><upper>5</upper></range><assumed_value>500</assumed_value>""", 0)]
    [InlineData("""<list>1</list><list>2</list><assumed_value>7</assumed_value>""", 1)]
    [InlineData("""<list>4</list><list>9</list><range><lower_included>true</lower_included><upper_included>true</upper_included><lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded><lower>0</lower><upper>5</upper></range><assumed_value>9</assumed_value>""", 4)]
    [InlineData("""<list>9</list><list>4</list><range><lower_included>true</lower_included><upper_included>true</upper_included><lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded><lower>0</lower><upper>5</upper></range><assumed_value>7</assumed_value>""", 4)]
    [InlineData("""<list>9</list><list>4</list><range><lower_included>true</lower_included><upper_included>true</upper_included><lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded><lower>0</lower><upper>5</upper></range>""", 4)]
    public void GivenACountDefaultItsConstraintForbids_WhenGenerated_ThenTheCountsOwnChoiceIsTakenInstead(string magnitude, long expected)
    {
        string item = Item("at0001", ExampleOpt.Value("DV_COUNT", "magnitude", "INTEGER", $"""<item xsi:type="C_INTEGER">{magnitude}</item>"""));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe($$"""{"_type":"DV_COUNT","magnitude":{{expected}}}""");
        TemplateValid(result, item);
    }

    [Fact]
    public void GivenACountListNoMemberOfWhichIsInItsRange_WhenGenerated_ThenUnsatisfiableConstraint()
    {
        string magnitude = $"<list>9</list><list>8</list>{Range("range", "0", true, "5", true)}";

        SdtReadResult result = Generate(Item("at0001", ExampleOpt.Value("DV_COUNT", "magnitude", "INTEGER", $"""<item xsi:type="C_INTEGER">{magnitude}</item>""")));

        result.Refusal().ShouldBe(new SdtIssue("/", "unsatisfiable-constraint", "The template constraint cannot be satisfied.", SdtIssueSeverity.Error));
    }

    [Theory]
    [InlineData("false", "true", "true", false)]
    [InlineData("true", "false", "false", true)]
    public void GivenABooleanDefaultItsConstraintForbids_WhenGenerated_ThenTheOnlyValidValueIsTakenInstead(string trueValid, string falseValid, string assumed, bool expected)
    {
        string item = Item("at0001", ExampleOpt.Value("DV_BOOLEAN", "value", "BOOLEAN", $"""<item xsi:type="C_BOOLEAN"><true_valid>{trueValid}</true_valid><false_valid>{falseValid}</false_valid><assumed_value>{assumed}</assumed_value></item>"""));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe($$"""{"_type":"DV_BOOLEAN","value":{{(expected ? "true" : "false")}}}""");
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<assumed_value>true</assumed_value>")]
    public void GivenABooleanNeitherOfWhoseValuesIsValid_WhenGenerated_ThenUnsatisfiableConstraint(string assumed)
    {
        // The web template lists a boolean's one valid value, and nothing when both or neither are: the source constraint
        // tells neither from both.
        string item = Item("at0001", ExampleOpt.Value("DV_BOOLEAN", "value", "BOOLEAN", $"""<item xsi:type="C_BOOLEAN"><true_valid>false</true_valid><false_valid>false</false_valid>{assumed}</item>"""));

        Generate(item).Refusal().ShouldBe(new SdtIssue("/", "unsatisfiable-constraint", "The template constraint cannot be satisfied.", SdtIssueSeverity.Error));
    }

    [Theory]
    [InlineData("<pattern>PTHMS</pattern><assumed_value>P5D</assumed_value>", "PT0S")]
    [InlineData("<range><lower_included>true</lower_included><upper_included>true</upper_included><lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded><lower>PT0S</lower><upper>PT30M</upper></range><assumed_value>PT1H</assumed_value>", "PT0S")]
    [InlineData("<range><lower_included>true</lower_included><upper_included>true</upper_included><lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded><lower>PT1H</lower><upper>PT2H</upper></range><assumed_value>PT30M</assumed_value>", "PT1H")]
    public void GivenADurationDefaultItsConstraintForbids_WhenGenerated_ThenTheDurationsOwnChoiceIsTakenInstead(string constraint, string expected)
    {
        string item = Item("at0001", ExampleOpt.Value("DV_DURATION", "value", "DURATION", $"""<item xsi:type="C_DURATION">{constraint}</item>"""));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe($$"""{"_type":"DV_DURATION","value":"{{expected}}"}""");
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData("<pattern>PTM</pattern>", "PT1H", true, "PT60M")]
    [InlineData("", "PT0S", false, "PT1S")]
    public void GivenADurationWhoseZeroAndInclusiveBoundItsConstraintForbids_WhenGenerated_ThenTheFirstFixedCandidateItAdmitsIsTaken(string pattern, string lower, bool lowerIncluded, string expected)
    {
        // PT1H is outside the pattern PTM, but the same bound in minutes is not; zero is excluded, one second past it is not.
        string item = Item("at0001", ExampleOpt.Value("DV_DURATION", "value", "DURATION", $"""<item xsi:type="C_DURATION">{pattern}{Range("range", lower, lowerIncluded, null, false)}</item>"""));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe($$"""{"_type":"DV_DURATION","value":"{{expected}}"}""");
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData("", null, false, "PT0S", false)]
    [InlineData("<pattern>PY</pattern>", "PT1S", true, "PT2S", true)]
    public void GivenADurationNoFixedCandidateMeets_WhenGenerated_ThenMissingEvidenceRatherThanAClaimItIsUnsatisfiable(string pattern, string? lower, bool lowerIncluded, string? upper, bool upperIncluded)
    {
        // Below an excluded zero lie only negative durations, and whole years never fall within two seconds; neither is a
        // candidate, and the generator has not shown that nothing else is.
        string item = Item("at0001", ExampleOpt.Value("DV_DURATION", "value", "DURATION", $"""<item xsi:type="C_DURATION">{pattern}{Range("range", lower, lowerIncluded, upper, upperIncluded)}</item>"""));

        Generate(item).Refusal().ShouldBe(new SdtIssue("/", "missing-evidence", "No admissible example value is known.", SdtIssueSeverity.Error));
    }

    [Theory]
    [InlineData("PT2H", true, "PT1H", true)]
    [InlineData("PT1H", true, "PT60M", false)]
    public void GivenADurationRangeWithNoValueBetweenItsBounds_WhenGenerated_ThenUnsatisfiableConstraint(string lower, bool lowerIncluded, string upper, bool upperIncluded)
    {
        string item = Item("at0001", ExampleOpt.Value("DV_DURATION", "value", "DURATION", $"""<item xsi:type="C_DURATION">{Range("range", lower, lowerIncluded, upper, upperIncluded)}</item>"""));

        Generate(item).Refusal().ShouldBe(new SdtIssue("/", "unsatisfiable-constraint", "The template constraint cannot be satisfied.", SdtIssueSeverity.Error));
    }

    [Theory]
    [InlineData("DV_TIME", "10:00:00.0000000000000000000000000001", "10:00:00.0000000000000000000000000002")]
    [InlineData("DV_DATE_TIME", "2020-01-01T10:00:00.0000000000000000000000000001", "2020-01-01T10:00:00.0000000000000000000000000002")]
    [InlineData("DV_DURATION", "PT10H0.0000000000000000000000000001S", "PT10H0.0000000000000000000000000002S")]
    public void GivenARangeWhoseEndsDifferOnlyBeyondDecimalPrecision_WhenGenerated_ThenItsInclusiveLowerEndIsTheExample(string rmType, string lower, string upper)
    {
        // Folded into a decimal (or a DateTime tick) the ends are equal and the range looks empty; the validator compares
        // them exactly and admits the lower end.
        string item = Item("at0001", Ranged(rmType, Range("range", lower, true, upper, false)));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe($$"""{"_type":"{{rmType}}","value":"{{lower}}"}""");
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData("DV_TIME", "10:00:00.0000000000000000000000000002", true, "10:00:00.0000000000000000000000000001", true)]
    [InlineData("DV_TIME", "10:00:00.0000000000000000000000000001", true, "10:00:00.0000000000000000000000000001", false)]
    [InlineData("DV_DATE_TIME", "2020-01-01T10:00:00.0000000000000000000000000002", true, "2020-01-01T10:00:00.0000000000000000000000000001", true)]
    [InlineData("DV_DURATION", "PT10H0.0000000000000000000000000002S", true, "PT10H0.0000000000000000000000000001S", true)]
    [InlineData("DV_DURATION", "PT10H0.0000000000000000000000000001S", false, "PT10H0.0000000000000000000000000001S", true)]
    public void GivenARangeWhoseUpperEndTheValidatorPlacesBelowItsLowerEnd_WhenGenerated_ThenUnsatisfiableConstraint(string rmType, string lower, bool lowerIncluded, string upper, bool upperIncluded)
    {
        // The validator's own comparison shows the upper end below the lower end, or equal to it with an end excluded:
        // no value lies between them.
        string item = Item("at0001", Ranged(rmType, Range("range", lower, lowerIncluded, upper, upperIncluded)));

        Generate(item).Refusal().ShouldBe(new SdtIssue("/", "unsatisfiable-constraint", "The template constraint cannot be satisfied.", SdtIssueSeverity.Error));
    }

    [Theory]
    [InlineData("DV_TIME", "10:00:00.")]
    [InlineData("DV_DATE_TIME", "2020-01-01T10:00:00.")]
    public void GivenATemporalRangeEndWithATenThousandDigitFraction_WhenGenerated_ThenMissingEvidenceWithinTheBudgetRatherThanAClaimItIsUnsatisfiable(string rmType, string prefix)
    {
        // The end is longer than any the generator reads, so it is neither scanned nor proven to admit nothing.
        string lower = prefix + new string('0', 9_999) + "1";
        string item = Item("at0001", Ranged(rmType, Range("range", lower, true, null, false)));

        Generate(item).Refusal().ShouldBe(new SdtIssue("/", "missing-evidence", "No admissible example value is known.", SdtIssueSeverity.Error));
    }

    [Fact]
    public void GivenADurationRangeEndWithATenThousandDigitFraction_WhenGenerated_ThenItsCandidatesAreDerivedWithinTheBudgetWithoutThrowing()
    {
        // One second with 10,000 fractional zeros is exact in a decimal, so the end itself is admitted; a final 1 makes it
        // inexact, so neither the RM nor the validator reads that end and no candidate is admitted.
        string exact = "PT1." + new string('0', 10_000) + "S";
        string inexact = "PT1." + new string('0', 9_999) + "1S";
        string exactItem = Item("at0001", Ranged("DV_DURATION", Range("range", exact, true, null, false)));
        string inexactItem = Item("at0001", Ranged("DV_DURATION", Range("range", "PT1S", true, inexact, true)));

        SdtReadResult result = Generate(exactItem);

        Value(result).ShouldBe($$"""{"_type":"DV_DURATION","value":"{{exact}}"}""");
        TemplateValid(result, exactItem);
        Generate(inexactItem).Refusal().ShouldBe(new SdtIssue("/", "missing-evidence", "No admissible example value is known.", SdtIssueSeverity.Error));
    }

    [Theory]
    [InlineData("PT79228162514264337593543950335S", false, null, false, "missing-evidence")]
    [InlineData("PT79228162514264337593543950335S", true, null, false, "PT79228162514264337593543950335S")]
    [InlineData("P1DT79228162514264337593543950335S", false, null, false, "missing-evidence")]
    [InlineData("P1DT79228162514264337593543950335S", true, null, false, "P1DT79228162514264337593543950335S")]
    [InlineData("P2147483647Y2147483647M2147483647W2147483647DT2147483647H2147483647M79228162514264337593543950335S", true, null, false, "P2147483647Y2147483647M2147483647W2147483647DT2147483647H2147483647M79228162514264337593543950335S")]
    [InlineData("P79228162514264337593543950335Y", false, null, false, "missing-evidence")]
    [InlineData("P79228162514264337593543950335Y", true, null, false, "missing-evidence")]
    public void GivenADurationRangeEndPastDecimalsRange_WhenGenerated_ThenAnAdmittedExampleOrMissingEvidenceNotAnException(string lower, bool lowerIncluded, string? upper, bool upperIncluded, string outcome)
    {
        // One second inside an exclusive end of decimal.MaxValue seconds, or an end's seconds of decimal.MaxValue added to
        // its other components, passes decimal's range: that candidate is skipped, and the end as written is still checked
        // by the validator. Years past an int are no RM duration, so nothing is folded and no candidate passes.
        string item = Item("at0001", Ranged("DV_DURATION", Range("range", lower, lowerIncluded, upper, upperIncluded)));

        SdtReadResult result = Generate(item);

        Outcome(result, item, "DV_DURATION", outcome);
    }

    [Theory]
    [InlineData("DV_DATE_TIME", "0001-01-01T00:00:00+14:00", true, "9999-12-31T23:59:59-14:00", true, "2026-12-19T02:43:17Z")]
    [InlineData("DV_DATE_TIME", "9999-12-31T23:59:59Z", false, null, false, "9999-12-31T23:59:59.1Z")]
    [InlineData("DV_DATE_TIME", null, false, "0001-01-01T00:00:00Z", false, "missing-evidence")]
    [InlineData("DV_DATE", "9999-12-31", false, null, false, "missing-evidence")]
    [InlineData("DV_TIME", "23:59:59Z", false, null, false, "23:59:59.1Z")]
    [InlineData("DV_TIME", "00:00:00+14:00", true, null, false, "missing-evidence")]
    [InlineData("DV_DATE_TIME", "0000-01-01T00:00:00Z", true, null, false, "missing-evidence")]
    [InlineData("DV_DATE", "0000-01-01", true, null, false, "missing-evidence")]
    public void GivenATemporalRangeEndAtTheEdgeOfTheRepresentableRange_WhenGenerated_ThenAnAdmittedExampleOrARefusalNotAnException(string rmType, string? lower, bool lowerIncluded, string? upper, bool upperIncluded, string outcome)
    {
        // UTC normalization or one step past these ends leaves DateTime's range or the day, and the validator cannot place
        // a year-0000 bound on a DateTime; none of these may throw.
        string item = Item("at0001", Ranged(rmType, Range("range", lower, lowerIncluded, upper, upperIncluded)));

        SdtReadResult result = Generate(item);

        Outcome(result, item, rmType, outcome);
    }

    [Fact]
    public void GivenAYear0000RangeEndAndAnAssumedValue_WhenGenerated_ThenTheAssumedValuesCheckIsNoExceptionEither()
    {
        // The assumed value is compared with the year-0000 end before any range path; that check decides nothing.
        string item = Item("at0001", TemporalItem("DV_DATE", Range("range", "0000-01-01", true, null, false) + "<assumed_value>2001-02-03</assumed_value>"));

        Generate(item).Refusal().Code.ShouldBe("missing-evidence");
    }

    [Fact]
    public void GivenADurationDefaultItsConstraintAdmits_WhenGenerated_ThenTheDefaultIsTaken()
    {
        string item = Item("at0001", ExampleOpt.Value("DV_DURATION", "value", "DURATION", """<item xsi:type="C_DURATION"><pattern>PTHM</pattern><assumed_value>PT10M</assumed_value></item>"""));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe("""{"_type":"DV_DURATION","value":"PT10M"}""");
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData("DV_DATE_TIME", "", "2001-02-03T04:05:06Z", "2001-02-03T04:05:06Z")]
    [InlineData("DV_DATE", "", "2001-02-03", "2001-02-03")]
    [InlineData("DV_TIME", "", "04:05:06", "04:05:06")]
    [InlineData("DV_DATE_TIME", "<pattern>YYYY-MM-DDTHH:MM:SS</pattern>", "2001-02-03T04:05:06Z", "2001-02-03T04:05:06Z")]
    [InlineData("DV_DATE_TIME", "<pattern>YYYY-MM-DD</pattern>", "2001-02-03T04:05:06Z", "2026-12-19")]
    [InlineData("DV_DATE_TIME", "", "not a date time", "2026-12-19T02:43:17Z")]
    [InlineData("DV_DATE", "<range><lower_included>true</lower_included><upper_included>false</upper_included><lower_unbounded>false</lower_unbounded><upper_unbounded>true</upper_unbounded><lower>2020-01-01</lower></range>", "2001-02-03", "2026-12-19")]
    public void GivenATemplateLevelTemporalDefault_WhenGenerated_ThenItIsTakenOnlyWhereItsConstraintAdmitsIt(string rmType, string constraint, string preset, string expected)
    {
        string item = Item("at0001", TemporalItem(rmType, constraint));

        SdtReadResult result = ExampleHarness.Generate(WithDefault(item, rmType, preset));

        Value(result).ShouldBe($$"""{"_type":"{{rmType}}","value":"{{expected}}"}""");
        TemplateValid(result, item);
    }

    [Fact]
    public void GivenATemplateLevelDefaultOnAnUnconstrainedDate_WhenGenerated_ThenItIsTakenWhereItIsADate()
    {
        string item = Item("at0001", Complex("DV_DATE", string.Empty, lower: 1));

        Value(ExampleHarness.Generate(WithDefault(item, "DV_DATE", "2001-02-03"))).ShouldBe("""{"_type":"DV_DATE","value":"2001-02-03"}""");
        Value(ExampleHarness.Generate(WithDefault(item, "DV_DATE", "2001-02-03T04"))).ShouldBe("""{"_type":"DV_DATE","value":"2026-12-19"}""");
    }

    [Fact]
    public void GivenAnExternalCodeListWithoutLabels_WhenGenerated_ThenUnresolvedTermRatherThanAGuessedDisplay()
    {
        SdtReadResult result = Generate(Item("at0001", CodedText("SNOMED-CT", "271649006")));

        result.Refusal().ShouldBe(new SdtIssue("/", "unresolved-term", "Term cannot be resolved.", SdtIssueSeverity.Error));
    }

    [Theory]
    [InlineData("<list>Alpha</list><list>Beta</list>", "Alpha")]
    [InlineData("<list>Alpha</list><list>Beta</list><assumed_value>Beta</assumed_value>", "Beta")]
    [InlineData("<pattern>Ex.*</pattern>", "Example text")]
    [InlineData("<pattern>[A-Z][a-z]+</pattern><list>example</list><list>Gamma</list>", "Gamma")]
    public void GivenAMergedCodedTextWhoseCodeHasNoDisplay_WhenGenerated_ThenItsFreeTextMeetsTheTextBranchConstraint(string text, string expected)
    {
        string item = Item("at0001", CodedText("SNOMED-CT", "271649006") + ExampleOpt.Value("DV_TEXT", "value", "STRING", $"""<item xsi:type="C_STRING">{text}</item>"""));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe($$"""{"_type":"DV_TEXT","value":"{{expected}}"}""");
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData("<pattern>[0-9]+</pattern>")]
    [InlineData("<pattern>[0-9]+</pattern><list>Alpha</list>")]
    public void GivenAMergedCodedTextWhoseTextBranchAdmitsNoKnownText_WhenGenerated_ThenUnsatisfiableConstraint(string text)
    {
        SdtReadResult result = Generate(Item("at0001", CodedText("SNOMED-CT", "271649006") + ExampleOpt.Value("DV_TEXT", "value", "STRING", $"""<item xsi:type="C_STRING">{text}</item>""")));

        result.Refusal().ShouldBe(new SdtIssue("/", "unsatisfiable-constraint", "The template constraint cannot be satisfied.", SdtIssueSeverity.Error));
    }

    [Fact]
    public void GivenAFreeText_WhenGenerated_ThenItIsTheFixedSyntheticText()
    {
        SdtReadResult result = Generate(Item("at0001", Complex("DV_TEXT", string.Empty, lower: 1)));

        Value(result).ShouldBe("""{"_type":"DV_TEXT","value":"Example text"}""");
    }

    [Theory]
    [InlineData("[A-Za-z ]+")]
    [InlineData("Example.*")]
    public void GivenATextPatternTheSyntheticTextMatches_WhenGenerated_ThenTheSyntheticTextIsUsed(string pattern) =>
        Value(Generate(Item("at0001", PatternText(pattern)))).ShouldBe("""{"_type":"DV_TEXT","value":"Example text"}""");

    [Theory]
    [InlineData("[0-9]+")]
    [InlineData("(unclosed")]
    public void GivenATextPatternTheSyntheticTextDoesNotMatch_WhenGenerated_ThenUnsatisfiableConstraint(string pattern) =>
        Generate(Item("at0001", PatternText(pattern))).Refusal().Code.ShouldBe("unsatisfiable-constraint");

    [Theory]
    [InlineData("<pattern></pattern>")]
    [InlineData("<pattern></pattern><list>Alpha</list><list_open>true</list_open>")]
    public void GivenAnExplicitEmptyTextPattern_WhenGenerated_ThenUnsatisfiableConstraintAsTheValidatorAdmitsOnlyEmptyText(string text)
    {
        // The web template writes no empty pattern, but the template validator keeps it: it admits only the empty text,
        // which no text value may be.
        Generate(Item("at0001", ExampleOpt.Value("DV_TEXT", "value", "STRING", $"""<item xsi:type="C_STRING">{text}</item>""")))
            .Refusal().ShouldBe(new SdtIssue("/", "unsatisfiable-constraint", "The template constraint cannot be satisfied.", SdtIssueSeverity.Error));
    }

    [Theory]
    [InlineData("Ex)(ample text")]
    [InlineData("a)|(Example text")]
    public void GivenATextPatternThatCompilesOnlyInsideTheWholeStringWrapper_WhenGenerated_ThenUnsatisfiableConstraintAsTheValidatorRejectsEveryText(string pattern)
    {
        // Wrapped as \A(?:...)\z the pattern compiles and matches the synthetic text, but the template validator compiles it
        // on its own first, finds it invalid and rejects every text: no text the example could write is valid.
        Generate(Item("at0001", PatternText(pattern))).Refusal().Code.ShouldBe("unsatisfiable-constraint");
        Generate(Item("at0001", CodedText("SNOMED-CT", "271649006") + PatternText(pattern))).Refusal().Code.ShouldBe("unsatisfiable-constraint");
    }

    [Theory]
    [InlineData("<list>Alpha</list><list>Beta</list><assumed_value>Gamma</assumed_value>", "Alpha")]
    [InlineData("<pattern>[A-Z][a-z]+( [a-z]+)*</pattern><assumed_value>lower</assumed_value>", "Example text")]
    [InlineData("<pattern>[A-Z][a-z]+</pattern><list>example</list><list>Gamma</list>", "Gamma")]
    [InlineData("<pattern>[A-Z][a-z]+</pattern><list>example</list><list>Gamma</list><assumed_value>example</assumed_value>", "Gamma")]
    [InlineData("<list>Alpha</list><list>Beta</list><assumed_value>Beta</assumed_value>", "Beta")]
    [InlineData("<list>Alpha</list><list_open>true</list_open><assumed_value>Gamma</assumed_value>", "Gamma")]
    public void GivenATextWhoseDefaultOrFirstListedValueIsIllegal_WhenGenerated_ThenItsFirstAdmissibleTextIsTaken(string text, string expected)
    {
        string item = Item("at0001", ExampleOpt.Value("DV_TEXT", "value", "STRING", $"""<item xsi:type="C_STRING">{text}</item>"""));

        SdtReadResult result = Generate(item);

        Value(result).ShouldBe($$"""{"_type":"DV_TEXT","value":"{{expected}}"}""");
        TemplateValid(result, item);
    }

    [Theory]
    [InlineData("<pattern>[0-9]+</pattern><list>Alpha</list>")]
    [InlineData("<pattern>[0-9]+</pattern><assumed_value>Alpha</assumed_value>")]
    [InlineData("<pattern>[0-9]+</pattern><list>Alpha</list><assumed_value>Example text</assumed_value>")]
    public void GivenATextWhoseDefaultListAndPatternAdmitNoKnownText_WhenGenerated_ThenUnsatisfiableConstraint(string text)
    {
        SdtReadResult result = Generate(Item("at0001", ExampleOpt.Value("DV_TEXT", "value", "STRING", $"""<item xsi:type="C_STRING">{text}</item>""")));

        result.Refusal().ShouldBe(new SdtIssue("/", "unsatisfiable-constraint", "The template constraint cannot be satisfied.", SdtIssueSeverity.Error));
    }

    /// <summary>A proportion with one constrained real term and a fixed type.</summary>
    private static string Proportion(string term, string range, int type) =>
        Complex(
            "DV_PROPORTION",
            string.Empty,
            Single(term, Primitive("REAL", $"""<item xsi:type="C_REAL">{range}</item>"""), 1, 1)
            + Single("type", Primitive("INTEGER", $"""<item xsi:type="C_INTEGER"><list>{type}</list></item>"""), 1, 1),
            lower: 1);

    /// <summary>A temporal value of <paramref name="rmType"/> whose primitive holds the elements <paramref name="constraint"/>.</summary>
    private static string TemporalItem(string rmType, string constraint)
    {
        string primitive = rmType["DV_".Length..];
        return ExampleOpt.Value(rmType, "value", primitive, $"""<item xsi:type="C_{primitive}">{constraint}</item>""");
    }

    private static string TemporalOf(string rmType, string? pattern, string range = "") => rmType switch
    {
        "DV_DATE" => Date(pattern, range),
        "DV_TIME" => Time(pattern, range),
        _ => DateTime(pattern, range),
    };

    /// <summary>A date, time, date time or duration value constrained only by <paramref name="range"/>.</summary>
    private static string Ranged(string rmType, string range) => rmType == "DV_DURATION"
        ? ExampleOpt.Value("DV_DURATION", "value", "DURATION", $"""<item xsi:type="C_DURATION">{range}</item>""")
        : TemporalOf(rmType, null, range);

    /// <summary>The template of <paramref name="item"/> with a template-level default of <paramref name="rmType"/> whose <c>value</c> is <paramref name="value"/> on its value.</summary>
    private static WebTemplate WithDefault(string item, string rmType, string value)
    {
        string constraints = "<attributes><rm_attribute_name>value</rm_attribute_name>"
            + $"""<children><default_value xsi:type="{rmType}"><value>{value}</value></default_value></children>"""
            + $"<differential_path>[openEHR-EHR-COMPOSITION.sdt_inline.v1]/content[{EntryId}]/data[at0900]/items[at0001]</differential_path></attributes>";
        return WebTemplateGenerator.Generate(OptFixtures.Parse(Composition(Entry(item, Terms), constraints: constraints)));
    }

    private static SdtReadResult Generate(string item, string? terms = null) =>
        ExampleHarness.Generate(ExampleOpt.Template(Entry(item, terms ?? Terms)));

    /// <summary>The canonical JSON of the first item's value of the content cluster.</summary>
    private static string Value(SdtReadResult result) =>
        Canonical(((Element)((ItemTree)((AdminEntry)result.Example().Content![0]).Data!).Items![0]).Value!);

    /// <summary>The first item's value, an ordinal.</summary>
    private static DvOrdinal OrdinalOf(SdtReadResult result) =>
        (DvOrdinal)((Element)((ItemTree)((AdminEntry)result.Example().Content![0]).Data!).Items![0]).Value!;

    /// <summary>The first item's value, a quantity.</summary>
    private static DvQuantity QuantityOf(SdtReadResult result) =>
        (DvQuantity)((Element)((ItemTree)((AdminEntry)result.Example().Content![0]).Data!).Items![0]).Value!;

    private static DvProportion ProportionOf(SdtReadResult result) =>
        (DvProportion)((Element)((ItemTree)((AdminEntry)result.Example().Content![0]).Data!).Items![0]).Value!;

    /// <summary>The example has no RM finding and no template finding against the source OPT of <paramref name="item"/>'s template.</summary>
    private static void TemplateValid(SdtReadResult result, string item)
    {
        Rm.Composition example = result.Example();
        RmValidator.Validate(example).ShouldBeEmpty();
        TemplateValidator.Validate(example, ExampleOpt.Template(Entry(item, Terms)).Source!).Select(issue => $"{issue.Path}: {issue.Code}").ShouldBeEmpty();
    }

    /// <summary>
    /// <paramref name="outcome"/> is a refusal code, which the result is refused with, or else the value of
    /// <paramref name="rmType"/> the result's example holds and that both validators admit.
    /// </summary>
    private static void Outcome(SdtReadResult result, string item, string rmType, string outcome)
    {
        if (outcome is "missing-evidence" or "unsatisfiable-constraint")
        {
            result.Refusal().Code.ShouldBe(outcome);
        }
        else
        {
            Value(result).ShouldBe($$"""{"_type":"{{rmType}}","value":"{{outcome}}"}""");
            TemplateValid(result, item);
        }
    }
}
