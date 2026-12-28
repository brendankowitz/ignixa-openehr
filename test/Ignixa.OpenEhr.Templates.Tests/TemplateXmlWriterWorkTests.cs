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
/// names, however many declarations are in scope or hidden: an element declaring <c>D</c> namespaces with <c>N</c>
/// children costs <c>O(D + N)</c> declaration visits, never <c>O(D * N)</c>.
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
        var element = TemplateXml.Parse(Document(shape, declarations, children));
        var visits = 0L;

        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using (var writer = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true }))
        {
            TemplateXmlWriter.WriteElement(writer, element, [], () => visits++);
        }

        visits.ShouldBeLessThanOrEqualTo(4L * (declarations + children) + 16, $"{visits} declaration visits");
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
