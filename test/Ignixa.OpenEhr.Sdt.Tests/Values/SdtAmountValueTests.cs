// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.Values.SdtTextValueTests;
using static Ignixa.OpenEhr.Sdt.Tests.Values.ValueHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Values;

/// <summary>Quantities, counts and proportions with the amount extras: kinds, zero and false, ranges and statuses.</summary>
public class SdtAmountValueTests
{
    private const string InvalidValue = "invalid-value";
    private const string InvalidValueMessage = "Invalid field value.";
    private const string Missing = "missing-required";
    private const string MissingMessage = "Required field missing.";

    [Fact]
    public void GivenMagnitudeAndUnit_WhenRead_ThenQuantity() =>
        Read("quantity", """{ "|magnitude": 5.5, "|unit": "kg" }""").Json().ShouldBe("""{"_type":"DV_QUANTITY","magnitude":5.5,"units":"kg"}""");

    [Fact]
    public void GivenZeroMagnitudeAndPrecision_WhenRead_ThenZeroIsKeptNotAbsent() =>
        Read("quantity", """{ "|magnitude": 0, "|precision": 0, "|unit": "" }""").Json().ShouldBe("""{"_type":"DV_QUANTITY","magnitude":0,"precision":0,"units":""}""");

    [Fact]
    public void GivenQuantityWithoutMagnitude_WhenRead_ThenMissingRequired() =>
        Read("quantity", """{ "|unit": "kg" }""").Refused().ShouldBe(Issue(Missing, MissingMessage, 0));

    [Fact]
    public void GivenQuantityWithoutUnit_WhenRead_ThenMissingRequired() =>
        Read("quantity", """{ "|magnitude": 5, "|precision": 1 }""").Refused().ShouldBe(Issue(Missing, MissingMessage, 1));

    [Fact]
    public void GivenQuantityWithoutUnits_WhenWritten_ThenItNeedsAFragmentAndRoundTrips()
    {
        var quantity = new DvQuantity { Magnitude = 5, Precision = 1 };
        Write("quantity", quantity).RequiresFragment.ShouldBeTrue();
        RoundTrip("quantity", quantity).ShouldBe(["|raw"]);
    }

    [Fact]
    public void GivenReferenceRangeWithoutMeaning_WhenRead_ThenMissingRequiredAtTheReferenceRange() =>
        Read("quantity", """
            {
              "|magnitude": 1,
              "|unit": "kg",
              "/_other_reference_ranges:0/lower|magnitude": 2,
              "/_other_reference_ranges:0/lower|unit": "kg",
              "/_other_reference_ranges:0|upper_unbounded": true
            }
            """).Refused().ShouldBe(Issue(Missing, MissingMessage, 4, "/value/other_reference_ranges[0]"));

    [Fact]
    public void GivenReferenceRangeWithoutMeaning_WhenRoundTripped_ThenOnlyTheReferenceRangeIsAFragment() =>
        RoundTrip("quantity", new DvQuantity
        {
            Magnitude = 1,
            Units = "kg",
            OtherReferenceRanges = [new ReferenceRange<DvOrdered> { Range = new DvInterval<DvOrdered> { Lower = new DvQuantity { Magnitude = 2, Units = "kg" }, UpperUnbounded = true } }],
        }).ShouldBe(
        [
            "|magnitude 1",
            "|unit \"kg\"",
            """/_other_reference_ranges:0|raw {"_type":"REFERENCE_RANGE","range":{"_type":"DV_INTERVAL","lower":{"_type":"DV_QUANTITY","magnitude":2,"units":"kg"},"lower_unbounded":false,"upper_unbounded":true,"lower_included":false,"upper_included":false}}""",
        ]);

    [Theory]
    [InlineData("""{ "|magnitude": "5" }""", 0)]
    [InlineData("""{ "|magnitude": true }""", 0)]
    [InlineData("""{ "|magnitude": 1e400 }""", 0)]
    [InlineData("""{ "|magnitude": 1, "|unit": "kg", "|precision": 1.5 }""", 2)]
    [InlineData("""{ "|magnitude": 1, "|unit": "kg", "|precision": 2147483648 }""", 2)]
    [InlineData("""{ "|magnitude": 1, "|unit": 1 }""", 1)]
    [InlineData("""{ "|magnitude": 1, "|unit": "kg", "|accuracy_is_percent": "false" }""", 2)]
    public void GivenPartOfTheWrongJsonKindOrRange_WhenRead_ThenInvalidValue(string fields, int ordinal) =>
        Read("quantity", fields).Refused().ShouldBe(Issue(InvalidValue, InvalidValueMessage, ordinal));

