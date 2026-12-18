// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.Binding.Staged;

namespace Ignixa.OpenEhr.Sdt.Tests.Binding;

/// <summary>Element choices, merged coded text with <c>|other</c>, duplicates and fragment overlaps.</summary>
public class SdtStagingConflictTests
{
    private const string Choice = "alternative_types.en.v1/alternative_types:0/alternative_types";
    private const string Location = "blood_pressure/blood_pressure/location_of_measurement";

    private static WebTemplate Alternatives => WebTemplateTrees.Generate(OptFixtures.AlternativeTypes);

    private static WebTemplate BloodPressure => WebTemplateTrees.Generate(OptFixtures.BloodPressure);

    private static WebTemplate Eva => WebTemplateTrees.Generate(ObsEva);

    [Fact]
    public void GivenOneElementChoice_WhenStaged_ThenTheChoiceIsTheElementValue() =>
        FlatLines(Alternatives, $$"""{ "{{Choice}}/quantity_value|magnitude": 1 }""").ShouldBe(
        [
            "Root / COMPOSITION",
            "  Occurrence content[openEHR-EHR-OBSERVATION.alternative_types.v1]:0 OBSERVATION alternative_types",
            "    Level data[at0001] HISTORY",
            "      Level events[at0002] EVENT",
            "        Level data[at0003] ITEM_TREE",
            "          Occurrence items[at0004] ELEMENT alternative_types",
            "            Occurrence value DV_QUANTITY quantity_value",
            "              = |magnitude 1",
        ]);

    [Fact]
    public void GivenTwoChoicesOfOneElement_WhenStaged_ThenConflictInEitherOrder()
    {
        SdtIssue expected = Issue("conflict", "Conflicting field assignments.", "/content[0]/data/events/data/items", ordinal: 1);

        FlatRefusal(Alternatives, $$"""{ "{{Choice}}/quantity_value|magnitude": 1, "{{Choice}}/count_value": 2 }""").ShouldBe(expected);
        FlatRefusal(Alternatives, $$"""{ "{{Choice}}/count_value": 2, "{{Choice}}/quantity_value|magnitude": 1 }""").ShouldBe(expected);
    }

    [Fact]
    public void GivenNullFlavourAndAChoice_WhenStaged_ThenConflictInEitherOrder()
    {
        SdtIssue expected = Issue("conflict", "Conflicting field assignments.", "/content[0]/data/events/data/items", ordinal: 1);

        FlatRefusal(Alternatives, $$"""{ "{{Choice}}/_null_flavour|code": "271", "{{Choice}}/count_value": 2 }""").ShouldBe(expected);
        FlatRefusal(Alternatives, $$"""{ "{{Choice}}/count_value": 2, "{{Choice}}/_null_flavour|code": "271" }""").ShouldBe(expected);
    }

    [Fact]
    public void GivenOtherOnMergedCodedText_WhenStaged_ThenItSelectsTheTextAlternativeAndKeepsTextMetadata() =>
        FlatLines(BloodPressure, $$"""{ "{{Location}}|other": "left wrist", "{{Location}}|formatting": "plain" }""").ShouldBe(
        [
            "Root / COMPOSITION",
            "  Occurrence content[openEHR-EHR-OBSERVATION.blood_pressure.v2] OBSERVATION blood_pressure",
            "    Level protocol[at0011] ITEM_TREE",
            "      Occurrence items[at0014] ELEMENT location_of_measurement",
            "        Value value DV_TEXT",
            "          = |formatting \"plain\"",
            "          = |other \"left wrist\"",
        ]);

    [Fact]
    public void GivenCodeOnMergedCodedText_WhenStaged_ThenItSelectsTheCodedAlternative() =>
        FlatLines(BloodPressure, $$"""{ "{{Location}}|code": "at0025" }""").ShouldContain("        Value value DV_CODED_TEXT");

    [Theory]
    [InlineData("|code\": \"at0025\"")]
    [InlineData("|value\": \"Right arm\"")]
    [InlineData("|terminology\": \"local\"")]
    [InlineData("|preferred_term\": \"Right arm\"")]
    [InlineData("\": \"Right arm\"")]
    public void GivenOtherWithACodedPart_WhenStaged_ThenConflictInEitherOrder(string codedPart)
    {
        SdtIssue expected = Issue("conflict", "Conflicting field assignments.", "/content/protocol/items/value", ordinal: 1);

        FlatRefusal(BloodPressure, $$"""{ "{{Location}}|other": "left wrist", "{{Location}}{{codedPart}} }""").ShouldBe(expected);
        FlatRefusal(BloodPressure, $$"""{ "{{Location}}{{codedPart}}, "{{Location}}|other": "left wrist" }""").ShouldBe(expected);
    }

