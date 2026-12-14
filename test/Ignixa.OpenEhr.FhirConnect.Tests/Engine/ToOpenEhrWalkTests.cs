// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.InboundTemplate;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// The FHIR → openEHR walk over <see cref="InboundTemplate"/>: start selection, scopes (one frame per driving FHIR
/// occurrence), hierarchy anchors, <c>followedBy</c>, the event adapter, direction and the final gate.
/// </summary>
public class ToOpenEhrWalkTests
{
    private const string EventData = "$archetype/data[at0001]/events[at0002]/data[at0003]";

    // Systolic and diastolic components, each selected by its own LOINC code; a comment per note.
    internal const string PressureMappings = """
        - name: "systolic"
          with: { fhir: "$resource.component", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]" }
          fhirCondition: { targetRoot: "$resource.component", targetAttribute: "code.coding.code", operator: "one of", criteria: "8480-6" }
          followedBy:
            mappings:
              - name: "value"
                with: { fhir: "value", openehr: "items[at0004]" }
        - name: "diastolic"
          with: { fhir: "$resource.component", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]" }
          fhirCondition: { targetRoot: "$resource.component", targetAttribute: "code.coding.code", operator: "one of", criteria: "8462-4" }
          followedBy:
            mappings:
              - name: "value"
                with: { fhir: "value", openehr: "items[at0005]" }
        - name: "comment"
          with: { fhir: "$resource.note.author", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
        """;

    internal static string Pressure(string id, double systolic, double diastolic, string time = "2024-03-01T10:00:00+01:00", string extra = "") =>
        $$$"""
        {"resourceType":"Observation","id":"{{{id}}}","status":"final","code":{"text":"bp"},"effectiveDateTime":"{{{time}}}",
         "component":[
           {"code":{"coding":[{"system":"http://loinc.org","code":"0000-0","display":"Other"}]},"valueQuantity":{"value":1,"code":"mm[Hg]"}},
           {"code":{"coding":[{"system":"http://loinc.org","code":"8462-4","display":"Diastolic"}]},"valueQuantity":{"value":{{{diastolic}}},"code":"mm[Hg]"}},
           {"code":{"coding":[{"system":"http://loinc.org","code":"8480-6","display":"Systolic"}]},"valueQuantity":{"value":{{{systolic}}},"code":"mm[Hg]"}}]{{{extra}}}}
        """;

    internal static FhirConnectRepository Repository(string mappings, string resource = "Observation", string? preprocessor = null, params FhirConnectSource[] models) =>
        InboundHarness.Repository(InboundTemplate.TemplateId, ObservationArchetype, resource, mappings, preprocessor, models);

    internal static FhirConnectResult<Composition> Run(string mappings, string json, string resource = "Observation", string? preprocessor = null, params FhirConnectSource[] models) =>
        InboundHarness.Run(Repository(mappings, resource, preprocessor, models), Template, json);

    internal static double[] Magnitudes(Composition composition, string path) =>
        [.. InboundHarness.Select(composition, path + "/value").Cast<DvQuantity>().Select(quantity => quantity.Magnitude)];

    internal static string?[] Texts(Composition composition, string path) =>
        [.. InboundHarness.Select(composition, path + "/value").Cast<DvText>().Select(text => text.Value)];

