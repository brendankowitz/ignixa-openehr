// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Construction;
using Ignixa.OpenEhr.Sdt.Formats.Context;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Tests.Compositions;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// R40e C008: the materializer groups a staged object's children by RM attribute before it checks that each attribute
/// exists, and a linear search per child made distinct attributes quadratic. The groups come from an ordinal index now:
/// one probe per child, the groups in first-seen order and each group's children in staged order, so the first
/// unknown attribute reported is the same one.
/// </summary>
public class SdtAttributeGroupingTests
{
    [Theory]
    [InlineData(1_000)]
    [InlineData(4_000)]
    public void GivenDistinctShortAttributesWithInterleavedRepeats_WhenGrouped_ThenEachChildIsOneProbeOfTheIndex(int distinct)
    {
        // Each name twice, the repeats interleaved after all first occurrences: 2 x distinct children.
        string[] children = [.. Enumerable.Range(0, distinct).Select(Name), .. Enumerable.Range(0, distinct).Select(Name)];
        var comparer = new CountingComparer();

        var groups = SdtOrderedGroups.Group(children, child => child, comparer);

        groups.Count.ShouldBe(distinct);
        comparer.Comparisons.ShouldBeLessThanOrEqualTo(children.Length);
        comparer.Hashes.ShouldBe(children.Length);
    }

    [Fact]
    public void GivenInterleavedChildren_WhenGrouped_ThenGroupsAreInFirstSeenOrderAndEachGroupInStagedOrder()
    {
        (string Attribute, int Order)[] children = [("b", 0), ("a", 1), ("b", 2), ("c", 3), ("a", 4), ("b", 5)];

        var groups = SdtOrderedGroups.Group(children, child => child.Attribute, StringComparer.Ordinal);

        groups.Select(group => (group.Name, string.Join(",", group.Items.Select(item => item.Order))))
            .ShouldBe([("b", "0,2,5"), ("a", "1,4"), ("c", "3")]);
    }

    [Fact]
    public void GivenAttributesDifferingOnlyInCase_WhenGrouped_ThenTheyAreSeparateGroups() =>
        SdtOrderedGroups.Group(["items", "Items", "items"], child => child, StringComparer.Ordinal).Select(group => group.Items.Count).ShouldBe([2, 1]);

    /// <summary>
    /// M6b: the probes above are the helper's; this reads a document through the materializer, so grouping there by any
    /// other means (the inline <c>FindIndex</c> the helper replaced) fails here: it either bypasses the attribute-name
    /// comparer, so no child is hashed, or compares each child with every group so far.
    /// </summary>
    [Theory]
    [InlineData(1_000)]
    [InlineData(2_000)]
    public void GivenASectionWithManyDistinctUnknownAttributes_WhenMaterialized_ThenEachStagedChildIsOneProbeOfTheGroupingIndex(int distinct)
    {
        // The template admits an element under each of `distinct` attributes a SECTION does not have; one value each stages
        // that many children of the section, grouped before the first unknown attribute is refused. The composition's own
        // two children (its category and content) are grouped first.
        WebTemplate template = DistinctAttributes(distinct);
        string flat = Document(template, distinct);
        CompositionHarness.ReadFlat(template, flat).Refused().Code.ShouldBe("unsupported-template");

        using JsonDocument document = JsonDocument.Parse(flat);
        SdtStagingResult staged = SdtStaging.Flat(document.RootElement, template, CompositionHarness.Options());
        staged.Issue.ShouldBeNull();
        var comparer = new CountingComparer();

        Should.Throw<SdtRefusalException>(() => SdtMaterializer.Materialize(staged.Document!, SdtContextResolver.Resolve(staged.Document!, staged.Ledger), staged.Ledger, comparer))
            .Issue.Code.ShouldBe("unsupported-template");

        // At most one comparison and exactly one hash per child: no child is compared with every group so far, and none
        // bypasses the index.
        comparer.Comparisons.ShouldBeLessThanOrEqualTo(distinct + 2);
        comparer.Hashes.ShouldBe(distinct + 2);
    }

    private static string Name(int index) => "a" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A composition whose content section holds one text element under each of the attributes <c>a0</c>, <c>a1</c>, ….</summary>
    private static WebTemplate DistinctAttributes(int count)
    {
        string NodeId(int index) => "at" + (index + 1).ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
        string attributes = string.Concat(Enumerable.Range(0, count).Select(index => Single(Name(index), Element(NodeId(index)))));
        string terms = Term("at0000", "Section") + string.Concat(Enumerable.Range(0, count).Select(index => Term(NodeId(index), "E" + Name(index))));
        return WebTemplateGenerator.Generate(OptFixtures.Parse(Composition(
            Root("SECTION", "openEHR-EHR-SECTION.sdt_attributes.v1", attributes, terms),
            Single("category", CodedText("openehr", "431"), 1, 1))));
    }

    /// <summary>A FLAT document with a value for each element of the content section (each element is collapsed into its value's node).</summary>
    private static string Document(WebTemplate template, int count)
    {
        WebTemplateNode section = template.Tree.Children.Single(node => node.RmType == "SECTION");
        section.Children.Count.ShouldBe(count);
        var flat = new StringBuilder("""{ "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/time": "2021-04-01T12:40:31Z", """);
        flat.Append(System.Globalization.CultureInfo.InvariantCulture, $"\"{template.Tree.Id}/category|code\": \"431\", \"{template.Tree.Id}/category|terminology\": \"openehr\", \"{template.Tree.Id}/category|value\": \"persistent\"");
        foreach (WebTemplateNode element in section.Children)
        {
            flat.Append(System.Globalization.CultureInfo.InvariantCulture, $", \"{template.Tree.Id}/{section.Id}/{element.Id}\": \"a\"");
        }

        return flat.Append('}').ToString();
    }

    private sealed class CountingComparer : IEqualityComparer<string>
    {
        public int Hashes { get; private set; }

        public int Comparisons { get; private set; }

        public bool Equals(string? x, string? y)
        {
            Comparisons++;
            return string.Equals(x, y, StringComparison.Ordinal);
        }

        public int GetHashCode([DisallowNull] string obj)
        {
            Hashes++;
            return StringComparer.Ordinal.GetHashCode(obj);
        }
    }
}