    [Fact]
    public void GivenWrongKind_WhenRead_ThenTheIssueIsFixedAtTheValue() =>
        Read("quantity", """{ "|magnitude": "five" }""").Refused().ShouldBe(Issue(InvalidValue, InvalidValueMessage, 0));

    [Fact]
    public void GivenAllQuantityPartsAndExtras_WhenRead_ThenEachIsSet() =>
        Read("quantity", """
            {
              "|magnitude": 7,
              "|unit": "mm[Hg]",
              "|precision": 1,
              "|units_system": "UCUM",
              "|units_display_name": "millimetres",
              "|magnitude_status": "<=",
              "|normal_status": "N",
              "|accuracy": 0,
              "|accuracy_is_percent": false,
              "/_normal_range/lower|magnitude": 1,
              "/_normal_range/lower|unit": "mm[Hg]",
              "/_normal_range|upper_unbounded": true,
              "/_other_reference_ranges:0/meaning": "critical",
              "/_other_reference_ranges:0/upper|magnitude": 0.5,
              "/_other_reference_ranges:0/upper|unit": "mm[Hg]",
              "/_other_reference_ranges:0|lower_unbounded": true,
              "/_other_reference_ranges:0|upper_included": false
            }
            """).Json().ShouldBe(
            """{"_type":"DV_QUANTITY","normal_status":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"N"},"""
            + "\"" + """normal_range":{"_type":"DV_INTERVAL","lower":{"_type":"DV_QUANTITY","magnitude":1,"units":"mm[Hg]"},"lower_unbounded":false,"upper_unbounded":true,"lower_included":true,"upper_included":false},"""
            + "\"" + """other_reference_ranges":[{"_type":"REFERENCE_RANGE","meaning":{"_type":"DV_TEXT","value":"critical"},"range":{"_type":"DV_INTERVAL","upper":{"_type":"DV_QUANTITY","magnitude":0.5,"units":"mm[Hg]"},"lower_unbounded":true,"upper_unbounded":false,"lower_included":false,"upper_included":false}}],"""
            + "\"" + """magnitude_status":"<=","accuracy":0.0,"accuracy_is_percent":false,"magnitude":7,"precision":1,"units":"mm[Hg]","units_system":"UCUM","units_display_name":"millimetres"}""");

    [Fact]
    public void GivenCodedReferenceRangeMeaning_WhenRead_ThenTheMeaningIsCodedText() =>
        Read("quantity", """
            {
              "|magnitude": 1,
              "|unit": "kg",
              "/_other_reference_ranges:0/meaning|code": "at1",
              "/_other_reference_ranges:0/meaning|terminology": "local",
              "/_other_reference_ranges:0/meaning|value": "High",
              "/_other_reference_ranges:0/lower|magnitude": 2,
              "/_other_reference_ranges:0/lower|unit": "kg",
              "/_other_reference_ranges:0|upper_unbounded": true
            }
            """).Json().ShouldBe(
            "{\"_type\":\"DV_QUANTITY\",\"other_reference_ranges\":[{\"_type\":\"REFERENCE_RANGE\",\"meaning\":"
            + """{"_type":"DV_CODED_TEXT","value":"High","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"at1"}},"""
            + "\"range\":" + """{"_type":"DV_INTERVAL","lower":{"_type":"DV_QUANTITY","magnitude":2,"units":"kg"},"lower_unbounded":false,"upper_unbounded":true,"lower_included":true,"upper_included":false}}],"magnitude":1,"units":"kg"}""");

    [Fact]
    public void GivenReferenceRangeIndicesWithAHole_WhenRead_ThenCardinality() =>
        Read("quantity", """{ "|magnitude": 1, "|unit": "kg", "/_other_reference_ranges:1/meaning": "x" }""").Refused()
            .ShouldBe(Issue("cardinality", "Invalid occurrence count.", 2, "/value/other_reference_ranges[1]", SdtIssueKind.Index, (51, 1)));

    [Fact]
    public void GivenNormalRangeFragmentOfQuantities_WhenRead_ThenItIsStoredInTheWideClosure() =>
        Read("quantity", """{ "|magnitude": 1, "|unit": "kg", "/_normal_range|raw": { "_type": "DV_INTERVAL", "lower": { "_type": "DV_QUANTITY", "magnitude": 1, "units": "kg" }, "upper_unbounded": true, "lower_unbounded": false, "lower_included": true, "upper_included": false } }""")
            .Json().ShouldBe("{\"_type\":\"DV_QUANTITY\",\"normal_range\":" + """{"_type":"DV_INTERVAL","lower":{"_type":"DV_QUANTITY","magnitude":1,"units":"kg"},"lower_unbounded":false,"upper_unbounded":true,"lower_included":true,"upper_included":false},"magnitude":1,"units":"kg"}""");

