// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using System.Xml;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// The work of choosing prefixes while a retained default value is written is linear in its namespace declarations and
/// names, however many declarations are in scope or hidden and however long the namespace names are: an element declaring
/// <c>D</c> namespaces with <c>N</c> named children costs <c>O(D + N)</c>, never <c>O(D * N)</c> or <c>O(length * N)</c>.
/// The work is what <see cref="TemplateXmlNamespaceIndex"/> reports: one per declaration added, removed or examined and
/// one per name used as a key, or the name's length were it hashed by content.
/// </summary>
public class TemplateXmlWriterWorkTests
{
    // A scan of the declarations in scope per name would visit about declarations * children of them (12 million here), and
    // for the rebound shape, where each hidden declaration is checked against those after it, about 160 million.
    [Theory]
    [InlineData("one namespace", 2000, 6000)]
    [InlineData("alternating namespaces", 2000, 6000)]
    [InlineData("rebound prefixes of one namespace", 300, 900)]
    public void GivenManyDeclarationsInScope_WhenWritingAnElement_ThenPrefixWorkIsLinear(string shape, int declarations, int children)
    {
        var work = Work(Document(shape, declarations, children));

        work.ShouldBeLessThanOrEqualTo(Linear(declarations, children), $"{work} units of prefix work");
    }

    // Hashing the namespace name of each element and attribute by content would cost about length * 2 * children
    // (120 million here), though each name is written once, in its declaration.
    [Fact]
    public void GivenLongNamespaceNames_WhenWritingManyNamesInThem_ThenPrefixWorkDoesNotGrowWithTheirLength()
    {
        const int length = 10_000;
        const int children = 6000;
        var xml = new StringBuilder($"<w xmlns:f0='urn:{new string('u', length)}' xmlns:f1='urn:{new string('v', length)}'>");
        for (var i = 0; i < children; i++)
        {
            xml.Append(CultureInfo.InvariantCulture, $"<f{i % 2}:b f{(i + 1) % 2}:c='1'/>");
        }

        var work = Work(xml.Append("</w>").ToString());

        work.ShouldBeLessThanOrEqualTo(Linear(2, children), $"{work} units of prefix work");
    }

    // Up to a dozen units per declaration (added, then removed) and per name (an element and an attribute per child).
    private static long Linear(int declarations, int children) => 12L * (declarations + (2L * children)) + 64;

    private static long Work(string xml)
    {
        var element = TemplateXml.Parse(xml);
        var work = 0L;
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using (var writer = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true }))
        {
            TemplateXmlWriter.WriteElement(writer, element, [], units => work += units);
        }

        return work;
    }

    // An element declaring two prefixes and then declarations more namespaces, holding children elements in the first two
    // namespaces; or, for rebound prefixes, an element binding q and declarations more prefixes to one namespace and a child
    // that rebinds all but q to another, holding children elements and attributes named with q.
    private static string Document(string shape, int declarations, int children)
    {
        var xml = new StringBuilder();
        if (shape == "rebound prefixes of one namespace")
        {
            xml.Append("<w xmlns:q='urn:x'");
            AppendDeclarations(xml, "urn:x", declarations);
            xml.Append("><v");
            AppendDeclarations(xml, "urn:y", declarations);
            xml.Append('>');
            for (var i = 0; i < children; i++)
            {
                xml.Append("<q:b q:c='1'/>");
            }

            return xml.Append("</v></w>").ToString();
        }

        xml.Append("<w xmlns:f0='g0' xmlns:f1='g1'");
        for (var i = 0; i < declarations; i++)
        {
            xml.Append(CultureInfo.InvariantCulture, $" xmlns:a{i}='u{i}'");
        }

        xml.Append('>');
        for (var i = 0; i < children; i++)
        {
            xml.Append(CultureInfo.InvariantCulture, $"<f{(shape == "alternating namespaces" ? i % 2 : 0)}:b/>");
        }

        return xml.Append("</w>").ToString();
    }

    private static void AppendDeclarations(StringBuilder xml, string namespaceUri, int declarations)
    {
        for (var i = 0; i < declarations; i++)
        {
            xml.Append(CultureInfo.InvariantCulture, $" xmlns:p{i}='{namespaceUri}'");
        }
    }
}
