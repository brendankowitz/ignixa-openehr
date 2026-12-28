// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml;

namespace Ignixa.OpenEhr.Templates;

/// <summary>Rejects an out-of-range start element before <see cref="TemplateXmlBuilder"/> adds it to the tree.</summary>
internal sealed class DepthLimitedXmlReader(XmlReader reader, DiagnosticBudget budget) : XmlReader, IXmlLineInfo
{
    private readonly IXmlLineInfo _lineInfo = (IXmlLineInfo)reader;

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

        // XmlReader reports depth zero for the root element.
        if (reader.NodeType == XmlNodeType.Element && reader.Depth >= OperationalTemplateParser.MaxElementDepth)
        {
            throw ParserDiagnostics.Error(budget,
                $"'{reader.LocalName}' exceeds the maximum XML element depth of {OperationalTemplateParser.MaxElementDepth}",
                LineNumber, LinePosition, inner: null);
        }

        return true;
    }
}
