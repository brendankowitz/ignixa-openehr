// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

public class EngineOccurrenceTests
{
    [Theory]
    [InlineData("$archetype/data", "events/data/items")]
    [InlineData("$archetype/data/events", "data/items")]
    public void GivenANestedExplicitEvent_WhenTestingAnUnqualifiedPath_ThenOnlyTheChildEventCanQualifyIt(string root, string attribute)
    {
        var repository = Repository($$"""
            - name: outer
              with:
                openehr: "$archetype/data/events[at0002]"
                type: NONE
              followedBy:
                mappings:
                  - name: inner
                    with:
                      openehr: "$archetype/data/events[at0009]/data/items"
                      fhir: "$resource.identifier.value"
                    openehrCondition:
                      targetRoot: "{{root}}"
                      targetAttribute: "{{attribute}}"
                      operator: "one of"
                      criteria: "keep"
            """);
        var result = Run(repository, TestComposition(Observation(
            Event("2024-02-15T10:00:00Z", Element("at0004", DvText("keep"))),
            OtherEvent(Element("at0004", DvText("reject"))),
            OtherEvent(Element("at0004", DvText("keep"))))));

        Items(SingleResource(result), "identifier").Select(id => (string?)id!["value"]).ShouldBe(["keep"]);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenRepeatedTermMappings_WhenAConditionCrossesMappings_ThenOnlyTheCurrentTermCanQualify()
    {
        var repository = Repository("""
            - name: term
              with:
                openehr: "$archetype/data/events/data/items/value/mappings/target"
                fhir: "$resource.code.coding"
              openehrCondition:
                targetRoot: "$archetype"
                targetAttribute: "data/events/data/items/value/mappings/target/code_string"
                operator: "one of"
                criteria: "keep"
            """);
        const string TextWithTerms = """
            {"_type":"DV_TEXT","value":"terms","mappings":[
              {"match":"=","target":{"terminology_id":{"value":"local"},"code_string":"reject"}},
              {"match":"=","target":{"terminology_id":{"value":"local"},"code_string":"keep"}}]}
            """;

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", TextWithTerms)))));

        SingleResource(result)["code"]!["coding"]!.AsArray().Select(coding => (string?)coding!["code"]).ShouldBe(["keep"]);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenRepeatedPrimitiveValues_WhenAConditionRereadsItsMatch_ThenOccurrencesAlignByPosition()
    {
        var repository = Repository("""
            - name: octet
              with:
                openehr: "$archetype/data/events/data/items/value/data"
                type: NONE
              openehrCondition:
                targetRoot: "$archetype/data/events/data/items/value/data"
                targetAttribute: "../data"
                operator: "one of"
                criteria: "1"
              followedBy:
                mappings:
                  - name: note
                    with:
                      fhir: "$resource.note.text"
                      value: "seen"
            """);
        const string Multimedia = """{"_type":"DV_MULTIMEDIA","data":"AQIB","size":3}""";

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", Multimedia)))));

        Items(SingleResource(result), "note").Select(note => (string?)note!["text"]).ShouldBe(["seen", "seen"]);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenABoundItem_WhenReturningToAnExplicitSiblingByParentHop_ThenItsValueIsStillReadable()
    {
        var repository = Repository("""
            - name: outer
              with:
                openehr: "$archetype/data/events/data/items[at0004]"
                type: NONE
              followedBy:
                mappings:
                  - name: sibling
                    with:
                      openehr: "../items[at0005]/value/../value"
                      fhir: "$resource.identifier.value"
            """);

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z",
            Element("at0004", DvText("outer")), Element("at0005", DvText("sibling"))))));

        Items(SingleResource(result), "identifier").Select(id => (string?)id!["value"]).ShouldBe(["sibling"]);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5394", Justification = "A fixed seed makes generated test cases reproducible.")]
    public void GivenSeededRepeatedEventsAndItems_WhenConditionsTraverseBoundPositions_ThenOnlyItemsOnTheCurrentChainQualify()
    {
        var random = new Random(10304);
        foreach (var attribute in new[] { "events/data/items", "events[at0009]/data/items", "events/data/items[at0005]/value/../value" })
        {
            var repository = Repository($$"""
                - name: outer
                  with:
                    openehr: "$archetype/data/events[at0002]"
                    type: NONE
                  followedBy:
                    mappings:
                      - name: marker
                        with:
                          openehr: "$archetype/data/events[at0009]/data/items[at0004]"
                          type: NONE
                        followedBy:
                          mappings:
                            - name: item
                              with:
                                openehr: "../items[at0005]"
                                fhir: "$resource.component.code"
                              openehrCondition:
                                targetRoot: "$archetype/data"
                                targetAttribute: "{{attribute}}"
                                operator: "one of"
                                criteria: "keep"
                """);
            for (var trial = 0; trial < 12; trial++)
            {
                List<string> expected = [];
                List<string> events = [Event("2024-02-15T10:00:00Z", Element("at0005", DvCoded("outer", "local", "keep")))];
                var eventCount = random.Next(2, 6);
                for (var e = 0; e < eventCount; e++)
                {
                    List<string> items = [Element("at0004", DvCoded("marker", "local", "keep"))];
                    var itemCount = random.Next(2, 6);
                    for (var i = 0; i < itemCount; i++)
                    {
                        var label = $"event-{e}-item-{i}";
                        var keep = random.Next(2) == 1;
                        items.Add(Element("at0005", DvCoded(label, "local", keep ? "keep" : "reject")));
                        if (keep)
                        {
                            expected.Add(label);
                        }
                    }

                    events.Add(OtherEvent([.. items]));
                }

                var result = Run(repository, TestComposition(Observation([.. events])));
                var resource = Resources(result.Value.ShouldNotBeNull()).SingleOrDefault();
                Items(resource, "component").Select(component => Text(component, "code", "text")).ShouldBe(expected, $"path {attribute}, trial {trial}");
                result.Issues.ShouldBeEmpty();
            }
        }
    }

    private static FhirConnectRepository Repository(string mappings) => Load(
        MapModel("OBSERVATION.a", ObservationArchetype, "Observation", mappings),
        Context("OBSERVATION.a", ["OBSERVATION.a"]));

    private static string OtherEvent(params string[] items) =>
        Event("2024-02-15T11:00:00Z", items).Replace("\"archetype_node_id\":\"at0002\"", "\"archetype_node_id\":\"at0009\"", StringComparison.Ordinal);
}
