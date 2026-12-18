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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenALocatableInAnAttributeTheOperationalTemplateLeavesOpen_WhenRoundTripped_ThenItsOwnerIsAFragment(bool structured)
    {
        // The section declares no attributes: its items are open, and the web template has no route into them.
        WebTemplate template = Template(OptFixtures.ClinicalContentValidation);
        Rm.Composition composition = Parse(Text("cnf-compositions/compositions/CANONICAL_JSON/clinical_content_validation__full.json"));
        composition.Content = [composition.Content![0]];

        string written = structured ? WriteStructured(template, composition) : WriteFlat(template, composition);

        Canonical((structured ? ReadStructured(template, written) : ReadFlat(template, written)).Accepted()).ShouldBe(Canonical(composition));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAStructureTheOperationalTemplateConstrainsToAnotherNode_WhenWritten_ThenUnrepresentable(bool structured)
    {
        // The evaluation's data is constrained to at0001 with nothing below it, so the web template has no route into it.
        WebTemplate template = Template(OptFixtures.ClinicalContentValidation);
        Rm.Composition composition = Parse(Text("cnf-compositions/compositions/CANONICAL_JSON/clinical_content_validation__full.json"));
        composition.Content = [composition.Content![1]];
        string flat = WriteFlat(template, composition);
        Canonical(ReadFlat(template, flat).Accepted()).ShouldBe(Canonical(composition));
        ((Evaluation)composition.Content[0]).Data!.ArchetypeNodeId = "at9999";

        WriteRefusal(template, composition, structured).ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/content[0]/data"));
        JsonObject document = JsonNode.Parse(flat)!.AsObject();
        string fragment = document.Select(property => property.Key).Single(key => key.EndsWith("|raw", StringComparison.Ordinal) && !key.Contains("/_", StringComparison.Ordinal));
        document[fragment]!["data"]!["archetype_node_id"] = "at9999";
        (ReadFlat(template, document.ToJsonString()).Refused().Code, ReadFlat(template, document.ToJsonString()).Refused().Path).ShouldBe(("template-mismatch", "/content[0]/data"));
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
    public void GivenAProtocolTheOperationalTemplateLeavesOpen_WhenRoundTripped_ThenTheObservationIsAFragment(bool structured)
    {
        // The observation declares no protocol: any is admitted, though no field route reaches it.
        Rm.Composition composition = Parse(CompositionReadTests.ObservationCanonical);
        ((Observation)composition.Content![0]).Protocol = new ItemTree { ArchetypeNodeId = "at9999", Name = new DvText { Value = "Protocol" } };

        string written = structured ? WriteStructured(Observation, composition) : WriteFlat(Observation, composition);

        written.ShouldContain("|raw", Case.Sensitive);
        Canonical((structured ? ReadStructured(Observation, written) : ReadFlat(Observation, written)).Accepted()).ShouldBe(Canonical(composition));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAForeignNullFlavourInsideAnOccurrenceFragment_WhenWritten_ThenUnrepresentableAtTheFlavour(bool structured)
    {
        // The tree's name forces the observation's whole fragment before the element's attributes are reached.
        Rm.Composition composition = FragmentComposition();
        Element element = (Element)Tree(composition).Items![0];
        element.Value = null;
        element.NullFlavour = Foreign();

        WriteRefusal(Observation, composition, structured)
            .ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/content[0]/data/events[0]/data/items[0]/null_flavour"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAForeignNullFlavourInsideAnOccurrenceFragment_WhenRead_ThenInvalidValueAtTheFlavour(bool structured)
    {
        JsonObject document = JsonNode.Parse(structured ? WriteStructured(Observation, FragmentComposition()) : WriteFlat(Observation, FragmentComposition()))!.AsObject();
        JsonObject element = RawFragment(document)["data"]!["events"]![0]!["data"]!["items"]![0]!.AsObject();
        element.Remove("value");
        element["null_flavour"] = JsonNode.Parse(
            """{ "_type": "DV_CODED_TEXT", "value": "zz", "defining_code": { "_type": "CODE_PHRASE", "terminology_id": { "_type": "TERMINOLOGY_ID", "value": "local" }, "code_string": "zz" } }""");

        SdtIssue refusal = (structured ? ReadStructured(Observation, document.ToJsonString()) : ReadFlat(Observation, document.ToJsonString())).Refused();

        (refusal.Code, refusal.Path).ShouldBe(("invalid-value", "/content[0]/data/events[0]/data/items[0]/null_flavour"));
    }

    /// <summary>A null flavour coded outside the openEHR terminology's null flavour group.</summary>
    private static DvCodedText Foreign() => new()
    {
        Value = "zz",
        DefiningCode = new Rm.CodePhrase { TerminologyId = new TerminologyId { Value = "local" }, CodeString = "zz" },
    };

    /// <summary>The one whole-occurrence fragment of a written FLAT or STRUCTURED document.</summary>
    private static JsonObject RawFragment(JsonNode node) => TryRawFragment(node) ?? throw new ShouldAssertException("No fragment.");

    private static JsonObject? TryRawFragment(JsonNode node) => node switch
    {
        JsonObject obj => obj.FirstOrDefault(property => property.Key.EndsWith("|raw", StringComparison.Ordinal) && property.Value is JsonObject).Value?.AsObject()
            ?? obj.Select(property => property.Value is null ? null : TryRawFragment(property.Value)).FirstOrDefault(found => found is not null),
        JsonArray array => array.Select(item => item is null ? null : TryRawFragment(item)).FirstOrDefault(found => found is not null),
        _ => null,
    };

    /// <summary>The observation with a non-derived name on its hidden item tree, which only its whole fragment carries.</summary>
    private static Rm.Composition FragmentComposition()
    {
        Rm.Composition composition = Parse(CompositionReadTests.ObservationCanonical);
        Tree(composition).Name = new DvText { Value = "Tree" };
        return composition;
    }

    private static ItemTree Tree(Rm.Composition composition) => (ItemTree)((Observation)composition.Content![0]).Data!.Events![0].Data!;
}
