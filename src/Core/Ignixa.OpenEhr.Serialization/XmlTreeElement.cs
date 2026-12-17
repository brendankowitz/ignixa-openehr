// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization;

/// <summary>An element of the tree <see cref="XmlTreeBuilder"/> builds: its name, XML attributes and child nodes in document order.</summary>
internal sealed class XmlTreeElement : XmlTreeNode
{
    public XmlTreeElement(string namespaceUri, string localName, XmlTreeAttribute[] attributes, XmlTreeNode[] children, int line, int position)
        : base(line, position)
    {
        NamespaceUri = namespaceUri;
        LocalName = localName;
        Attributes = Array.AsReadOnly(attributes);
        Children = Array.AsReadOnly(children);
    }

    /// <summary>The element's namespace URI, resolved by the parser; empty for no namespace.</summary>
    public string NamespaceUri { get; }

    public string LocalName { get; }

    /// <summary>The element's XML attributes in document order, its own namespace declarations included.</summary>
    public IReadOnlyList<XmlTreeAttribute> Attributes { get; }

    /// <summary>The child elements and text nodes in document order.</summary>
    public IReadOnlyList<XmlTreeNode> Children { get; }

    /// <summary>The attribute with this namespace URI (empty for none) and local name; null when the element has none.</summary>
    public XmlTreeAttribute? FindAttribute(string namespaceUri, string localName)
    {
        foreach (var attribute in Attributes)
        {
            if (attribute.Is(namespaceUri, localName))
            {
                return attribute;
            }
        }

        return null;
    }

    /// <summary>This element with <paramref name="children"/> as its child nodes; used once, when its end tag is read.</summary>
    public XmlTreeElement WithChildren(XmlTreeNode[] children) =>
        new(NamespaceUri, LocalName, [.. Attributes], children, Line, Position);
}
