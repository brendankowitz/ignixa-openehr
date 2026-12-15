// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>Slots that re-enter a model: the same occurrence is refused, deeper occurrences are walked up to MaxDepth.</summary>
public class EngineRecursionTests
{
    private const string Time = "2024-02-15T10:00:00Z";

    [Fact]
    public void GivenNestedMatchingSections_WhenDiscoveringStarts_ThenBothAreMappedInDocumentOrder()
    {
        const string Archetype = "openEHR-EHR-SECTION.test.v1";
        var repository = Load(MapModel("SECTION.a", Archetype, "Observation", """
            - name: label
              with: { fhir: "$resource.code.text", openehr: "$archetype/name" }
            """), Context("SECTION.a", ["SECTION.a"]));
        var composition = TestComposition();
        var inner = new Section { ArchetypeNodeId = Archetype, Name = new DvText { Value = "inner" } };
        composition.Content = [new Section { ArchetypeNodeId = Archetype, Name = new DvText { Value = "outer" }, Items = [inner] }];

        var result = Run(repository, composition);

        Resources(result.Value.ShouldNotBeNull()).Select(resource => Text(resource, "code", "text")).ShouldBe(["outer", "inner"]);
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenDeepSections_WhenDiscoveringStarts_ThenOnlyInBudgetStartsAreMappedInDocumentOrder(bool includeReachable)
    {
        var load = FhirConnectRepository.Load(
            [MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: text
                  with: { fhir: "$resource.code.text", openehr: "$archetype/name" }
                """), Context("OBSERVATION.a", ["OBSERVATION.a"])],
            new FhirConnectLoadOptions { MaxDepth = 8 });
        load.HasFatal.ShouldBeFalse(string.Join("\n", load.Issues));
        var composition = TestComposition();
        ContentItem deep = NestedSections(160, "too deep");
        composition.Content = includeReachable ? [NestedSections(7, "boundary"), deep, NestedSections(0, "last")] : [deep];

        var result = Run(load.Repository, composition);

        Resources(result.Value.ShouldNotBeNull()).Select(resource => Text(resource, "code", "text")).ShouldBe(
            includeReachable ? ["boundary", "last"] : Array.Empty<string>());
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName).ShouldBe((FhirConnectIssueCodes.MappingSkipped, "OBSERVATION.a"));
        issue.Message.ShouldContain("MaxDepth (8)");
        issue.OpenEhrPath.ShouldNotBeNull().ShouldEndWith("/items[at0001][1]");
    }

    private static ContentItem NestedSections(int count, string label)
    {
        ContentItem item = new Observation { ArchetypeNodeId = ObservationArchetype, Name = new DvText { Value = label } };
        for (var i = 0; i < count; i++)
        {
            item = new Section { ArchetypeNodeId = "at0001", Items = [item] };
        }

        return item;
    }

    [Fact]
    public void GivenASlotThatReentersItsModelAtTheSameNode_WhenMapping_ThenTheReentryIsAPositionedIssueAndTheRestIsMapped()
    {
        var repository = Load(
            TopModel(),
            MapModel("CLUSTER.c", ClusterArchetype, "Extension", """
                - name: "text"
                  with:
                    fhir: "$fhirRoot.value"
                    openehr: "$archetype/items[at0001]"
                - name: "self"
                  with:
                    fhir: "$fhirRoot"
                    openehr: "$archetype"
                  slotArchetype: "CLUSTER.c"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.c"]));

        var result = Run(repository, TestComposition(Observation(Event(Time, Cluster(ClusterArchetype, Element("at0001", DvText("outer")))))));

        SingleResource(result)["extension"]!.ToJsonString().ShouldBe("""[{"valueString":"outer"}]""");
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code, issue.MappingName, issue.FhirPath, issue.Line).ShouldBe(
            (FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.MappingSkipped, "self", "Observation.extension", 18));
        issue.OpenEhrPath.ShouldBe($"/content[{ObservationArchetype}][1]/data[at0001]/events[at0002][1]/data[at0003]/items[{ClusterArchetype}][1]");
        issue.Message.ShouldContain("re-enters model 'CLUSTER.c'");
    }

    [Fact]
    public void GivenASlotThatReentersItsModelAtANestedOccurrence_WhenMapping_ThenEachLevelIsMapped()
    {
        var repository = Load(TopModel(), NestingClusterModel(), Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.c"]));

        var result = Run(repository, TestComposition(Observation(Event(Time, Nested(3)))));

        // Each level holds its text and the next level as child extensions, so every Extension has one body (R4 ext-1).
        SingleResource(result)["extension"]!.ToJsonString().ShouldBe(
            """[{"extension":[{"url":"text","valueString":"level 1"},{"extension":[{"url":"text","valueString":"level 2"},{"extension":[{"url":"text","valueString":"level 3"}],"url":"nested"}],"url":"nested"}]}]""");
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenNestingDeeperThanMaxDepth_WhenMapping_ThenMappingStopsAtTheCapWithOneIssue()
    {
        var load = FhirConnectRepository.Load(
            [TopModel(), NestingClusterModel(), Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.c"])],
            new FhirConnectLoadOptions { MaxDepth = 8 });
        load.HasFatal.ShouldBeFalse(string.Join("\n", load.Issues));

        var result = Run(load.Repository, TestComposition(Observation(Event(Time, Nested(12)))));

        var texts = new List<string>();
        for (var level = SingleResource(result)["extension"]![0]; level is not null;
            level = level["extension"]!.AsArray().FirstOrDefault(child => (string?)child!["url"] == "nested"))
        {
            texts.Add((string)level["extension"]!.AsArray().Single(child => (string?)child!["url"] == "text")!["valueString"]!);
        }

        // Mapping frames nest one per slot level plus the level's own mappings: the slot is frame 1, level k's
        // mappings are frame k + 1, so frame 9 (level 8's mappings) is the first one past the cap.
        texts.ShouldBe(["level 1", "level 2", "level 3", "level 4", "level 5", "level 6", "level 7"]);
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code, issue.MappingName).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.MappingSkipped, "text"));
        issue.Message.ShouldContain("MaxDepth (8)");
        issue.OpenEhrPath.ShouldNotBeNull().ShouldEndWith($"/items[{ClusterArchetype}][1]");
    }

    [Fact]
    public void GivenASlotBackToTheResourceStartModelAtItsOwnOccurrence_WhenMapping_ThenTheStartBodyRunsOnceAndTheCycleIsReported()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "component"
                  with:
                    fhir: "$resource.component.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0001]"
                - name: "self"
                  with:
                    fhir: "$fhirRoot"
                    openehr: "$archetype"
                  slotArchetype: "OBSERVATION.a"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event(Time, Element("at0001", DvText("once"))))));

        Items(SingleResource(result), "component").Select(component => Text(component, "code", "text")).ShouldBe(["once"]);
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName).ShouldBe((FhirConnectIssueCodes.MappingSkipped, "self"));
        issue.Message.ShouldContain("re-enters model 'OBSERVATION.a'");
    }

    [Fact]
    public void GivenASlotBackToTheBundleStartModelAtItsOwnOccurrence_WhenMapping_ThenItsEntriesAreAddedOnceAndTheCycleIsReported()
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
                      - name: "code"
                        with:
                          fhir: "$fhirRoot.code.text"
                          openehr: "$composition/content[openEHR-EHR-OBSERVATION.test.v1]/data[at0001]/events[at0002]/data[at0003]/items[at0001]"
                - name: "self"
                  with:
                    fhir: "$resource"
                    openehr: "$archetype"
                  slotArchetype: "COMPOSITION.p"
                """),
            Context("COMPOSITION.p", ["COMPOSITION.p"]));

        var result = Run(repository, TestComposition(Observation(Event(Time, Element("at0001", DvText("once"))))));

        Resources(result.Value.ShouldNotBeNull()).Count.ShouldBe(1);
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName).ShouldBe((FhirConnectIssueCodes.MappingSkipped, "self"));
    }

    private static FhirConnectSource TopModel() =>
        MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
            - name: "slot"
              with:
                fhir: "$resource.extension"
                openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[{{ClusterArchetype}}]"
              slotArchetype: "CLUSTER.c"
            """);

    private static FhirConnectSource NestingClusterModel() =>
        MapModel("CLUSTER.c", ClusterArchetype, "Extension", $$"""
            - name: "text"
              with:
                fhir: "$fhirRoot.extension.where(url='text').value"
                openehr: "$archetype/items[at0001]"
            - name: "nested"
              with:
                fhir: "$fhirRoot.extension.where(url='nested')"
                openehr: "$archetype/items[{{ClusterArchetype}}]"
              slotArchetype: "CLUSTER.c"
            """);

    /// <summary><paramref name="levels"/> clusters, each holding its level's text and the next cluster.</summary>
    private static string Nested(int levels)
    {
        var cluster = Cluster(ClusterArchetype, Element("at0001", DvText($"level {levels}")));
        for (var level = levels - 1; level >= 1; level--)
        {
            cluster = Cluster(ClusterArchetype, Element("at0001", DvText($"level {level}")), cluster);
        }

        return cluster;
    }
}
