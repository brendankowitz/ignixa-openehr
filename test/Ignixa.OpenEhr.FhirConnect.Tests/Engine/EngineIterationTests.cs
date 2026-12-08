// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>Iteration: followedBy occurrences, the hierarchy split, type NONE, unidirectional mappings and manual constants.</summary>
public class EngineIterationTests
{
    [Theory]
    [InlineData("Observation", false)]
    [InlineData("Observation", true)]
    [InlineData("Bundle", false)]
    public void GivenTwoStartOccurrences_WhenReadingFromComposition_ThenEachStartSeesOnlyItsOwnData(string resourceType, bool split)
    {
        const string ResourceMapping = """
            - name: note
              with: { fhir: "$resource.identifier.value", openehr: "$composition/content/data/events/data/items" }
            """;
        const string BundleMapping = """
            - name: entry
              with: { fhir: "$resource.entry.resource", openehr: "$composition/content/data/events" }
              reference:
                resourceType: Observation
                mappings:
                  - name: note
                    with: { fhir: "$fhirRoot.identifier.value", openehr: "data/items" }
            """;
        const string AbsoluteSplit = """
            preprocessor:
              hierarchy:
                with: { fhir: "$resource", openehr: "$composition/content/data/events" }
                split: { fhir: { create: resource } }
            """;
        var repository = Load(MapModel("OBSERVATION.a", ObservationArchetype, resourceType,
            resourceType == "Bundle" ? BundleMapping : ResourceMapping, split ? AbsoluteSplit : null),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));
        var composition = TestComposition(
            Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("first")))),
            Observation(Event("2024-02-15T11:00:00Z", Element("at0004", DvText("second")))));

        var result = Run(repository, composition);

        Resources(result.Value.ShouldNotBeNull()).Select(resource => resource["identifier"]!.ToJsonString()).ShouldBe(
            ["""[{"value":"first"}]""", """[{"value":"second"}]"""]);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAFollowedByParentMatchingTwoEvents_WhenMapping_ThenEachMatchGetsItsOwnComponentAndSiblingsShareIt()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "component"
                  with:
                    fhir: "$resource.component"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]"
                  followedBy:
                    mappings:
                      - name: "code"
                        with:
                          fhir: "code.text"
                          openehr: "items[at0004]"
                      - name: "value"
                        with:
                          fhir: "value"
                          openehr: "items[at0005]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var observation = SingleResource(Run(repository, Events()));

        observation["component"]!.ToJsonString().ShouldBe("""
            [{"code":{"text":"first"},"valueQuantity":{"value":1,"system":"http://unitsofmeasure.org","code":"mm[Hg]"}},{"code":{"text":"second"},"valueQuantity":{"value":2,"system":"http://unitsofmeasure.org","code":"mm[Hg]"}}]
            """);
    }

    [Fact]
    public void GivenAHierarchySplitOnEvents_WhenAMappingUsesAnAbsolutePathThroughTheEvents_ThenEachResourceSeesOnlyItsOwnEvent()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "note"
                  with:
                    fhir: "$resource.note.text"
                    openehr: "$composition/content[openEHR-EHR-OBSERVATION.test.v1]/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """, Split),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var resources = Resources(Run(repository, Events()).Value.ShouldNotBeNull());

        resources.Select(resource => resource["note"]!.ToJsonString()).ShouldBe(["""[{"text":"first"}]""", """[{"text":"second"}]"""]);
    }

    [Fact]
    public void GivenABundleModelIteratingEventsIntoASplitSlottedModel_WhenMapping_ThenEachEntryHoldsOnlyItsEventAndThereIsNoCrossProduct()
    {
        var repository = Load(
            MapModel("COMPOSITION.p", CompositionArchetype, "Bundle", """
                - name: "parent"
                  with:
                    fhir: "$resource.entry"
                    openehr: "$composition/content[openEHR-EHR-OBSERVATION.test.v1]/data[at0001]/events[at0002]"
                  followedBy:
                    mappings:
                      - name: "entry"
                        with:
                          fhir: "resource"
                          openehr: "$reference"
                        reference:
                          resourceType: "Observation"
                          mappings:
                            - name: "slot"
                              with:
                                fhir: "$fhirRoot"
                                openehr: "$composition/content[openEHR-EHR-OBSERVATION.test.v1]"
                              slotArchetype: "OBSERVATION.a"
                """),
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "text"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """, Split),
            Context("COMPOSITION.p", ["COMPOSITION.p", "OBSERVATION.a"]));

        var result = Run(repository, Events());

        Resources(result.Value.ShouldNotBeNull()).Select(resource => resource["code"]!.ToJsonString()).ShouldBe(["""{"text":"first"}""", """{"text":"second"}"""]);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenATypeNoneParentOnACodedElement_WhenMapping_ThenItsValueIsNotConvertedAndItsChildrenRun()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "code"
                  with:
                    fhir: "$resource.code"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0006]"
                    type: "NONE"
                  followedBy:
                    mappings:
                      - name: "text"
                        with:
                          fhir: "text"
                          openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("first")), Element("at0006", DvCoded("Final", "local", "at0018"))))));

        SingleResource(result)["code"]!.ToJsonString().ShouldBe("""{"text":"first"}""");
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenUnidirectionalMappings_WhenMappingToFhir_ThenFhirToOpenEhrOnesAreSkippedSilentlyAndOpenEhrToFhirOnesRun()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "inbound"
                  unidirectional: "fhir->openehr"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                - name: "outbound"
                  unidirectional: "openEHR->fhir"
                  with:
                    fhir: "$resource.value.as(string)"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("first"))))));

        var observation = SingleResource(result);
        observation.ContainsKey("code").ShouldBeFalse();
        ((string?)observation["valueString"]).ShouldBe("first");
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("at0018", "final")]
    [InlineData("at0017", null)]
    public void GivenAManualGatedByAnOpenEhrCondition_WhenMapping_ThenItsConstantsAreWrittenOnlyWhenTheSourceMatches(string code, string? expectedStatus)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "status"
                  with:
                    fhir: "$resource"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0006]"
                  manual:
                    - name: "final"
                      fhir:
                        - path: "status"
                          value: "final"
                      openehrCondition:
                        targetRoot: "$archetype"
                        targetAttribute: "data[at0001]/events[at0002]/data[at0003]/items[at0006]/defining_code/code_string"
                        operator: "one of"
                        criteria: "at0018"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0006", DvCoded("status", "local", code))))));

        ((string?)Resources(result.Value.ShouldNotBeNull()).SingleOrDefault()?["status"]).ShouldBe(expectedStatus);
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("coding.as(FHIR.Coding)", "coding.ofType(Coding)")]
    [InlineData("coding", "coding.as(Coding)")]
    [InlineData("coding.as(Coding)", "coding")]
    public void GivenAManualWithMixedAnchors_WhenBothReachTheSameParent_ThenTheEntriesShareOneCoding(string systemStep, string codeStep)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: loinc
                  with:
                    fhir: "$resource"
                  manual:
                    - name: coding
                      fhir:
                        - path: "$resource.code.{{systemStep}}.system"
                          value: "http://loinc.org"
                        - path: "$fhirRoot.code.{{codeStep}}.code"
                          value: "26436-6"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, Events());

        SingleResource(result)["code"]!["coding"]!.ToJsonString().ShouldBe("""[{"system":"http://loinc.org","code":"26436-6"}]""");
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("as(Quantity)", FhirConnectIssueCodes.FhirSchema)]
    [InlineData("as(Coding).as(Coding)", FhirConnectIssueCodes.FhirPath)]
    public void GivenACachedCoding_WhenAManualEntryHasAnInvalidCast_ThenTheWriterStillRefusesIt(string cast, string issueCode)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: loinc
                  with: { fhir: "$resource.code" }
                  manual:
                    - name: coding
                      fhir:
                        - { path: "coding.system", value: "http://loinc.org" }
                        - { path: "coding.{{cast}}.code", value: "26436-6" }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, Events());

        SingleResource(result)["code"]!["coding"]!.ToJsonString().ShouldBe("""[{"system":"http://loinc.org"}]""");
        result.Issues.ShouldHaveSingleItem().Code.ShouldBe(issueCode);
    }

    [Fact]
    public void GivenAManualWithSeveralEntries_WhenMapping_ThenTheEntriesMergeIntoOneOccurrenceAndEachMappingGetsItsOwn()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "loinc"
                  with:
                    fhir: "$resource.category"
                  manual:
                    - name: "loinc"
                      fhir:
                        - path: "coding.system"
                          value: "http://loinc.org"
                        - path: "coding.code"
                          value: "26436-6"
                - name: "hl7"
                  with:
                    fhir: "$resource.category"
                  manual:
                    - name: "hl7"
                      fhir:
                        - path: "coding.system"
                          value: "http://terminology.hl7.org/CodeSystem/v2-0074"
                        - path: "coding.code"
                          value: "LAB"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var observation = SingleResource(Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z")))));

        observation["category"]!.ToJsonString().ShouldBe("""
            [{"coding":[{"system":"http://loinc.org","code":"26436-6"}]},{"coding":[{"system":"http://terminology.hl7.org/CodeSystem/v2-0074","code":"LAB"}]}]
            """);
    }

    [Fact]
    public void GivenAnEventSelectedByAParentWithFollowedBy_WhenMapping_ThenItIsStructureAndOnlyALeafEventMappingWritesItsTime()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "event"
                  with:
                    fhir: "$resource"
                    openehr: "$archetype/data[at0001]/events[at0002]"
                  followedBy:
                    mappings:
                      - name: "time"
                        with:
                          fhir: "effective"
                          openehr: "$openehrRoot"
                """, Split),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z"))));

        ((string?)SingleResource(result)["effectiveDateTime"]).ShouldBe("2024-02-15T10:00:00Z");
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAHierarchySplitWithUnique_WhenMapping_ThenUniqueIsReportedAsUnsupportedAndEachOccurrenceStillGetsAResource()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "text"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """, Split + "\n        unique:\n          - \"$resource.code\""),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, Events());

        Resources(result.Value.ShouldNotBeNull()).Count.ShouldBe(2);
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.File).ShouldBe((FhirConnectIssueCodes.UnsupportedConstruct, "maps/OBSERVATION.a.yml"));
        issue.Message.ShouldContain("unique");
    }

    [Fact]
    public void GivenASplitModelEnteredThroughASlotWithoutABoundEvent_WhenMapping_ThenTheSplitIsReportedAndNotApplied()
    {
        var repository = Load(
            MapModel("COMPOSITION.p", CompositionArchetype, "Bundle", """
                - name: "entry"
                  with:
                    fhir: "$resource.entry.resource"
                    openehr: "$reference"
                  reference:
                    resourceType: "Observation"
                    mappings:
                      - name: "slot"
                        with:
                          fhir: "$fhirRoot"
                          openehr: "$composition/content[openEHR-EHR-OBSERVATION.test.v1]"
                        slotArchetype: "OBSERVATION.a"
                """),
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "text"
                  with:
                    fhir: "$resource.note.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """, Split),
            Context("COMPOSITION.p", ["COMPOSITION.p", "OBSERVATION.a"]));

        var result = Run(repository, Events());

        Items(SingleResource(result), "note").Count.ShouldBe(2);
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnsupportedConstruct && issue.Message.Contains("inside a slot"));
    }

    private const string Split = """
        preprocessor:
          hierarchy:
            with:
              fhir: "$resource"
              openehr: "$archetype/data[at0001]/events[at0002]"
            split:
              fhir:
                create: "resource"
        """;

    private static Ignixa.OpenEhr.Rm.Composition Events() => TestComposition(Observation(
        Event("2024-02-15T10:00:00Z", Element("at0004", DvText("first")), Element("at0005", DvQuantity(1, "mm[Hg]"))),
        Event("2024-02-15T11:00:00Z", Element("at0004", DvText("second")), Element("at0005", DvQuantity(2, "mm[Hg]")))));
}
