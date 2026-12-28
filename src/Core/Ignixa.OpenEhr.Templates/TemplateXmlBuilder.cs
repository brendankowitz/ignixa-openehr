// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Xml;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// Builds the <see cref="TemplateXmlElement"/> tree of an OPT document straight from an <see cref="XmlReader"/>, in one
/// forward pass, in place of LINQ to XML: <c>XDocument.Load</c> interns every element, attribute and <c>xmlns</c> prefix
/// name in a process-wide table that keeps it for as long as its namespace is referenced, so names taken from untrusted
/// documents could pile up. Here they are the reader's strings, collected with the tree. The reader must report line
/// information (<see cref="IXmlLineInfo"/> with <see cref="IXmlLineInfo.HasLineInfo"/>), as a reader from
/// <see cref="XmlReader.Create(Stream, XmlReaderSettings)"/>, alone or wrapped in <see cref="DepthLimitedXmlReader"/>, does.
/// </summary>
/// <remarks>
/// The tree holds what <c>XDocument.Load(reader, LoadOptions.SetLineInfo)</c> held below the root, node for node: each
/// text, whitespace and CDATA node the reader reports (none merged, as LINQ to XML merged them only without line
/// information), comments and processing instructions, empty-element tags told apart from a start and end tag, attributes
/// named as LINQ to XML named them, and the line information the reader reported for each element, attribute and node.
/// Nodes outside the root element are not kept. The reader is read to its end, so its own checks (well-formedness, depth,
/// document size) fire at the same reads as they did for <c>XDocument.Load</c>, and their exceptions propagate unchanged.
/// Equal names, namespace names and namespace declaration values are one string instance, from the reader's name table,
/// which belongs to the parse alone, so the default-value writer compares them by reference.
/// </remarks>
internal static class TemplateXmlBuilder
{
    /// <summary>Reads the whole document and returns its root element.</summary>
    /// <exception cref="ArgumentException">The reader does not report line information.</exception>
    /// <exception cref="XmlException">The reader refused the document.</exception>
    public static TemplateXmlElement Load(XmlReader reader)
    {
        if (reader is not IXmlLineInfo lineInfo || !lineInfo.HasLineInfo())
        {
            throw new ArgumentException("The XML reader must report line information.", nameof(reader));
        }

        // The elements whose end tag has not been read yet, innermost last; their child lists are reused across siblings.
        var open = new List<TemplateXmlOpenElement>();
        var depth = 0;
        TemplateXmlElement? root = null;
        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    var namespaceUri = reader.NamespaceURI;
                    var localName = reader.LocalName;
                    var (line, position) = (lineInfo.LineNumber, lineInfo.LinePosition);
                    var attributes = ReadAttributes(reader, lineInfo);
                    if (reader.IsEmptyElement)
                    {
                        Add(new TemplateXmlElement(namespaceUri, localName, attributes, [], isEmpty: true, line, position));
                    }
                    else
                    {
                        if (depth == open.Count)
                        {
                            open.Add(new TemplateXmlOpenElement());
                        }

                        open[depth++].Start(namespaceUri, localName, attributes, line, position);
                    }

                    break;
                case XmlNodeType.EndElement:
                    Add(open[--depth].Close());
                    break;
                case XmlNodeType.Text or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace or XmlNodeType.CDATA:
                    var text = reader.Value;
                    AddChild(new TemplateXmlText(text, reader.NodeType == XmlNodeType.CDATA, lineInfo.LineNumber, lineInfo.LinePosition));
                    break;
                case XmlNodeType.Comment:
                    var comment = reader.Value;
                    AddChild(new TemplateXmlComment(comment, lineInfo.LineNumber, lineInfo.LinePosition));
                    break;
                case XmlNodeType.ProcessingInstruction:
                    var (target, data) = (reader.Name, reader.Value);
                    AddChild(new TemplateXmlProcessingInstruction(target, data, lineInfo.LineNumber, lineInfo.LinePosition));
                    break;
                case XmlNodeType.XmlDeclaration or XmlNodeType.EndEntity:
                    break;
                default:
                    // DTDs are prohibited and entities expanded by the parser's reader settings, so nothing else is reported.
                    throw new InvalidOperationException($"The XML reader reported an unexpected '{reader.NodeType}' node.");
            }
        }

        return root ?? throw new InvalidOperationException("The XML reader reported no root element.");

        void Add(TemplateXmlElement element)
        {
            if (depth == 0)
            {
                root = element;
            }
            else
            {
                open[depth - 1].Children.Add(element);
            }
        }

        // Text, comments and processing instructions outside the root element belong to the document, not to the tree.
        void AddChild(TemplateXmlNode node)
        {
            if (depth > 0)
            {
                open[depth - 1].Children.Add(node);
            }
        }
    }

    private static ImmutableArray<TemplateXmlAttribute> ReadAttributes(XmlReader reader, IXmlLineInfo lineInfo)
    {
        if (!reader.MoveToFirstAttribute())
        {
            return [];
        }

        var attributes = new TemplateXmlAttribute[reader.AttributeCount];
        var index = 0;
        do
        {
            // LINQ to XML put an unprefixed attribute, the default namespace declaration included, in no namespace.
            var namespaceUri = reader.Prefix.Length == 0 ? string.Empty : reader.NamespaceURI;
            var (localName, value) = (reader.LocalName, reader.Value);
            if (namespaceUri.Length == 0 ? localName == "xmlns" : namespaceUri == TemplateXmlAttribute.XmlnsNamespace)
            {
                // A declaration's value is a namespace name, which the reader atomizes in its name table for elements and
                // attributes but may return as another instance here; the table's instance lets names be compared by reference.
                value = reader.NameTable.Add(value);
            }

            attributes[index++] = new TemplateXmlAttribute(namespaceUri, localName, value, lineInfo.LineNumber, lineInfo.LinePosition);
        }
        while (reader.MoveToNextAttribute());

        reader.MoveToElement();

        // The array is this method's alone, so the element takes it over without a copy.
        return ImmutableCollectionsMarshal.AsImmutableArray(attributes);
    }
}
