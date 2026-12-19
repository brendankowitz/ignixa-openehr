// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.Binding.Staged;

namespace Ignixa.OpenEhr.Sdt.Tests.Binding;

/// <summary>The <c>_</c> RM attribute allowlist and the <c>ctx/</c> families.</summary>
public class SdtStagingAttributeTests
{
    private static WebTemplate Eva => WebTemplateTrees.Generate(ObsEva);

    [Fact]
    public void GivenAllowlistedAttributes_WhenStaged_ThenEachLandsOnItsOwnerUnderItsRegisteredName() =>
        FlatLines(Eva, """
            {
              "minimal/_link:0|type": "t",
              "minimal/minimal:0/_uid": "a",
              "minimal/_link:0|target": "ehr://x",
              "minimal/minimal:0/text/_name": "N",
              "minimal/minimal:0/text/_null_flavour|code": "271"
            }
            """).ShouldBe(
        [
            "Root / COMPOSITION",
            "  = links:0|target \"ehr://x\"",
            "  = links:0|type \"t\"",
            "  Occurrence content[openEHR-EHR-OBSERVATION.minimal.v1]:0 OBSERVATION minimal",
            "    = uid \"a\"",
            "    Level data[at0001] HISTORY",
            "      Level events[at0002] EVENT",
            "        Level data[at0003] ITEM_TREE",
            "          Occurrence items[at0004] ELEMENT text",
            "            = name \"N\"",
            "            = null_flavour|code \"271\"",
        ]);

    [Fact]
    public void GivenAttributeSubPath_WhenStaged_ThenTheSubPathIsKeptForTheDescriptors() =>
        FlatLines(Eva, """{ "minimal/context/_participation:0/relationship|code": "10" }""")
            .ShouldContain("    = participations:0/relationship|code \"10\"");

    [Fact]
    public void GivenListAttributeWithoutIndex_WhenStaged_ThenInvalidIndex() =>
        FlatRefusal(Eva, """{ "minimal/_link|type": "t" }""")
            .ShouldBe(Issue("invalid-index", "Invalid occurrence index.", "/", SdtIssueKind.Index, (13, 0), 0));

    [Fact]
    public void GivenSingleAttributeWithIndex_WhenStaged_ThenInvalidIndex() =>
        FlatRefusal(Eva, """{ "minimal/_uid:0": "u" }""")
            .ShouldBe(Issue("invalid-index", "Invalid occurrence index.", "/", SdtIssueKind.Index, (13, 1), 0));

    [Fact]
    public void GivenListAttributeIndicesWithAHole_WhenStaged_ThenCardinality() =>
        FlatRefusal(Eva, """{ "minimal/_link:1|type": "t" }""")
            .ShouldBe(Issue("cardinality", "Invalid occurrence count.", "/links[1]", SdtIssueKind.Index, (14, 1), 0));

    [Theory]
    [InlineData("_foo", 4)]
    [InlineData("_archetype_node_id", 18)]
    [InlineData("_items", 6)]
    [InlineData("_instruction_details", 20)]
    [InlineData("_null_flavour", 13)]
    public void GivenAttributeNotAllowedOnAnObservation_WhenStaged_ThenUnknownKey(string segment, int length) =>
        FlatRefusal(Eva, $$"""{ "minimal/minimal:0/{{segment}}|code": "x" }""")
            .ShouldBe(Issue("unknown-key", "Unknown field.", "/content[0]", SdtIssueKind.Segment, (18, length), 0));

    [Fact]
    public void GivenArchetypeDetailsWithoutRaw_WhenStaged_ThenUnknownKey() =>
        FlatRefusal(Eva, """{ "minimal/minimal:0/_archetype_details|template_id": "x" }""")
            .ShouldBe(Issue("unknown-key", "Unknown field.", "/content[0]", SdtIssueKind.Segment, (18, 18), 0));

    [Fact]
    public void GivenArchetypeDetailsAsRaw_WhenStaged_ThenItIsTheOccurrencesFragment() =>
        FlatLines(Eva, """{ "minimal/minimal:0/_archetype_details|raw": {"_type":"ARCHETYPED"} }""")
            .ShouldContain("    = archetype_details|raw {\"_type\":\"ARCHETYPED\"}");

    [Fact]
    public void GivenArchetypeDetailsOnANodeThatIsNotAnArchetypeRoot_WhenStaged_ThenUnknownKey() =>
        FlatRefusal(Eva, """{ "minimal/minimal:0/text/_archetype_details|raw": {"_type":"ARCHETYPED"} }""")
            .ShouldBe(Issue("unknown-key", "Unknown field.", "/content[0]/data/events/data/items", SdtIssueKind.Segment, (23, 18), 0));

