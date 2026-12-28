// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml;
using System.Xml.Linq;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// The per-element namespace index: it answers like LINQ to XML's ancestor walk, and it is built by one
/// pass whose work is bounded by the elements and declarations, not by depth.
/// </summary>
public class ParseScopeTests(ITestOutputHelper output)
{
    private const string Xmlns = "http://www.w3.org/2000/xmlns/";

    [Fact]
    public void GivenTheCnfCorpus_WhenIndexed_ThenEveryElementResolvesEveryPrefixAsLinqToXmlDoes()
    {
        var compared = 0;
        var maxDepth = 0;
        foreach (var name in Fixtures.Valid.Concat(Fixtures.Invalid))
        {
            XDocument document;
            try
            {
                document = XDocument.Load(Fixtures.FullPath(name), LoadOptions.SetLineInfo);
            }
            catch (XmlException)
            {
                continue;
            }

            Mismatches(document, TemplateXml.Load(Fixtures.FullPath(name))).ShouldBeEmpty(name);
            compared += document.Descendants().Count();
            maxDepth = Math.Max(maxDepth, document.Descendants().Max(e => e.Ancestors().Count() + 1));
        }

        output.WriteLine($"CNF corpus: {compared} elements compared, observed maximum XML element depth {maxDepth}.");
        compared.ShouldBeGreaterThan(1000);
        maxDepth.ShouldBeLessThanOrEqualTo(OperationalTemplateParser.MaxElementDepth);
    }

    [Fact]
    public void GivenShadowingUndeclarationAndSiblings_WhenIndexed_ThenEachElementSeesItsNearestDeclarations()
    {
        const string xml =
            "<a xmlns='urn:d1' xmlns:p='urn:p1' xmlns:q='urn:q1'>" +
            "<b xmlns='' xmlns:p='urn:p2'><c><d xmlns='urn:d3'/></c></b>" +
            "<e/>" +
            "</a>";
        var a = TemplateXml.Parse(xml);
        var b = a.Elements().First();
        var c = b.Elements().Single();
        var d = c.Elements().Single();
        var e = a.Elements().Last();

        Mismatches(XDocument.Parse(xml), a).ShouldBeEmpty();

        string?[] Seen(TemplateXmlElement element) =>
        [
            Resolve(element, null), Resolve(element, "p"), Resolve(element, "q"), Resolve(element, "r"),
        ];

        Seen(a).ShouldBe(["urn:d1", "urn:p1", "urn:q1", null]);
        Seen(b).ShouldBe(["", "urn:p2", "urn:q1", null]);
        Seen(c).ShouldBe(["", "urn:p2", "urn:q1", null]);
        Seen(d).ShouldBe(["urn:d3", "urn:p2", "urn:q1", null]);
        Seen(e).ShouldBe(["urn:d1", "urn:p1", "urn:q1", null]);
    }

    [Fact]
    public void GivenTheXmlAndXmlnsPrefixes_WhenIndexed_ThenTheyAreAlwaysBound()
    {
        var root = TemplateXml.Parse("<a/>");

        Mismatches(XDocument.Parse("<a/>"), root).ShouldBeEmpty();

        Resolve(root, "xml").ShouldBe("http://www.w3.org/XML/1998/namespace");
        Resolve(root, "xmlns").ShouldBe("http://www.w3.org/2000/xmlns/");
    }

    [Fact]
    public void GivenAnIndexedElement_WhenResolvingXsiType_ThenTheIndexAnswersWithoutWalkingAncestors()
    {
        var root = TemplateXml.Indexed(
            "<a xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xmlns:oe='http://schemas.openehr.org/v1'>" +
            "<b><c xsi:type='oe:T'/></b></a>");
        var c = root.DescendantsAndSelf().Single(e => e.LocalName == "c");

        // The tree has no parent links, so the declarations on c's ancestors are reachable only through its index.
        typeof(TemplateXmlElement).GetProperty("Parent").ShouldBeNull();
        XsiType.TryResolveLeafItem(c).ShouldBe("T");
    }