    [Fact]
    public void GivenNormalRangeFragmentClosedOverAnotherBoundType_WhenRead_ThenWrongType() =>
        Read("quantity", """{ "|magnitude": 1, "|unit": "kg", "/_normal_range|raw": { "_type": "DV_INTERVAL<DV_COUNT>", "lower": { "_type": "DV_COUNT", "magnitude": 1 }, "upper_unbounded": true, "lower_unbounded": false, "lower_included": true, "upper_included": false } }""")
            .Refused().ShouldBe(Issue("wrong-type", "Incompatible RM type.", 2, "/value/normal_range"));

    [Fact]
    public void GivenBareIntervalFragmentWithBoundsOfAnotherType_WhenRead_ThenInvalidRawSinceTheWideStorageIsCheckedAgainstTheLogicalType() =>
        Read("quantity", """{ "|magnitude": 1, "|unit": "kg", "/_normal_range|raw": { "_type": "DV_INTERVAL", "lower": { "_type": "DV_COUNT", "magnitude": 1 }, "upper_unbounded": true, "lower_unbounded": false, "lower_included": true, "upper_included": false } }""")
            .Refused().ShouldBe(Issue("invalid-raw", "Invalid canonical fragment.", 2, "/value/normal_range"));

    [Fact]
    public void GivenFullQuantity_WhenRoundTripped_ThenEveryPartIsEmittedInDescriptorOrder() =>
        RoundTrip("quantity", new DvQuantity
        {
            Magnitude = 0,
            Units = "kg",
            Precision = 0,
            UnitsSystem = "UCUM",
            UnitsDisplayName = "kilogram",
            MagnitudeStatus = "=",
            NormalStatus = Phrase("openehr", "N"),
            Accuracy = 0.0,
            AccuracyIsPercent = false,
            NormalRange = new DvInterval<DvOrdered> { Lower = new DvQuantity { Magnitude = 1, Units = "kg" }, UpperUnbounded = true, LowerIncluded = true, UpperIncluded = false },
            OtherReferenceRanges =
            [
                new ReferenceRange<DvOrdered>
                {
                    Meaning = Coded("local", "at1", "High"),
                    Range = new DvInterval<DvOrdered> { Lower = new DvQuantity { Magnitude = 2, Units = "kg" }, Upper = new DvQuantity { Magnitude = 3, Units = "kg" }, LowerIncluded = false, UpperIncluded = true },
                },
            ],
        }).ShouldBe(
        [
            "|magnitude 0",
            "|unit \"kg\"",
            "|precision 0",
            "|units_system \"UCUM\"",
            "|units_display_name \"kilogram\"",
            "|magnitude_status \"=\"",
            "|normal_status \"N\"",
            "/_normal_range/lower|magnitude 1",
            "/_normal_range/lower|unit \"kg\"",
            "/_normal_range|upper_unbounded true",
            "/_normal_range|upper_included false",
            "/_other_reference_ranges:0/meaning|code \"at1\"",
            "/_other_reference_ranges:0/meaning|value \"High\"",
            "/_other_reference_ranges:0/meaning|terminology \"local\"",
            "/_other_reference_ranges:0/lower|magnitude 2",
            "/_other_reference_ranges:0/lower|unit \"kg\"",
            "/_other_reference_ranges:0|lower_included false",
            "/_other_reference_ranges:0/upper|magnitude 3",
            "/_other_reference_ranges:0/upper|unit \"kg\"",
            "|accuracy 0",
            "|accuracy_is_percent false",
        ]);

    [Theory]
    [InlineData("=")]
    [InlineData(">")]
    [InlineData(">=")]
    [InlineData("<")]
    [InlineData("<=")]
    [InlineData("~")]
    public void GivenEachMagnitudeStatusOfTheCodeSet_WhenRoundTripped_ThenItIsCarried(string status) =>
        RoundTrip("quantity", new DvQuantity { Magnitude = 1, Units = "kg", MagnitudeStatus = status }).ShouldBe(["|magnitude 1", "|unit \"kg\"", $"|magnitude_status \"{status}\""]);