    [Fact]
    public void GivenInstructionDetailsOnAnAction_WhenStaged_ThenItLandsOnTheAction() =>
        FlatLines(WebTemplateTrees.Generate(OptFixtures.MinimalAction), """{ "minimal_action.en.v1/minimal:0/_instruction_details|composition_uid": "c::s::1" }""").ShouldBe(
        [
            "Root / COMPOSITION",
            "  Occurrence content[openEHR-EHR-ACTION.minimal.v1]:0 ACTION minimal",
            "    = instruction_details|composition_uid \"c::s::1\"",
        ]);

    [Fact]
    public void GivenAttributeTheTemplateGivesANode_WhenStagedWithBothSpellings_ThenBothAreTheSameSlot()
    {
        WebTemplate instruction = WebTemplateTrees.Generate(OptFixtures.MinimalInstruction);

        FlatLines(instruction, """{ "minimal_instruction.en.v1/minimal:0/_expiry_time": "2026-12-18T10:00:00Z" }""")
            .ShouldContain("    Occurrence expiry_time DV_DATE_TIME expiry_time");
        FlatRefusal(instruction, """{ "minimal_instruction.en.v1/minimal:0/_expiry_time": "2026-12-18T10:00:00Z", "minimal_instruction.en.v1/minimal:0/expiry_time": "2026-12-18T10:00:00Z" }""")
            .ShouldBe(Issue("duplicate-field", "Field assigned twice.", "/content[0]/expiry_time", ordinal: 1));
    }

    [Fact]
    public void GivenHistoryOrigin_WhenStaged_ThenItIsTheOriginOfTheHistoryTheEventsShare() =>
        FlatLines(Eva, """{ "minimal/minimal:0/time": "2026-12-18T10:00:00Z", "minimal/minimal:0/history_origin": "2026-12-18T09:00:00Z" }""").ShouldBe(
        [
            "Root / COMPOSITION",
            "  Occurrence content[openEHR-EHR-OBSERVATION.minimal.v1]:0 OBSERVATION minimal",
            "    Level data[at0001] HISTORY",
            "      = origin \"2026-12-18T09:00:00Z\"",
            "      Level events[at0002] EVENT",
            "        Occurrence time DV_DATE_TIME time",
            "          = @ \"2026-12-18T10:00:00Z\"",
        ]);

    [Fact]
    public void GivenSampleCountOnAnIntervalEvent_WhenStaged_ThenItIsTheEventsAttribute()
    {
        WebTemplate bloodPressure = WebTemplateTrees.Generate(OptFixtures.BloodPressure);

        FlatLines(bloodPressure, """{ "blood_pressure/blood_pressure/a24_hour_average|sample_count": 3 }""")
            .ShouldContain("        = sample_count 3");
        FlatRefusal(bloodPressure, """{ "blood_pressure/blood_pressure|sample_count": 3 }""")
            .ShouldBe(Issue("unknown-suffix", "Unknown attribute suffix.", "/content", SdtIssueKind.Suffix, (30, 12), 0));
    }

    [Fact]
    public void GivenAcceptedContextFamilies_WhenStaged_ThenTheyAreRecordedInKeyOrder() =>
        FlatLines(Eva, """
            {
              "ctx/participation_name:0": "Nurse",
              "ctx/language": "en",
              "ctx/health_care_facility|id": "f",
              "minimal/minimal:0/text": "t"
            }
            """).TakeLast(3).ShouldBe(
        [
            "ctx health_care_facility|id \"f\"",
            "ctx language \"en\"",
            "ctx participation_name:0 \"Nurse\"",
        ]);

    [Fact]
    public void GivenStructuredContext_WhenStaged_ThenItStagesLikeFlat()
    {
        const string flat = """
            {
              "ctx/participation_name:1": "B",
              "ctx/participation_name:0": "A",
              "ctx/language": "en",
              "ctx/health_care_facility|id": "f",
              "ctx/health_care_facility|name": "Clinic",
              "minimal/minimal:0/text": "t"
            }
            """;
        const string structured = """
            {
              "minimal": { "minimal": [ { "text": [ "t" ] } ] },
              "ctx": {
                "language": "en",
                "participation_name": [ "A", "B" ],
                "health_care_facility": { "|name": "Clinic", "|id": "f" }
              }
            }
            """;

        StructuredLines(Eva, structured).ShouldBe(FlatLines(Eva, flat));
    }

    [Fact]
    public void GivenUnknownContextField_WhenStaged_ThenUnknownContextWithoutEchoingIt() =>
        FlatRefusal(Eva, """{ "ctx/nope": "x" }""")
            .ShouldBe(Issue("unknown-context", "Unknown context field.", kind: SdtIssueKind.Segment, span: (4, 4), ordinal: 0));