    [Fact]
    public void GivenAnObservationWithComponentsAndNotes_WhenConverted_ThenEachComponentFillsItsOwnElementOfOneEvent()
    {
        var result = Run(PressureMappings, Pressure("o1", 120, 80, extra: ""","note":[{"authorString":"first","text":"a"},{"authorString":"second","text":"b"}]"""));

        var composition = InboundHarness.Value(result);
        InboundHarness.Select(composition, InboundTemplate.Observation).ShouldHaveSingleItem();
        InboundHarness.Select(composition, Event).ShouldHaveSingleItem();
        InboundHarness.Select(composition, Event + "/time").ShouldHaveSingleItem().ShouldBeOfType<DvDateTime>().Value.ShouldBe("2024-03-01T10:00:00+01:00");
        InboundHarness.Select(composition, History + "/origin").ShouldHaveSingleItem().ShouldBeOfType<DvDateTime>().Value.ShouldBe("2024-03-01T10:00:00+01:00");
        Magnitudes(composition, Systolic).ShouldBe([120]);
        Magnitudes(composition, Diastolic).ShouldBe([80]);
        Texts(composition, Comment).ShouldBe(["first", "second"], InboundHarness.Describe(result));
        result.Issues.ShouldNotContain(issue => issue.Severity == FhirConnectIssueSeverity.Fatal || issue.Code == FhirConnectIssueCodes.TemplateConstraint, InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenABundleOfTwoObservations_WhenConverted_ThenEachStartResourceGetsItsOwnObservationAndEvent()
    {
        var bundle = $$"""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{{Pressure("o1", 120, 80)}}},{"resource":{{Pressure("o2", 130, 85, "2024-03-02T10:00:00+01:00")}}}]}""";

        var composition = InboundHarness.Value(Run(PressureMappings, bundle));

        InboundHarness.Select(composition, InboundTemplate.Observation).Count.ShouldBe(2);
        Magnitudes(composition, Systolic).ShouldBe([120, 130]);
        Magnitudes(composition, Diastolic).ShouldBe([80, 85]);
        InboundHarness.Select(composition, Event + "/time").Cast<DvDateTime>().Select(time => time.Value).ShouldBe(["2024-03-01T10:00:00+01:00", "2024-03-02T10:00:00+01:00"]);
    }

    [Fact]
    public void GivenTwoMatchesAtASingleton_WhenConverted_ThenTheFirstIsKeptAndTheSecondIsAConflict()
    {
        var json = Pressure("o1", 120, 80).Replace("\"0000-0\"", "\"8480-6\"", StringComparison.Ordinal);

        var result = Run(PressureMappings, json);

        Magnitudes(InboundHarness.Value(result), Systolic).ShouldBe([1]);
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.OpenEhrConflict && issue.OpenEhrPath!.EndsWith("items[at0004]/value", StringComparison.Ordinal));
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenAHierarchyOverComponents_WhenConverted_ThenEachComponentAnchorsItsOwnEvent()
    {
        const string preprocessor = """
            preprocessor:
              hierarchy:
                with: { fhir: "$resource.component", openehr: "$archetype/data[at0001]/events[at0002]" }
            """;
        const string mappings = """
            - name: "value"
              with: { fhir: "$fhirRoot.value", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]" }
            """;

        var composition = InboundHarness.Value(Run(mappings, Pressure("o1", 120, 80), preprocessor: preprocessor));

        InboundHarness.Select(composition, Event).Count.ShouldBe(3);
        Magnitudes(composition, Systolic).ShouldBe([1, 80, 120]);
        InboundHarness.Select(composition, Event + "/time").Cast<DvDateTime>().Select(time => time.Value).Distinct().ShouldBe(["2024-03-01T10:00:00+01:00"]);
    }

    [Fact]
    public void GivenAHierarchySelectorThatMatchesNothing_WhenConverted_ThenTheModelsMappingsDoNotRun()
    {
        const string preprocessor = """
            preprocessor:
              hierarchy:
                with: { fhir: "$resource.component", openehr: "$archetype/data[at0001]/events[at0002]" }
            """;
        const string mappings = """
            - name: "comment"
              with: { fhir: "$resource.code.text", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
            """;

        var composition = InboundHarness.Value(Run(mappings, """{"resourceType":"Observation","status":"final","code":{"text":"bp"},"effectiveDateTime":"2024-03-01T10:00:00Z"}""", preprocessor: preprocessor));

        InboundHarness.Select(composition, Event).ShouldBeEmpty();
    }

    [Fact]
    public void GivenAnOpenEhrSideSplit_WhenConverted_ThenItIsReportedAndTheHierarchyStillAnchorsEachMatch()
    {
        const string preprocessor = """
            preprocessor:
              hierarchy:
                with: { fhir: "$resource.component", openehr: "$archetype/data[at0001]/events[at0002]" }
                split: { openehr: { create: "event" } }
            """;
        const string mappings = """
            - name: "value"
              with: { fhir: "$fhirRoot.value", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]" }
            """;

        var result = Run(mappings, Pressure("o1", 120, 80), preprocessor: preprocessor);

        InboundHarness.Select(InboundHarness.Value(result), Event).Count.ShouldBe(3);
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnsupportedConstruct && issue.Message.Contains("split.openehr", StringComparison.Ordinal));
    }

    [Fact]
    public void GivenASourceWithoutATimeForItsEvent_WhenConverted_ThenTheEventIsOmittedAndNoTimeIsInvented()
    {
        var json = Pressure("o1", 120, 80).Replace("\"effectiveDateTime\":\"2024-03-01T10:00:00+01:00\",", string.Empty, StringComparison.Ordinal);

        var result = Run(PressureMappings, json);

        InboundHarness.Select(InboundHarness.Value(result), Event).ShouldBeEmpty();
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.TemplateConstraint);
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenTwoSpellingsOfOneHistory_WhenItsOriginIsDerived_ThenItIsTheEarliestTimeAcrossBothSpellings()
    {
        static string EventMapping(string name, string history, string component) => $$"""
            - name: "{{name}}"
              with: { fhir: "$resource.component.where(code.text = '{{component}}')", openehr: "$archetype/{{history}}/events[at0002]" }
              type: "NONE"
              followedBy:
                mappings:
                  - name: "time"
                    with: { fhir: "value", openehr: "time" }
                  - name: "text"
                    with: { fhir: "code.text", openehr: "data[at0003]/items[at0007]" }
            """;
        Ignixa.OpenEhr.Paths.ArchetypePath.Parse(InboundTemplate.Observation + "/data[ at0001 ]").Path.ShouldNotBeNull();
        var mappings = EventMapping("later", "data[at0001]", "a") + "\n" + EventMapping("earlier", "data[ at0001 ]", "b");
        const string json = """
            {"resourceType":"Observation","status":"final","code":{"text":"bp"},"component":[
              {"code":{"text":"a"},"valueDateTime":"2024-03-02T10:00:00Z"},{"code":{"text":"b"},"valueDateTime":"2024-03-01T10:00:00Z"}]}
            """;

        var result = Run(mappings, json);

        var composition = InboundHarness.Value(result);
        Texts(composition, Comment).ShouldBe(["a", "b"]);
        InboundHarness.Select(composition, History + "/origin").ShouldHaveSingleItem().ShouldBeOfType<DvDateTime>().Value.ShouldBe("2024-03-01T10:00:00Z");
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.OpenEhrConflict);
    }

