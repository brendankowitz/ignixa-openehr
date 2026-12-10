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

            Mismatches(document).ShouldBeEmpty(name);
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
        var document = XDocument.Parse(
            "<a xmlns='urn:d1' xmlns:p='urn:p1' xmlns:q='urn:q1'>" +
            "<b xmlns='' xmlns:p='urn:p2'><c><d xmlns='urn:d3'/></c></b>" +
            "<e/>" +
            "</a>");
        var a = document.Root!;
        var b = a.Elements().First();
        var c = b.Elements().Single();
        var d = c.Elements().Single();
        var e = a.Elements().Last();

        Mismatches(document).ShouldBeEmpty();

        string?[] Seen(XElement element) =>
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
        var document = XDocument.Parse("<a/>");

        Mismatches(document).ShouldBeEmpty();

        var root = Indexed(document);
        Resolve(root, "xml").ShouldBe("http://www.w3.org/XML/1998/namespace");
        Resolve(root, "xmlns").ShouldBe("http://www.w3.org/2000/xmlns/");
    }

    [Fact]
    public void GivenAnIndexedElementRemovedFromItsAncestors_WhenResolvingXsiType_ThenTheIndexAnswersWithoutWalkingAncestors()
    {
        var document = XDocument.Parse(
            "<a xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xmlns:oe='http://schemas.openehr.org/v1'>" +
            "<b><c xsi:type='oe:T'/></b></a>");
        var c = Indexed(document).Descendants().Single(e => e.Name.LocalName == "c");
        XsiType.TryResolveLeafItem(c).ShouldBe("T");

        c.Remove();

        c.Parent.ShouldBeNull();
        XsiType.TryResolveLeafItem(c).ShouldBe("T");
    }

    [Fact]
    public void GivenADefaultElementWithAncestorOnlyDeclarations_WhenDetachedAndMadeSelfContained_ThenInheritedNamesStillResolve()
    {
        var document = XDocument.Parse(
            "<a xmlns='urn:default' xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xmlns:oe='http://schemas.openehr.org/v1'>" +
            "<b xmlns:oe='urn:shadowed'><c xsi:type='oe:T'><value>x</value></c></b>" +
            "<d xsi:type='oe:U'/>" +
            "</a>");
        var root = Indexed(document);
        var c = root.Descendants().Single(e => e.Name.LocalName == "c");
        var d = root.Elements().Last();
        c.Attributes().Any(a => a.IsNamespaceDeclaration).ShouldBeFalse();
        c.Remove();
        c.Parent.ShouldBeNull();

        var reparsed = XElement.Parse(OperationalTemplateParser.SelfContainedXml(c, int.MaxValue));

        var type = reparsed.Attribute(XName.Get("type", "http://www.w3.org/2001/XMLSchema-instance"))!.Value;
        type.ShouldBe("oe:T");
        reparsed.GetNamespaceOfPrefix("oe")!.NamespaceName.ShouldBe("urn:shadowed");
        reparsed.GetDefaultNamespace().NamespaceName.ShouldBe("urn:default");
        reparsed.Elements().Single().Name.ShouldBe((XNamespace)"urn:default" + "value");

        // The sibling that stayed in the document is unaffected and resolves the outer binding of the same prefix.
        var sibling = XElement.Parse(OperationalTemplateParser.SelfContainedXml(d, int.MaxValue));
        sibling.GetNamespaceOfPrefix("oe")!.NamespaceName.ShouldBe("http://schemas.openehr.org/v1");
        sibling.GetDefaultNamespace().NamespaceName.ShouldBe("urn:default");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(500)]
    public void GivenNestedElementsEachDeclaringNamespaces_WhenIndexed_ThenWorkIsOneVisitPerElementAndDeclaration(int depth)
    {
        var deepest = Nested(depth, declarationsPerElement: 2);

        var visits = 0;
        ParseScope.Build(new XDocument(deepest.Ancestors().LastOrDefault() ?? deepest), new DiagnosticBudget(), () => visits++);

        visits.ShouldBe(depth * (1 + 2));
        Resolve(deepest, "p0_0").ShouldBe("urn:p0_0");
        Resolve(deepest, $"p{depth - 1}_1").ShouldBe($"urn:p{depth - 1}_1");
    }

    [Fact]
    public void GivenNestedDeclaringElements_WhenResolving_ThenEachScopeIsProbedOnceNotItsDeclarations()
    {
        const int depth = 500;
        const int declarationsPerElement = 8;
        var deepest = Nested(depth, declarationsPerElement);
        ParseScope.Build(new XDocument(deepest.Ancestors().Last()), new DiagnosticBudget());
        var scope = ParseScope.Of(deepest);

        Probes(scope, "p499_0").ShouldBe(1);
        Probes(scope, "p250_7").ShouldBe(depth - 250);
        Probes(scope, "p0_0").ShouldBe(depth);
        Probes(scope, "undeclared").ShouldBe(depth);
        Probes(scope, null).ShouldBe(depth);

        // The visit count is per scope, so a scope's own declarations are never scanned: an inherited scope
        // holding many declarations is still one probe.
        var wide = new XElement("a", Enumerable.Range(0, 100).Select(i => new XAttribute(XNamespace.Xmlns + $"w{i}", $"urn:w{i}")));
        var leaf = wide;
        for (var i = 0; i < 300; i++)
        {
            var child = new XElement("b");
            leaf.Add(child);
            leaf = child;
        }

        ParseScope.Build(new XDocument(wide), new DiagnosticBudget());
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
        var warm = Nested(depth, declarationsPerElement).Ancestors().Last();
        ParseScope.Build(new XDocument(warm), new DiagnosticBudget());
        var root = Nested(depth, declarationsPerElement).Ancestors().Last();
        var document = new XDocument(root);
        var budget = new DiagnosticBudget();

        var before = GC.GetAllocatedBytesForCurrentThread();
        ParseScope.Build(document, budget);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        const int declarations = depth * declarationsPerElement;
        output.WriteLine($"{allocated} bytes for {depth} elements and {declarations} declarations: {allocated / declarations} per declaration.");
        allocated.ShouldBeLessThan(declarations * 320L + depth * 512L);
    }

    [Fact]
    public void GivenDefaultAndPrefixedDeclarations_WhenListed_ThenEachKeepsItsDeclarationName()
    {
        var document = XDocument.Parse("<a xmlns='urn:d' xmlns:p='urn:p'><b xmlns:p='urn:p2'/></a>");
        var b = Indexed(document).Elements().Single();

        ParseScope.Of(b).DeclarationsNearestFirst().ShouldNotBeNull().ShouldBe(
        [
            (XNamespace.Xmlns + "p", "urn:p2"),
            ((XName)"xmlns", "urn:d"),
        ]);
    }

    [Fact]
    public void GivenMoreThanTheLimitOfDistinctDeclarations_WhenListed_ThenItStopsAndReportsOverTheLimit()
    {
        var limit = ParseScope.MaxDeclarations;
        var atLimit = new XElement("a", Declare("p", limit));
        var overLimit = new XElement("a", Declare("p", limit + 1));
        var shadowed = new XElement("a", Declare("p", limit), new XElement("b", Declare("p", limit)));
        Indexed(new XDocument(atLimit));
        Indexed(new XDocument(overLimit));
        Indexed(new XDocument(shadowed));

        ParseScope.Of(atLimit).DeclarationsNearestFirst().ShouldNotBeNull().Count.ShouldBe(limit);
        ParseScope.Of(overLimit).DeclarationsNearestFirst().ShouldBeNull();
        ParseScope.Of(shadowed.Elements().Single()).DeclarationsNearestFirst().ShouldNotBeNull().Count.ShouldBe(limit);

        static XAttribute[] Declare(string prefix, int count) =>
            [.. Enumerable.Range(0, count).Select(i => new XAttribute(XNamespace.Xmlns + $"{prefix}{i}", $"urn:{prefix}{i}"))];
    }

    [Fact]
    public void GivenADefaultNamespace_WhenResolvingAnEmptyOrBuiltInPrefix_ThenTheDefaultKeyIsNotConsulted()
    {
        var a = Indexed(XDocument.Parse("<a xmlns='urn:d'/>"));

        Resolve(a, null).ShouldBe("urn:d");
        Resolve(a, string.Empty).ShouldBeNull();
        Resolve(a, "xml").ShouldBe("http://www.w3.org/XML/1998/namespace");
    }

    [Fact]
    public void GivenAnElementDetachedFromItsDocument_WhenReportingAnError_ThenTheScopesBudgetIsChargedWithoutTheDocument()
    {
        var document = XDocument.Parse("<a><b x='1'>text</b></a>", LoadOptions.SetLineInfo);
        var budget = new DiagnosticBudget(DiagnosticBudget.Reserve);
        ParseScope.Build(document, budget);
        var b = document.Root!.Elements().Single();
        b.Remove();
        b.Document.ShouldBeNull();

        ParserDiagnostics.Error(b, "a reason that cannot fit").Message.ShouldContain(DiagnosticBudget.Truncated);
        ParserDiagnostics.Error(b.Attribute("x")!, "a reason that cannot fit").Message.ShouldContain(DiagnosticBudget.Truncated);

        var roomy = new DiagnosticBudget();
        var other = XDocument.Parse("<a><b/></a>", LoadOptions.SetLineInfo);
        ParseScope.Build(other, roomy);
        var detached = other.Root!.Elements().Single();
        detached.Remove();

        ParserDiagnostics.Error(detached, "a reason that fits").Message.ShouldContain("a reason that fits");
    }

    // A chain of depth elements, element i declaring prefixes p{i}_0.. p{i}_{n-1}; returns the deepest.
    private static XElement Nested(int depth, int declarationsPerElement)
    {
        XElement? deepest = null;
        for (var i = 0; i < depth; i++)
        {
            var child = new XElement(
                $"e{i}",
                Enumerable.Range(0, declarationsPerElement).Select(j => new XAttribute(XNamespace.Xmlns + $"p{i}_{j}", $"urn:p{i}_{j}")));
            deepest?.Add(child);
            deepest = child;
        }

        return deepest!;
    }

    private static XElement Indexed(XDocument document)
    {
        ParseScope.Build(document, new DiagnosticBudget());
        return document.Root!;
    }

    private static string? Resolve(XElement element, string? prefix) => ParseScope.Of(element).NamespaceName(prefix);

    // Where the index disagrees with LINQ to XML's ancestor walk, for every element and every declared prefix.
    private static List<string> Mismatches(XDocument document)
    {
        var visits = 0;
        ParseScope.Build(document, new DiagnosticBudget(), () => visits++);
        var root = document.Root!;
        visits.ShouldBe(root.DescendantsAndSelf().Sum(element =>
            1 + element.Attributes().Count(attribute => attribute.IsNamespaceDeclaration)));
        string[] prefixes =
        [
            .. root.DescendantsAndSelf().Attributes()
                .Where(a => a.IsNamespaceDeclaration && a.Name.Namespace == XNamespace.Xmlns)
                .Select(a => a.Name.LocalName)
                .Distinct(),
            "undeclared", "xml", "xmlns",
        ];
        var mismatches = new List<string>();
        foreach (var element in root.DescendantsAndSelf())
        {
            Compare(element, null, element.GetDefaultNamespace().NamespaceName);
            foreach (var prefix in prefixes)
            {
                Compare(element, prefix, element.GetNamespaceOfPrefix(prefix)?.NamespaceName);
            }
        }

        return mismatches;

        void Compare(XElement element, string? prefix, string? expected)
        {
            var actual = Resolve(element, prefix);
            if (actual != expected)
            {
                mismatches.Add($"{element.Name} line {((IXmlLineInfo)element).LineNumber} prefix '{prefix}': {actual} != {expected}");
            }
        }
    }
}
