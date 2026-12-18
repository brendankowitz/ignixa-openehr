// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// A whole-occurrence fragment is no escape from the template (design section 6, canonical fragments): reading checks
/// the identity of its root and of every archetype root inside it, and that every locatable in it stays on a template
/// route; writing refuses what would need such a fragment rather than writing one reading refuses.
/// </summary>
public class CompositionFragmentRouteTests
{
    private const string Root = "minimal_observation.en.v1";
    private const string Fragment = Root + "/minimal:0|raw";
    private const string Evil = "openEHR-EHR-OBSERVATION.evil.v1";

    private static WebTemplate Observation => Template(OptFixtures.MinimalObservation);

    public static TheoryData<string, string> ReadProbes => new()
    {
        { "archetype_id", "/content[0]/archetype_details" },
        { "template_id", "/content[0]/archetype_details" },
        { "extra element", "/content[0]/data/events[0]/data/items[1]" },
        { "element node id", "/content[0]/data/events[0]/data/items[0]" },
        { "details below the root", "/content[0]/data/events[0]/data/items[0]/archetype_details" },
        { "unrouted protocol", "/content[0]/protocol" },
    };

    [Theory]
    [MemberData(nameof(ReadProbes))]
    public void GivenAnOccurrenceFragmentOffItsRoutes_WhenRead_ThenTemplateMismatchAtTheMember(string probe, string path)
    {
        JsonObject flat = JsonNode.Parse(WriteFlat(Observation, FragmentComposition()))!.AsObject();
        JsonObject raw = flat[Fragment]!.AsObject();
        JsonObject element = raw["data"]!["events"]![0]!["data"]!["items"]![0]!.AsObject();
        switch (probe)
        {
            case "archetype_id":
                raw["archetype_details"]!["archetype_id"]!["value"] = Evil;
                break;
            case "template_id":
                raw["archetype_details"]!["template_id"] = new JsonObject { ["_type"] = "TEMPLATE_ID", ["value"] = "evil.v1" };
                break;
            case "extra element":
                raw["data"]!["events"]![0]!["data"]!["items"]!.AsArray().Add(JsonNode.Parse(
                    """{ "_type": "ELEMENT", "archetype_node_id": "at9999", "name": { "_type": "DV_TEXT", "value": "Extra" }, "value": { "_type": "DV_TEXT", "value": "x" } }"""));
                break;
            case "element node id":
                element["archetype_node_id"] = "at9999";
                break;
            case "details below the root":
                element["archetype_details"] = JsonNode.Parse("""{ "_type": "ARCHETYPED", "archetype_id": { "_type": "ARCHETYPE_ID", "value": "openEHR-EHR-ELEMENT.evil.v1" }, "rm_version": "1.1.0" }""");
                break;
            case "unrouted protocol":
                raw["protocol"] = JsonNode.Parse("""{ "_type": "ITEM_TREE", "archetype_node_id": "at9999", "name": { "_type": "DV_TEXT", "value": "Protocol" } }""");
                break;
        }

        SdtIssue refusal = ReadFlat(Observation, flat.ToJsonString()).Refused();

        (refusal.Code, refusal.Path).ShouldBe(("template-mismatch", path));
    }

    [Theory]
    [InlineData("archetype_id")]
    [InlineData("template_id")]
    public void GivenAnArchetypeRootNestedInAFragmentWithAnotherIdentity_WhenRead_ThenTemplateMismatchAtItsDetails(string member)
    {
        WebTemplate nested = Template("cnf/valid_templates/nested/nested.opt");
        JsonObject flat = JsonNode.Parse(WriteFlat(nested, Parse(Text("cnf-compositions/compositions/CANONICAL_JSON/nested.en.v1__full.json"))))!.AsObject();
        JsonObject cluster = flat["nested.en.v1/nested:0/nested:0/current_activity|raw"]!["description"]!["items"]![1]!.AsObject();
        cluster["archetype_node_id"]!.GetValue<string>().ShouldBe("openEHR-EHR-CLUSTER.nested.v1");
        if (member == "archetype_id")
        {
            cluster["archetype_details"]!["archetype_id"]!["value"] = "openEHR-EHR-CLUSTER.evil.v1";
        }
        else
        {
            cluster["archetype_details"]!["template_id"]!["value"] = "evil.v1";
        }

        SdtIssue refusal = ReadFlat(nested, flat.ToJsonString()).Refused();

        (refusal.Code, refusal.Path).ShouldBe(("template-mismatch", "/content[0]/items[0]/activities[0]/description/items[1]/archetype_details"));
    }

    [Fact]
    public void GivenAnOccurrenceFragmentOnItsRoutes_WhenRead_ThenItIsAccepted() =>
        Canonical(ReadFlat(Observation, WriteFlat(Observation, FragmentComposition())).Accepted()).ShouldBe(Canonical(FragmentComposition()));

    [Theory]
    [InlineData("archetype_id", false)]
    [InlineData("archetype_id", true)]
    [InlineData("template_id", false)]
    [InlineData("template_id", true)]
    public void GivenAnOccurrenceWhoseArchetypeDetailsChangeItsIdentity_WhenWritten_ThenTemplateMismatchInsteadOfAFragment(string member, bool structured)
    {
        Rm.Composition composition = Parse(CompositionReadTests.ObservationCanonical);
        Archetyped details = ((Observation)composition.Content![0]).ArchetypeDetails!;
        if (member == "archetype_id")
        {
            details.ArchetypeId = new ArchetypeId { Value = Evil };
        }
        else
        {
            details.TemplateId = new TemplateId { Value = "evil.v1" };
        }

        WriteRefusal(Observation, composition, structured).ShouldBe(Issue("template-mismatch", "Template identity mismatch.", "/content[0]/archetype_details"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnElementTheTemplateDoesNotDefine_WhenWritten_ThenUnrepresentableInsteadOfAFragment(bool structured)
    {
        Rm.Composition composition = Parse(CompositionReadTests.ObservationCanonical);
        Tree(composition).Items!.Add(new Element { ArchetypeNodeId = "at9999", Name = new DvText { Value = "Extra" }, Value = new DvText { Value = "x" } });

        WriteRefusal(Observation, composition, structured)
            .ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/content[0]/data/events[0]/data/items[1]"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAProtocolTheTemplateDoesNotRoute_WhenWritten_ThenUnrepresentableInsteadOfAFragment(bool structured)
    {
        Rm.Composition composition = Parse(CompositionReadTests.ObservationCanonical);
        ((Observation)composition.Content![0]).Protocol = new ItemTree { ArchetypeNodeId = "at9999", Name = new DvText { Value = "Protocol" } };

        WriteRefusal(Observation, composition, structured).ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/content[0]/protocol"));
    }

    /// <summary>The observation with a non-derived name on its hidden item tree, which only its whole fragment carries.</summary>
    private static Rm.Composition FragmentComposition()
    {
        Rm.Composition composition = Parse(CompositionReadTests.ObservationCanonical);
        Tree(composition).Name = new DvText { Value = "Tree" };
        return composition;
    }

    private static ItemTree Tree(Rm.Composition composition) => (ItemTree)((Observation)composition.Content![0]).Data!.Events![0].Data!;
}
