// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>slotArchetype, slotContext and reference: contained resources and Bundle entries.</summary>
public class EngineSlotAndReferenceTests
{
    [Fact]
    public void GivenANonLocatableSlot_WhenEnteringAnArchetypeModel_ThenItsConstantsAreSkipped()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: slot
                  with: { fhir: "$resource", openehr: "$archetype/name" }
                  slotArchetype: "CLUSTER.c"
                """),
            MapModel("CLUSTER.c", ClusterArchetype, "Observation", """
                - name: status
                  with: { fhir: "$resource.status", value: final }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.c"]));

        var result = Run(repository, TestComposition(Observation()));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.MappingSkipped, "slot", "Observation"));
        issue.OpenEhrPath.ShouldNotBeNull().ShouldEndWith("/name");
    }

    [Theory]
    [InlineData("$resource.entry.resource.reference")]
    [InlineData("$fhirRoot.entry.resource.reference")]
    public void GivenABundleEntryResourceWithReferenceSuffix_WhenResolvingTheReference_ThenTheFullPathIsRefused(string path)
    {
        var repository = Load(
            MapModel("COMPOSITION.p", CompositionArchetype, "Bundle", $$"""
                - name: invalidEntry
                  with: { fhir: "{{path}}", openehr: "$composition" }
                  reference:
                    resourceType: Observation
                    mappings:
                      - name: status
                        with: { fhir: "$fhirRoot.status", value: final }
                """),
            Context("COMPOSITION.p", ["COMPOSITION.p"]));

        var result = Run(repository, TestComposition(Observation()));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.FhirPath, issue.MappingName).ShouldBe((FhirConnectIssueCodes.UnsupportedConstruct, path, "invalidEntry"));
    }

    [Fact]
    public void GivenANestedRootStart_WhenItSlotsAComposition_ThenNeitherTheSlotNorItsDescendantsAreEvaluated()
    {
        var repository = Load(
            MapModel("COMPOSITION.outer", CompositionArchetype, "Observation", """
                - name: enter
                  with: { fhir: "$resource", openehr: "$composition/content" }
                  slotContext: S
                """),
            MapModel("OBSERVATION.inner", ObservationArchetype, "Observation", """
                - name: parent
                  with: { fhir: "$resource", type: NONE }
                  followedBy:
                    mappings:
                      - name: composition
                        with: { fhir: "$resource", openehr: "$composition" }
                        slotArchetype: COMPOSITION.extras
                        followedBy:
                          mappings:
                            - name: descendant
                              with: { fhir: "$resource.id", value: unexpected }
                      - name: neverResolve
                        with: { fhir: "$resource.noSuchElement", openehr: "$archetype/no_such_attribute" }
                        slotArchetype: COMPOSITION.extras
                      - name: keep
                        with: { fhir: "$resource.status", value: final }
                """),
            MapModel("COMPOSITION.extras", CompositionArchetype, "Observation", """
                - name: extra
                  with: { fhir: "$resource.code.text", value: unexpected }
                """),
            Context("COMPOSITION.outer", ["COMPOSITION.outer"], contexts: ["S"]),
            Context("OBSERVATION.inner", ["OBSERVATION.inner", "COMPOSITION.extras"], name: "S"));

        var result = Run(repository, TestComposition(Observation()));

        SingleResource(result).ToJsonString().ShouldBe("""{"resourceType":"Observation","status":"final"}""");
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenASlotArchetype_WhenMapping_ThenTheSlottedModelRunsWithArchetypeAtTheSlotNodeAndFhirRootAtTheSlotTarget()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "slot"
                  with:
                    fhir: "$resource.code"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[{{ClusterArchetype}}]"
                  slotArchetype: "CLUSTER.c"
                """),
            MapModel("CLUSTER.c", ClusterArchetype, "CodeableConcept", """
                - name: "text"
                  with:
                    fhir: "$fhirRoot.text"
                    openehr: "$archetype/items[at0001]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.c"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Cluster(ClusterArchetype, Element("at0001", DvText("in the cluster")))))));

        SingleResource(result)["code"]!.ToJsonString().ShouldBe("""{"text":"in the cluster"}""");
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenASlotHoldingAnotherArchetype_WhenMapping_ThenTheSlottedModelIsSkippedWithAnIssue()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "slot"
                  with:
                    fhir: "$resource.code"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0009]"
                  slotArchetype: "CLUSTER.c"
                """),
            MapModel("CLUSTER.c", ClusterArchetype, "CodeableConcept", """
                - name: "text"
                  with:
                    fhir: "$fhirRoot.text"
                    openehr: "$archetype/items[at0001]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.c"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0009", DvText("not a cluster"))))));

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.MappingSkipped, "slot", "Observation.code"));
    }

    [Fact]
    public void GivenASlotContext_WhenMapping_ThenTheSubContextsStartModelRunsAtTheSlotNode()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "slot"
                  with:
                    fhir: "$resource.code"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[{{ClusterArchetype}}]"
                  slotContext: "S"
                """),
            MapModel("CLUSTER.c", ClusterArchetype, "CodeableConcept", """
                - name: "text"
                  with:
                    fhir: "$fhirRoot.text"
                    openehr: "$archetype/items[at0001]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"], contexts: ["S"]),
            Context("CLUSTER.c", ["CLUSTER.c"], name: "S", sub: true));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Cluster(ClusterArchetype, Element("at0001", DvText("from the sub-context")))))));

        SingleResource(result)["code"]!.ToJsonString().ShouldBe("""{"text":"from the sub-context"}""");
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenReferencesFromTwoAnalytes_WhenMapping_ThenEachIsAContainedResourceNumberedInReferenceOrder()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "DiagnosticReport", $$"""
                - name: "result"
                  with:
                    fhir: "$resource.result"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[{{ClusterArchetype}}]"
                  followedBy:
                    mappings:
                      - name: "hop"
                        with:
                          fhir: "$fhirRoot"
                          openehr: "$reference"
                        reference:
                          resourceType: "Observation"
                          mappings:
                            - name: "code"
                              with:
                                fhir: "$fhirRoot.code.text"
                                openehr: "$openehrRoot/items[at0001]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var report = SingleResource(Run(repository, TestComposition(Observation(Event(
            "2024-02-15T10:00:00Z",
            Cluster(ClusterArchetype, Element("at0001", DvText("leukocytes"))),
            Cluster(ClusterArchetype, Element("at0001", DvText("erythrocytes"))))))));

        report.ToJsonString().ShouldBe("""
            {"resourceType":"DiagnosticReport","contained":[{"resourceType":"Observation","id":"1","code":{"text":"leukocytes"}},{"resourceType":"Observation","id":"2","code":{"text":"erythrocytes"}}],"result":[{"reference":"#1"},{"reference":"#2"}]}
            """);
    }

    [Fact]
    public void GivenAnIdentifierOnlyReferenceFollowedByAReferenceMapping_WhenMapping_ThenTheResolvedReferenceSupersedesItWithAWarning()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "DiagnosticReport", """
                - name: "identifierOnly"
                  with:
                    fhir: "$resource.encounter.as(Reference).identifier.value"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                - name: "resolved"
                  with:
                    fhir: "$resource.encounter"
                    openehr: "$reference"
                  reference:
                    resourceType: "Encounter"
                    mappings:
                      - name: "identifier"
                        with:
                          fhir: "$fhirRoot.identifier.value"
                          openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("MII_0000001"))))));

        SingleResource(result).ToJsonString().ShouldBe("""
            {"resourceType":"DiagnosticReport","contained":[{"resourceType":"Encounter","id":"1","identifier":[{"value":"MII_0000001"}]}],"encounter":{"reference":"#1"}}
            """);
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.FhirConflict, "resolved", "DiagnosticReport.encounter"));
    }

    [Fact]
    public void GivenABundleStartModel_WhenAReferenceTargetsEntryResource_ThenEachMatchAddsABundleEntry()
    {
        var repository = Load(
            MapModel("COMPOSITION.p", CompositionArchetype, "Bundle", """
                - name: "entries"
                  with:
                    fhir: "$resource.entry"
                    openehr: "$composition/content[openEHR-EHR-OBSERVATION.test.v1]/data[at0001]/events[at0002]"
                  followedBy:
                    mappings:
                      - name: "observation"
                        with:
                          fhir: "resource"
                          openehr: "$reference"
                        reference:
                          resourceType: "Observation"
                          mappings:
                            - name: "text"
                              with:
                                fhir: "$fhirRoot.code.text"
                                openehr: "$openehrRoot/data[at0003]/items[at0004]"
                """),
            Context("COMPOSITION.p", ["COMPOSITION.p"]));

        var result = Run(repository, TestComposition(Observation(
            Event("2024-02-15T10:00:00Z", Element("at0004", DvText("first"))),
            Event("2024-02-15T11:00:00Z", Element("at0004", DvText("second"))))));

        result.Value.ShouldNotBeNull().ToJsonString().ShouldBe("""
            {"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Observation","code":{"text":"first"}}},{"resource":{"resourceType":"Observation","code":{"text":"second"}}}]}
            """);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenABundleStartModel_WhenAMappingWritesAnythingButAnEntryResource_ThenItIsReportedAndNothingIsWritten()
    {
        var repository = Load(
            MapModel("COMPOSITION.p", CompositionArchetype, "Bundle", """
                - name: "identifier"
                  with:
                    fhir: "$resource.identifier.value"
                    openehr: "$composition/context/start_time"
                """),
            Context("COMPOSITION.p", ["COMPOSITION.p"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z"))));

        result.Value.ShouldNotBeNull().ToJsonString().ShouldBe("""{"resourceType":"Bundle","type":"collection"}""");
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.UnsupportedConstruct, "identifier", "$resource.identifier.value"));
        issue.OpenEhrPath.ShouldBe("/context/start_time");
    }

    [Fact]
    public void GivenAReferenceTargetSpelledWithATrailingReference_WhenMapping_ThenTheEnclosingReferenceElementPointsAtTheContainedResource()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "specimen"
                  with:
                    fhir: "$resource.specimen.reference"
                    openehr: "$reference"
                  reference:
                    resourceType: "Specimen"
                    mappings:
                      - name: "note"
                        with:
                          fhir: "$fhirRoot.accessionIdentifier.value"
                          openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("blood"))))));

        SingleResource(result).ToJsonString().ShouldBe("""
            {"resourceType":"Observation","contained":[{"resourceType":"Specimen","id":"1","accessionIdentifier":{"value":"blood"}}],"specimen":{"reference":"#1"}}
            """);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenReferenceMappings_WhenMapping_ThenResourceStaysTheTopLevelResourceAndFhirRootIsTheReferencedOne()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "DiagnosticReport", """
                - name: "encounter"
                  with:
                    fhir: "$resource.encounter"
                    openehr: "$reference"
                  reference:
                    resourceType: "Encounter"
                    mappings:
                      - name: "onTheReferenced"
                        with:
                          fhir: "$fhirRoot.identifier.value"
                          openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                      - name: "onTheTopLevel"
                        with:
                          fhir: "$resource.conclusion"
                          openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0005]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("case-1")), Element("at0005", DvText("normal"))))));

        SingleResource(result).ToJsonString().ShouldBe("""
            {"resourceType":"DiagnosticReport","contained":[{"resourceType":"Encounter","id":"1","identifier":[{"value":"case-1"}]}],"encounter":{"reference":"#1"},"conclusion":"normal"}
            """);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenASlotEnteredFromReferenceMappings_WhenMapping_ThenResourceInTheSlottedModelIsTheSlotTarget()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "DiagnosticReport", $$"""
                - name: "result"
                  with:
                    fhir: "$resource.result"
                    openehr: "$reference"
                  reference:
                    resourceType: "Observation"
                    mappings:
                      - name: "analyte"
                        with:
                          fhir: "$fhirRoot"
                          openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[{{ClusterArchetype}}]"
                        slotArchetype: "CLUSTER.c"
                """),
            MapModel("CLUSTER.c", ClusterArchetype, "Observation", """
                - name: "code"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/items[at0001]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.c"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Cluster(ClusterArchetype, Element("at0001", DvText("leukocytes")))))));

        SingleResource(result).ToJsonString().ShouldBe("""
            {"resourceType":"DiagnosticReport","contained":[{"resourceType":"Observation","id":"1","code":{"text":"leukocytes"}}],"result":[{"reference":"#1"}]}
            """);
        result.Issues.ShouldBeEmpty();
    }
}
