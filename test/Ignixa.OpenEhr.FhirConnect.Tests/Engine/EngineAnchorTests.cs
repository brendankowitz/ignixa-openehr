// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>The FHIR Connect variables: what each openEHR and FHIR anchor refers to when a mapping runs.</summary>
public class EngineAnchorTests
{
    [Fact]
    public void GivenCompositionAndArchetypeAnchors_WhenMapping_ThenCompositionReadsTheRootAndArchetypeTheStartContentItem()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "issued"
                  with:
                    fhir: "$resource.issued"
                    openehr: "$composition/context/start_time"
                - name: "note"
                  with:
                    fhir: "$resource.note.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var observation = SingleResource(Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("first")))))));

        ((string?)observation["issued"]).ShouldBe("2024-02-15T12:00:00+01:00");
        Text(observation, "note", "text").ShouldBe("first");
    }

    [Theory]
    [InlineData("$openehrRoot/items[at0004]")]
    [InlineData("$openEHRRoot/items[at0004]")]
    [InlineData("items[at0004]")]
    [InlineData("/items[at0004]")]
    public void GivenAFollowedByPath_WhenItIsRelativeToThePrecedingOccurrence_ThenEverySpellingReadsBelowTheParentMatch(string childPath)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "parent"
                  with:
                    fhir: "$resource"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]"
                  followedBy:
                    mappings:
                      - name: "child"
                        with:
                          fhir: "$fhirRoot.code.text"
                          openehr: "{{childPath}}"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("relative"))))));

        Text(SingleResource(result), "code", "text").ShouldBe("relative");
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenFhirRootAndResourceAnchors_WhenMappingBelowAParent_ThenFhirRootIsTheParentTargetAndResourceTheResourceRoot()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "component"
                  with:
                    fhir: "$resource.component"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]"
                  followedBy:
                    mappings:
                      - name: "componentText"
                        with:
                          fhir: "$fhirRoot.code.text"
                          openehr: "items[at0004]"
                      - name: "resourceText"
                        with:
                          fhir: "$resource.code.text"
                          openehr: "items[at0005]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var observation = SingleResource(Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("component code")), Element("at0005", DvText("observation code")))))));

        Text(observation, "component", "code", "text").ShouldBe("component code");
        Text(observation, "code", "text").ShouldBe("observation code");
    }

    [Fact]
    public void GivenAnAnchorOnlyChildTarget_WhenTheWriterRefusesTheChildsWrite_ThenTheIssueNamesTheChildMappingAndItsOccurrence()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "code"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                    type: "NONE"
                  followedBy:
                    mappings:
                      - name: "first"
                        with:
                          fhir: "$fhirRoot"
                          openehr: "$openehrRoot"
                      - name: "second"
                        with:
                          fhir: "$fhirRoot"
                          openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0005]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("x")), Element("at0005", DvText("y"))))));

        Text(SingleResource(result), "code", "text").ShouldBe("x");
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.Line).ShouldBe((FhirConnectIssueCodes.FhirConflict, "second", 25));
        issue.Message.ShouldStartWith("mapping 'second'");
        issue.OpenEhrPath.ShouldBe($"/content[{ObservationArchetype}][1]/data[at0001]/events[at0002][1]/data[at0003]/items[at0005][1]");
    }

    [Fact]
    public void GivenAReferenceAnchor_WhenTheReferenceMappingRuns_ThenItsMappingsSeeTheParentOccurrenceAsOpenEhrRoot()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "DiagnosticReport", """
                - name: "result"
                  with:
                    fhir: "$resource.result"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                  followedBy:
                    mappings:
                      - name: "hop"
                        with:
                          fhir: "$fhirRoot"
                          openehr: "$reference"
                        reference:
                          resourceType: "Observation"
                          mappings:
                            - name: "note"
                              with:
                                fhir: "$fhirRoot.note.text"
                                openehr: "$openehrRoot"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var report = SingleResource(Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("analyte")))))));

        Text(report, "result", "reference").ShouldBe("#1");
        Text(report, "contained", "note", "text").ShouldBe("analyte");
    }
}