    [Fact]
    public void GivenIndexedContextFamilyWithoutIndex_WhenStaged_ThenInvalidIndex() =>
        FlatRefusal(Eva, """{ "ctx/participation_name": "x" }""")
            .ShouldBe(Issue("invalid-index", "Invalid occurrence index.", kind: SdtIssueKind.Index, span: (22, 0), ordinal: 0));

    [Fact]
    public void GivenSingleContextFieldWithIndex_WhenStaged_ThenInvalidIndex() =>
        FlatRefusal(Eva, """{ "ctx/language:0": "en" }""")
            .ShouldBe(Issue("invalid-index", "Invalid occurrence index.", kind: SdtIssueKind.Index, span: (13, 1), ordinal: 0));

    [Fact]
    public void GivenContextFieldTwice_WhenStaged_ThenAssignedTwice() =>
        FlatRefusal(Eva, """{ "ctx/language": "en", "ctx/language": "de" }""")
            .ShouldBe(Issue("duplicate-field", "Field assigned twice.", ordinal: 1));

    [Fact]
    public void GivenIndexedContextFieldNotStartingAtZero_WhenStaged_ThenCardinality() =>
        FlatRefusal(Eva, """{ "minimal/minimal:0/text": "t", "ctx/participation_name:5": "A" }""")
            .ShouldBe(Issue("cardinality", "Invalid occurrence count.", kind: SdtIssueKind.Index, span: (23, 1), ordinal: 1));

    [Fact]
    public void GivenParticipationFamiliesSharingIndices_WhenStaged_ThenTheyAreOneDenseGroup() =>
        FlatLines(Eva, """
            {
              "minimal/minimal:0/text": "t",
              "ctx/participation_function:1": "B",
              "ctx/participation_name:0": "A"
            }
            """).TakeLast(2).ShouldBe(["ctx participation_function:1 \"B\"", "ctx participation_name:0 \"A\""]);

    [Fact]
    public void GivenParticipationFamiliesWithAHole_WhenStaged_ThenCardinalityAtTheHighestIndex() =>
        FlatRefusal(Eva, """
            {
              "ctx/participation_function:2": "C",
              "ctx/participation_name:0": "A",
              "minimal/minimal:0/text": "t"
            }
            """).ShouldBe(Issue("cardinality", "Invalid occurrence count.", kind: SdtIssueKind.Index, span: (27, 1), ordinal: 0));

    [Fact]
    public void GivenLinksAndParticipations_WhenStaged_ThenEachFamilyCountsItsOwnIndices() =>
        FlatRefusal(Eva, """{ "minimal/minimal:0/text": "t", "ctx/participation_name:0": "A", "ctx/link:1|type": "t" }""")
            .ShouldBe(Issue("cardinality", "Invalid occurrence count.", kind: SdtIssueKind.Index, span: (9, 1), ordinal: 2));

    [Fact]
    public void GivenStructuredContextFieldSpelledPositionallyAndIndexed_WhenStaged_ThenMixedEncodingIsRefusedInEitherOrder()
    {
        StructuredRefusal(Eva, """{ "minimal": { "minimal": [ { "text": [ "t" ] } ] }, "ctx": { "participation_name": [ "A" ], "participation_name:1": "B" } }""")
            .ShouldBe(Issue("invalid-shape", "Invalid JSON shape.", ordinal: 5));
        StructuredRefusal(Eva, """{ "minimal": { "minimal": [ { "text": [ "t" ] } ] }, "ctx": { "participation_name:1": "B", "participation_name": [ "A" ] } }""")
            .ShouldBe(Issue("invalid-shape", "Invalid JSON shape.", ordinal: 5));
    }

    [Fact]
    public void GivenStructuredIndexedContextFieldWithAHole_WhenStaged_ThenCardinality() =>
        StructuredRefusal(Eva, """{ "minimal": { "minimal": [ { "text": [ "t" ] } ] }, "ctx": { "participation_name:1": "B" } }""")
            .ShouldBe(Issue("cardinality", "Invalid occurrence count.", kind: SdtIssueKind.Index, span: (19, 1), ordinal: 4));

    [Fact]
    public void GivenContextFragment_WhenStaged_ThenInvalidRaw() =>
        FlatRefusal(Eva, """{ "ctx/language|raw": { "_type": "CODE_PHRASE" } }""")
            .ShouldBe(Issue("invalid-raw", "Invalid canonical fragment.", kind: SdtIssueKind.Suffix, span: (13, 3), ordinal: 0));
}
