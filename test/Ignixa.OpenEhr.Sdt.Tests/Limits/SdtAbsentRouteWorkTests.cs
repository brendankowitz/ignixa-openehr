// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Emission;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Tests.Compositions;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// R40e C005: the writer and the fragment check project an owner's child routes and group them by attribute on every
/// occurrence of the owner, and only populated members paid for their candidates. The child routes are now paid before
/// they are projected and grouped, and the writer's template-order pass before it scans them, so routes of absent or empty
/// optional members cost work on every occurrence; the order of what is written is unchanged.
/// </summary>
public class SdtAbsentRouteWorkTests
{
    private const int Occurrences = 8;

    [Fact]
    public void GivenRepeatedOwnersWithManyAbsentOptionalChildren_WhenWritten_ThenEveryOwnersRoutesCostWork()
    {
        long Work(int children)
        {
            WebTemplate template = Template(children);
            var ledger = new SdtLedger(CompositionHarness.Options());
            SdtEmitter.Emit(Read(template), template, ledger);
            return ledger.Work;
        }

        // Eight more absent children per cluster occurrence. Before, only the populated child paid for them, as candidates
        // (72 in all); now each is also paid when the owner's routes are projected, grouped and scanned in template order.
        (Work(16) - Work(8)).ShouldBe(72 + (Occurrences * 8 * 3));
    }

    [Fact]
    public void GivenRepeatedOwnersWithManyAbsentOptionalChildrenInAFragment_WhenRead_ThenEveryOwnersRoutesCostWorkAndOneUnitBelowTheNeedIsRefused()
    {
        int Need(int children, out string flat, out WebTemplate template)
        {
            WebTemplate generated = Template(children);
            string written = Fragment(generated);
            (flat, template) = (written, generated);
            return LimitHarness.SmallestAccepted(work => CompositionHarness.ReadFlat(generated, written, new SdtFormatOptions { MaxWorkUnits = work }), 1, 4_000_000, "work-limit");
        }

        int few = Need(8, out _, out _);
        int many = Need(16, out string flat, out WebTemplate template);

        // Before, only the populated child paid for the eight more candidates per occurrence (64 in all); now each route is
        // also paid when the owner's routes are projected and grouped.
        (many - few).ShouldBe((Occurrences * 8) + (Occurrences * 8 * 2));
        CompositionHarness.ReadFlat(template, flat, new SdtFormatOptions { MaxWorkUnits = many - 1 }).Refused().Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenTwoPopulatedChildrenPerOwner_WhenWritten_ThenTheyAreWrittenInTemplateOrder()
    {
        WebTemplate template = Template(8);

        string flat = CompositionHarness.WriteFlat(template, Read(template, populated: [5, 0]));

        int first = flat.IndexOf("/leaf_0", StringComparison.Ordinal);
        int sixth = flat.IndexOf("/leaf_5", StringComparison.Ordinal);
        (first >= 0 && sixth > first).ShouldBeTrue();
    }

    /// <summary>The composition with <see cref="Occurrences"/> clusters, each holding its <paramref name="populated"/> leaves (the first by default).</summary>
    private static Rm.Composition Read(WebTemplate template, int[]? populated = null)
    {
        populated ??= [0];
        var flat = new StringBuilder("""{ "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/time": "2021-01-01T10:00:00Z", """);
        flat.Append(CultureInfo.InvariantCulture, $"\"{template.Tree.Id}/category|code\": \"433\", \"{template.Tree.Id}/category|terminology\": \"openehr\", \"{template.Tree.Id}/category|value\": \"event\"");
        WebTemplateNode cluster = template.Tree.SelfAndDescendants().Single(node => node.RmType == "CLUSTER");
        foreach (int leaf in populated)
        {
            WebTemplateNode node = cluster.Children.Single(child => child.Id == "leaf_" + leaf.ToString(CultureInfo.InvariantCulture));
            string key = NestedClusters.Key(template, node);
            for (int occurrence = 0; occurrence < Occurrences; occurrence++)
            {
                string indexed = key.Replace(cluster.Id + ":0", cluster.Id + ":" + occurrence.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
                flat.Append(CultureInfo.InvariantCulture, $", \"{indexed}\": \"x\"");
            }
        }

        return CompositionHarness.ReadFlat(template, flat.Append(" }").ToString(), new SdtFormatOptions { MaxWorkUnits = int.MaxValue }).Accepted();
    }

    /// <summary>The FLAT document of <see cref="Read"/>'s composition with its entry written as one fragment.</summary>
    private static string Fragment(WebTemplate template)
    {
        Rm.Composition composition = Read(template);

        // A non-derived name on the hidden item tree: the entry is written as one fragment holding every cluster.
        ((AdminEntry)composition.Content![0]).Data!.Name = new DvText { Value = "Other tree" };
        string flat = CompositionHarness.WriteFlat(template, composition);
        flat.ShouldContain("|raw");
        return flat;
    }

    /// <summary>An admin entry whose item tree repeats a cluster of <paramref name="children"/> optional text elements, <c>leaf_0</c>, <c>leaf_1</c>, ...</summary>
    private static WebTemplate Template(int children)
    {
        string[] codes = [.. Enumerable.Range(0, children).Select(index => "at" + (1000 + index).ToString(CultureInfo.InvariantCulture))];
        string items = Complex("CLUSTER", "at0001", Multiple("items", string.Concat(codes.Select(code => Element(code)))), upper: null);
        string terms = Term("at0000", "Admin") + Term("at0998", "Tree") + Term("at0001", "Group")
            + string.Concat(codes.Select((code, index) => Term(code, "Leaf " + index.ToString(CultureInfo.InvariantCulture))));
        string entry = Root("ADMIN_ENTRY", "openEHR-EHR-ADMIN_ENTRY.sdt_absent.v1", Single("data", Complex("ITEM_TREE", "at0998", Multiple("items", items), lower: 1), 1, 1), terms);
        return WebTemplateGenerator.Generate(OptFixtures.Parse(Composition(entry)));
    }
}