    [Fact]
    public void GivenAnExplicitlyMappedEventTime_WhenConverted_ThenItWinsOverTheEffectiveTime()
    {
        var mappings = PressureMappings + """

            - name: "time"
              with: { fhir: "$resource.issued", openehr: "$archetype/data[at0001]/events[at0002]/time" }
            """;

        var composition = InboundHarness.Value(Run(mappings, Pressure("o1", 120, 80, extra: ""","issued":"2024-03-05T08:00:00Z" """)));

        InboundHarness.Select(composition, Event + "/time").ShouldHaveSingleItem().ShouldBeOfType<DvDateTime>().Value.ShouldBe("2024-03-05T08:00:00Z");
    }

    [Fact]
    public void GivenAnEffectivePeriodOnly_WhenConverted_ThenNoPointTimeIsGuessed()
    {
        var json = Pressure("o1", 120, 80).Replace("\"effectiveDateTime\":\"2024-03-01T10:00:00+01:00\"", "\"effectivePeriod\":{\"start\":\"2024-03-01T10:00:00+01:00\"}", StringComparison.Ordinal);

        var result = Run(PressureMappings, json);

        InboundHarness.Select(InboundHarness.Value(result), Event).ShouldBeEmpty();
    }

    [Fact]
    public void GivenAMappingOnlyForTheOtherDirection_WhenConverted_ThenItIsSkippedAndAFhirToOpenEhrOneRuns()
    {
        const string mappings = """
            - name: "outbound"
              unidirectional: "openehr->fhir"
              with: { fhir: "$resource.note.author", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
            - name: "inbound"
              unidirectional: "fhir->openehr"
              with: { fhir: "$resource.code.text", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
            """;

        var composition = InboundHarness.Value(Run(mappings, Pressure("o1", 120, 80, extra: ""","note":[{"authorString":"outbound only","text":"c"}]""")));

        Texts(composition, Comment).ShouldBe(["bp"]);
    }