    [Fact]
    public void GivenADefaultElementWithAncestorOnlyDeclarations_WhenMadeSelfContained_ThenInheritedNamesStillResolve()
    {
        var root = TemplateXml.Indexed(
            "<a xmlns='urn:default' xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xmlns:oe='http://schemas.openehr.org/v1'>" +
            "<b xmlns:oe='urn:shadowed'><c xsi:type='oe:T'><value>x</value></c></b>" +
            "<d xsi:type='oe:U'/>" +
            "</a>");
        var c = root.DescendantsAndSelf().Single(e => e.LocalName == "c");
        var d = root.Elements().Last();
        c.Attributes.Any(a => a.IsNamespaceDeclaration).ShouldBeFalse();

        var reparsed = XElement.Parse(OperationalTemplateParser.SelfContainedXml(c, int.MaxValue));

        var type = reparsed.Attribute(XName.Get("type", "http://www.w3.org/2001/XMLSchema-instance"))!.Value;
        type.ShouldBe("oe:T");
        reparsed.GetNamespaceOfPrefix("oe")!.NamespaceName.ShouldBe("urn:shadowed");
        reparsed.GetDefaultNamespace().NamespaceName.ShouldBe("urn:default");
        reparsed.Elements().Single().Name.ShouldBe((XNamespace)"urn:default" + "value");

        // The sibling resolves the outer binding of the same prefix.
        var sibling = XElement.Parse(OperationalTemplateParser.SelfContainedXml(d, int.MaxValue));
        sibling.GetNamespaceOfPrefix("oe")!.NamespaceName.ShouldBe("http://schemas.openehr.org/v1");
        sibling.GetDefaultNamespace().NamespaceName.ShouldBe("urn:default");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(500)]
    public void GivenNestedElementsEachDeclaringNamespaces_WhenIndexed_ThenWorkIsOneVisitPerElementAndDeclaration(int depth)
    {
        var root = TemplateXml.Parse(Nested(depth, declarationsPerElement: 2));
        var deepest = Deepest(root);

        var visits = 0;
        ParseScope.Build(root, new DiagnosticBudget(), () => visits++);

        visits.ShouldBe(depth * (1 + 2));
        Resolve(deepest, "p0_0").ShouldBe("urn:p0_0");
        Resolve(deepest, $"p{depth - 1}_1").ShouldBe($"urn:p{depth - 1}_1");
    }

    [Fact]
    public void GivenNestedDeclaringElements_WhenResolving_ThenEachScopeIsProbedOnceNotItsDeclarations()
    {
        const int depth = 500;
        const int declarationsPerElement = 8;
        var deepest = Deepest(TemplateXml.Indexed(Nested(depth, declarationsPerElement)));
        var scope = ParseScope.Of(deepest);

        Probes(scope, "p499_0").ShouldBe(1);
        Probes(scope, "p250_7").ShouldBe(depth - 250);
        Probes(scope, "p0_0").ShouldBe(depth);
        Probes(scope, "undeclared").ShouldBe(depth);
        Probes(scope, null).ShouldBe(depth);

        // The visit count is per scope, so a scope's own declarations are never scanned: an inherited scope
        // holding many declarations is still one probe.
        var wide = "<a" + Declare("w", 100) + ">" + string.Concat(Enumerable.Repeat("<b>", 300)) +
            string.Concat(Enumerable.Repeat("</b>", 300)) + "</a>";
        var leaf = Deepest(TemplateXml.Indexed(wide));
        Probes(ParseScope.Of(leaf), "w0").ShouldBe(1);
        Probes(ParseScope.Of(leaf), "undeclared").ShouldBe(1);

        static int Probes(ParseScope scope, string? prefix)
        {
            var probes = 0;
            scope.NamespaceName(prefix, () => probes++);
            return probes;
        }
    }

