// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using static Ignixa.OpenEhr.Sdt.Tests.Binding.Staged;

namespace Ignixa.OpenEhr.Sdt.Tests.Binding;

/// <summary>The read-only aliases admitted under the root archetype's spelling (the EHRbase root prefix).</summary>
public class SdtStagingAliasTests
{
    private static WebTemplate Eva => WebTemplateTrees.Generate(ObsEva);

    [Fact]
    public void GivenRootContextAliases_WhenStagedUnderTheArchetypeRoot_ThenTheyAreTheContextFields() =>
        FlatLines(Eva, """
            {
              "minimal/start_time": "2026-12-18T10:00:00Z",
              "minimal/setting|code": "238",
              "minimal/_participation:0|function": "nurse"
            }
            """).ShouldBe(FlatLines(Eva, """
            {
              "minimal/context/_participation:0|function": "nurse",
              "minimal/context/setting|code": "238",
              "minimal/context/start_time": "2026-12-18T10:00:00Z"
            }
            """));

    [Fact]
    public void GivenRootContextAlias_WhenStagedUnderTheTemplateIdRoot_ThenUnknownKey() =>
        FlatRefusal(Eva, """{ "obs_eva.en.v1/start_time": "2026-12-18T10:00:00Z" }""")
            .ShouldBe(Issue("unknown-key", "Unknown field.", "/", SdtIssueKind.Segment, (14, 10), 0));

    [Fact]
    public void GivenRootParticipationAlias_WhenStagedUnderTheTemplateIdRoot_ThenUnknownKey() =>
        FlatRefusal(Eva, """{ "obs_eva.en.v1/_participation:0|function": "nurse" }""")
            .ShouldBe(Issue("unknown-key", "Unknown field.", "/", SdtIssueKind.Segment, (14, 16), 0));

    [Fact]
    public void GivenAliasAndExplicitSpellingOfOneField_WhenStaged_ThenAssignedTwice() =>
        FlatRefusal(Eva, """{ "minimal/start_time": "2026-12-18T10:00:00Z", "minimal/context/start_time": "2026-12-18T10:00:00Z" }""")
            .ShouldBe(Issue("duplicate-field", "Field assigned twice.", "/context/start_time", ordinal: 1));

    [Fact]
    public void GivenSecondSiblingSpelledTheEhrbaseWay_WhenStagedUnderTheArchetypeRoot_ThenItIsTheSecondSibling() =>
        FlatLines(Eva, """{ "minimal/minimal2:0/quantity|magnitude": 5 }""").ShouldBe(
        [
            "Root / COMPOSITION",
            "  Occurrence content[openEHR-EHR-EVALUATION.minimal.v1]:0 EVALUATION minimal_1",
            "    Level data[at0001] ITEM_TREE",
            "      Occurrence items[at0002] ELEMENT quantity",
            "        Value value DV_QUANTITY",
            "          = |magnitude 5",
        ]);

    [Fact]
    public void GivenSecondSiblingSpelledTheEhrbaseWay_WhenStagedUnderTheTemplateIdRoot_ThenUnknownKey() =>
        FlatRefusal(Eva, """{ "obs_eva.en.v1/minimal2:0/quantity|magnitude": 5 }""")
            .ShouldBe(Issue("unknown-key", "Unknown field.", "/", SdtIssueKind.Segment, (14, 10), 0));

    [Fact]
    public void GivenAliasAndLiteralSpellingOfTheSecondSibling_WhenStaged_ThenAssignedTwice() =>
        FlatRefusal(Eva, """{ "minimal/minimal2:0/quantity|magnitude": 5, "minimal/minimal_1:0/quantity|magnitude": 5 }""")
            .ShouldBe(Issue("duplicate-field", "Field assigned twice.", "/content[0]/data/items/value", ordinal: 1));