    [Fact]
    public void GivenAStartModelForTheOtherDirectionOnly_WhenConverted_ThenNoSourceIsConvertedAndOnlyMetadataIsBuilt()
    {
        var repository = EngineHarness.Load(
            new FhirConnectSource("maps/start.yml",
                $"grammar: FHIRConnect/v1.0.0\ntype: model\nmetadata:\n  name: start\n  version: 1.0.0\nspec:\n  system: FHIR\n  version: R4\n  unidirectional: openehr->fhir\n"
                + $"  openEhrConfig:\n    archetype: {ObservationArchetype}\n  fhirConfig:\n    structureDefinition: http://hl7.org/fhir/StructureDefinition/Observation\n"
                + "mappings:\n" + PressureMappings + "\n"),
            EngineHarness.Context("start", ["start"], templateId: InboundTemplate.TemplateId));

        var result = InboundHarness.Run(repository, Template, Pressure("o1", 120, 80));

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Observation).ShouldBeEmpty();
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnsupportedConstruct && issue.Severity == FhirConnectIssueSeverity.Warning);
    }

    [Fact]
    public void GivenATargetOutsideTheTemplate_WhenConverted_ThenItIsReportedOnceAndOtherValuesStillMap()
    {
        var mappings = PressureMappings + """

            - name: "missing"
              with: { fhir: "$resource.component.code.text", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0073]" }
            """;

        var result = Run(mappings, Pressure("o1", 120, 80));

        Magnitudes(InboundHarness.Value(result), Systolic).ShouldBe([120]);
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.UnresolvedPath).ShouldHaveSingleItem().MappingName.ShouldBe("missing");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenAValueOutsideItsTemplateDomainBesideGoodValues_WhenConverted_ThenTheCandidateIsFatalAndNoCompositionIsReturned()
    {
        var json = Pressure("o1", 120, 80).Replace("\"value\":80,\"code\":\"mm[Hg]\"", "\"value\":80,\"code\":\"kg\"", StringComparison.Ordinal);

        var result = Run(PressureMappings, json);

        // The systolic write and the event are accepted without an issue; only the final template gate rejects the
        // diastolic unit, and that rejection withholds the whole candidate.
        result.Value.ShouldBeNull();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        result.Issues.ShouldNotContain(issue => issue.MappingName != null, InboundHarness.Describe(result));
        result.Issues.Where(issue => issue.Code != FhirConnectIssueCodes.UnmappedSource).ShouldHaveSingleItem(InboundHarness.Describe(result)).ShouldSatisfyAllConditions(
            issue => issue.Severity.ShouldBe(FhirConnectIssueSeverity.Fatal),
            issue => issue.Code.ShouldBe(FhirConnectIssueCodes.TemplateConstraint),
            issue => issue.OpenEhrPath.ShouldNotBeNull().ShouldContain("items[at0005]"),
            issue => issue.MappingName.ShouldBeNull());
        InboundHarness.ShouldNotDisclose(result, "kg");
    }

    [Fact]
    public void GivenAnIntervalEventTarget_WhenConverted_ThenItIsReportedBeforeStagingAndThePointEventStillMaps()
    {
        var mappings = PressureMappings + """

            - name: "interval"
              with: { fhir: "$resource.code.text", openehr: "$archetype/data[at0001]/events[at0009]/data[at0003]/items[at0004]" }
            """;

        var result = Run(mappings, Pressure("o1", 120, 80));

        var composition = InboundHarness.Value(result);
        InboundHarness.Select(composition, Interval).ShouldBeEmpty();
        Magnitudes(composition, Systolic).ShouldBe([120]);
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnsupportedConstruct && issue.MappingName == "interval");
    }

    [Fact]
    public void GivenASourceValueForAnIntervalEventTarget_WhenConverted_ThenTheConfigurationIssueAndTheUncarriedValueAreReportedApart()
    {
        // F130: the target can never be written (configuration), and the source value it would have taken is not consumed,
        // so its loss is reported as source data rather than hidden behind the configuration diagnostic.
        var mappings = PressureMappings + """

            - name: "interval"
              with: { fhir: "$resource.code.text", openehr: "$archetype/data[at0001]/events[at0009]/data[at0003]/items[at0004]" }
            """;

        var result = Run(mappings, Pressure("o1", 120, 80));

        InboundHarness.Value(result);
        result.Issues.Where(issue => issue.MappingName == "interval").ShouldHaveSingleItem(InboundHarness.Describe(result)).ShouldSatisfyAllConditions(
            issue => issue.Code.ShouldBe(FhirConnectIssueCodes.UnsupportedConstruct),
            issue => issue.Category.ShouldBe(FhirConnectIssueCategory.Configuration),
            issue => issue.OpenEhrPath.ShouldBe(IntervalItem + "/value"));
        result.Issues.Where(issue => issue.FhirPath == "Observation.code").ShouldHaveSingleItem(InboundHarness.Describe(result)).ShouldSatisfyAllConditions(
            issue => issue.Code.ShouldBe(FhirConnectIssueCodes.UnmappedSource),
            issue => issue.Category.ShouldBe(FhirConnectIssueCategory.SourceData));
    }

    [Fact]
    public void GivenSlotsNestedPastMaxDepth_WhenConverted_ThenTheFirstFramePastItIsSkippedOnce()
    {
        var result = InboundHarness.Run(NestedPastMaxDepth(), Template, NestedSource(string.Empty));

        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.MappingSkipped).ShouldHaveSingleItem().Message.ShouldContain("MaxDepth (8)");
        InboundHarness.Value(result);
    }

    [Fact]
    public void GivenAFloodOfIssues_WhenSlotsNestPastMaxDepth_ThenTheLimitIssueTakesTheReservedLimitSlot()
    {
        // The limit slot is kept for the first Limit issue, whatever its code: here a mapping-skipped frame past MaxDepth.
        var flood = string.Concat(Enumerable.Range(0, 300).Select(i => string.Create(CultureInfo.InvariantCulture, $",\"x{i}\":1")));

        var result = InboundHarness.Run(NestedPastMaxDepth(), Template, NestedSource(flood));

        result.Issues.Count.ShouldBeLessThanOrEqualTo(SourceLimits.MaxIssues);
        result.Issues.ShouldContain(issue => issue.Message == "more issues were found than are listed; the fidelity still counts them", InboundHarness.Describe(result));
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.MappingSkipped).ShouldHaveSingleItem(InboundHarness.Describe(result)).ShouldSatisfyAllConditions(
            issue => issue.Category.ShouldBe(FhirConnectIssueCategory.Limit),
            issue => issue.Message.ShouldContain("MaxDepth (8)"));
    }

    // Each level re-enters the analyte model one extension deeper: a new source occurrence, so it is not a cycle.
    private static FhirConnectRepository NestedPastMaxDepth()
    {
        var repository = FhirConnectRepository.Load(
            [
                EngineHarness.MapModel("start", ObservationArchetype, "Observation", """
                    - name: "enter"
                      with: { fhir: "$resource", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[openEHR-EHR-CLUSTER.inbound_analyte.v1]" }
                      slotArchetype: "rec"
                    """),
                EngineHarness.MapModel("rec", AnalyteArchetype, "Observation", """
                    - name: "deeper"
                      with: { fhir: "$fhirRoot.extension", openehr: "$archetype" }
                      slotArchetype: "rec"
                    """),
                EngineHarness.Context("start", ["start", "rec"], templateId: InboundTemplate.TemplateId),
            ],
            new FhirConnectLoadOptions { MaxDepth = 8 });
        repository.HasFatal.ShouldBeFalse(string.Join("\n", repository.Issues));
        return repository.Repository;
    }

    private static string NestedSource(string members)
    {
        var nested = """{"url":"http://example.org/leaf","valueString":"x"}""";
        for (var i = 0; i < 12; i++)
        {
            nested = $$"""{"url":"http://example.org/level","extension":[{{nested}}]}""";
        }

        return $$"""{"resourceType":"Observation","status":"final","code":{"text":"bp"},"extension":[{{nested}}]{{members}}}""";
    }

    [Fact]
    public void GivenAStartArchetypeTheTemplateDoesNotHold_WhenConverted_ThenNoSourceIsConvertedAndNoSiteIsGuessed()
    {
        var repository = InboundHarness.Repository(InboundTemplate.TemplateId, "openEHR-EHR-OBSERVATION.elsewhere.v1", "Observation", PressureMappings);

        var result = InboundHarness.Run(repository, Template, Pressure("o1", 120, 80));

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Observation).ShouldBeEmpty();
        InboundHarness.Mapped(result).ShouldHaveSingleItem().Code.ShouldBe(FhirConnectIssueCodes.UnresolvedPath);
    }

    [Fact]
    public void GivenARefusedSource_WhenABundleStartMappingNeedsNoRead_ThenNothingRunsAndOnlyCallerMetadataIsBuilt()
    {
        var repository = EngineHarness.Load(
            EngineHarness.MapModel("start", InboundTemplate.CompositionArchetype, "Bundle", """
                - name: "constant"
                  unidirectional: "fhir->openehr"
                  with: { openehr: "$composition/context/other_context[at0001]/items[at0002]", value: "written without a read" }
                """),
            EngineHarness.Context("start", ["start"], templateId: InboundTemplate.TemplateId));
        var mixed = """
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","id":"a","status":"final","code":{"text":"x"},"subject":{"reference":"Patient/one"}}},
              {"resource":{"resourceType":"Observation","id":"b","status":"final","code":{"text":"x"},"subject":{"reference":"Patient/two"}}}]}
            """;

        var refused = InboundHarness.Run(repository, Template, mixed);
        var empty = InboundHarness.Run(repository, Template, """{"resourceType":"Bundle","type":"collection"}""");

        InboundHarness.Select(InboundHarness.Value(refused), InboundTemplate.Note).ShouldBeEmpty();
        InboundHarness.Codes(refused).ShouldBe([(FhirConnectIssueCodes.InvalidValue, FhirConnectIssueSeverity.Error)]);
        Texts(InboundHarness.Value(empty), InboundTemplate.Note).ShouldBe(["written without a read"]);
    }

    [Fact]
    public void GivenABareResourceWhoseIdentityAdmissionRefuses_WhenABundleStartMappingNeedsNoRead_ThenNothingRunsAndOnlyCallerMetadataIsBuilt()
    {
        var repository = EngineHarness.Load(
            EngineHarness.MapModel("start", InboundTemplate.CompositionArchetype, "Bundle", """
                - name: "constant"
                  unidirectional: "fhir->openehr"
                  with: { openehr: "$composition/context/other_context[at0001]/items[at0002]", value: "written without a read" }
                """),
            EngineHarness.Context("start", ["start"], templateId: InboundTemplate.TemplateId));

        var refused = InboundHarness.Run(repository, Template, """{"resourceType":"Observation","id":123,"status":"final","code":{"text":"x"}}""");

        InboundHarness.Select(InboundHarness.Value(refused), InboundTemplate.Note).ShouldBeEmpty(InboundHarness.Describe(refused));
        refused.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.InvalidValue);
    }

    [Fact]
    public void GivenALargeFragmentReadByManyMappings_WhenTheBudgetIsSpent_ThenConversionStopsAndNoLaterSiblingIsResolved()
    {
        // 300 reads of one CodeableConcept of 1,000 codings: each copy costs about 3,000 steps of the 250,000-step budget.
        var mappings = string.Concat(Enumerable.Range(0, 300).Select(i =>
            $"- name: \"copy{i}\"\n  with: {{ fhir: \"$resource.code\", openehr: \"$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]\" }}\n"))
            + "- name: \"late\"\n  with: { fhir: \"$resource.status\", openehr: \"$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0099]\" }\n";
        var codings = string.Join(",", Enumerable.Repeat("""{"system":"http://example.org/cs","code":"c"}""", 1_000));
        var converter = new InboundConverter();

        var result = new FhirConnectEngine(Repository(mappings), converter, [Template])
            .ToOpenEhr(InboundHarness.Node($$$"""{"resourceType":"Observation","status":"final","code":{"coding":[{{{codings}}}]}}"""), InboundTemplate.TemplateId, InboundHarness.Context(InboundTemplate.TemplateId));

        converter.Calls.ShouldBeInRange(1, 100);
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.MappingLimit).ShouldHaveSingleItem();
        result.Issues.ShouldNotContain(issue => issue.MappingName == "late");
    }

    [Fact]
    public void GivenMoreDispatchesThanTheCallsWorkBudget_WhenConverted_ThenTheWalkStopsWithOneMappingLimit()
    {
        static string Children(int count) => string.Concat(Enumerable.Range(0, count).Select(i => $"      - name: \"c{i}\"\n        with: {{ openehr: \"$openehrRoot\" }}\n        type: \"NONE\"\n"));
        static FhirConnectResult<Composition> RunWith(int children)
        {
            var mappings = $"- name: \"each\"\n  with: {{ fhir: \"$resource.component\", openehr: \"{EventData}\" }}\n  type: \"NONE\"\n  followedBy:\n    mappings:\n" + Children(children);
            var components = string.Join(",", Enumerable.Repeat("""{"code":{"text":"x"}}""", 1_024));
            return Run(mappings, $$"""{"resourceType":"Observation","status":"final","code":{"text":"bp"},"component":[{{components}}]}""");
        }

        RunWith(100).Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.MappingLimit);
        var limited = RunWith(140);

        limited.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.MappingLimit).ShouldHaveSingleItem();
        limited.Fidelity.ShouldBe(Fidelity.Unmapped);
    }
}
