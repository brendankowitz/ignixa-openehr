// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Ignixa.OpenEhr.Templates;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// Acceptance item 2, the blood pressure round trip: a coded R4 blood pressure Observation goes through <c>ToOpenEhr</c>
/// and back through <c>ToFhir</c> with one engine, the vendored <c>Blood Pressure</c> OPT and the ported
/// <c>blood_pressure</c> mappings, bare and as a one-entry Bundle.
/// </summary>
/// <remarks>
/// <para>
/// <b>Round-trip evidence</b> is what the vendored mappings carry in both directions, projected from each Observation
/// (<see cref="Facts"/>): <c>code.text</c> (the <c>description</c> mapping, ELEMENT at0033) and each systolic (8480-6) and
/// diastolic (8462-4) component's value and UCUM unit code, keyed by its LOINC code, so a value that changes component
/// is a different fact while wire order is not a fact. The output's components are checked apart
/// (<see cref="ShouldHaveTheMappedComponents"/>): exactly systolic then diastolic, so an extra or reordered component
/// fails even though the facts cannot see it. The event time is evidence on the composition only
/// (<see cref="Clinical"/>): it comes from <c>effectiveDateTime</c> through the event adapter, but no vendored mapping
/// maps an event time back to FHIR.
/// </para>
/// <para>
/// <b>Not carried</b> by the vendored mappings, and so not round-trip evidence: <c>status</c> and the panel coding
/// (85354-9) have no node in the OPT and no mapping; inbound they are reported as <c>unmapped-source</c>, outbound they
/// are absent. Nor is <c>Quantity.system</c>: the template drops <c>units_system</c> (<c>undeclared-member</c>), and the
/// converter supplies UCUM on the way back with a <c>data-type</c> warning, whatever the source had.
/// <c>effectiveDateTime</c> stops at the composition. Each is pinned below rather than left out silently.
/// </para>
/// <para>
/// <b>Constants of the ToFhir direction</b> are asserted apart and kept out of the projection: <c>performer.display</c>
/// "John Doe" (<c>performerHardcodedInFhir</c>), the code-only shape of each component coding (<c>loincCodeManual</c>:
/// the code is a constant per openEHR node, so only its pairing with a value is evidence) and the Bundle's
/// <c>collection</c> type.
/// </para>
/// <para>
/// The red cases feed self-authored broken variants of the real intermediate composition (swapped or dropped
/// components, a wrong event time, an invented interval event) through the same assertions the round trip uses and
/// require them to fail.
/// </para>
/// </remarks>
public class BloodPressureRoundTripTests
{
    private const string SystolicCode = "8480-6";
    private const string DiastolicCode = "8462-4";
    private const string Effective = "2024-05-01T09:30:00+02:00";
    private const string Content = "/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]";
    private const string Ucum = "http://unitsofmeasure.org";

    private const string Systolic = """
        {"code":{"coding":[{"system":"http://loinc.org","code":"8480-6"}]},"valueQuantity":{"value":125,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}
        """;

    private const string Diastolic = """
        {"code":{"coding":[{"system":"http://loinc.org","code":"8462-4"}]},"valueQuantity":{"value":85,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}
        """;

    private static readonly Lazy<OperationalTemplate> BloodPressureTemplate = new(() => Template(BloodPressureOpt));

    /// <summary>The round-trip facts of <see cref="Source"/>, literal.</summary>
    private static readonly string[] ExpectedFacts =
    [
        "code.text Blood pressure",
        "component 8462-4 85 mm[Hg]",
        "component 8480-6 125 mm[Hg]",
    ];

    /// <summary>The clinical content of the composition <see cref="Source"/> converts to, literal.</summary>
    private static readonly string[] ExpectedClinical =
    [
        "content OBSERVATION openEHR-EHR-OBSERVATION.blood_pressure.v2",
        "origin 2024-05-01T09:30:00+02:00",
        "event POINT_EVENT at0006 2024-05-01T09:30:00+02:00",
        "item at0004 DV_QUANTITY magnitude=125 units=mm[Hg]",
        "item at0005 DV_QUANTITY magnitude=85 units=mm[Hg]",
        "item at0033 DV_TEXT value=Blood pressure",
    ];

