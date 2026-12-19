// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.Values.SdtTextValueTests;
using static Ignixa.OpenEhr.Sdt.Tests.Values.ValueHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Values;

/// <summary>Ordinals (row derivation, symbol terminology) and intervals (logical bound type, flags and their defaults).</summary>
public class SdtOrdinalIntervalValueTests
{
    private const string Unresolved = "unresolved-term";
    private const string UnresolvedMessage = "Term cannot be resolved.";

    private const string LocalFirst =
        """{"_type":"DV_ORDINAL","symbol":{"_type":"DV_CODED_TEXT","value":"First","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"at0101"}},"value":1}""";

    [Fact]
    public void GivenOrdinalCodeOnly_WhenRead_ThenTheRowGivesNumberDisplayAndTerminology() =>
        Read("ordinal", """{ "|code": "at0101" }""").Json().ShouldBe(LocalFirst);

    [Fact]
    public void GivenAllOrdinalParts_WhenRead_ThenTheExplicitPartsAreKept() =>
        Read("ordinal", """{ "|ordinal": 0, "|code": "at0101", "|value": "Eins" }""").Json()
            .ShouldBe("""{"_type":"DV_ORDINAL","symbol":{"_type":"DV_CODED_TEXT","value":"Eins","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"at0101"}},"value":0}""");

    [Fact]
    public void GivenExternalRowCodeWithDisplay_WhenRead_ThenTheRowsTerminologyIsUsed() =>
        Read("ordinal", """{ "|code": "999", "|value": "Severe" }""").Json()
            .ShouldBe("""{"_type":"DV_ORDINAL","symbol":{"_type":"DV_CODED_TEXT","value":"Severe","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"SNOMED-CT"},"code_string":"999"}},"value":3}""");

    [Fact]
    public void GivenExternalRowCodeWithoutLabel_WhenTheDisplayIsOmitted_ThenUnresolvedTerm() =>
        Read("ordinal", """{ "|code": "999" }""").Refused().ShouldBe(Issue(Unresolved, UnresolvedMessage, 0));

    [Fact]
    public void GivenUnlistedOrdinalCode_WhenRead_ThenUnresolvedTermSinceNoTerminologyIsDerivable() =>
        Read("ordinal", """{ "|ordinal": 9, "|code": "at0199", "|value": "x" }""").Refused().ShouldBe(Issue(Unresolved, UnresolvedMessage, 2));

    [Fact]
    public void GivenOrdinalWithoutCode_WhenRead_ThenMissingRequired() =>
        Read("ordinal", """{ "|ordinal": 1, "|value": "First" }""").Refused().ShouldBe(Issue("missing-required", "Required field missing.", 1));

    [Fact]
    public void GivenTerminologyOnOrdinal_WhenRead_ThenUnknownSuffix() =>
        Read("ordinal", """{ "|code": "at0101", "|terminology": "local" }""").Refused()
            .ShouldBe(Issue("unknown-suffix", "Unknown attribute suffix.", 1, kind: SdtIssueKind.Suffix, span: (26, 11)));

    [Fact]
    public void GivenUnconstrainedOrdinal_WhenRead_ThenLocalIsAssumedWithAWarning()
    {
        ValueRead read = Read("free_ordinal", """{ "|ordinal": 2, "|code": "c", "|value": "Two" }""");
        read.Json().ShouldBe("""{"_type":"DV_ORDINAL","symbol":{"_type":"DV_CODED_TEXT","value":"Two","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"c"}},"value":2}""");
        read.Warnings.ShouldBe([new SdtIssue("/value", "assumed-terminology", "Terminology was inferred.", SdtIssueSeverity.Warning, FieldOrdinal: 2)]);
    }

    [Fact]
    public void GivenUnconstrainedOrdinalWithoutNumber_WhenRead_ThenMissingRequired() =>
        Read("free_ordinal", """{ "|code": "c", "|value": "Two" }""").Refused().ShouldBe(Issue("missing-required", "Required field missing.", 1));

