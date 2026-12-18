// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// In-memory templates (original MIT test content) whose admin entry's item tree nests <c>depth</c> repeatable
/// clusters, the innermost holding a repeatable text element <c>leaf</c>, and FLAT documents filling them: depth and
/// width on demand for limit and scaling tests.
/// </summary>
internal static class NestedClusters
{
    private const string Base = "\"ctx/language\": \"en\", \"ctx/territory\": \"US\", \"ctx/composer_name\": \"Silvia Blake\", \"ctx/time\": \"2021-01-01T10:00:00Z\"";

    /// <summary>The template with <paramref name="depth"/> nested clusters in the item tree of an admin entry.</summary>
    public static WebTemplate Template(int depth)
    {
        string items = Element("at0999", upper: null);
        var terms = new StringBuilder(Term("at0000", "Admin") + Term("at0998", "Tree") + Term("at0999", "Leaf"));
        for (int level = depth; level >= 1; level--)
        {
            string code = "at" + level.ToString("0000", System.Globalization.CultureInfo.InvariantCulture);
            items = Complex("CLUSTER", code, Multiple("items", items), upper: null);
            terms.Append(Term(code, "C" + level.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        string entry = Root("ADMIN_ENTRY", "openEHR-EHR-ADMIN_ENTRY.sdt_nested.v1", Single("data", Complex("ITEM_TREE", "at0998", Multiple("items", items), lower: 1), 1, 1), terms.ToString());
        return WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Composition(entry)));
    }

    /// <summary>The FLAT key prefix of the leaf element (every repeatable level at index 0), without the leaf's index.</summary>
    public static string LeafPrefix(WebTemplate template)
    {
        var key = new StringBuilder(template.Tree.Id);
        WebTemplateNode node = template.Tree;
        while (node.Kind != WebTemplateNodeKind.ElementValue)
        {
            node = node.Children.Single(child => child.RmType is "ADMIN_ENTRY" or "CLUSTER" || child.Kind == WebTemplateNodeKind.ElementValue);
            key.Append('/').Append(node.Id).Append(node.Kind == WebTemplateNodeKind.ElementValue || node.Max == 1 ? string.Empty : ":0");
        }

        return key.ToString();
    }

    /// <summary>The FLAT key of the first occurrence of <paramref name="target"/>: each node on the way at index 0 where it repeats.</summary>
    public static string Key(WebTemplate template, WebTemplateNode target)
    {
        List<WebTemplateNode> chain = Chain(template.Tree, target) ?? throw new InvalidOperationException("The node is not in the template.");
        return string.Join('/', chain.Select((node, position) => position == 0 || node.Max == 1 ? node.Id : node.Id + ":0"));

        static List<WebTemplateNode>? Chain(WebTemplateNode from, WebTemplateNode to) =>
            ReferenceEquals(from, to) ? [from] : from.Children.Select(child => Chain(child, to)).FirstOrDefault(found => found is not null) is { } below ? [from, .. below] : null;
    }

    /// <summary>A FLAT document with <paramref name="leaves"/> leaf occurrences, each holding <paramref name="value"/>.</summary>
    public static string Flat(WebTemplate template, int leaves, string value = "x")
    {
        string prefix = LeafPrefix(template);
        var flat = new StringBuilder("{ ").Append(Base)
            .Append($", \"{template.Tree.Id}/category|code\": \"433\", \"{template.Tree.Id}/category|terminology\": \"openehr\", \"{template.Tree.Id}/category|value\": \"event\"");
        for (int index = 0; index < leaves; index++)
        {
            flat.Append($", \"{prefix}:{index}\": ").Append(System.Text.Json.JsonSerializer.Serialize(value));
        }

        return flat.Append(" }").ToString();
    }

    /// <summary>The composition of <see cref="Flat"/>, read with roomy limits.</summary>
    public static Rm.Composition Composition(WebTemplate template, int leaves, string value = "x") =>
        CompositionHarness.ReadFlat(template, Flat(template, leaves, value), new SdtFormatOptions { MaxWorkUnits = int.MaxValue }).Accepted();
}