    /// <summary>
    /// Every issue of converting the bare <see cref="Source"/> (category, code, severity, mapping, FHIR path, openEHR path
    /// below <see cref="Content"/> as <c>~</c>). The fidelity is <c>Unmapped</c> because of the first four, which no source
    /// can satisfy: the <c>at1042</c> state constants address an INTERVAL_EVENT no point measurement grounds, and the
    /// OPT declares no <c>other_participations</c>. They are <c>Configuration</c> (F130); the rest, the source content not
    /// carried or carried with a loss, are <c>SourceData</c>.
    /// </summary>
    private static readonly string[] ExpectedIssues =
    [
        "Configuration|unsupported-construct|Warning|position||~/data[at0001]/events[at1042]/state[at0007]/items[at0008]/value",
        "Configuration|unsupported-construct|Warning|confoundingFactors||~/data[at0001]/events[at1042]/state[at0007]/items[at1052]/value",
        "Configuration|unsupported-construct|Warning|otherParticipationsPerformer||~/other_participations/performer",
        "Configuration|unsupported-construct|Warning|otherParticipationsDataAbsentReason||~/other_participations/function",
        "SourceData|unmapped-source|Warning||Observation.status|",
        "SourceData|unmapped-source|Warning||Observation.code.coding|",
        "SourceData|unmapped-source|Warning||Observation.component[0].code.coding[0].system|",
        "SourceData|unmapped-source|Warning||Observation.component[1].code.coding[0].system|",
        "SourceData|undeclared-member|Warning|value|Observation.component[0].valueQuantity|~/data[at0001]/events[at0006]/data[at0003]/items[at0004]/value/units_system",
        "SourceData|undeclared-member|Warning|value|Observation.component[0].valueQuantity|~/data[at0001]/events[at0006]/data[at0003]/items[at0004]/value/units_display_name",
        "SourceData|undeclared-member|Warning|value|Observation.component[1].valueQuantity|~/data[at0001]/events[at0006]/data[at0003]/items[at0005]/value/units_system",
        "SourceData|undeclared-member|Warning|value|Observation.component[1].valueQuantity|~/data[at0001]/events[at0006]/data[at0003]/items[at0005]/value/units_display_name",
    ];

    /// <summary>A valid, coded R4 blood pressure Observation with a time: panel 85354-9, systolic and diastolic in UCUM mm[Hg].</summary>
    private static string Source => Observation(Systolic, Diastolic);

    private static string TemplateId => BloodPressureTemplate.Value.TemplateId;

    public static TheoryData<string> Shapes => new() { "bare", "bundle" };