    [Theory]
    [InlineData("HHH")]
    [InlineData("HH")]
    [InlineData("H")]
    [InlineData("N")]
    [InlineData("L")]
    [InlineData("LL")]
    [InlineData("LLL")]
    public void GivenEachNormalStatusOfTheCodeSet_WhenRoundTripped_ThenItIsCarried(string status) =>
        RoundTrip("quantity", new DvQuantity { Magnitude = 1, Units = "kg", NormalStatus = Phrase("openehr", status) }).ShouldBe(["|magnitude 1", "|unit \"kg\"", $"|normal_status \"{status}\""]);

    [Theory]
    [InlineData("|magnitude_status", "=>")]
    [InlineData("|magnitude_status", " =")]
    [InlineData("|magnitude_status", "")]
    [InlineData("|normal_status", "n")]
    [InlineData("|normal_status", "HHHH")]
    [InlineData("|normal_status", "")]
    public void GivenStatusOutsideItsCodeSet_WhenRead_ThenInvalidValue(string key, string status) =>
        Read("quantity", $$"""{ "|magnitude": 1, "|unit": "kg", "{{key}}": "{{status}}" }""").Refused().ShouldBe(Issue(InvalidValue, InvalidValueMessage, 2));

    [Theory]
    [MemberData(nameof(QuantitiesWithAStatusOutsideItsCodeSet))]
    public void GivenStatusOutsideItsCodeSet_WhenWritten_ThenTheValueNeedsAFragmentAndRoundTrips(DvQuantity quantity)
    {
        Write("quantity", quantity).RequiresFragment.ShouldBeTrue();
        RoundTrip("quantity", quantity).ShouldBe(["|raw"]);
    }

    public static TheoryData<DvQuantity> QuantitiesWithAStatusOutsideItsCodeSet() =>
    [
        new DvQuantity { Magnitude = 1, Units = "kg", MagnitudeStatus = "=>" },
        new DvQuantity { Magnitude = 1, Units = "kg", NormalStatus = Phrase("openehr", "n") },
    ];

    [Fact]
    public void GivenNormalStatusWithPreferredTerm_WhenRoundTripped_ThenTheQuantityIsAFragment()
    {
        var quantity = new DvQuantity { Magnitude = 1, Units = "kg", NormalStatus = Phrase("openehr", "N", "normal") };
        Write("quantity", quantity).RequiresFragment.ShouldBeTrue();
        RoundTrip("quantity", quantity).ShouldBe(["|raw"]);
    }

    [Fact]
    public void GivenNormalRangeWithBoundMismatchingItsFlag_WhenRoundTripped_ThenOnlyTheRangeIsAFragment() =>
        RoundTrip("quantity", new DvQuantity
        {
            Magnitude = 1,
            Units = "kg",
            NormalRange = new DvInterval<DvOrdered> { Lower = new DvQuantity { Magnitude = 1 }, LowerUnbounded = true, Upper = new DvQuantity { Magnitude = 2 } },
        }).ShouldBe(
        [
            "|magnitude 1",
            "|unit \"kg\"",
            """/_normal_range|raw {"_type":"DV_INTERVAL","lower":{"_type":"DV_QUANTITY","magnitude":1},"upper":{"_type":"DV_QUANTITY","magnitude":2},"lower_unbounded":true,"upper_unbounded":false,"lower_included":false,"upper_included":false}""",
        ]);

    [Fact]
    public void GivenBareCount_WhenRead_ThenInt64Magnitude() =>
        Read("count", """{ "": 9223372036854775807, "|accuracy": 0.5, "|accuracy_is_percent": true }""").Json()
            .ShouldBe("""{"_type":"DV_COUNT","accuracy":0.5,"accuracy_is_percent":true,"magnitude":9223372036854775807}""");

    [Theory]
    [InlineData("5.0")]
    [InlineData("5e0")]
    [InlineData("9223372036854775808")]
    [InlineData("\"5\"")]
    public void GivenCountThatIsNotAnInt64Token_WhenRead_ThenInvalidValue(string token) =>
        Read("count", $$"""{ "": {{token}} }""").Refused().ShouldBe(Issue(InvalidValue, InvalidValueMessage, 0));

    [Fact]
    public void GivenZeroCount_WhenRoundTripped_ThenTheBareZeroIsEmitted() =>
        RoundTrip("count", new DvCount { Magnitude = 0 }).ShouldBe([" 0"]);