    [Fact]
    public void GivenADeclarationHeavySkippedSubtree_WhenIndexed_ThenAllocationIsLinearInElementsAndDeclarations()
    {
        // 300 nested elements declaring 8 prefixes each: 2,400 declarations, each nearer one shadowing nothing.
        // Retaining the inherited declarations at every element would allocate a copied or path-copied map per
        // declaration (on the order of a kilobyte each); keeping only an element's own declarations costs the
        // dictionary entry plus a fixed share of the scope.
        const int depth = 300;
        const int declarationsPerElement = 8;
        ParseScope.Build(TemplateXml.Parse(Nested(depth, declarationsPerElement)), new DiagnosticBudget());
        var root = TemplateXml.Parse(Nested(depth, declarationsPerElement));
        var budget = new DiagnosticBudget();

        var before = GC.GetAllocatedBytesForCurrentThread();
        ParseScope.Build(root, budget);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        const int declarations = depth * declarationsPerElement;
        output.WriteLine($"{allocated} bytes for {depth} elements and {declarations} declarations: {allocated / declarations} per declaration.");
        allocated.ShouldBeLessThan(declarations * 320L + depth * 512L);
    }

    [Fact]
    public void GivenDefaultAndPrefixedDeclarations_WhenListed_ThenEachKeepsItsDeclarationName()
    {
        var b = TemplateXml.Indexed("<a xmlns='urn:d' xmlns:p='urn:p'><b xmlns:p='urn:p2'/></a>").Elements().Single();

        ParseScope.Of(b).DeclarationsNearestFirst().ShouldNotBeNull().Select(a => (a.NamespaceUri, a.LocalName, a.Value)).ShouldBe(
        [
            (Xmlns, "p", "urn:p2"),
            (string.Empty, "xmlns", "urn:d"),
        ]);
    }

    [Fact]
    public void GivenMoreThanTheLimitOfDistinctDeclarations_WhenListed_ThenItStopsAndReportsOverTheLimit()
    {
        var limit = ParseScope.MaxDeclarations;
        var atLimit = TemplateXml.Indexed($"<a{Declare("p", limit)}/>");
        var overLimit = TemplateXml.Indexed($"<a{Declare("p", limit + 1)}/>");
        var shadowed = TemplateXml.Indexed($"<a{Declare("p", limit)}><b{Declare("p", limit)}/></a>");

        ParseScope.Of(atLimit).DeclarationsNearestFirst().ShouldNotBeNull().Count.ShouldBe(limit);
        ParseScope.Of(overLimit).DeclarationsNearestFirst().ShouldBeNull();
        ParseScope.Of(shadowed.Elements().Single()).DeclarationsNearestFirst().ShouldNotBeNull().Count.ShouldBe(limit);
    }

    [Fact]
    public void GivenADefaultNamespace_WhenResolvingAnEmptyOrBuiltInPrefix_ThenTheDefaultKeyIsNotConsulted()
    {
        var a = TemplateXml.Indexed("<a xmlns='urn:d'/>");

        Resolve(a, null).ShouldBe("urn:d");
        Resolve(a, string.Empty).ShouldBeNull();
        Resolve(a, "xml").ShouldBe("http://www.w3.org/XML/1998/namespace");
    }

    [Fact]
    public void GivenAnElementOfAnIndexedDocument_WhenReportingAnError_ThenItsScopesBudgetIsChargedWithoutTheDocument()
    {
        var b = TemplateXml.Indexed("<a><b x='1'>text</b></a>", new DiagnosticBudget(DiagnosticBudget.Reserve)).Elements().Single();
        var x = b.FindAttribute(string.Empty, "x")!;

        ParserDiagnostics.Error(b, "a reason that cannot fit").Message.ShouldContain(DiagnosticBudget.Truncated);
        ParserDiagnostics.Error(b, x.Line, x.Position, "a reason that cannot fit").Message.ShouldContain(DiagnosticBudget.Truncated);

        var other = TemplateXml.Indexed("<a><b/></a>", new DiagnosticBudget()).Elements().Single();

        ParserDiagnostics.Error(other, "a reason that fits").Message.ShouldContain("a reason that fits");
    }

