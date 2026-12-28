// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// Builds the <see cref="TemplateXmlElement"/> tree of an OPT document straight from an <see cref="XmlReader"/>, in one
/// forward pass, in place of LINQ to XML: <c>XDocument.Load</c> interns every element, attribute and <c>xmlns</c> prefix
/// name in a process-wide table that keeps it for as long as its namespace is referenced, so names taken from untrusted
/// documents could pile up. Here they are the reader's strings, collected with the tree.
/// </summary>
/// <remarks>
/// The tree holds what <c>XDocument.Load(reader, LoadOptions.SetLineInfo)</c> held below the root, node for node: each
/// text, whitespace and CDATA node the reader reports (none merged), comments and processing instructions, empty-element
/// tags told apart from a start and end tag, attributes named as LINQ to XML named them, and the line information the
/// reader reported for each element, attribute and node. Nodes outside the root element are not kept. The reader is read
/// to its end, so its own checks (well-formedness, depth, document size) fire at the same reads as they did for
/// <c>XDocument.Load</c>, and their exceptions propagate unchanged.
/// </remarks>
internal static class TemplateXmlBuilder
{
    /// <summary>Reads the whole document and returns its root element.</summary>
    /// <exception cref="XmlException">The reader refused the document.</exception>
    public static TemplateXmlElement Load(XmlReader reader)
    {
        var lineInfo = reader as IXmlLineInfo;

        // The elements whose end tag has not been read yet, innermost last; their child lists are reused across siblings.
        var open = new List<OpenElement>();
        var depth = 0;
        TemplateXmlElement? root = null;
        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    var namespaceUri = reader.NamespaceURI;
                    var localName = reader.LocalName;
                    var (line, position) = Location(lineInfo);
                    var attributes = ReadAttributes(reader, lineInfo);
                    if (reader.IsEmptyElement)
                    {
                        Add(new TemplateXmlElement(namespaceUri, localName, attributes, [], isEmpty: true, line, position));
                    }
                    else
                    {
                        if (depth == open.Count)
                        {
                            open.Add(new OpenElement());
                        }

                        open[depth++].Start(namespaceUri, localName, attributes, line, position);
                    }

                    break;
                case XmlNodeType.EndElement:
                    Add(open[--depth].Close());
                    break;
                case XmlNodeType.Text or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace or XmlNodeType.CDATA:
                    var text = reader.Value;
                    var (textLine, textPosition) = Location(lineInfo);
                    AddChild(new TemplateXmlText(text, reader.NodeType == XmlNodeType.CDATA, textLine, textPosition));
                    break;
                case XmlNodeType.Comment:
                    var comment = reader.Value;
                    var (commentLine, commentPosition) = Location(lineInfo);
                    AddChild(new TemplateXmlComment(comment, commentLine, commentPosition));
                    break;
                case XmlNodeType.ProcessingInstruction:
                    var (target, data) = (reader.Name, reader.Value);
                    var (instructionLine, instructionPosition) = Location(lineInfo);
                    AddChild(new TemplateXmlProcessingInstruction(target, data, instructionLine, instructionPosition));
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

    private static TemplateXmlAttribute[] ReadAttributes(XmlReader reader, IXmlLineInfo? lineInfo)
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
            var (line, position) = Location(lineInfo);
            attributes[index++] = new TemplateXmlAttribute(namespaceUri, localName, value, line, position);
        }
        while (reader.MoveToNextAttribute());

        reader.MoveToElement();
        return attributes;
    }

    private static (int Line, int Position) Location(IXmlLineInfo? lineInfo) =>
        lineInfo is not null && lineInfo.HasLineInfo() ? (lineInfo.LineNumber, lineInfo.LinePosition) : (0, 0);

    // The start tag of an element whose end tag has not been read, with the children read so far.
    private sealed class OpenElement
    {
        private string _namespaceUri = string.Empty;
        private string _localName = string.Empty;
        private TemplateXmlAttribute[] _attributes = [];
        private int _line;
        private int _position;

        public List<TemplateXmlNode> Children { get; } = [];

        public void Start(string namespaceUri, string localName, TemplateXmlAttribute[] attributes, int line, int position)
        {
            (_namespaceUri, _localName, _attributes, _line, _position) = (namespaceUri, localName, attributes, line, position);
            Children.Clear();
        }

        public TemplateXmlElement Close()
        {
            var element = new TemplateXmlElement(_namespaceUri, _localName, _attributes, [.. Children], isEmpty: false, _line, _position);
            Children.Clear();
            return element;
        }
    }
}
