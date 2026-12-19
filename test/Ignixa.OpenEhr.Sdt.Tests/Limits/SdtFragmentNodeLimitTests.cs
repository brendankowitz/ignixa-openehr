// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Tests.Compositions;
using static Ignixa.OpenEhr.Sdt.Tests.Limits.LimitHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// <see cref="SdtFormatOptions.MaxNodes"/> counts every RM object a canonical fragment (<c>|raw</c>) decodes, not only
/// its root (design section 7): each JSON object of a fragment is charged before the canonical reader runs, so a read at
/// the measured need succeeds, one below is refused with <c>node-limit</c>, and under a small limit a larger fragment
/// is refused without being decoded. Pinned for a whole-occurrence (structural) fragment and a value-slot fragment, in
/// both shapes, and for an explicit <c>_archetype_details|raw</c>.
/// </summary>
public class SdtFragmentNodeLimitTests
{
    private const string Admin = "openEHR-EHR-ADMIN_ENTRY.sdt_fragment_nodes.v1";
    private const string Base = "\"ctx/language\": \"en\", \"ctx/territory\": \"US\", \"ctx/composer_name\": \"Silvia Blake\", \"ctx/time\": \"2021-01-01T10:00:00Z\"";

    /// <summary>The admin entry's tree holds a text element (<c>at0002</c>) and the open cluster <c>at0004</c>, which constrains nothing below it.</summary>
    private static WebTemplate Routed { get; } = WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Composition(OptXml.Root(
        "ADMIN_ENTRY",
        Admin,
        OptXml.Single("data", OptXml.Complex("ITEM_TREE", "at0001", OptXml.Multiple("items", OptXml.Element("at0002") + OptXml.Complex("CLUSTER", "at0004", upper: null)), lower: 1), 1, 1),
        OptXml.Term("at0000", "Admin") + OptXml.Term("at0001", "Tree") + OptXml.Term("at0002", "Text") + OptXml.Term("at0004", "Open")))));

    /// <summary>
    /// The structural fragment: the open cluster with <paramref name="elements"/> elements, written by the library as the
    /// cluster's whole-occurrence fragment. Each element is three canonical objects (itself, its name and its value). At
    /// 16 elements the need is 79: 29 for the staged occurrences (the cluster's included) and the objects built from fields,
    /// and 50 for the fragment's objects (the cluster, its name and three per element); the decoded cluster is not also
    /// charged as a built object.
    /// </summary>
    [Theory]
    [InlineData(false, 79)]
    [InlineData(true, 79)]
    public void GivenAStructuralFragment_WhenReadAtItsMeasuredNodeNeed_ThenAcceptedAndOneBelowIsNodeLimitAndEachObjectCounts(bool structured, int pinned)
    {
        int Need(int elements) => NodeNeed(Routed, structured, Cluster(structured, elements));

        int need = Need(16);

        (Need(32) - need).ShouldBe(3 * 16, "every element of the fragment is three canonical objects");
        AtNeedAndOneBelow(Routed, structured, Cluster(structured, 16), need);
        need.ShouldBe(pinned);
    }

    /// <summary>
    /// The value-slot fragment: the readback's composer as a party fragment with <paramref name="identifiers"/>
    /// identifiers, one object each. At 16 identifiers the need is 51: the readback's 35 (its pinned node need) with the
    /// composer counted as its fragment's 17 objects (the party and its identifiers) instead of one built value.
    /// </summary>
    [Theory]
    [InlineData(false, 51)]
    [InlineData(true, 51)]
    public void GivenAValueSlotFragment_WhenReadAtItsMeasuredNodeNeed_ThenAcceptedAndOneBelowIsNodeLimitAndEachObjectCounts(bool structured, int pinned)
    {
        WebTemplate template = Template(Case(LimitHarness.Observation));
        int Need(int identifiers) => NodeNeed(template, structured, Composer(structured, identifiers));

        int need = Need(16);

        (Need(32) - need).ShouldBe(16, "every identifier of the fragment is one canonical object");
        AtNeedAndOneBelow(template, structured, Composer(structured, 16), need);
        need.ShouldBe(pinned);
    }

    /// <summary>
    /// An explicit <c>_archetype_details|raw</c> on the composition is three canonical objects (the details, the archetype
    /// id and the template id); the details derived without it are the template's and cost no node.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenExplicitArchetypeDetails_WhenRead_ThenTheirThreeCanonicalObjectsAreCharged(bool structured)
    {
        string plain = Cluster(structured, 1);
        string explicitDetails = WithRootDetails(plain, structured);

        ReadAt(Routed, structured, explicitDetails, 200_000).Accepted();
        (NodeNeed(Routed, structured, explicitDetails) - NodeNeed(Routed, structured, plain)).ShouldBe(3);
    }

    /// <summary>
    /// Under a node limit just past what the document needs with a one-object fragment content, a fragment of n and of 2n
    /// objects is refused with <c>node-limit</c> before it is decoded. Doubling it adds no RM object and no copied text;
    /// what remains size-dependent is field reading's traversal stack of the borrowed fragment (24 bytes per queued
    /// container, charged as work before it is queued), so the growth stays below 64 bytes per added object where
    /// decoding cost about 1.8 KB (an identifier) and 6.8 KB (an element) per object.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void GivenALargeFragmentUnderATinyNodeLimit_WhenRead_ThenNodeLimitBeforeDecodingAnyOfItsObjects(bool structured, bool valueSlot)
    {
        WebTemplate template = valueSlot ? Template(Case(LimitHarness.Observation)) : Routed;
        string Document(int count) => valueSlot ? Composer(structured, count) : Cluster(structured, count);
        int limit = NodeNeed(template, structured, Document(1)) + 2;

        long single = RefusedAllocation(template, structured, Document(1000), limit);
        long doubled = RefusedAllocation(template, structured, Document(2000), limit);

        (doubled - single).ShouldBeLessThan(64 * 1000, $"n: {single} B, 2n: {doubled} B");
    }

    /// <summary>The routed composition, its text element read from fields, with the open cluster holding <paramref name="elements"/> elements, written in the shape.</summary>
    private static string Cluster(bool structured, int elements)
    {
        string root = Routed.Tree.Id;
        string text = NestedClusters.Key(Routed, Routed.Tree.SelfAndDescendants().Single(node => node.Id == "text"));
        Rm.Composition composition = CompositionHarness.ReadFlat(Routed, $$"""
            { {{Base}}, "{{root}}/category|code": "433", "{{root}}/category|value": "event", "{{root}}/category|terminology": "openehr",
              "{{text}}": "Some text" }
            """).Accepted();
        ((ItemTree)((AdminEntry)composition.Content![0]).Data!).Items!.Add(new Rm.Cluster
        {
            ArchetypeNodeId = "at0004",
            Name = new DvText { Value = "Open" },
            Items = [.. Enumerable.Range(0, elements).Select(index => (Item)new Element
            {
                ArchetypeNodeId = "at9999",
                Name = new DvText { Value = "Element" },
                Value = new DvText { Value = index.ToString(CultureInfo.InvariantCulture) },
            })],
        });

        string written = structured ? CompositionHarness.WriteStructured(Routed, composition) : CompositionHarness.WriteFlat(Routed, composition);
        CompositionHarness.RawFragment(JsonNode.Parse(written)!)["_type"]!.GetValue<string>().ShouldBe("CLUSTER");
        return written;
    }

    /// <summary>The observation readback with its composer replaced by a party fragment holding <paramref name="identifiers"/> identifiers.</summary>
    private static string Composer(bool structured, int identifiers) =>
        Wire(Case(LimitHarness.Observation), structured, wire => SdtReadLimitTests.AddRawComposer(wire, structured, "identifiers", new JsonArray(
            [.. Enumerable.Range(0, identifiers).Select(index => (JsonNode)new JsonObject { ["_type"] = "DV_IDENTIFIER", ["id"] = index.ToString(CultureInfo.InvariantCulture) })])));

    /// <summary><paramref name="written"/> with the composition's own archetype details as an explicit fragment.</summary>
    private static string WithRootDetails(string written, bool structured)
    {
        var details = new JsonObject
        {
            ["_type"] = "ARCHETYPED",
            ["archetype_id"] = new JsonObject { ["_type"] = "ARCHETYPE_ID", ["value"] = "openEHR-EHR-COMPOSITION.sdt_inline.v1" },
            ["template_id"] = new JsonObject { ["_type"] = "TEMPLATE_ID", ["value"] = "sdt_inline.v1" },
            ["rm_version"] = "1.0.4",
        };
        JsonObject wire = JsonNode.Parse(written)!.AsObject();
        string root = Routed.Tree.Id;
        if (structured)
        {
            wire[root]!["_archetype_details"] = new JsonArray(new JsonObject { ["|raw"] = details });
        }
        else
        {
            wire[root + "/_archetype_details|raw"] = details;
        }

        return wire.ToJsonString();
    }

    private static SdtReadResult ReadAt(WebTemplate template, bool structured, string json, int maxNodes) =>
        Read(template, structured, json, Options(options => options with { MaxNodes = maxNodes }));

    private static int NodeNeed(WebTemplate template, bool structured, string json) =>
        SmallestAccepted(maxNodes => ReadAt(template, structured, json, maxNodes), 1, 200_000, "node-limit");

    private static void AtNeedAndOneBelow(WebTemplate template, bool structured, string json, int need)
    {
        ReadAt(template, structured, json, need).Accepted();
        ReadAt(template, structured, json, need - 1).Issues.ShouldHaveSingleItem().Code.ShouldBe("node-limit");
    }

    /// <summary>The fewest bytes a read of <paramref name="json"/> allocates, parsed beforehand; the read must be refused with <c>node-limit</c>.</summary>
    private static long RefusedAllocation(WebTemplate template, bool structured, string json, int maxNodes)
    {
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 512 });
        SdtFormatOptions options = CompositionHarness.Options(Options(o => o with { MaxNodes = maxNodes }));
        SdtReadResult Read() => structured
            ? CompositionHarness.Structured.Read(document.RootElement, template, options)
            : CompositionHarness.Flat.Read(document.RootElement, template, options);

        SdtReadResult refused = Read();
        refused.IsSuccess.ShouldBeFalse();
        refused.Issues.ShouldHaveSingleItem().Code.ShouldBe("node-limit");
        return Allocated(() => Read());
    }
}
