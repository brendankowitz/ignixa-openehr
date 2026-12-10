// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml;
using System.Xml.Linq;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// The per-element namespace index: it answers like LINQ to XML's ancestor walk, and it is built by one
/// pass whose work is bounded by the elements and declarations, not by depth.
/// </summary>
public class ParseScopeTests
{
    [Fact]
    public void GivenTheCnfCorpus_WhenIndexed_ThenEveryElementResolvesEveryPrefixAsLinqToXmlDoes()
    {
        var compared = 0;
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
        }

        compared.ShouldBeGreaterThan(1000);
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
    [InlineData(2000)]
    public void GivenNestedElementsEachDeclaringNamespaces_WhenIndexed_ThenWorkIsOneVisitPerElementAndDeclaration(int depth)
    {
        const int declarationsPerElement = 2;
        var root = new XElement("e0", Declarations(0));
        var deepest = root;
        for (var i = 1; i < depth; i++)
        {
            var child = new XElement($"e{i}", Declarations(i));
            deepest.Add(child);
            deepest = child;
        }

        var visits = 0;
        ParseScope.Build(new XDocument(root), new DiagnosticBudget(), () => visits++);

        visits.ShouldBe(depth * (1 + declarationsPerElement));
        Resolve(deepest, "p0").ShouldBe("urn:p0");
        Resolve(deepest, $"q{depth - 1}").ShouldBe($"urn:q{depth - 1}");
        return;

        static XAttribute[] Declarations(int i) =>
        [
            new(XNamespace.Xmlns + $"p{i}", $"urn:p{i}"),
            new(XNamespace.Xmlns + $"q{i}", $"urn:q{i}"),
        ];
    }

    [Fact]
    public void GivenDefaultAndPrefixedDeclarations_WhenListed_ThenEachKeepsItsDeclarationName()
    {
        var document = XDocument.Parse("<a xmlns='urn:d' xmlns:p='urn:p'><b xmlns:p='urn:p2'/></a>");
        var b = Indexed(document).Elements().Single();

        ParseScope.Of(b).DeclarationsNearestFirst().ShouldBe(
        [
            (XNamespace.Xmlns + "p", "urn:p2"),
            ((XName)"xmlns", "urn:d"),
        ]);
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

    private static XElement Indexed(XDocument document)
    {
        ParseScope.Build(document, new DiagnosticBudget());
        return document.Root!;
    }

    private static string? Resolve(XElement element, string? prefix) => ParseScope.Of(element).NamespaceName(prefix);

    // Where the index disagrees with LINQ to XML's ancestor walk, for every element and every declared prefix.
    private static List<string> Mismatches(XDocument document)
    {
        var root = Indexed(document);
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
