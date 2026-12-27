// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// What a whole-occurrence fragment holds where the web template has no route (design section 6, canonical fragments):
/// an object the operational template admits only by a node id, a slot or an attribute it leaves open is admitted
/// with its subtree checked against what admits it. A slot admits only the archetypes its assertions include and do
/// not exclude; below a node-id match the child constraint applies; below an open attribute no template constrains an
/// archetype, so no archetype root there may claim a template or an archetype other than its own node id.
/// </summary>
public class CompositionFragmentAdmissionTests
{
    private const string Admin = "openEHR-EHR-ADMIN_ENTRY.sdt_admission.v1";
    private const string Good = "openEHR-EHR-CLUSTER.good.v1";
    private const string Bad = "openEHR-EHR-CLUSTER.bad.v1";
    private const string Other = "openEHR-EHR-CLUSTER.other.v1";
    private const string Evil = "evil.v1";
    private const string Base = "\"ctx/language\": \"en\", \"ctx/territory\": \"US\", \"ctx/composer_name\": \"Silvia Blake\", \"ctx/time\": \"2021-01-01T10:00:00Z\"";

    private static readonly string[] Includes = [@"openEHR-EHR-CLUSTER\.(good|bad)\.v1"];
    private static readonly string[] Excludes = [@"openEHR-EHR-CLUSTER\.bad\.v1"];

    private static WebTemplate Observation => Template(OptFixtures.MinimalObservation);

    /// <summary>
    /// The admin entry's tree holds a text element (a route), the slot <c>at0003</c> (no route) and the cluster
    /// <c>at0004</c>, which constrains nothing below it.
    /// </summary>
    private static WebTemplate Routed { get; } = Generate(OptXml.Multiple(
        "items",
        OptXml.Element("at0002") + OptXml.Slot("CLUSTER", "at0003", Includes, Excludes) + OptXml.Complex("CLUSTER", "at0004", upper: null)));

    /// <summary>The admin entry's tree holds only the slot <c>at0003</c>, so no route passes the tree.</summary>
    private static WebTemplate Unrouted { get; } = Generate(OptXml.Multiple("items", OptXml.Slot("CLUSTER", "at0003", Includes, Excludes)));