    [Fact]
    public void GivenLocalOrdinal_WhenRoundTripped_ThenNumberCodeAndDisplayAreEmittedWithoutTerminology() =>
        RoundTrip("ordinal", Ordinal("local", "at0101", "First", 1)).ShouldBe(["|ordinal 1", "|code \"at0101\"", "|value \"First\""]);

    [Fact]
    public void GivenOrdinalWithNormalRangeAndStatus_WhenRoundTripped_ThenTheRangeIsOfOrdinals()
    {
        DvOrdinal ordinal = Ordinal("local", "at0102", "Second", 2);
        ordinal.NormalStatus = Phrase("openehr", "N");
        ordinal.NormalRange = new DvInterval<DvOrdered> { Lower = Ordinal("local", "at0101", "First", 1), UpperUnbounded = true, LowerIncluded = true };
        RoundTrip("ordinal", ordinal).ShouldBe(
        [
            "|ordinal 2",
            "|code \"at0102\"",
            "|value \"Second\"",
            "|normal_status \"N\"",
            "/_normal_range/lower|ordinal 1",
            "/_normal_range/lower|code \"at0101\"",
            "/_normal_range/lower|value \"First\"",
            "/_normal_range|upper_unbounded true",
            "/_normal_range|upper_included false",
        ]);
    }