    [Fact]
    public void GivenACodedBloodPressureObservation_WhenRoundTripped_ThenItsMappedFactsComeBackUnchanged()
    {
        Facts(Resource(Source)).ShouldBe(ExpectedFacts);

        var (_, _, roundTripped) = RoundTrip(Source);

        ShouldCarryTheSourceFacts(roundTripped);
        ShouldHaveTheMappedComponents(roundTripped);
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void GivenACodedBloodPressureObservation_WhenConverted_ThenTheCompositionIsValidWithOnePointEventAtTheEffectiveTime(string shape)
    {
        var (result, composition, roundTripped) = RoundTrip(Shaped(shape, Source));

        ShouldBeTheSourceComposition(composition);
        ShouldCarryTheSourceFacts(roundTripped);
        ShouldHaveTheMappedComponents(roundTripped);
        result.Issues.ShouldNotContain(issue => issue.Severity == FhirConnectIssueSeverity.Fatal || issue.Severity == FhirConnectIssueSeverity.Error, InboundHarness.Describe(result));
        Issues(result, shape).ShouldBe(ExpectedIssues, ignoreOrder: true);
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.ShouldNotDisclose(result, "Blood pressure");
        InboundHarness.ShouldNotDisclose(result, "mmHg");
    }

    [Fact]
    public void GivenTheObservationBareAndInAOneEntryBundle_WhenRoundTripped_ThenBothGiveTheSameCompositionProjectionAndIssues()
    {
        var bare = RoundTrip(Source);
        var bundled = RoundTrip(Shaped("bundle", Source));

        OpenEhrJson.Serialize(bundled.Composition).ShouldBe(OpenEhrJson.Serialize(bare.Composition));
        Facts(bundled.Observation).ShouldBe(Facts(bare.Observation));
        ShouldCarryTheSourceFacts(bundled.Observation);
        ShouldHaveTheMappedComponents(bare.Observation);
        ShouldHaveTheMappedComponents(bundled.Observation);
        Issues(bundled.Result, "bundle").ShouldBe(Issues(bare.Result, "bare"), ignoreOrder: true);
    }

    [Fact]
    public void GivenTheComponentsInAnotherWireOrderAfterAnUnrelatedOne_WhenRoundTripped_ThenEachValueStaysWithItsCode()
    {
        const string MeanArterial = """
            {"code":{"coding":[{"system":"http://loinc.org","code":"8478-0"}]},"valueQuantity":{"value":98,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}
            """;

        var (result, composition, roundTripped) = RoundTrip(Observation(MeanArterial, Diastolic, Systolic));

        ShouldBeTheSourceComposition(composition);
        ShouldCarryTheSourceFacts(roundTripped);
        ShouldHaveTheMappedComponents(roundTripped);

        // The unrelated component's code was read as condition evidence; its value is reported uncovered, not placed.
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnmappedSource && issue.FhirPath == "Observation.component[0].valueQuantity", InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenTheRoundTrippedObservation_WhenReadingTheConstantsOfTheToFhirMappings_ThenTheyAreThereButNotRoundTripEvidence()
    {
        var engine = Engine();
        var result = engine.ToOpenEhr(InboundHarness.Node(Source), TemplateId, InboundHarness.Context(TemplateId));
        var bundle = engine.ToFhir(InboundHarness.Value(result), TemplateId, new ToFhirContext()).Value.ShouldNotBeNull();
        var roundTripped = Resources(bundle).ShouldHaveSingleItem();

        // performerHardcodedInFhir: a constant the source never had, and the projection never reads.
        Resource(Source).ContainsKey("performer").ShouldBeFalse();
        JsonNode.DeepEquals(roundTripped["performer"], JsonNode.Parse("""[{"display":"John Doe"}]""")).ShouldBeTrue();

        // loincCodeManual: each component's coding is the code constant of its openEHR node, without the source's system.
        ShouldHaveTheMappedComponents(roundTripped);
        var codes = Items(roundTripped, "component").Select(component => component["code"]).ToList();
        JsonNode.DeepEquals(codes[0], JsonNode.Parse("""{"coding":[{"code":"8480-6"}]}""")).ShouldBeTrue(codes[0]?.ToJsonString());
        JsonNode.DeepEquals(codes[1], JsonNode.Parse("""{"coding":[{"code":"8462-4"}]}""")).ShouldBeTrue(codes[1]?.ToJsonString());
        ((string?)bundle["type"]).ShouldBe("collection");

        // The projection is unchanged when the constants are removed.
        var bare = roundTripped.DeepClone().AsObject();
        bare.Remove("performer");
        Facts(bare).ShouldBe(ExpectedFacts);
    }

    [Fact]
    public void GivenTheVendoredMappings_WhenRoundTripped_ThenStatusEffectiveTimeAndPanelCodingAreReportedNotCarriedBack()
    {
        var (result, composition, roundTripped) = RoundTrip(Source);

        // No OPT node and no mapping for status or the panel coding: reported inbound, absent outbound.
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.UnmappedSource).Select(issue => issue.FhirPath)
            .ShouldContain("Observation.status");
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.UnmappedSource).Select(issue => issue.FhirPath)
            .ShouldContain("Observation.code.coding");

        // The effective time reaches the composition (event time and history origin) but no mapping maps it back.
        Clinical(composition).ShouldContain($"event POINT_EVENT at0006 {Effective}");
        roundTripped.Select(member => member.Key).ShouldBe(["resourceType", "code", "performer", "component"], ignoreOrder: true);
        roundTripped["code"]!.AsObject().Select(member => member.Key).ShouldBe(["text"]);
    }

    [Fact]
    public void GivenTheIntermediateCompositionWithItsComponentsSwapped_WhenCheckedAsTheRoundTrip_ThenItFails()
    {
        var (_, composition, _) = RoundTrip(Source);
        var broken = Json(composition);
        Item(broken, "at0004")["value"]!["magnitude"] = 85;
        Item(broken, "at0005")["value"]!["magnitude"] = 125;

        Should.Throw<ShouldAssertException>(() => ShouldBeTheSourceComposition(FromJson(broken)));
        Should.Throw<ShouldAssertException>(() => ShouldCarryTheSourceFacts(ToFhir(Engine(), FromJson(broken))));
    }

    [Fact]
    public void GivenTheIntermediateCompositionWithoutTheDiastolicComponent_WhenCheckedAsTheRoundTrip_ThenItFails()
    {
        var (_, composition, _) = RoundTrip(Source);
        var broken = Json(composition);
        var items = Event(broken)["data"]!["items"]!.AsArray();
        items.Remove(Item(broken, "at0005"));

        Should.Throw<ShouldAssertException>(() => ShouldBeTheSourceComposition(FromJson(broken)));
        Should.Throw<ShouldAssertException>(() => ShouldCarryTheSourceFacts(ToFhir(Engine(), FromJson(broken))));
    }

    [Fact]
    public void GivenTheIntermediateCompositionWithAnotherEventTime_WhenCheckedAsTheRoundTrip_ThenTheCompositionCheckFails()
    {
        var (_, composition, _) = RoundTrip(Source);
        var broken = Json(composition);

        // The caller's composition start time is the fallback D4 forbids for a clinical time.
        Event(broken)["time"]!["value"] = "2024-01-02T03:04:05Z";

        Should.Throw<ShouldAssertException>(() => ShouldBeTheSourceComposition(FromJson(broken)));

        // ToFhir maps no event time, so only the composition check can see it.
        ShouldCarryTheSourceFacts(ToFhir(Engine(), FromJson(broken)));
    }

