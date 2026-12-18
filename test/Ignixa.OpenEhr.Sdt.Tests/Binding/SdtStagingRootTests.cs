// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.Binding.Staged;

namespace Ignixa.OpenEhr.Sdt.Tests.Binding;

public class SdtStagingRootTests
{
    private static readonly string[] ObservationText =
    [
        "Root / COMPOSITION",
        "  Occurrence content[openEHR-EHR-OBSERVATION.minimal.v1]:0 OBSERVATION minimal",
        "    Level data[at0001] HISTORY",
        "      Level events[at0002] EVENT",
        "        Level data[at0003] ITEM_TREE",
        "          Occurrence items[at0004] ELEMENT text",
        "            Value value DV_TEXT",
        "              = @ \"t\"",
        "        Occurrence time DV_DATE_TIME time",
        "          = @ \"2026-12-18T10:00:00Z\"",
    ];

    private static WebTemplate Eva => WebTemplateTrees.Generate(ObsEva);

    [Fact]
    public void GivenTemplateIdRoot_WhenStaged_ThenTwoFieldsOfACollapsedEventShareOneHistoryAndEvent() =>
        FlatLines(Eva, """{ "obs_eva.en.v1/minimal:0/time": "2026-12-18T10:00:00Z", "obs_eva.en.v1/minimal:0/text": "t" }""").ShouldBe(ObservationText);

    [Fact]
    public void GivenRootArchetypeTermRoot_WhenStaged_ThenItStagesLikeTheTemplateIdRoot() =>
        FlatLines(Eva, """{ "minimal/minimal:0/text": "t", "minimal/minimal:0/time": "2026-12-18T10:00:00Z" }""").ShouldBe(ObservationText);

    [Fact]
    public void GivenBothRootSpellingsInOneDocument_WhenStaged_ThenTheSecondSpellingIsRefused() =>
        FlatRefusal(Eva, """{ "minimal/minimal:0/text": "t", "obs_eva.en.v1/minimal:0/time": "2026-12-18T10:00:00Z" }""")
            .ShouldBe(Issue("unknown-root", "Unknown composition root.", kind: SdtIssueKind.Segment, span: (0, 13), ordinal: 1));

    [Fact]
    public void GivenBothRootSpellingsInStructured_WhenStaged_ThenTheSecondRootIsRefused() =>
        StructuredRefusal(Eva, """{ "minimal": { "minimal": [ { "text": [ "t" ] } ] }, "obs_eva.en.v1": { "minimal": [ { "text": [ "u" ] } ] } }""")
            .ShouldBe(Issue("unknown-root", "Unknown composition root.", kind: SdtIssueKind.Segment, span: (0, 13), ordinal: 3));

    [Fact]
    public void GivenOtherRoot_WhenStaged_ThenUnknownRoot() =>
        FlatRefusal(Eva, """{ "obs_eva/minimal:0/text": "t" }""")
            .ShouldBe(Issue("unknown-root", "Unknown composition root.", kind: SdtIssueKind.Segment, span: (0, 7), ordinal: 0));

    [Fact]
    public void GivenOnlyContextFields_WhenStaged_ThenACompositionFieldIsMissing() =>
        FlatRefusal(Eva, """{ "ctx/language": "en" }""").ShouldBe(Issue("missing-required", "Required field missing."));

    [Fact]
    public void GivenEmptyFlatObject_WhenStaged_ThenACompositionFieldIsMissing() =>
        FlatRefusal(Eva, "{}").ShouldBe(Issue("missing-required", "Required field missing."));

    [Fact]
    public void GivenValueOnTheRootItself_WhenStaged_ThenUnknownKey() =>
        FlatRefusal(Eva, """{ "minimal": "x" }""").ShouldBe(Issue("unknown-key", "Unknown field.", kind: SdtIssueKind.Segment, span: (0, 7), ordinal: 0));

    [Fact]
    public void GivenRawOnTheRoot_WhenStaged_ThenTheFragmentIsRefused() =>
        FlatRefusal(Eva, """{ "minimal|raw": { "_type": "COMPOSITION" } }""")
            .ShouldBe(Issue("invalid-raw", "Invalid canonical fragment.", kind: SdtIssueKind.Suffix, span: (8, 3), ordinal: 0));

    [Fact]
    public void GivenTemplateWithoutItsOperationalTemplate_WhenStaged_ThenUnsupported()
    {
        WebTemplate detached = new("t", "en", ["en"], Eva.Tree);

        FlatRefusal(detached, """{ "obs_eva.en.v1/minimal:0/text": "t" }""").ShouldBe(Issue("unsupported-template", "Unsupported template route."));
    }

    [Fact]
    public void GivenUnknownSegment_WhenStaged_ThenItsSpanAndTheParentRmPathAreReported() =>
        FlatRefusal(WebTemplateTrees.Generate(OptFixtures.BloodPressure), """{ "blood_pressure/blood_pressure/any_event:1/nope": 1 }""")
            .ShouldBe(Issue("unknown-key", "Unknown field.", "/content/data/events[1]", SdtIssueKind.Segment, (42, 4), 0));

    [Fact]
    public void GivenUnknownStructuredProperty_WhenStaged_ThenItsLocalSpanAndOrdinalAreReported() =>
        StructuredRefusal(Eva, """{ "minimal": { "minimal": [ { "text": [ "t" ], "nope": [ 1 ] } ] } }""")
            .ShouldBe(Issue("unknown-key", "Unknown field.", "/content[0]", SdtIssueKind.Segment, (0, 4), 3));
}