    [Fact]
    public void GivenOrdinalBoundInTheNormalRange_WhenRead_ThenTheElementsRowsGiveItsNumberAndTerminology()
    {
        ValueRead read = Read("ordinal", """{ "|code": "at0101", "/_normal_range/lower|code": "999", "/_normal_range/lower|value": "Severe", "/_normal_range|upper_unbounded": true }""");
        read.Json().ShouldBe(
            "{\"_type\":\"DV_ORDINAL\",\"normal_range\":" + """{"_type":"DV_INTERVAL","lower":{"_type":"DV_ORDINAL","symbol":{"_type":"DV_CODED_TEXT","value":"Severe","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"SNOMED-CT"},"code_string":"999"}},"value":3},"lower_unbounded":false,"upper_unbounded":true,"lower_included":true,"upper_included":false},"symbol":{"_type":"DV_CODED_TEXT","value":"First","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"at0101"}},"value":1}""");
        read.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void GivenOrdinalBoundInAnOtherReferenceRange_WhenRead_ThenTheElementsRowsGiveItsNumberAndTerminology() =>
        Read("ordinal", """{ "|code": "at0101", "/_other_reference_ranges:0/meaning": "high", "/_other_reference_ranges:0/lower|code": "999", "/_other_reference_ranges:0/lower|value": "Severe", "/_other_reference_ranges:0|upper_unbounded": true }""")
            .Json().ShouldBe(
                "{\"_type\":\"DV_ORDINAL\",\"other_reference_ranges\":" + """[{"_type":"REFERENCE_RANGE","meaning":{"_type":"DV_TEXT","value":"high"},"range":{"_type":"DV_INTERVAL","lower":{"_type":"DV_ORDINAL","symbol":{"_type":"DV_CODED_TEXT","value":"Severe","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"SNOMED-CT"},"code_string":"999"}},"value":3},"lower_unbounded":false,"upper_unbounded":true,"lower_included":true,"upper_included":false}}],"symbol":{"_type":"DV_CODED_TEXT","value":"First","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"at0101"}},"value":1}""");

    [Fact]
    public void GivenOrdinalWithAnExternalRowBoundInItsNormalRange_WhenRoundTripped_ThenTheFieldsCarryTheBound()
    {
        DvOrdinal ordinal = Ordinal("local", "at0101", "First", 1);
        ordinal.NormalRange = new DvInterval<DvOrdered> { Lower = Ordinal("SNOMED-CT", "999", "Severe", 3), UpperUnbounded = true, LowerIncluded = true };
        RoundTrip("ordinal", ordinal).ShouldBe(
        [
            "|ordinal 1",
            "|code \"at0101\"",
            "|value \"First\"",
            "/_normal_range/lower|ordinal 3",
            "/_normal_range/lower|code \"999\"",
            "/_normal_range/lower|value \"Severe\"",
            "/_normal_range|upper_unbounded true",
            "/_normal_range|upper_included false",
        ]);
    }

    [Fact]
    public void GivenDateIntervalBounds_WhenRead_ThenTheBoundsHaveTheLogicalType() =>
        Read("date_interval", """{ "/lower": "2020", "/upper": "2021-02" }""").Json()
            .ShouldBe("""{"_type":"DV_INTERVAL","lower":{"_type":"DV_DATE","value":"2020"},"upper":{"_type":"DV_DATE","value":"2021-02"},"lower_unbounded":false,"upper_unbounded":false,"lower_included":true,"upper_included":true}""");

    [Fact]
    public void GivenQuantityIntervalBoundNodes_WhenRead_ThenEachBoundIsAQuantity() =>
        Read("quantity_interval", """{ "/lower|magnitude": 1, "/lower|unit": "kg", "/upper|magnitude": 2, "/upper|unit": "kg", "|upper_included": false }""").Json()
            .ShouldBe("""{"_type":"DV_INTERVAL","lower":{"_type":"DV_QUANTITY","magnitude":1,"units":"kg"},"upper":{"_type":"DV_QUANTITY","magnitude":2,"units":"kg"},"lower_unbounded":false,"upper_unbounded":false,"lower_included":true,"upper_included":false}""");

    [Fact]
    public void GivenUnboundedSide_WhenRead_ThenItIsExcludedByDefault() =>
        Read("date_interval", """{ "|lower_unbounded": true, "/upper": "2021" }""").Json()
            .ShouldBe("""{"_type":"DV_INTERVAL","upper":{"_type":"DV_DATE","value":"2021"},"lower_unbounded":true,"upper_unbounded":false,"lower_included":false,"upper_included":true}""");

    [Fact]
    public void GivenUnboundedSideWithABound_WhenRead_ThenConflict() =>
        Read("date_interval", """{ "|lower_unbounded": true, "/lower": "2020", "/upper": "2021" }""").Refused()
            .ShouldBe(Issue("conflict", "Conflicting field assignments.", 1));

    [Fact]
    public void GivenBoundedSideWithoutItsBound_WhenRead_ThenMissingRequired() =>
        Read("date_interval", """{ "/upper": "2021" }""").Refused().ShouldBe(Issue("missing-required", "Required field missing.", 0));

    [Fact]
    public void GivenFalseIncludedFlagsAndExplicitFalseUnbounded_WhenRoundTripped_ThenOnlyDeviationsAreEmitted() =>
        RoundTrip("date_interval", new DvInterval<DvDate>
        {
            Lower = new DvDate { Value = "2020" },
            Upper = new DvDate { Value = "2021" },
            LowerIncluded = false,
            UpperIncluded = false,
        }).ShouldBe(["/lower \"2020\"", "|lower_included false", "/upper \"2021\"", "|upper_included false"]);

    [Fact]
    public void GivenUnboundedSideThatIsIncluded_WhenRoundTripped_ThenTheDeviationIsEmitted() =>
        RoundTrip("date_interval", new DvInterval<DvDate> { Upper = new DvDate { Value = "2021" }, LowerUnbounded = true, LowerIncluded = true, UpperIncluded = true })
            .ShouldBe(["|lower_unbounded true", "|lower_included true", "/upper \"2021\""]);

    [Fact]
    public void GivenQuantityInterval_WhenRoundTripped_ThenTheBoundNodesCarryTheBounds() =>
        RoundTrip("quantity_interval", new DvInterval<DvQuantity>
        {
            Lower = new DvQuantity { Magnitude = 1, Units = "kg" },
            UpperUnbounded = true,
            LowerIncluded = true,
        }).ShouldBe(["/lower|magnitude 1", "/lower|unit \"kg\"", "|upper_unbounded true", "|upper_included false"]);

    [Fact]
    public void GivenTheSpecificationsHalfOpenQuantityInterval_WhenRoundTripped_ThenEveryFalseIncludedFlagIsEmittedAsInTheSpecification() =>
        RoundTrip("quantity_interval", new DvInterval<DvQuantity>
        {
            Lower = new DvQuantity { Magnitude = 72.83, Units = "Unit" },
            UpperUnbounded = true,
        }).ShouldBe(["/lower|magnitude 72.83", "/lower|unit \"Unit\"", "|lower_included false", "|upper_unbounded true", "|upper_included false"]);

    [Fact]
    public void GivenIntervalWhoseBoundDisagreesWithItsFlag_WhenWritten_ThenItNeedsAFragmentAndRoundTrips()
    {
        var interval = new DvInterval<DvDate> { Upper = new DvDate { Value = "2021" }, LowerIncluded = true, UpperIncluded = true };
        Write("date_interval", interval).RequiresFragment.ShouldBeTrue();
        RoundTrip("date_interval", interval).ShouldBe(["|raw"]);
    }

    [Fact]
    public void GivenIntervalBoundThatNeedsAFragment_WhenRoundTripped_ThenOnlyTheBoundIsRaw() =>
        RoundTrip("date_interval", new DvInterval<DvDate>
        {
            Lower = new DvDate { Value = "not a date" },
            Upper = new DvDate { Value = "2021" },
            LowerIncluded = true,
            UpperIncluded = true,
        }).ShouldBe(["""/lower|raw {"_type":"DV_DATE","value":"not a date"}""", "/upper \"2021\""]);

    [Fact]
    public void GivenOrdinalIntervalBoundNodes_WhenRead_ThenEachBoundTakesItsTerminologyFromItsOwnRows() =>
        Read("ordinal_interval", """{ "/lower|code": "999", "/lower|value": "Severe", "/upper|code": "LA1", "/upper|value": "Worst" }""").Json()
            .ShouldBe(
                """{"_type":"DV_INTERVAL","lower":{"_type":"DV_ORDINAL","symbol":{"_type":"DV_CODED_TEXT","value":"Severe","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"SNOMED-CT"},"code_string":"999"}},"value":3},"""
                + "\"" + """upper":{"_type":"DV_ORDINAL","symbol":{"_type":"DV_CODED_TEXT","value":"Worst","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"LOINC"},"code_string":"LA1"}},"value":5},"""
                + "\"" + """lower_unbounded":false,"upper_unbounded":false,"lower_included":true,"upper_included":true}""");

    [Fact]
    public void GivenOrdinalIntervalWithExternalRowBounds_WhenRoundTripped_ThenTheBoundNodesCarryThemAsFields() =>
        RoundTrip("ordinal_interval", new DvInterval<DvOrdinal>
        {
            Lower = Ordinal("SNOMED-CT", "999", "Severe", 3),
            Upper = Ordinal("SNOMED-CT", "998", "Worse", 4),
            LowerIncluded = true,
            UpperIncluded = true,
        }).ShouldBe(["/lower|ordinal 3", "/lower|code \"999\"", "/lower|value \"Severe\"", "/upper|ordinal 4", "/upper|code \"998\"", "/upper|value \"Worse\""]);

    [Fact]
    public void GivenOrdinalIntervalBoundWithALocalCodeOfAnExternalRow_WhenRoundTripped_ThenThatBoundIsAFragment() =>
        RoundTrip("ordinal_interval", new DvInterval<DvOrdinal>
        {
            Lower = Ordinal("local", "999", "Severe", 3),
            Upper = Ordinal("SNOMED-CT", "998", "Worse", 4),
            LowerIncluded = true,
            UpperIncluded = true,
        }).ShouldBe(
        [
            "/lower|raw " + """{"_type":"DV_ORDINAL","symbol":{"_type":"DV_CODED_TEXT","value":"Severe","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"999"}},"value":3}""",
            "/upper|ordinal 4",
            "/upper|code \"998\"",
            "/upper|value \"Worse\"",
        ]);

    [Fact]
    public void GivenTheValueBox_WhenItsIntervalsWithBoundNodesAreListed_ThenTheGuardCoversQuantityAndOrdinalBounds() =>
        IntervalsWithBoundNodes().ShouldBe(["quantity_interval", "ordinal_interval"], ignoreOrder: true);

    /// <summary>
    /// A generic guard over every interval whose bounds have template nodes of their own: each bound written from its own
    /// node's constraint reads back canonically equal, whether the symbol agrees with the bound's row (carried as fields)
    /// or not (carried as a fragment of the bound).
    /// </summary>
    [Theory]
    [MemberData(nameof(IntervalsWithBoundNodes))]
    public void GivenAnIntervalWithBoundNodes_WhenEachBoundSampleIsRoundTripped_ThenItReadsBackEqual(string element)
    {
        WebTemplateNode node = Node(ValueBox.Template, element);
        foreach ((object interval, bool fieldsAlone) in BoundSamples(node))
        {
            string[] keys = RoundTrip(element, interval);
            keys.Any(key => key.Contains("|raw", StringComparison.Ordinal)).ShouldBe(!fieldsAlone, Json(interval));
        }
    }

    public static TheoryData<string> IntervalsWithBoundNodes() =>
    [
        .. ValueBox.Template.Tree.SelfAndDescendants()
            .Where(node => node.Kind == WebTemplateNodeKind.ElementValue && node.RmType.StartsWith("DV_INTERVAL<", StringComparison.Ordinal))
            .Where(node => BoundNode(node, "lower") is { RmType: "DV_QUANTITY" or "DV_ORDINAL" } && BoundNode(node, "upper") is not null)
            .Select(node => node.Id),
    ];

    internal static DvOrdinal Ordinal(string terminology, string code, string display, int value) =>
        new() { Value = value, Symbol = Coded(terminology, code, display) };

    private static WebTemplateNode? BoundNode(WebTemplateNode interval, string side) => interval.Children.FirstOrDefault(child => child.Id == side);

    /// <summary>
    /// Intervals of the bound type of <paramref name="interval"/>'s bound nodes, each flagged with whether fields alone
    /// carry it. An ordinal bound takes every row of its own node, once with the row's terminology and once with another.
    /// </summary>
    private static IEnumerable<(object Interval, bool FieldsAlone)> BoundSamples(WebTemplateNode interval)
    {
        WebTemplateNode lower = BoundNode(interval, "lower")!;
        WebTemplateNode upper = BoundNode(interval, "upper")!;
        if (lower.RmType == "DV_QUANTITY")
        {
            yield return (new DvInterval<DvQuantity> { Lower = new DvQuantity { Magnitude = 1, Units = "kg" }, Upper = new DvQuantity { Magnitude = 2, Units = "kg" }, LowerIncluded = true, UpperIncluded = true }, true);
            yield return (new DvInterval<DvQuantity> { Lower = new DvQuantity { Magnitude = 1 }, UpperUnbounded = true, LowerIncluded = true }, false);
            yield break;
        }

        IReadOnlyList<Templates.Ordinal> lowerRows = Rows(lower);
        IReadOnlyList<Templates.Ordinal> upperRows = Rows(upper);
        for (int index = 0; index < Math.Max(lowerRows.Count, upperRows.Count); index++)
        {
            Templates.Ordinal low = lowerRows[index % lowerRows.Count];
            Templates.Ordinal high = upperRows[index % upperRows.Count];
            foreach (bool agrees in new[] { true, false })
            {
                string lowTerminology = agrees ? low.Symbol.TerminologyId : Other(low.Symbol.TerminologyId);
                yield return (new DvInterval<DvOrdinal>
                {
                    Lower = Ordinal(lowTerminology, low.Symbol.CodeString, "Low", low.Value),
                    Upper = Ordinal(high.Symbol.TerminologyId, high.Symbol.CodeString, "High", high.Value),
                    LowerIncluded = true,
                    UpperIncluded = true,
                }, agrees);
            }
        }
    }

    private static IReadOnlyList<Templates.Ordinal> Rows(WebTemplateNode bound) => ((Templates.CDvOrdinal)bound.Route[^1].Effective!).List;

    private static string Other(string terminology) => terminology == "local" ? "SNOMED-CT" : "local";
}