    [Fact]
    public void GivenOtherOnANodeWithoutTheOtherInput_WhenStaged_ThenUnknownSuffix() =>
        FlatRefusal(BloodPressure, """{ "blood_pressure/blood_pressure/any_event:0/position|other": "x" }""")
            .ShouldBe(Issue("unknown-suffix", "Unknown attribute suffix.", "/content/data/events[0]/state/items", SdtIssueKind.Suffix, (51, 5), 0));

    [Fact]
    public void GivenTheSameFlatKeyTwice_WhenStaged_ThenTheSecondIsAssignedTwice() =>
        FlatRefusal(Eva, """{ "minimal/minimal:0/text": "a", "minimal/minimal:0/text": "a" }""")
            .ShouldBe(Issue("duplicate-field", "Field assigned twice.", "/content[0]/data/events/data/items/value", ordinal: 1));

    [Fact]
    public void GivenTheSameDecodedStructuredMemberTwice_WhenStaged_ThenInvalidShape() =>
        StructuredRefusal(Eva, """{ "minimal": { "minimal": [ { "text": [ "a" ], "te\u0078t": [ "b" ] } ] } }""")
            .ShouldBe(Issue("invalid-shape", "Invalid JSON shape.", ordinal: 3));

    [Fact]
    public void GivenRawOccurrenceAndAFieldBelowIt_WhenStaged_ThenConflictInEitherOrder()
    {
        SdtIssue expected = Issue("conflict", "Conflicting field assignments.", "/content[0]", ordinal: 1);

        FlatRefusal(Eva, """{ "minimal/minimal:0|raw": { "_type": "OBSERVATION" }, "minimal/minimal:0/text": "a" }""").ShouldBe(expected);
        FlatRefusal(Eva, """{ "minimal/minimal:0/text": "a", "minimal/minimal:0|raw": { "_type": "OBSERVATION" } }""").ShouldBe(expected);
    }

    [Fact]
    public void GivenRawElementValueAndElementMetadata_WhenStaged_ThenBothAreKept() =>
        FlatLines(Eva, """{ "minimal/minimal:0/text|raw": {"_type":"DV_TEXT","value":"a"}, "minimal/minimal:0/text/_uid": "u" }""")
            .ShouldBe(
            [
                "Root / COMPOSITION",
                "  Occurrence content[openEHR-EHR-OBSERVATION.minimal.v1]:0 OBSERVATION minimal",
                "    Level data[at0001] HISTORY",
                "      Level events[at0002] EVENT",
                "        Level data[at0003] ITEM_TREE",
                "          Occurrence items[at0004] ELEMENT text",
                "            = uid \"u\"",
                "            Value value DV_TEXT",
                "              = |raw {\"_type\":\"DV_TEXT\",\"value\":\"a\"}",
            ]);

    [Fact]
    public void GivenRawElementValueAndNullFlavour_WhenStaged_ThenConflictInEitherOrder()
    {
        SdtIssue expected = Issue("conflict", "Conflicting field assignments.", "/content[0]/data/events/data/items", ordinal: 1);

        FlatRefusal(Eva, """{ "minimal/minimal:0/text|raw": { "_type": "DV_TEXT" }, "minimal/minimal:0/text/_null_flavour|code": "271" }""").ShouldBe(expected);
        FlatRefusal(Eva, """{ "minimal/minimal:0/text/_null_flavour|code": "271", "minimal/minimal:0/text|raw": { "_type": "DV_TEXT" } }""").ShouldBe(expected);
    }

    [Fact]
    public void GivenRawAttributeAndAPartOfIt_WhenStaged_ThenConflictInEitherOrder()
    {
        SdtIssue expected = Issue("conflict", "Conflicting field assignments.", "/", ordinal: 1);

        FlatRefusal(Eva, """{ "minimal/_link:0|raw": { "_type": "LINK" }, "minimal/_link:0|type": "t" }""").ShouldBe(expected);
        FlatRefusal(Eva, """{ "minimal/_link:0|type": "t", "minimal/_link:0|raw": { "_type": "LINK" } }""").ShouldBe(expected);
    }

    [Fact]
    public void GivenRawWithAnotherSuffix_WhenStaged_ThenUnknownSuffix() =>
        FlatRefusal(Eva, """{ "minimal/minimal:0/text|raw|code": "x" }""")
            .ShouldBe(Issue("invalid-raw", "Invalid canonical fragment.", kind: SdtIssueKind.Suffix, span: (23, 3), ordinal: 0));
}
