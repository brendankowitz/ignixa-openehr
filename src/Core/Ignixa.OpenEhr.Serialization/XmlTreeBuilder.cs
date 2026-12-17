// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// Builds the immutable <see cref="XmlTreeElement"/> tree of a document straight from an <see cref="XmlReader"/>, in one forward
/// pass. It replaces LINQ to XML on the reading path: <c>XDocument.Load</c> interns every element, attribute and <c>xmlns</c>
/// prefix name in a process-wide <c>XNamespace</c> table, so untrusted documents with unique names would grow memory without
/// bound. Here names are plain strings from the reader's own name table, collected with the tree.
/// </summary>
/// <remarks>
/// The reader is expected to be the budgeted <see cref="DepthLimitedXmlReader"/> over the hardened settings: its checks run at
/// each <see cref="XmlReader.Read"/>, before the node concerned is built here. Line information is taken from the reader where it
/// provides it. Comments, processing instructions and the XML declaration are not represented; text, CDATA and whitespace nodes
/// are kept as the parser reports them. Parser errors propagate as <see cref="XmlException"/>.
/// </remarks>
internal static class XmlTreeBuilder
{
    /// <summary>Reads the whole document and returns its root element.</summary>
    /// <exception cref="XmlException">The text is not well-formed (the parser's own errors), or has no root element.</exception>
    public static XmlTreeElement Load(XmlReader reader)
    {
        var lineInfo = reader as IXmlLineInfo;

        // The elements whose end tag has not been read yet, innermost on top.
        var open = new Stack<(XmlTreeElement Start, List<XmlTreeNode> Children)>();
        XmlTreeElement? root = null;
        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    var start = StartElement(reader, lineInfo);
                    if (reader.IsEmptyElement)
                    {
                        Close(start, [], open, ref root);
                    }
                    else
                    {
                        open.Push((start, []));
                    }

                    break;
                case XmlNodeType.EndElement:
                    var (element, children) = open.Pop();
                    Close(element, children, open, ref root);
                    break;
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                    // Whitespace outside the root element is not part of it.
                    if (open.TryPeek(out var parent))
                    {
                        parent.Children.Add(new XmlTreeText(reader.Value, Line(lineInfo), Position(lineInfo)));
                    }

                    break;
            }
        }

        return root ?? throw new XmlException("Root element is missing.");
    }

    /// <summary>The start tag as a childless element: name, location and attributes. The reader is left on the element.</summary>
    private static XmlTreeElement StartElement(XmlReader reader, IXmlLineInfo? lineInfo)
    {
        var (namespaceUri, localName, line, position) = (reader.NamespaceURI, reader.LocalName, Line(lineInfo), Position(lineInfo));
        var attributes = new XmlTreeAttribute[reader.AttributeCount];
        if (reader.MoveToFirstAttribute())
        {
            var index = 0;
            do
            {
                attributes[index++] = new XmlTreeAttribute(reader.NamespaceURI, reader.LocalName, reader.Prefix, reader.Value, Line(lineInfo), Position(lineInfo));
            }
            while (reader.MoveToNextAttribute());

            reader.MoveToElement();
        }

        return new XmlTreeElement(namespaceUri, localName, attributes, [], line, position);
    }

    /// <summary>Completes an element with its children and adds it to its parent, or makes it the root.</summary>
    private static void Close(XmlTreeElement start, List<XmlTreeNode> children, Stack<(XmlTreeElement Start, List<XmlTreeNode> Children)> open, ref XmlTreeElement? root)
    {
        var element = children.Count == 0 ? start : start.WithChildren([.. children]);
        if (open.TryPeek(out var parent))
        {
            parent.Children.Add(element);
        }
        else
        {
            root = element;
        }
    }

    private static int Line(IXmlLineInfo? lineInfo) => lineInfo is not null && lineInfo.HasLineInfo() ? lineInfo.LineNumber : 0;

    private static int Position(IXmlLineInfo? lineInfo) => lineInfo is not null && lineInfo.HasLineInfo() ? lineInfo.LinePosition : 0;
}