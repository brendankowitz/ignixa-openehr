// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Xml;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// Enforces the structural budgets of canonical XML reading before <see cref="XmlTreeBuilder"/> builds anything: a start element beyond
/// <see cref="RmXml.MaxDepth"/> levels (the root is level 1) or beyond <see cref="OpenEhrXmlReaderOptions.MaxElements"/>
/// elements; an element with more than <see cref="RmXml.MaxAttributesPerElement"/> XML attributes or a document with more than
/// <see cref="OpenEhrXmlReaderOptions.MaxAttributes"/> (namespace declarations included, checked at the element's start, before its
/// attributes are read); and more than <see cref="OpenEhrXmlReaderOptions.MaxTextNodes"/> text, CDATA or whitespace nodes. Every
/// node counts, whatever its namespace. Modelled on the template parser's reader of the same name.
/// </summary>
/// <remarks>
/// The errors are <see cref="OpenEhrXmlException"/>s at the document path with the node's line and position; they name no
/// element, since the element is unvalidated input. The wrapped reader is owned by the caller.
/// </remarks>
internal sealed class DepthLimitedXmlReader(XmlReader reader, OpenEhrXmlReaderOptions options) : XmlReader, IXmlLineInfo
{
    private readonly IXmlLineInfo _lineInfo = (IXmlLineInfo)reader;
    private int _elements;
    private long _attributes;
    private int _textNodes;

    public override int AttributeCount => reader.AttributeCount;

    public override string BaseURI => reader.BaseURI;

    public override bool CanResolveEntity => reader.CanResolveEntity;

    public override int Depth => reader.Depth;

    public override bool EOF => reader.EOF;

    public override bool IsEmptyElement => reader.IsEmptyElement;

    public override string LocalName => reader.LocalName;

    public override string Name => reader.Name;

    public override string NamespaceURI => reader.NamespaceURI;

    public override XmlNameTable NameTable => reader.NameTable;

    public override XmlNodeType NodeType => reader.NodeType;

    public override string Prefix => reader.Prefix;

    public override ReadState ReadState => reader.ReadState;

    public override XmlReaderSettings? Settings => reader.Settings;

    public override string Value => reader.Value;

    public int LineNumber => _lineInfo.LineNumber;

    public int LinePosition => _lineInfo.LinePosition;

    public override string GetAttribute(int i) => reader.GetAttribute(i);

    public override string? GetAttribute(string name) => reader.GetAttribute(name);

    public override string? GetAttribute(string name, string? namespaceURI) => reader.GetAttribute(name, namespaceURI);

    public override string? LookupNamespace(string prefix) => reader.LookupNamespace(prefix);

    public override bool MoveToAttribute(string name) => reader.MoveToAttribute(name);

    public override bool MoveToAttribute(string name, string? ns) => reader.MoveToAttribute(name, ns);

    public override bool MoveToElement() => reader.MoveToElement();

    public override bool MoveToFirstAttribute() => reader.MoveToFirstAttribute();

    public override bool MoveToNextAttribute() => reader.MoveToNextAttribute();

    public override bool ReadAttributeValue() => reader.ReadAttributeValue();

    public override void ResolveEntity() => reader.ResolveEntity();

    public bool HasLineInfo() => _lineInfo.HasLineInfo();

    public override bool Read()
    {
        if (!reader.Read())
        {
            return false;
        }

        switch (reader.NodeType)
        {
            case XmlNodeType.Element:
                CountElement();
                break;
            case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                if (++_textNodes > options.MaxTextNodes)
                {
                    throw Budget(string.Create(CultureInfo.InvariantCulture, $"The document has more than the maximum of {options.MaxTextNodes} text, CDATA or whitespace nodes"));
                }

                break;
        }

        return true;
    }

    private void CountElement()
    {
        // XmlReader reports depth zero for the root element, which is level 1.
        if (reader.Depth >= RmXml.MaxDepth)
        {
            throw Budget($"The maximum depth of {RmXml.MaxDepth} elements is exceeded");
        }

        if (++_elements > options.MaxElements)
        {
            throw Budget(string.Create(CultureInfo.InvariantCulture, $"The document has more than the maximum of {options.MaxElements} elements"));
        }

        // The parser has read the start tag's attributes, but XmlTreeBuilder has not yet copied them.
        var attributes = reader.AttributeCount;
        if (attributes > RmXml.MaxAttributesPerElement)
        {
            throw Budget($"An element has more than the maximum of {RmXml.MaxAttributesPerElement} XML attributes");
        }

        _attributes += attributes;
        if (_attributes > options.MaxAttributes)
        {
            throw Budget(string.Create(CultureInfo.InvariantCulture, $"The document has more than the maximum of {options.MaxAttributes} XML attributes"));
        }
    }

    private OpenEhrXmlException Budget(string reason) =>
        new(reason, RmXmlPath.Document.ToString(), LineNumber, LinePosition);
}
