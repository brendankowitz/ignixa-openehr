// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// R40e C004, closed by the identifier limits: matching an element to a route compares node-id predicates, and the
/// comparison count was paid but not the width of equal-length ids. Every predicate is now a template node id of at most
/// 256 characters (refused past it when the template is parsed) and every node id a fragment or a written composition
/// holds is at most 256 too (<c>value-limit</c>), so each comparison is a small constant. At the limit, ids of one length
/// that differ only at their end still select their own routes, same-id siblings are still told apart by name, and a
/// longer id in a nested fragment or a written composition is refused.
/// </summary>
public class CompositionNodeIdLimitTests
{
    private const int Limit = 256;

    private static readonly string First = "at" + new string('0', Limit - 3) + "1";
    private static readonly string Second = "at" + new string('0', Limit - 3) + "2";
    private static readonly string Named = "at" + new string('0', Limit - 3) + "3";

    private static readonly WebTemplate Template = Build();

    [Fact]
    public void GivenNodeIdsAtTheLimitDifferingOnlyAtTheirEnd_WhenReadAndWrittenBack_ThenEachElementKeepsItsOwnRouteAndName()
    {
        Rm.Composition composition = CompositionHarness.ReadFlat(Template, Document()).Accepted();

        Items(composition).Select(element => (element.ArchetypeNodeId, element.Name!.Value, ((DvText)element.Value!).Value))
            .ShouldBe([(First, "First", "a"), (Second, "Second", "b"), (Named, "n0", "c"), (Named, "n1", "d")], ignoreOrder: true);
        string flat = CompositionHarness.WriteFlat(Template, composition);
        CompositionHarness.Canonical(CompositionHarness.ReadFlat(Template, flat).Accepted()).ShouldBe(CompositionHarness.Canonical(composition));
    }

    [Fact]
    public void GivenANestedFragmentWhoseElementNodeIdIsOneOverTheLimit_WhenRead_ThenValueLimit()
    {
        Rm.Composition composition = CompositionHarness.ReadFlat(Template, Document()).Accepted();

        // A non-derived name on the hidden item tree: the entry is written as one fragment holding every element.
        ((AdminEntry)composition.Content![0]).Data!.Name = new DvText { Value = "Other tree" };
        string flat = CompositionHarness.WriteFlat(Template, composition);
        flat.ShouldContain("|raw");

        CompositionHarness.ReadFlat(Template, flat).Accepted();
        SdtIssue refusal = CompositionHarness.ReadFlat(Template, flat.Replace(First, First + "1", StringComparison.Ordinal)).Refused();
        refusal.Code.ShouldBe("value-limit");
        refusal.Kind.ShouldBe(SdtIssueKind.Limit);
    }

    [Fact]
    public void GivenACompositionWhoseElementNodeIdIsOneOverTheLimit_WhenWritten_ThenValueLimitInBothShapes()
    {
        Rm.Composition composition = CompositionHarness.ReadFlat(Template, Document()).Accepted();
        Items(composition)[0].ArchetypeNodeId += "1";

        CompositionHarness.WriteRefusal(Template, composition).Code.ShouldBe("value-limit");
        CompositionHarness.WriteRefusal(Template, composition, structured: true).Code.ShouldBe("value-limit");
    }

    private static List<Element> Items(Rm.Composition composition) =>
        [.. ((ItemTree)((AdminEntry)composition.Content![0]).Data!).Items!.Cast<Element>()];

    private static string Document()
    {
        WebTemplateNode[] leaves = [.. Template.Tree.SelfAndDescendants().Where(node => node.Kind == WebTemplateNodeKind.ElementValue)];
        string[] values = ["a", "b", "c", "d"];
        var flat = new StringBuilder("""{ "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/time": "2021-01-01T10:00:00Z", """);
        flat.Append($"\"{Template.Tree.Id}/category|code\": \"433\", \"{Template.Tree.Id}/category|terminology\": \"openehr\", \"{Template.Tree.Id}/category|value\": \"event\"");
        for (int index = 0; index < leaves.Length; index++)
        {
            flat.Append($", \"{NestedClusters.Key(Template, leaves[index])}\": \"{values[index]}\"");
        }

        return flat.Append(" }").ToString();
    }

    private static WebTemplate Build()
    {
        string items = Element(First) + Element(Second) + Element(Named, attributes: NameList(false, "n0", "n1"));
        string terms = Term("at0000", "Admin") + Term("at0998", "Tree") + Term(First, "First") + Term(Second, "Second") + Term(Named, "Named");
        string entry = Root("ADMIN_ENTRY", "openEHR-EHR-ADMIN_ENTRY.sdt_ids.v1", Single("data", Complex("ITEM_TREE", "at0998", Multiple("items", items), lower: 1), 1, 1), terms);
        return WebTemplateGenerator.Generate(OptFixtures.Parse(Composition(entry)));
    }
}