    [Fact]
    public void GivenProportionComponents_WhenRead_ThenNoMagnitudeIsStored() =>
        Read("proportion", """{ "|numerator": 1, "|denominator": 4, "|type": 2, "|precision": 0 }""").Json()
            .ShouldBe("""{"_type":"DV_PROPORTION","numerator":1,"denominator":4,"type":2,"precision":0}""");

    [Fact]
    public void GivenMatchingQuotient_WhenRead_ThenItIsAcceptedAndNotStored() =>
        Read("proportion", """{ "": 0.25, "|numerator": 1, "|denominator": 4, "|type": 2 }""").Json()
            .ShouldBe("""{"_type":"DV_PROPORTION","numerator":1,"denominator":4,"type":2}""");

    [Fact]
    public void GivenQuotientThatIsNotNumeratorOverDenominator_WhenRead_ThenInvalidValueAndTheComponentsAreNotReplaced() =>
        Read("proportion", """{ "": 0.26, "|numerator": 1, "|denominator": 4, "|type": 2 }""").Refused()
            .ShouldBe(Issue(InvalidValue, InvalidValueMessage, 0));

    [Theory]
    [InlineData("""{ "|numerator": 1, "|denominator": 0, "|type": 2 }""", 1)]
    [InlineData("""{ "": 0, "|numerator": 1, "|denominator": -0.0, "|type": 2 }""", 2)]
    public void GivenZeroDenominator_WhenRead_ThenInvalidValueAtTheDenominator(string fields, int ordinal) =>
        Read("proportion", fields).Refused().ShouldBe(Issue(InvalidValue, InvalidValueMessage, ordinal));

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    public void GivenProportionKindOutsideZeroToFour_WhenRead_ThenInvalidValueAtTheType(int type) =>
        Read("proportion", $$"""{ "|numerator": 1, "|denominator": 4, "|type": {{type}} }""").Refused().ShouldBe(Issue(InvalidValue, InvalidValueMessage, 2));

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void GivenProportionKindAtTheBoundsOfZeroToFour_WhenRead_ThenItIsKept(int type) =>
        Read("proportion", $$"""{ "|numerator": 1, "|denominator": 4, "|type": {{type}} }""").Json()
            .ShouldBe($$"""{"_type":"DV_PROPORTION","numerator":1,"denominator":4,"type":{{type}}}""");

    [Fact]
    public void GivenProportionWithoutType_WhenRead_ThenMissingRequired() =>
        Read("proportion", """{ "|numerator": 1, "|denominator": 4 }""").Refused().ShouldBe(Issue(Missing, MissingMessage, 1));

    [Fact]
    public void GivenProportion_WhenRoundTripped_ThenTheFiniteQuotientIsEmittedFirst() =>
        RoundTrip("proportion", new DvProportion { Numerator = 1, Denominator = 3, Type = 3 })
            .ShouldBe([" 0.3333333333333333", "|numerator 1", "|denominator 3", "|type 3"]);

    [Theory]
    [MemberData(nameof(ProportionsOutOfRange))]
    public void GivenProportionWithZeroDenominatorOrKindOutsideZeroToFour_WhenWritten_ThenItNeedsAFragmentAndRoundTrips(DvProportion proportion)
    {
        Write("proportion", proportion).RequiresFragment.ShouldBeTrue();
        RoundTrip("proportion", proportion).ShouldBe(["|raw"]);
    }

    public static TheoryData<DvProportion> ProportionsOutOfRange() =>
    [
        new DvProportion { Numerator = 1, Denominator = 0, Type = 0 },
        new DvProportion { Numerator = 1, Denominator = -0.0, Type = 0 },
        new DvProportion { Numerator = 1, Denominator = 4, Type = -1 },
        new DvProportion { Numerator = 1, Denominator = 4, Type = 5 },
    ];

    [Fact]
    public void GivenProportionWhoseQuotientOverflows_WhenRoundTripped_ThenNoQuotientIsEmitted() =>
        RoundTrip("proportion", new DvProportion { Numerator = 1e308, Denominator = 1e-308, Type = 0 }).ShouldBe(["|numerator 1E+308", "|denominator 1E-308", "|type 0"]);

    [Fact]
    public void GivenQuotientInTheStructuredValueCarrier_WhenRead_ThenItIsTheBareQuotient() =>
        ReadStructured("proportion", """{ "sdt_inline.v1": { "box": [ { "proportion": [ { "|value": 0.5, "|numerator": 1, "|denominator": 2, "|type": 1 } ] } ] } }""")
            .Json().ShouldBe("""{"_type":"DV_PROPORTION","numerator":1,"denominator":2,"type":1}""");
}