    [Theory]
    [InlineData("obs_eva.composition.xml-4e5e7c18", ObsEva)]
    [InlineData("obs_act.composition.xml-0d722339", ObsAct)]
    [InlineData("obs_inst.composition.xml-cf562c3d", ObsInst)]
    public void GivenEhrbaseCaptureOfACombinationTemplate_WhenStagedFromBothShapes_ThenTheyAgreeAndBindTheSecondSibling(string capture, string template)
    {
        WebTemplate generated = WebTemplateTrees.Generate(template);
        string directory = Path.Combine(AppContext.BaseDirectory, "ehrbase-oracle", "compositions", capture);

        string[] flat = FlatLines(generated, File.ReadAllText(Path.Combine(directory, "flat.json")));
        string[] structured = StructuredLines(generated, File.ReadAllText(Path.Combine(directory, "structured.json")));

        structured.ShouldBe(flat);
        flat.ShouldContain(line => line.StartsWith("  Occurrence content[", StringComparison.Ordinal) && line.EndsWith(" minimal_1", StringComparison.Ordinal));
    }

    [Fact]
    public void GivenTwoSameNamedSiblings_WhenTheSecondIsSpelledTheEhrbaseWay_ThenItBinds() =>
        FlatLines(Siblings("Minimal", "Minimal"), """{ "inline/minimal2/text": "t" }""")
            .ShouldContain("  Occurrence content[openEHR-EHR-CLUSTER.sibling_1.v1] CLUSTER minimal_1");

    [Fact]
    public void GivenThreeSameNamedSiblings_WhenOneIsSpelledTheEhrbaseWay_ThenAmbiguousRoute() =>
        FlatRefusal(Siblings("Minimal", "Minimal", "Minimal"), """{ "inline/minimal2/text": "t" }""")
            .ShouldBe(Issue("ambiguous-route", "Ambiguous template route.", "/", SdtIssueKind.Segment, (7, 8), 0));

    [Fact]
    public void GivenASiblingLiterallyNamedLikeTheAlias_WhenStaged_ThenTheLiteralSiblingWins() =>
        FlatLines(Siblings("Minimal", "Minimal", "Minimal2"), """{ "inline/minimal2/text": "t" }""")
            .ShouldContain("  Occurrence content[openEHR-EHR-CLUSTER.sibling_2.v1] CLUSTER minimal2");

    [Fact]
    public void GivenSiblingsWhoseIdsAreLiteral_WhenSpelledWithATrailingTwo_ThenUnknownKey() =>
        FlatRefusal(Siblings("Minimal", "Other"), """{ "inline/minimal2/text": "t" }""")
            .ShouldBe(Issue("unknown-key", "Unknown field.", "/", SdtIssueKind.Segment, (7, 8), 0));

    [Fact]
    public void GivenTemplateWhoseRootTermSpellsItsId_WhenStaged_ThenTheRootIsTheTemplateIdAndAliasesAreOff()
    {
        // Blood Pressure's root term "Blood Pressure" generates "blood_pressure", its template id: one spelling is both
        // roots, so a document cannot opt into the EHRbase aliases by its root and is read as the template-id root.
        WebTemplate bloodPressure = WebTemplateTrees.Generate(OptFixtures.BloodPressure);
        using JsonDocument document = JsonDocument.Parse("""{ "blood_pressure/context/start_time": "2026-12-18T10:00:00Z" }""");

        SdtStaging.Flat(document.RootElement, bloodPressure).Document!.UsesArchetypeRoot.ShouldBeFalse();
        FlatRefusal(bloodPressure, """{ "blood_pressure/start_time": "2026-12-18T10:00:00Z" }""")
            .ShouldBe(Issue("unknown-key", "Unknown field.", "/", SdtIssueKind.Segment, (15, 10), 0));
    }

    /// <summary>A composition whose content holds one cluster per name, each with a text element.</summary>
    private static WebTemplate Siblings(params string[] names) =>
        WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Composition(string.Concat(names.Select((name, index) => OptXml.Root(
            "CLUSTER",
            $"openEHR-EHR-CLUSTER.sibling_{index}.v1",
            OptXml.Multiple("items", OptXml.Element("at0001")),
            OptXml.Term("at0000", name) + OptXml.Term("at0001", "Text")))))));
}