    [Fact]
    public void GivenTheIntermediateCompositionWithAnUngroundedIntervalEvent_WhenCheckedAsTheRoundTrip_ThenTheCompositionCheckFails()
    {
        var (_, composition, _) = RoundTrip(Source);
        var broken = Json(composition);

        // What the unconditional at1042 state constants would build if forced: a 24-hour average from one point reading.
        Event(broken).Parent!.AsArray().Add(JsonNode.Parse("""
            {"_type":"INTERVAL_EVENT","archetype_node_id":"at1042","name":{"_type":"DV_TEXT","value":"24 hour average"},
             "time":{"_type":"DV_DATE_TIME","value":"2024-05-01T09:30:00+02:00"},
             "width":{"_type":"DV_DURATION","value":"PT24H"},
             "math_function":{"_type":"DV_CODED_TEXT","value":"mean","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"146"}},
             "data":{"_type":"ITEM_TREE","archetype_node_id":"at0003","name":{"_type":"DV_TEXT","value":"blood pressure"},"items":[]},
             "state":{"_type":"ITEM_TREE","archetype_node_id":"at0007","name":{"_type":"DV_TEXT","value":"state structure"},
                      "items":[{"_type":"ELEMENT","archetype_node_id":"at1052","name":{"_type":"DV_TEXT","value":"Confounding factors"},"value":{"_type":"DV_TEXT","value":"confounding factor"}}]}}
            """));

        Should.Throw<ShouldAssertException>(() => ShouldBeTheSourceComposition(FromJson(broken)));
    }

    [Theory]
    [InlineData("supplied")]
    [InlineData("absent")]
    public void GivenTheSourceUnitSystem_WhenRoundTripped_ThenTheReturnedSystemIsTheConvertersUcumFallbackWithItsWarningNotAPreservedFact(string sourceSystem)
    {
        var source = sourceSystem == "supplied" ? Source : Source.Replace($"\"system\":\"{Ucum}\",", string.Empty, StringComparison.Ordinal);
        Items(Resource(source), "component").Select(component => component["valueQuantity"]!.AsObject().ContainsKey("system")).ShouldAllBe(has => has == (sourceSystem == "supplied"));
        var engine = Engine();

        // Inbound: the template keeps magnitude and units only, so a supplied system is dropped and reported.
        var inbound = engine.ToOpenEhr(InboundHarness.Node(source), TemplateId, InboundHarness.Context(TemplateId));
        var composition = InboundHarness.Value(inbound);
        Clinical(composition).ShouldBe(ExpectedClinical);
        inbound.Issues.Count(issue => issue.Code == FhirConnectIssueCodes.UndeclaredMember && issue.OpenEhrPath!.EndsWith("/value/units_system", StringComparison.Ordinal))
            .ShouldBe(sourceSystem == "supplied" ? 2 : 0, InboundHarness.Describe(inbound));

        // Outbound: with no units_system the converter supplies UCUM, because FHIR requires a system beside a code, and
        // says so for each quantity. The same system comes back whether the source had one or not: it is not preserved.
        var outbound = engine.ToFhir(composition, TemplateId, new ToFhirContext());
        var observation = Resources(outbound.Value.ShouldNotBeNull(string.Join("\n", outbound.Issues))).ShouldHaveSingleItem();
        Items(observation, "component").Select(component => component["valueQuantity"]?["system"]?.GetValue<string>()).ShouldBe(new[] { Ucum, Ucum });
        outbound.Issues.Select(issue => $"{issue.Code}|{issue.Severity}|{issue.MappingName}|{issue.OpenEhrPath?.Replace(Content, "~", StringComparison.Ordinal)}|{issue.DataTypeIssue?.Path}|{issue.DataTypeIssue?.LedgerRow}")
            .ShouldBe(
                [
                    "data-type|Warning|value|~[1]/data[at0001]/events[at0006][1]/data[at0003]/items[at0004][1]|DV_QUANTITY.units_system|dv-quantity-to-quantity#dv-quantity.units_system",
                    "data-type|Warning|value|~[1]/data[at0001]/events[at0006][1]/data[at0003]/items[at0005][1]|DV_QUANTITY.units_system|dv-quantity-to-quantity#dv-quantity.units_system",
                ],
                ignoreOrder: true);
        outbound.Fidelity.ShouldBe(Fidelity.Lossy);

        // The preserved facts (value and unit code) are the same either way; the system is not one of them.
        ShouldCarryTheSourceFacts(observation);
    }

