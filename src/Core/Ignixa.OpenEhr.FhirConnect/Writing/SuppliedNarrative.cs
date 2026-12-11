// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Decides whether supplied narrative can be published. Reference integrity does not follow links in XHTML, so only
/// narrative shown to be link-free is (parent decision D6); anything that cannot be shown to be is omitted.
/// </summary>
internal static class SuppliedNarrative
{
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";
    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";
    private const string XhtmlNamespace = "http://www.w3.org/1999/xhtml";

    // The R4 narrative elements (txt-1). Their content is text, never a target. style, script, object, embed, svg,
    // and markup in any other namespace are refused, whatever they hold.
    private static readonly HashSet<string> LinkFreeElements = new(StringComparer.Ordinal)
    {
        "a", "abbr", "acronym", "b", "big", "blockquote", "br", "caption", "cite", "code", "col", "colgroup", "dd", "dfn",
        "div", "dl", "dt", "em", "h1", "h2", "h3", "h4", "h5", "h6", "hr", "i", "img", "li", "ol", "p", "pre", "q", "samp",
        "small", "span", "strong", "sub", "sup", "table", "tbody", "td", "tfoot", "th", "thead", "tr", "tt", "ul", "var",
    };

    // The R4 narrative attributes (txt-1) that cannot hold a URI. href, src, cite, longdesc and every other
    // attribute are refused, whatever their value; style is checked separately.
    private static readonly HashSet<string> LinkFreeAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "abbr", "accesskey", "align", "alt", "axis", "bgcolor", "border", "cellhalign", "cellpadding", "cellspacing",
        "char", "charoff", "charset", "class", "colspan", "compact", "coords", "dir", "frame", "headers", "height",
        "hreflang", "hspace", "id", "lang", "name", "nowrap", "rel", "rev", "rowspan", "rules", "scope", "shape", "span",
        "start", "summary", "tabindex", "title", "type", "valign", "value", "vspace", "width",
    };

    /// <summary>
    /// Returns whether a projected Narrative is provably free of links: an object whose every <c>div</c> is a single
    /// XHTML <c>div</c> element, well-formed, without a document type or processing instruction, made only of the R4
    /// narrative elements in the XHTML namespace, whose attributes (with entities and character references decoded by
    /// the parser) are all link-free. A <c>style</c> passes only without CSS functions, escapes
    /// or at-rules. Anything else, including text the parser refuses, is not shown to be link-free. The value is
    /// already bounded in size; the parser streams it, resolves nothing external and expands no entity.
    /// </summary>
    public static bool ProvablyLinkFree(JsonNode? narrative)
    {
        if (narrative is null)
        {
            return true;
        }

        var element = JsonSerializer.SerializeToElement(narrative);
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var member in element.EnumerateObject())
        {
            if (member.NameEquals("div") && (member.Value.ValueKind != JsonValueKind.String || !LinkFreeXhtml(member.Value.GetString()!)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool LinkFreeXhtml(string xhtml)
    {
        var settings = new XmlReaderSettings
        {
            ConformanceLevel = ConformanceLevel.Fragment,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreWhitespace = true,
        };
        try
        {
            using var reader = XmlReader.Create(new StringReader(xhtml), settings);
            var roots = 0;
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        // Exactly one root, the XHTML div; below it only the narrative elements, all in XHTML.
                        if ((reader.Depth == 0 && (++roots > 1 || reader.LocalName != "div"))
                            || reader.NamespaceURI != XhtmlNamespace || !LinkFreeElements.Contains(reader.LocalName)
                            || !AttributesLinkFree(reader))
                        {
                            return false;
                        }

                        break;
                    case XmlNodeType.EndElement:
                        break;
                    case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace when reader.Depth > 0:
                        break; // Content of an allowed element is text, not a target.
                    default:
                        return false; // <?xml-stylesheet href=…?>, a document type, or text beside the root.
                }
            }

            return roots == 1;
        }
        catch (XmlException)
        {
            return false;
        }

        static bool AttributesLinkFree(XmlReader element)
        {
            while (element.MoveToNextAttribute())
            {
                var linkFree = element.NamespaceURI switch
                {
                    XmlnsNamespace => true, // A namespace declaration names a vocabulary, not a target.
                    XmlNamespace => element.LocalName is "lang" or "space",
                    "" => element.LocalName.Equals("style", StringComparison.OrdinalIgnoreCase)
                        ? LinkFreeStyle(element.Value)
                        : LinkFreeAttributes.Contains(element.LocalName),
                    _ => false,
                };
                if (!linkFree)
                {
                    return false;
                }
            }

            return true;
        }

        // url(), image-set() and every other CSS function, CSS escapes (\75 rl) and at-rules (@import) are refused.
        static bool LinkFreeStyle(string css) =>
            css.AsSpan().IndexOfAny('(', '\\', '@') < 0 && !css.Contains("url", StringComparison.OrdinalIgnoreCase);
    }
}
