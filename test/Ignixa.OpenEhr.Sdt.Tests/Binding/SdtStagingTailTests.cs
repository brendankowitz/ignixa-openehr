// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.Binding.Staged;

namespace Ignixa.OpenEhr.Sdt.Tests.Binding;

/// <summary>
/// The closed table of descriptor-owned sub-paths (design section 4): which segments may follow an <c>_</c> attribute
/// or a value node, per RM type, and the index discipline of each; and element metadata spelled on an element choice.
/// </summary>
public class SdtStagingTailTests
{
    private const string Choice = "alternative_types.en.v1/alternative_types:0/alternative_types";
    private const string Items = "/content[0]/data/events/data/items";

    private static WebTemplate Eva => WebTemplateTrees.Generate(ObsEva);

    private static WebTemplate Alternatives => WebTemplateTrees.Generate(OptFixtures.AlternativeTypes);

    [Theory]
    [InlineData("minimal/minimal:0/_uid/anything/else", "/content[0]", 23, 8)]
    [InlineData("minimal/minimal:0/_name/a:5", "/content[0]", 24, 3)]
    [InlineData("minimal/minimal:0/_feeder_audit/x/y|z", "/content[0]", 32, 1)]
    [InlineData("minimal/minimal:0/text/_foo:7/bar:3/baz|x", Items, 23, 6)]
    [InlineData("minimal/minimal:0/text/_null_flavour/_mapping:0/target|code", Items, 37, 10)]
    [InlineData("minimal/minimal:0/text/_null_reason/_mapping:0/target|code", Items, 36, 10)]
    [InlineData("minimal/minimal:0/history_origin/x", "/content[0]", 33, 1)]
    [InlineData("minimal/minimal:0/_link:0/meaning|code", "/content[0]", 26, 7)]
    [InlineData("minimal/minimal:0/_feeder_audit/originating_system_audit/provider/_relationship|code", "/content[0]", 66, 13)]
    [InlineData("minimal/context/_end_time/_mapping:0|code", "/context", 26, 10)]
    [InlineData("minimal/context/_location/x", "/context", 26, 1)]
    [InlineData("minimal/context/_health_care_facility/_relationship|code", "/context", 38, 13)]
    [InlineData("minimal/minimal:0/text/_mapping:0/target/_mapping:0|code", Items, 41, 10)]
    [InlineData("minimal/minimal:0/text/_normal_range/lower|magnitude", Items, 23, 13)]
    [InlineData("minimal/minimal:0/time/_mapping:0/target|code", "/content[0]/data/events/time", 23, 10)]
    [InlineData("obs_eva.en.v1/minimal_1:0/quantity/_accuracy", "/content[0]/data/items", 35, 9)]
    [InlineData("obs_eva.en.v1/minimal_1:0/quantity/_normal_range/meaning|value", "/content[0]/data/items", 49, 7)]
    public void GivenSegmentTheTableDoesNotList_WhenStaged_ThenUnknownKeyAtThatSegment(string key, string path, int start, int length) =>
        FlatRefusal(Eva, $$"""{ "{{key}}": "x" }""")
            .ShouldBe(Issue("unknown-key", "Unknown field.", path, SdtIssueKind.Segment, (start, length), 0));

    [Fact]
    public void GivenRepeatedSubPathWithoutIndex_WhenStaged_ThenInvalidIndex() =>
        FlatRefusal(Eva, """{ "minimal/minimal:0/text/_mapping/target|code": "x" }""")
            .ShouldBe(Issue("invalid-index", "Invalid occurrence index.", Items, SdtIssueKind.Index, (31, 0), 0));

    [Fact]
    public void GivenSingleSubPathWithIndex_WhenStaged_ThenInvalidIndex() =>
        FlatRefusal(Eva, """{ "minimal/minimal:0/text/_language:0|code": "x" }""")
            .ShouldBe(Issue("invalid-index", "Invalid occurrence index.", Items, SdtIssueKind.Index, (33, 1), 0));

    [Fact]
    public void GivenSingleSubPathInStructuredArrayOfTwo_WhenStaged_ThenCardinality() =>
        StructuredRefusal(Eva, """{ "minimal": { "minimal": [ { "text": [ { "_language": [ { "|code": "en" }, { "|code": "de" } ] } ] } ] } }""")
            .ShouldBe(Issue("cardinality", "Invalid occurrence count.", Items, SdtIssueKind.Index, (9, 0), 3));

    [Fact]
    public void GivenListedSubPathsOfText_WhenStaged_ThenTheyAreKeptOnTheValue() =>
        FlatLines(Eva, """
            {
              "minimal/minimal:0/text/_mapping:0/target|code": "c",
              "minimal/minimal:0/text/_mapping:0/purpose|value": "p",
              "minimal/minimal:0/text/_mapping:0|match": "=",
              "minimal/minimal:0/text/_language|code": "en",
              "minimal/minimal:0/text/_encoding|code": "UTF-8"
            }
            """).TakeLast(6).ShouldBe(
        [
            "            Value value DV_TEXT",
            "              = /_encoding|code \"UTF-8\"",
            "              = /_language|code \"en\"",
            "              = /_mapping:0/purpose|value \"p\"",
            "              = /_mapping:0/target|code \"c\"",
            "              = /_mapping:0|match \"=\"",
        ]);