    /// <summary>The admin entry's tree holds two text elements <c>at0002</c> told apart by their names, First and Second.</summary>
    private static WebTemplate Siblings { get; } = Generate(OptXml.Multiple(
        "items",
        OptXml.Element("at0002", attributes: OptXml.NameList(false, "First")) + OptXml.Element("at0002", attributes: OptXml.NameList(false, "Second"))));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnOpenProtocolClaimingAnotherArchetypeAndTemplate_WhenWritten_ThenTemplateMismatchAtItsDetails(bool structured)
    {
        Rm.Composition composition = Parse(CompositionReadTests.ObservationCanonical);
        ((Observation)composition.Content![0]).Protocol = new ItemTree
        {
            ArchetypeNodeId = "at9999",
            Name = new DvText { Value = "Protocol" },
            ArchetypeDetails = Details("openEHR-EHR-ITEM_TREE.evil.v1", Evil),
        };

        WriteRefusal(Observation, composition, structured)
            .ShouldBe(Issue("template-mismatch", "Template identity mismatch.", "/content[0]/protocol/archetype_details"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnOpenProtocolClaimingAnotherArchetypeAndTemplate_WhenRead_ThenTemplateMismatchAtItsDetails(bool structured)
    {
        Rm.Composition composition = Parse(CompositionReadTests.ObservationCanonical);
        ((Observation)composition.Content![0]).Protocol = new ItemTree { ArchetypeNodeId = "at9999", Name = new DvText { Value = "Protocol" } };
        JsonObject document = JsonNode.Parse(structured ? WriteStructured(Observation, composition) : WriteFlat(Observation, composition))!.AsObject();
        RawFragment(document)["protocol"]!["archetype_details"] = Json(Details("openEHR-EHR-ITEM_TREE.evil.v1", Evil));

        SdtIssue refusal = Read(Observation, document, structured).Refused();

        (refusal.Code, refusal.Path).ShouldBe(("template-mismatch", "/content[0]/protocol/archetype_details"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnOpenProtocolThatIsAnArchetypeRootOfItsOwn_WhenRoundTripped_ThenAccepted(bool structured)
    {
        // An attribute the template leaves open admits any archetype root that claims no template.
        Rm.Composition composition = Parse(CompositionReadTests.ObservationCanonical);
        ((Observation)composition.Content![0]).Protocol = new ItemTree
        {
            ArchetypeNodeId = "openEHR-EHR-ITEM_TREE.own.v1",
            Name = new DvText { Value = "Protocol" },
            ArchetypeDetails = Details("openEHR-EHR-ITEM_TREE.own.v1", templateId: null),
        };

        RoundTrip(Observation, composition, structured);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAForeignNullFlavourInAnOpenProtocol_WhenWritten_ThenUnrepresentableAtTheFlavour(bool structured)
    {
        Rm.Composition composition = Parse(CompositionReadTests.ObservationCanonical);
        ((Observation)composition.Content![0]).Protocol = new ItemTree
        {
            ArchetypeNodeId = "at9999",
            Name = new DvText { Value = "Protocol" },
            Items = [new Element { ArchetypeNodeId = "at9998", Name = new DvText { Value = "Missing" }, NullFlavour = Coded("local", "zz") }],
        };

        WriteRefusal(Observation, composition, structured)
            .ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/content[0]/protocol/items[0]/null_flavour"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenANestedArchetypeRootClaimingATemplateBelowAnOpenCluster_WhenWritten_ThenTemplateMismatchAtItsDetails(bool structured)
    {
        Rm.Composition composition = RoutedComposition();
        Tree(composition).Items!.Add(new Cluster
        {
            ArchetypeNodeId = "at0004",
            Name = new DvText { Value = "Open" },
            Items = [Filler(Other, Evil)],
        });

        WriteRefusal(Routed, composition, structured)
            .ShouldBe(Issue("template-mismatch", "Template identity mismatch.", "/content[0]/data/items[1]/items[0]/archetype_details"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenASlotFillerTheSlotIncludes_WhenRoundTripped_ThenAccepted(bool structured)
    {
        Rm.Composition composition = RoutedComposition();
        Tree(composition).Items!.Add(Filler(Good));

        RoundTrip(Routed, composition, structured);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenTwoSlotChecksIndividuallyWithinThePatternAllowance_WhenWritten_ThenTheirCombinedTimeRefuses(bool structured)
    {
        var (template, composition) = SingleSlotFiller();
        SdtIssue expected = new("/", "work-limit", "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit);

        Write(template, composition, structured, SlotPatternOptions());
        Tree(composition).Items!.Add(Filler(Good));

        Should.Throw<SdtWriteException>(() => Write(template, composition, structured, SlotPatternOptions())).Issue.ShouldBe(expected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenTwoSlotChecksIndividuallyWithinThePatternAllowance_WhenRead_ThenTheirCombinedTimeRefuses(bool structured)
    {
        var (template, composition) = SingleSlotFiller();
        var frozen = new SdtFormatOptions { WorkClock = ScriptedClock.Frozen() };
        string single = Write(template, composition, structured, frozen);
        ReadWithClock(single).IsSuccess.ShouldBeTrue();

        Tree(composition).Items!.Add(Filler(Good));
        ReadWithClock(Write(template, composition, structured, frozen)).Refused()
            .ShouldBe(new SdtIssue("/", "work-limit", "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit));

        SdtReadResult ReadWithClock(string document) => structured
            ? ReadStructured(template, document, SlotPatternOptions())
            : ReadFlat(template, document, SlotPatternOptions());
    }

    private static (WebTemplate Template, Rm.Composition Composition) SingleSlotFiller()
    {
        WebTemplate template = Generate(OptXml.Multiple("items", OptXml.Element("at0002") + OptXml.Slot("CLUSTER", "at0003", Includes, [])));
        Rm.Composition composition = RoutedComposition();
        Tree(composition).Items!.Add(Filler(Good));
        return (template, composition);
    }

    private static SdtFormatOptions SlotPatternOptions() => new()
    {
        WorkClock = new ScriptedClock(read => read * TimeSpan.FromSeconds(3).Ticks),
        MaxElapsedTime = TimeSpan.FromHours(1),
    };

    private static string Write(WebTemplate template, Rm.Composition composition, bool structured, SdtFormatOptions options) =>
        structured ? WriteStructured(template, composition, options) : WriteFlat(template, composition, options);

    [Theory]
    [InlineData(Bad, false)]
    [InlineData(Bad, true)]
    [InlineData(Other, false)]
    [InlineData(Other, true)]
    public void GivenASlotFillerTheSlotExcludesOrDoesNotInclude_WhenWritten_ThenUnrepresentable(string archetypeId, bool structured)
    {
        Rm.Composition composition = RoutedComposition();
        Tree(composition).Items!.Add(Filler(archetypeId));

        WriteRefusal(Routed, composition, structured)
            .ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/content[0]/data/items[1]"));
    }

    [Theory]
    [InlineData(Bad, false)]
    [InlineData(Bad, true)]
    [InlineData(Other, false)]
    [InlineData(Other, true)]
    public void GivenASlotFillerTheSlotExcludesOrDoesNotInclude_WhenRead_ThenTemplateMismatch(string archetypeId, bool structured)
    {
        Rm.Composition composition = RoutedComposition();
        Tree(composition).Items!.Add(Filler(Good));
        JsonObject document = JsonNode.Parse(structured ? WriteStructured(Routed, composition) : WriteFlat(Routed, composition))!.AsObject();
        JsonObject filler = RawFragment(document)["data"]!["items"]![1]!.AsObject();
        filler["archetype_node_id"] = archetypeId;
        filler["archetype_details"] = Json(Details(archetypeId, templateId: null));

        SdtIssue refusal = Read(Routed, document, structured).Refused();

        (refusal.Code, refusal.Path).ShouldBe(("template-mismatch", "/content[0]/data/items[1]"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenASlotWhoseAssertionIsNotAnArchetypeIdMatch_WhenAFillerIsWritten_ThenUnsupportedTemplate(bool structured)
    {
        WebTemplate template = Generate(OptXml.Multiple(
            "items",
            OptXml.Element("at0002") + OptXml.Slot("CLUSTER", "at0003", Includes, []).Replace("archetype_id/value", "archetype_id/other", StringComparison.Ordinal)));
        string text = NestedClusters.Key(template, template.Tree.SelfAndDescendants().Single(node => node.Id == "text"));
        Rm.Composition composition = ReadFlat(template, $$"""
            { {{Base}}, "{{template.Tree.Id}}/category|code": "433", "{{template.Tree.Id}}/category|value": "event", "{{template.Tree.Id}}/category|terminology": "openehr",
              "{{text}}": "Some text" }
            """).Accepted();
        Tree(composition).Items!.Add(Filler(Good));

        WriteRefusal(template, composition, structured)
            .ShouldBe(Issue("unsupported-template", "Unsupported template route.", "/content[0]/data/items[1]"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenASlotFillerBelowAChildConstrainedOnlyByNodeId_WhenRoundTripped_ThenAccepted(bool structured) =>
        RoundTrip(Unrouted, UnroutedComposition(Filler(Good)), structured);

    [Theory]
    [InlineData(Bad, false)]
    [InlineData(Bad, true)]
    [InlineData(Other, false)]
    [InlineData(Other, true)]
    public void GivenASlotFillerTheSlotRefusesBelowAChildConstrainedOnlyByNodeId_WhenWritten_ThenUnrepresentable(string archetypeId, bool structured)
    {
        Rm.Composition composition = UnroutedComposition(Filler(Good));
        Tree(composition).Items![0] = Filler(archetypeId);

        WriteRefusal(Unrouted, composition, structured)
            .ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/content[0]/data/items[0]"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnElementTheChildConstrainedOnlyByNodeIdDoesNotAdmit_WhenRead_ThenTemplateMismatch(bool structured)
    {
        JsonObject document = JsonNode.Parse(structured ? WriteStructured(Unrouted, UnroutedComposition(Filler(Good))) : WriteFlat(Unrouted, UnroutedComposition(Filler(Good))))!.AsObject();
        RawFragment(document)["data"]!["items"]!.AsArray().Add(JsonNode.Parse(
            """{ "_type": "ELEMENT", "archetype_node_id": "at0002", "name": { "_type": "DV_TEXT", "value": "Extra" }, "value": { "_type": "DV_TEXT", "value": "x" } }"""));

        SdtIssue refusal = Read(Unrouted, document, structured).Refused();

        (refusal.Code, refusal.Path).ShouldBe(("template-mismatch", "/content[0]/data/items[1]"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnElementNamedLikeNeitherOfItsSameIdSiblings_WhenWritten_ThenUnrepresentable(bool structured)
    {
        // The tree's name forces the admin entry's fragment; the element matches no sibling by name.
        Rm.Composition composition = SiblingComposition();
        Tree(composition).Items!.Add(new Element { ArchetypeNodeId = "at0002", Name = new DvText { Value = "Third" }, Value = new DvText { Value = "c" } });

        WriteRefusal(Siblings, composition, structured)
            .ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/content[0]/data/items[2]"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnElementNamedLikeNeitherOfItsSameIdSiblings_WhenRead_ThenTemplateMismatch(bool structured)
    {
        Rm.Composition composition = SiblingComposition();
        JsonObject document = JsonNode.Parse(structured ? WriteStructured(Siblings, composition) : WriteFlat(Siblings, composition))!.AsObject();
        RawFragment(document)["data"]!["items"]!.AsArray().Add(JsonNode.Parse(
            """{ "_type": "ELEMENT", "archetype_node_id": "at0002", "name": { "_type": "DV_TEXT", "value": "Third" }, "value": { "_type": "DV_TEXT", "value": "c" } }"""));

        SdtIssue refusal = Read(Siblings, document, structured).Refused();

        (refusal.Code, refusal.Path).ShouldBe(("template-mismatch", "/content[0]/data/items[2]"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenSameIdSiblingsInAFragment_WhenRoundTripped_ThenEachKeepsItsName(bool structured)
    {
        Rm.Composition composition = SiblingComposition();

        RoundTrip(Siblings, composition, structured);
        Tree(composition).Items!.Select(item => item.Name!.Value).ShouldBe(["First", "Second"]);
    }

    private static WebTemplate Generate(string treeItems) =>
        WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Composition(OptXml.Root(
            "ADMIN_ENTRY",
            Admin,
            OptXml.Single("data", OptXml.Complex("ITEM_TREE", "at0001", treeItems, lower: 1), 1, 1),
            OptXml.Term("at0000", "Admin") + OptXml.Term("at0001", "Tree") + OptXml.Term("at0002", "Text") + OptXml.Term("at0003", "Slot") + OptXml.Term("at0004", "Open")))));

    /// <summary>The admin entry of <see cref="Routed"/> with its text element, read from fields.</summary>
    private static Rm.Composition RoutedComposition()
    {
        WebTemplate template = Routed;
        string text = NestedClusters.Key(template, template.Tree.SelfAndDescendants().Single(node => node.Id == "text"));
        return ReadFlat(template, $$"""
            { {{Base}}, "{{template.Tree.Id}}/category|code": "433", "{{template.Tree.Id}}/category|value": "event", "{{template.Tree.Id}}/category|terminology": "openehr",
              "{{text}}": "Some text" }
            """).Accepted();
    }

    /// <summary>
    /// The admin entry of <see cref="Siblings"/> with both elements, read from fields, whose tree then takes a name no
    /// field carries, so the entry is written as its whole fragment.
    /// </summary>
    private static Rm.Composition SiblingComposition()
    {
        WebTemplate template = Siblings;
        string[] keys = [.. template.Tree.SelfAndDescendants().Where(node => node.Kind == WebTemplateNodeKind.ElementValue).Select(node => NestedClusters.Key(template, node))];
        keys.Length.ShouldBe(2);
        Rm.Composition composition = ReadFlat(template, $$"""
            { {{Base}}, "{{template.Tree.Id}}/category|code": "433", "{{template.Tree.Id}}/category|value": "event", "{{template.Tree.Id}}/category|terminology": "openehr",
              "{{keys[0]}}": "a", "{{keys[1]}}": "b" }
            """).Accepted();
        Tree(composition).Name = new DvText { Value = "Renamed tree" };
        return composition;
    }

    /// <summary>The admin entry of <see cref="Unrouted"/> holding <paramref name="item"/>, read from its fragment.</summary>
    private static Rm.Composition UnroutedComposition(Cluster item)
    {
        WebTemplate template = Unrouted;
        string admin = NestedClusters.Key(template, template.Tree.SelfAndDescendants().Single(node => node.RmType == "ADMIN_ENTRY"));
        var entry = new AdminEntry
        {
            ArchetypeNodeId = Admin,
            Name = new DvText { Value = "Admin" },
            ArchetypeDetails = Details(Admin, templateId: null),
            Language = new Rm.CodePhrase { TerminologyId = new TerminologyId { Value = "ISO_639-1" }, CodeString = "en" },
            Encoding = new Rm.CodePhrase { TerminologyId = new TerminologyId { Value = "IANA_character-sets" }, CodeString = "UTF-8" },
            Subject = new PartySelf(),
            Data = new ItemTree { ArchetypeNodeId = "at0001", Name = new DvText { Value = "Tree" }, Items = [item] },
        };
        return ReadFlat(template, $$"""
            { {{Base}}, "{{template.Tree.Id}}/category|code": "433", "{{template.Tree.Id}}/category|value": "event", "{{template.Tree.Id}}/category|terminology": "openehr",
              "{{admin}}|raw": {{Serialization.OpenEhrJson.Serialize(entry)}} }
            """).Accepted();
    }

    /// <summary>A slot filler: a cluster archetype root of <paramref name="archetypeId"/> holding one text element.</summary>
    private static Cluster Filler(string archetypeId, string? templateId = null) => new()
    {
        ArchetypeNodeId = archetypeId,
        Name = new DvText { Value = "Filler" },
        ArchetypeDetails = Details(archetypeId, templateId),
        Items = [new Element { ArchetypeNodeId = "at0001", Name = new DvText { Value = "Inner" }, Value = new DvText { Value = "x" } }],
    };

    private static Archetyped Details(string archetypeId, string? templateId) => new()
    {
        ArchetypeId = new ArchetypeId { Value = archetypeId },
        TemplateId = templateId is null ? null : new TemplateId { Value = templateId },
        RmVersion = "1.1.0",
    };

    private static DvCodedText Coded(string terminology, string code) => new()
    {
        Value = code,
        DefiningCode = new Rm.CodePhrase { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code },
    };

    private static JsonNode Json(object value) => JsonNode.Parse(Serialization.OpenEhrJson.Serialize(value))!;

    private static ItemTree Tree(Rm.Composition composition) => (ItemTree)((AdminEntry)composition.Content![0]).Data!;

    private static SdtReadResult Read(WebTemplate template, JsonObject document, bool structured) =>
        structured ? ReadStructured(template, document.ToJsonString()) : ReadFlat(template, document.ToJsonString());

    private static void RoundTrip(WebTemplate template, Rm.Composition composition, bool structured)
    {
        string written = structured ? WriteStructured(template, composition) : WriteFlat(template, composition);
        written.ShouldContain("|raw", Case.Sensitive);
        Canonical((structured ? ReadStructured(template, written) : ReadFlat(template, written)).Accepted()).ShouldBe(Canonical(composition));
    }

}