    [Fact]
    public void GivenTheRoundTrippedObservationWithAnExtraOrReorderedComponent_WhenChecked_ThenTheComponentCheckFailsWhereTheFactsCannot()
    {
        var (_, _, roundTripped) = RoundTrip(Source);

        var extraCoded = roundTripped.DeepClone().AsObject();
        extraCoded["component"]!.AsArray().Add(JsonNode.Parse("""{"code":{"coding":[{"code":"8478-0"}]},"valueQuantity":{"value":98,"system":"http://unitsofmeasure.org","code":"mm[Hg]"}}"""));
        var extraUncoded = roundTripped.DeepClone().AsObject();
        extraUncoded["component"]!.AsArray().Add(JsonNode.Parse("""{"code":{"text":"stray"},"valueQuantity":{"value":125,"system":"http://unitsofmeasure.org","code":"mm[Hg]"}}"""));
        var reordered = roundTripped.DeepClone().AsObject();
        reordered["component"] = new JsonArray(Items(roundTripped, "component").Reverse().Select(component => component.DeepClone()).ToArray());

        foreach (var broken in new[] { extraCoded, extraUncoded, reordered })
        {
            ShouldCarryTheSourceFacts(broken);
            Should.Throw<ShouldAssertException>(() => ShouldHaveTheMappedComponents(broken));
        }
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void GivenASystolicQuantityWithAUnitButNoValue_WhenConverted_ThenItIsReportedPositionedAndNothingIsCoerced(string shape)
    {
        // F90: a unit-only inbound Quantity is not supported in v0.1.
        const string UnitOnly = """
            {"code":{"coding":[{"system":"http://loinc.org","code":"8480-6"}]},"valueQuantity":{"unit":"mmHg-only","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}
            """;

        var (result, composition, roundTripped) = RoundTrip(Shaped(shape, Observation(UnitOnly, Diastolic)));

        var prefix = shape == "bundle" ? "Bundle.entry[0].resource." : "Observation.";
        var issue = result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.DataType).ShouldHaveSingleItem(InboundHarness.Describe(result));
        issue.Severity.ShouldBe(FhirConnectIssueSeverity.Warning);
        issue.MappingName.ShouldBe("value");
        issue.FhirPath.ShouldBe(prefix + "component[0].valueQuantity");
        issue.OpenEhrPath.ShouldBe(Content + "/data[at0001]/events[at0006]/data[at0003]/items[at0004]");
        issue.Message.ShouldBe("the FHIR Quantity value cannot be converted to openEHR DV_QUANTITY");
        InboundHarness.ShouldNotDisclose(result, "mmHg-only");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);

        // Not coerced: no systolic element at all (no zero, no unit-only quantity), and none comes back.
        Clinical(composition).ShouldBe(ExpectedClinical.Where(line => !line.StartsWith("item at0004 ", StringComparison.Ordinal)).ToArray());
        ValidationIssues(composition).ShouldBeEmpty();
        ShouldBeTheDiastolicOnlyOutput(roundTripped);
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void GivenACleanConversionAndOneThatDropsAPressure_WhenBothAreUnmapped_ThenTheirIssueCategoriesTellConfigurationFromLostSourceData(string shape)
    {
        // F130: the aggregate fidelity cannot tell them apart, the issues must.
        const string UnitOnly = """
            {"code":{"coding":[{"system":"http://loinc.org","code":"8480-6"}]},"valueQuantity":{"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}
            """;

        var (clean, _, _) = RoundTrip(Shaped(shape, Source));
        var (dropped, droppedComposition, _) = RoundTrip(Shaped(shape, Observation(UnitOnly, Diastolic)));

        clean.Fidelity.ShouldBe(Fidelity.Unmapped);
        dropped.Fidelity.ShouldBe(Fidelity.Unmapped);
        Clinical(droppedComposition).ShouldNotContain(line => line.StartsWith("item at0004 ", StringComparison.Ordinal));
        foreach (var result in new[] { clean, dropped })
        {
            result.Issues.ShouldAllBe(issue => issue.Category == FhirConnectIssueCategory.Configuration || issue.Category == FhirConnectIssueCategory.SourceData, InboundHarness.Describe(result));
        }

        // The same configuration diagnostics in both, none of them about the source: the never-applicable at1042
        // constants and the undeclared other_participations.
        string[] configuration =
        [
            "unsupported-construct|position|~/data[at0001]/events[at1042]/state[at0007]/items[at0008]/value",
            "unsupported-construct|confoundingFactors|~/data[at0001]/events[at1042]/state[at0007]/items[at1052]/value",
            "unsupported-construct|otherParticipationsPerformer|~/other_participations/performer",
            "unsupported-construct|otherParticipationsDataAbsentReason|~/other_participations/function",
        ];
        Described(clean, FhirConnectIssueCategory.Configuration).ShouldBe(configuration, ignoreOrder: true);
        Described(dropped, FhirConnectIssueCategory.Configuration).ShouldBe(configuration, ignoreOrder: true);

        // The clean conversion loses only what the template or the mappings do not carry, all of it Lossy; the dropped
        // one adds the systolic value that was not converted, a data-loss code the clean one does not have.
        var cleanLoss = clean.Issues.Where(issue => issue.Category == FhirConnectIssueCategory.SourceData).Select(issue => issue.Code).Distinct().ToList();
        cleanLoss.ShouldBe([FhirConnectIssueCodes.UnmappedSource, FhirConnectIssueCodes.UndeclaredMember], ignoreOrder: true);
        var droppedLoss = dropped.Issues.Where(issue => issue.Category == FhirConnectIssueCategory.SourceData).ToList();
        droppedLoss.Select(issue => issue.Code).Distinct().Except(cleanLoss).ShouldBe([FhirConnectIssueCodes.DataType]);
        var lost = droppedLoss.Single(issue => issue.Code == FhirConnectIssueCodes.DataType);
        (lost.MappingName, lost.FhirPath).ShouldBe(("value", (shape == "bundle" ? "Bundle.entry[0].resource." : "Observation.") + "component[0].valueQuantity"));
        lost.DataTypeIssue.ShouldNotBeNull().Severity.ShouldBe(ConversionIssueSeverity.Fatal);
    }