    [Fact]
    public void GivenListedSubPathsOfAQuantity_WhenStaged_ThenRangesAndTheirBoundsAreKept() =>
        FlatLines(Eva, """
            {
              "obs_eva.en.v1/minimal_1:0/quantity/_normal_range/lower|magnitude": 1,
              "obs_eva.en.v1/minimal_1:0/quantity/_normal_range/lower/_normal_range/upper|magnitude": 2,
              "obs_eva.en.v1/minimal_1:0/quantity/_other_reference_ranges:0/meaning|value": "high",
              "obs_eva.en.v1/minimal_1:0/quantity/_other_reference_ranges:0/upper|unit": "kg"
            }
            """).TakeLast(4).ShouldBe(
        [
            "          = /_normal_range/lower/_normal_range/upper|magnitude 2",
            "          = /_normal_range/lower|magnitude 1",
            "          = /_other_reference_ranges:0/meaning|value \"high\"",
            "          = /_other_reference_ranges:0/upper|unit \"kg\"",
        ]);

    [Fact]
    public void GivenListedSubPathsOfTemporalValuesAndHelperObjects_WhenStaged_ThenTheyAreKept()
    {
        string[] lines = FlatLines(Eva, """
            {
              "minimal/minimal:0/time/_accuracy": "PT1S",
              "minimal/minimal:0/_name/_mapping:0/target|code": "c",
              "minimal/minimal:0/_feeder_audit/originating_system_audit|system_id": "s",
              "minimal/minimal:0/_feeder_audit/originating_system_item_id:0|id": "i",
              "minimal/minimal:0/_feeder_audit/feeder_system_audit/provider/_identifier:0|id": "p",
              "minimal/context/_health_care_facility/_identifier:0|id": "f",
              "minimal/context/_participation:0/relationship|code": "10"
            }
            """);

        lines.ShouldContain("          = /_accuracy \"PT1S\"");
        lines.ShouldContain("    = name/_mapping:0/target|code \"c\"");
        lines.ShouldContain("    = feeder_audit/originating_system_audit|system_id \"s\"");
        lines.ShouldContain("    = feeder_audit/originating_system_item_id:0|id \"i\"");
        lines.ShouldContain("    = feeder_audit/feeder_system_audit/provider/_identifier:0|id \"p\"");
        lines.ShouldContain("    = health_care_facility/_identifier:0|id \"f\"");
        lines.ShouldContain("    = participations:0/relationship|code \"10\"");
    }

    [Fact]
    public void GivenStructuredSubPaths_WhenStaged_ThenARepeatedSoleItemKeepsIndexZeroAndASingleOneHasNone() =>
        StructuredLines(Eva, """{ "minimal": { "minimal": [ { "text": [ { "_mapping": [ { "target": [ { "|code": "c" } ] } ], "_language": [ { "|code": "en" } ] } ] } ] } }""")
            .ShouldBe(FlatLines(Eva, """{ "minimal/minimal:0/text/_language|code": "en", "minimal/minimal:0/text/_mapping:0/target|code": "c" }"""));

    [Fact]
    public void GivenDateTimeAttributesSpelledWithTheMarker_WhenStaged_ThenTheyTakeTheDateTimeSubPathsLikeAGeneratedNode()
    {
        FlatLines(Eva, """{ "minimal/context/_end_time": "2020", "minimal/context/_end_time/_accuracy": "PT1S" }""")
            .ShouldContain("    = end_time/_accuracy \"PT1S\"");
        WebTemplate instruction = WebTemplateTrees.Generate(OptFixtures.MinimalInstruction);
        FlatLines(instruction, """{ "minimal_instruction.en.v1/minimal:0/expiry_time/_accuracy": "PT1S" }""")
            .ShouldBe(FlatLines(instruction, """{ "minimal_instruction.en.v1/minimal:0/_expiry_time/_accuracy": "PT1S" }"""));
        FlatRefusal(instruction, """{ "minimal_instruction.en.v1/minimal:0/_expiry_time/_accuracy": "PT1S", "minimal_instruction.en.v1/minimal:0/expiry_time/_accuracy": "PT1S" }""")
            .Code.ShouldBe("duplicate-field");
    }

    [Fact]
    public void GivenElementMetadataSpelledOnAChoice_WhenStaged_ThenItLandsOnTheElement() =>
        FlatLines(Alternatives, $$"""{ "{{Choice}}/count_value/_uid": "u", "{{Choice}}/count_value": 2 }""").TakeLast(4).ShouldBe(
        [
            "          Occurrence items[at0004] ELEMENT alternative_types",
            "            = uid \"u\"",
            "            Occurrence value DV_COUNT count_value",
            "              = @ 2",
        ]);

    [Fact]
    public void GivenElementMetadataOnAChoiceAndOnTheElement_WhenStaged_ThenTheyAreTheSameSlot() =>
        FlatRefusal(Alternatives, $$"""{ "{{Choice}}/count_value/_uid": "u", "{{Choice}}/_uid": "u" }""")
            .ShouldBe(Issue("duplicate-field", "Field assigned twice.", "/content[0]/data/events/data/items", ordinal: 1));

    [Fact]
    public void GivenNullFlavourSpelledOnAChoiceAndAnotherChoice_WhenStaged_ThenConflictInEitherOrder()
    {
        SdtIssue expected = Issue("conflict", "Conflicting field assignments.", "/content[0]/data/events/data/items", ordinal: 1);

        FlatRefusal(Alternatives, $$"""{ "{{Choice}}/quantity_value/_null_flavour|code": "271", "{{Choice}}/count_value": 2 }""").ShouldBe(expected);
        FlatRefusal(Alternatives, $$"""{ "{{Choice}}/count_value": 2, "{{Choice}}/quantity_value/_null_flavour|code": "271" }""").ShouldBe(expected);
    }

    [Fact]
    public void GivenNullFlavourAndAValueOfTheSameChoice_WhenStaged_ThenConflict() =>
        FlatRefusal(Alternatives, $$"""{ "{{Choice}}/count_value/_null_flavour|code": "271", "{{Choice}}/count_value": 2 }""")
            .ShouldBe(Issue("conflict", "Conflicting field assignments.", "/content[0]/data/events/data/items", ordinal: 1));
}
