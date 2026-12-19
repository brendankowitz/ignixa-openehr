// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.Binding.Staged;

namespace Ignixa.OpenEhr.Sdt.Tests.Binding;

public class SdtStagingIndexTests
{
    /// <summary>A box cluster (max 1) holding text elements with at most three, exactly one and any number of occurrences.</summary>
    internal static WebTemplate Box { get; } = WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Template(
        OptXml.Element("at0001", upper: 3) + OptXml.Element("at0002") + OptXml.Element("at0003", upper: null),
        OptXml.Term("at0000", "Box") + OptXml.Term("at0001", "Three") + OptXml.Term("at0002", "One") + OptXml.Term("at0003", "Many"))));

    private static readonly string[] TwoThrees =
    [
        "Root / COMPOSITION",
        "  Occurrence content[openEHR-EHR-CLUSTER.sdt_inline.v1] CLUSTER box",
        "    Occurrence items[at0001]:0 ELEMENT three",
        "      Value value DV_TEXT",
        "        = @ \"a\"",
        "    Occurrence items[at0001]:1 ELEMENT three",
        "      Value value DV_TEXT",
        "        = @ \"b\"",
    ];

    [Fact]
    public void GivenIndicesInAnyOrder_WhenStaged_ThenOccurrencesAreOrderedByIndex() =>
        FlatLines(Box, """{ "sdt_inline.v1/box/three:1": "b", "sdt_inline.v1/box/three:0": "a" }""").ShouldBe(TwoThrees);

    [Fact]
    public void GivenArrayPositions_WhenStaged_ThenTheySupplyTheIndices() =>
        StructuredLines(Box, """{ "sdt_inline.v1": { "box": [ { "three": [ "a", "b" ] } ] } }""").ShouldBe(TwoThrees);

    [Fact]
    public void GivenExplicitlyIndexedStructuredProperties_WhenStaged_ThenTheyStageLikeFlat() =>
        StructuredLines(Box, """{ "sdt_inline.v1": { "box": [ { "three:1": [ "b" ], "three:0": [ "a" ] } ] } }""").ShouldBe(TwoThrees);

    [Fact]
    public void GivenRepeatableNodeWithoutIndex_WhenStaged_ThenInvalidIndexAtTheSegmentEnd() =>
        FlatRefusal(Box, """{ "sdt_inline.v1/box/three": "a" }""")
            .ShouldBe(Issue("invalid-index", "Invalid occurrence index.", "/content", SdtIssueKind.Index, (23, 0), 0));

    [Fact]
    public void GivenSingleNodeWithIndex_WhenStaged_ThenInvalidIndex() =>
        FlatRefusal(Box, """{ "sdt_inline.v1/box/one:0": "a" }""")
            .ShouldBe(Issue("invalid-index", "Invalid occurrence index.", "/content", SdtIssueKind.Index, (22, 1), 0));

    [Fact]
    public void GivenSingleNodeInStructuredArrayOfTwo_WhenStaged_ThenCardinality() =>
        StructuredRefusal(Box, """{ "sdt_inline.v1": { "box": [ { "one": [ "a", "b" ] } ] } }""")
            .ShouldBe(Issue("cardinality", "Invalid occurrence count.", "/content", SdtIssueKind.Index, (3, 0), 2));

    [Fact]
    public void GivenIndexAtTheFiniteMaximum_WhenStaged_ThenCardinality()
    {
        FlatLines(Box, """{ "sdt_inline.v1/box/three:2": "c", "sdt_inline.v1/box/three:1": "b", "sdt_inline.v1/box/three:0": "a" }""").Length.ShouldBe(11);
        FlatRefusal(Box, """{ "sdt_inline.v1/box/three:3": "d" }""")
            .ShouldBe(Issue("cardinality", "Invalid occurrence count.", "/content", SdtIssueKind.Index, (24, 1), 0));
    }

    [Fact]
    public void GivenIndicesWithAHole_WhenStaged_ThenCardinalityAtTheHighestIndex() =>
        FlatRefusal(Box, """{ "sdt_inline.v1/box/many:2": "c", "sdt_inline.v1/box/many:0": "a" }""")
            .ShouldBe(Issue("cardinality", "Invalid occurrence count.", "/content/items[2]", SdtIssueKind.Index, (23, 1), 0));

    [Fact]
    public void GivenIndicesNotStartingAtZero_WhenStaged_ThenCardinality() =>
        FlatRefusal(Box, """{ "sdt_inline.v1/box/many:1": "b" }""")
            .ShouldBe(Issue("cardinality", "Invalid occurrence count.", "/content/items[1]", SdtIssueKind.Index, (23, 1), 0));

    [Fact]
    public void GivenStructuredIndexedPropertyWithTwoItems_WhenStaged_ThenInvalidShape() =>
        StructuredRefusal(Box, """{ "sdt_inline.v1": { "box": [ { "three:0": [ "a", "b" ] } ] } }""")
            .ShouldBe(Issue("invalid-shape", "Invalid JSON shape.", ordinal: 2));

    [Fact]
    public void GivenStructuredIndexedAndPositionalSpellingsOfOneNode_WhenStaged_ThenMixedEncodingIsRefusedInEitherOrder()
    {
        StructuredRefusal(Box, """{ "sdt_inline.v1": { "box": [ { "three": [ "a" ], "three:1": [ "b" ] } ] } }""")
            .ShouldBe(Issue("invalid-shape", "Invalid JSON shape.", ordinal: 3));
        StructuredRefusal(Box, """{ "sdt_inline.v1": { "box": [ { "three:1": [ "b" ], "three": [ "a" ] } ] } }""")
            .ShouldBe(Issue("invalid-shape", "Invalid JSON shape.", ordinal: 3));
    }

    [Fact]
    public void GivenTwoGroupsUnderDifferentParents_WhenStaged_ThenEachCountsFromZero()
    {
        WebTemplate bloodPressure = WebTemplateTrees.Generate(OptFixtures.BloodPressure);
        const string json = """
            {
              "blood_pressure/blood_pressure/any_event:0/time": "2026-12-18T10:00:00Z",
              "blood_pressure/blood_pressure/any_event:1/time": "2026-12-18T10:05:00Z"
            }
            """;

        FlatLines(bloodPressure, json).Count(line => line.Contains("Occurrence time", StringComparison.Ordinal)).ShouldBe(2);
    }
}