    [Theory]
    [InlineData("""{"coding":[{"system":"http://loinc.org","display":"Systolic-marker"}]}""")]
    [InlineData("""{"text":"Systolic-marker"}""")]
    public void GivenASystolicComponentWithNoUsableCode_WhenConverted_ThenItIsReportedPositionedAndItsValueGoesNowhere(string code)
    {
        var uncoded = $$$"""{"code":{{{code}}},"valueQuantity":{"value":125,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}""";

        var (result, composition, roundTripped) = RoundTrip(Observation(uncoded, Diastolic));

        // The component is not guessed into either ELEMENT: the whole of it is reported uncovered.
        var issue = result.Issues.Where(issue => issue.FhirPath == "Observation.component[0]").ShouldHaveSingleItem(InboundHarness.Describe(result));
        issue.Code.ShouldBe(FhirConnectIssueCodes.UnmappedSource);
        issue.Severity.ShouldBe(FhirConnectIssueSeverity.Warning);
        InboundHarness.ShouldNotDisclose(result, "Systolic-marker");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);

        Clinical(composition).ShouldBe(ExpectedClinical.Where(line => !line.StartsWith("item at0004 ", StringComparison.Ordinal)).ToArray());
        ValidationIssues(composition).ShouldBeEmpty();
        ShouldBeTheDiastolicOnlyOutput(roundTripped);
    }

    [Fact]
    public void GivenTheDiastolicOnlyOutputWithAStrayOrMissingComponent_WhenChecked_ThenTheExactShapeCheckFails()
    {
        const string UnitOnly = """
            {"code":{"coding":[{"system":"http://loinc.org","code":"8480-6"}]},"valueQuantity":{"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}
            """;
        var (_, _, roundTripped) = RoundTrip(Observation(UnitOnly, Diastolic));
        ShouldBeTheDiastolicOnlyOutput(roundTripped);

        // A systolic value of another type: no valueQuantity, so a check of valueQuantity alone passes.
        var strayType = roundTripped.DeepClone().AsObject();
        strayType["component"]![0]!["valueString"] = "125";
        Items(strayType, "component").Where(component => Text(component, "code", "coding", "code") == SystolicCode).ShouldAllBe(component => component["valueQuantity"] == null);

        // The value on an uncoded component: no recognised fact holds 125, so a check of the facts alone passes.
        var strayComponent = roundTripped.DeepClone().AsObject();
        strayComponent["component"]!.AsArray().Add(JsonNode.Parse("""{"code":{"text":"Systolic"},"valueQuantity":{"value":125,"system":"http://unitsofmeasure.org","code":"mm[Hg]"}}"""));
        Facts(strayComponent).ShouldNotContain(fact => fact.Contains(" 125 ", StringComparison.Ordinal));

        // No systolic component at all: a check over systolic components holds vacuously.
        var missing = roundTripped.DeepClone().AsObject();
        missing["component"]!.AsArray().RemoveAt(0);
        Items(missing, "component").Where(component => Text(component, "code", "coding", "code") == SystolicCode).ShouldAllBe(component => component["valueQuantity"] == null);

        // A diastolic quantity that lost its unit code.
        var brokenDiastolic = roundTripped.DeepClone().AsObject();
        brokenDiastolic["component"]![1]!["valueQuantity"]!.AsObject().Remove("code");

        foreach (var broken in new[] { strayType, strayComponent, missing, brokenDiastolic })
        {
            Should.Throw<ShouldAssertException>(() => ShouldBeTheDiastolicOnlyOutput(broken));
        }
    }

    /// <summary>The composition assertions of the round trip; the red cases require them to fail on a broken variant.</summary>
    private static void ShouldBeTheSourceComposition(Composition composition)
    {
        Clinical(composition).ShouldBe(ExpectedClinical);
        ValidationIssues(composition).ShouldBeEmpty();
    }

    /// <summary>The FHIR assertion of the round trip; the red cases require it to fail on a broken variant.</summary>
    private static void ShouldCarryTheSourceFacts(JsonObject observation) => Facts(observation).ShouldBe(ExpectedFacts);

    /// <summary>
    /// The components of a full reading as ToFhir writes them, which <see cref="Facts"/> does not see: one Observation
    /// with exactly two components, systolic then diastolic (the order of the ToFhir mappings, not the source's wire
    /// order), each with exactly one coding. An extra component, coded or not, or a reordered output fails.
    /// </summary>
    private static void ShouldHaveTheMappedComponents(JsonObject observation)
    {
        ((string?)observation["resourceType"]).ShouldBe("Observation");
        Items(observation, "component").Select(ComponentCodes).ShouldBe(new[] { SystolicCode, DiastolicCode });
    }

    // A component's coding codes, joined; empty when it has no coding.
    private static string ComponentCodes(JsonObject component) =>
        string.Join('+', Items(component["code"], "coding").Select(coding => coding["code"]?.GetValue<string>() ?? "(no code)"));

    /// <summary>
    /// The exact output when only the diastolic value reached the composition: ToFhir still writes the systolic
    /// component, because its scope is the ITEM_TREE and its code is a constant (<c>loincCodeManual</c>), but with no
    /// <c>value[x]</c>; the diastolic quantity is intact; and there is nothing else, no extra component and no other
    /// Observation member. Objects are compared by member, not member order.
    /// </summary>
    private static void ShouldBeTheDiastolicOnlyOutput(JsonObject observation)
    {
        observation.Select(member => member.Key).ShouldBe(["resourceType", "code", "performer", "component"], ignoreOrder: true);
        var components = Items(observation, "component");
        components.Count.ShouldBe(2, observation.ToJsonString());
        components[0].Select(member => member.Key).ShouldNotContain(key => key.StartsWith("value", StringComparison.Ordinal));
        JsonNode.DeepEquals(components[0], JsonNode.Parse("""{"code":{"coding":[{"code":"8480-6"}]}}""")).ShouldBeTrue(components[0].ToJsonString());
        JsonNode.DeepEquals(components[1], JsonNode.Parse("""{"valueQuantity":{"code":"mm[Hg]","system":"http://unitsofmeasure.org","value":85},"code":{"coding":[{"code":"8462-4"}]}}"""))
            .ShouldBeTrue(components[1].ToJsonString());
    }

    /// <summary>
    /// The round-trip facts of an Observation, sorted: its <c>code.text</c>, and per systolic or diastolic component its
    /// LOINC code(s), value (exact, scale ignored) and UCUM unit code (<c>Quantity.code</c>). Other components, constants,
    /// unmapped members and <c>Quantity.system</c> are not read: the returned system is the converter's UCUM fallback
    /// whatever the source had, asserted apart with its warning.
    /// </summary>
    private static string[] Facts(JsonObject observation)
    {
        List<string> facts = [];
        if (Text(observation, "code", "text") is { } text)
        {
            facts.Add("code.text " + text);
        }

        foreach (var component in Items(observation, "component"))
        {
            string[] codes = [.. Items(component["code"], "coding").Select(coding => coding["code"]?.GetValue<string>()).Where(code => code is SystolicCode or DiastolicCode).OfType<string>()];
            if (codes.Length == 0)
            {
                continue;
            }

            var quantity = component["valueQuantity"];
            var value = quantity?["value"] is JsonValue number
                ? decimal.Parse(number.ToJsonString(), CultureInfo.InvariantCulture).ToString("G29", CultureInfo.InvariantCulture)
                : "(no value)";
            facts.Add($"component {string.Join('+', codes)} {value} {quantity?["code"]?.GetValue<string>() ?? "(no unit)"}");
        }

        facts.Sort(StringComparer.Ordinal);
        return [.. facts];
    }

    /// <summary>
    /// The clinical content of a composition, read from its canonical JSON (not through the engine's own path code):
    /// each entry, its history origin, each event's RM type, node id, time and whether it has a state, and each item's
    /// node id and every member of its value (by name, not in serialization order).
    /// </summary>
    private static string[] Clinical(Composition composition)
    {
        List<string> lines = [];
        foreach (var entry in Items(Json(composition), "content"))
        {
            lines.Add($"content {Text(entry, "_type")} {Text(entry, "archetype_node_id")}");
            lines.Add($"origin {Text(entry, "data", "origin", "value")}");
            foreach (var @event in Items(entry["data"], "events"))
            {
                lines.Add($"event {Text(@event, "_type")} {Text(@event, "archetype_node_id")} {Text(@event, "time", "value")}" + (@event["state"] is null ? string.Empty : " with state"));
                foreach (var item in Items(@event["data"], "items"))
                {
                    var value = item["value"]!.AsObject();
                    var members = value.Where(member => member.Key != "_type").OrderBy(member => member.Key, StringComparer.Ordinal).Select(member => $"{member.Key}={(member.Value is JsonValue scalar ? scalar.ToString() : member.Value?.ToJsonString())}");
                    lines.Add($"item {Text(item, "archetype_node_id")} {Text(value, "_type")} {string.Join(' ', members)}");
                }
            }
        }

        return [.. lines];
    }

    private static IReadOnlyList<TemplateValidationIssue> ValidationIssues(Composition composition) =>
        TemplateValidator.Validate(composition, BloodPressureTemplate.Value);

    /// <summary>Each issue as category, code, severity, mapping, FHIR path (a Bundle entry's as the bare resource's) and openEHR path.</summary>
    private static string[] Issues(FhirConnectResult<Composition> result, string shape) =>
        [.. result.Issues.Select(issue =>
            $"{issue.Category}|{issue.Code}|{issue.Severity}|{issue.MappingName}|{(shape == "bundle" ? issue.FhirPath?.Replace("Bundle.entry[0].resource.", "Observation.", StringComparison.Ordinal) : issue.FhirPath)}|{issue.OpenEhrPath?.Replace(Content, "~", StringComparison.Ordinal)}")];

    /// <summary>The issues of one category as code, mapping and openEHR path below <see cref="Content"/> (as <c>~</c>).</summary>
    private static string[] Described(FhirConnectResult<Composition> result, FhirConnectIssueCategory category) =>
        [.. result.Issues.Where(issue => issue.Category == category)
            .Select(issue => $"{issue.Code}|{issue.MappingName}|{issue.OpenEhrPath?.Replace(Content, "~", StringComparison.Ordinal)}")];

    private static (FhirConnectResult<Composition> Result, Composition Composition, JsonObject Observation) RoundTrip(string json)
    {
        var engine = Engine();
        var result = engine.ToOpenEhr(InboundHarness.Node(json), TemplateId, InboundHarness.Context(TemplateId));
        var composition = InboundHarness.Value(result);
        return (result, composition, ToFhir(engine, composition));
    }

    private static FhirConnectEngine Engine() => new(BloodPressureRepository, null, [BloodPressureTemplate.Value]);

    private static JsonObject ToFhir(FhirConnectEngine engine, Composition composition)
    {
        var result = engine.ToFhir(composition, TemplateId, new ToFhirContext());
        return Resources(result.Value.ShouldNotBeNull(string.Join("\n", result.Issues))).ShouldHaveSingleItem();
    }

    private static string Observation(params string[] components) =>
        $$"""
        {"resourceType":"Observation","id":"bp","status":"final",
         "code":{"coding":[{"system":"http://loinc.org","code":"85354-9","display":"Blood pressure panel with all children optional"}],"text":"Blood pressure"},
         "effectiveDateTime":"{{Effective}}",
         "component":[{{string.Join(",", components)}}]}
        """;

    private static string Shaped(string shape, string observation) => shape == "bundle"
        ? $$$"""{"resourceType":"Bundle","type":"collection","entry":[{"fullUrl":"urn:uuid:5c1e7e9a-3b0f-4d8e-9a51-2f7f0c2b9d10","resource":{{{observation}}}}]}"""
        : observation;

    private static JsonObject Resource(string json) => JsonNode.Parse(json)!.AsObject();

    private static JsonObject Json(Composition composition) => JsonNode.Parse(OpenEhrJson.Serialize(composition))!.AsObject();

    private static Composition FromJson(JsonObject json) => OpenEhrJson.Deserialize<Composition>(json.ToJsonString());

    private static JsonObject Event(JsonObject composition) => composition["content"]![0]!["data"]!["events"]![0]!.AsObject();

    private static JsonObject Item(JsonObject composition, string nodeId) =>
        Items(Event(composition)["data"], "items").Single(item => Text(item, "archetype_node_id") == nodeId);
}