    [Fact]
    public void GivenAWideFlatSubtree_WhenIndexed_ThenTheWalkHoldsOneFramePerOpenAncestor()
    {
        // A skipped metadata element with many children: the walk keeps one frame per open ancestor, not one per sibling.
        const int siblings = 100_000;
        var root = TemplateXml.Parse("<a><description>" + string.Concat(Enumerable.Repeat("<b/>", siblings)) + "</description></a>");
        var (visits, most) = (0, 0);

        ParseScope.Build(root, new DiagnosticBudget(), () => visits++, frames => most = Math.Max(most, frames));

        most.ShouldBeLessThanOrEqualTo(3);
        visits.ShouldBe(siblings + 2);
    }

    [Fact]
    public void GivenAnElementThatWasNotIndexed_WhenReadingItsScope_ThenItFails()
    {
        var root = TemplateXml.Parse("<a/>");

        Should.Throw<InvalidOperationException>(() => ParseScope.Of(root));
        ParseScope.Build(root, new DiagnosticBudget());
        Should.Throw<InvalidOperationException>(() => ParseScope.Build(root, new DiagnosticBudget()));
    }

    private static string Declare(string prefix, int count) =>
        string.Concat(Enumerable.Range(0, count).Select(i => $" xmlns:{prefix}{i}='urn:{prefix}{i}'"));

    // A chain of depth elements, element i declaring prefixes p{i}_0.. p{i}_{n-1}.
    private static string Nested(int depth, int declarationsPerElement)
    {
        var xml = new System.Text.StringBuilder();
        for (var i = 0; i < depth; i++)
        {
            xml.Append($"<e{i}");
            for (var j = 0; j < declarationsPerElement; j++)
            {
                xml.Append($" xmlns:p{i}_{j}='urn:p{i}_{j}'");
            }

            xml.Append('>');
        }

        for (var i = depth - 1; i >= 0; i--)
        {
            xml.Append($"</e{i}>");
        }

        return xml.ToString();
    }

    private static TemplateXmlElement Deepest(TemplateXmlElement root)
    {
        var element = root;
        while (element.Elements().SingleOrDefault() is { } child)
        {
            element = child;
        }

        return element;
    }

    private static string? Resolve(TemplateXmlElement element, string? prefix) => ParseScope.Of(element).NamespaceName(prefix);

    // Where the index disagrees with LINQ to XML's ancestor walk, for every element and every declared prefix.
    private static List<string> Mismatches(XDocument document, TemplateXmlElement root)
    {
        var visits = 0;
        ParseScope.Build(root, new DiagnosticBudget(), () => visits++);
        var expectedRoot = document.Root!;
        visits.ShouldBe(expectedRoot.DescendantsAndSelf().Sum(element =>
            1 + element.Attributes().Count(attribute => attribute.IsNamespaceDeclaration)));
        string[] prefixes =
        [
            .. expectedRoot.DescendantsAndSelf().Attributes()
                .Where(a => a.IsNamespaceDeclaration && a.Name.Namespace == XNamespace.Xmlns)
                .Select(a => a.Name.LocalName)
                .Distinct(),
            "undeclared", "xml", "xmlns",
        ];
        var mismatches = new List<string>();
        foreach (var (expected, element) in expectedRoot.DescendantsAndSelf().Zip(root.DescendantsAndSelf(), (x, t) => (x, t)))
        {
            expected.Name.LocalName.ShouldBe(element.LocalName);
            Compare(element, null, expected.GetDefaultNamespace().NamespaceName);
            foreach (var prefix in prefixes)
            {
                Compare(element, prefix, expected.GetNamespaceOfPrefix(prefix)?.NamespaceName);
            }
        }

        return mismatches;

        void Compare(TemplateXmlElement element, string? prefix, string? expected)
        {
            var actual = Resolve(element, prefix);
            if (actual != expected)
            {
                mismatches.Add($"{element.LocalName} line {element.Line} prefix '{prefix}': {actual} != {expected}");
            }
        }
    }
}
