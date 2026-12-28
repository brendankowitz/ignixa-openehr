// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// One attribute of a <see cref="TemplateXmlElement"/>, namespace declarations included, named as LINQ to XML named it:
/// an unprefixed attribute, the default declaration <c>xmlns</c> among them, has no namespace; a prefixed one has the
/// namespace its prefix is bound to, and <c>xmlns:p</c> the XMLNS namespace with local name <c>p</c>. The prefix itself is
/// not kept. The value is as the reader reported it, attribute-value normalized.
/// </summary>
/// <param name="namespaceUri">The namespace; empty for an unprefixed attribute.</param>
/// <param name="localName">The local name.</param>
/// <param name="value">The value.</param>
/// <param name="line">The 1-based line the reader reported for the attribute's name; 0 when it had none.</param>
/// <param name="position">The 1-based position of the attribute's name in that line; 0 when the reader had none.</param>
internal sealed class TemplateXmlAttribute(string namespaceUri, string localName, string value, int line, int position)
{
    /// <summary>The namespace of prefix declarations (<c>xmlns:p</c>), fixed by Namespaces in XML.</summary>
    public const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";

    /// <summary>The namespace the <c>xml</c> prefix is bound to, fixed by Namespaces in XML.</summary>
    public const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

    public string NamespaceUri { get; } = namespaceUri;

    public string LocalName { get; } = localName;

    public string Value { get; } = value;

    public int Line { get; } = line;

    public int Position { get; } = position;

    /// <summary>Whether this declares a namespace: the default (<c>xmlns</c>) or a prefix (<c>xmlns:p</c>).</summary>
    public bool IsNamespaceDeclaration => NamespaceUri.Length == 0 ? LocalName == "xmlns" : NamespaceUri == XmlnsNamespace;

    /// <summary>Whether the attribute has this namespace (empty for none) and local name.</summary>
    public bool Is(string namespaceUri, string localName) => NamespaceUri == namespaceUri && LocalName == localName;
}
