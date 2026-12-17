// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// One XML attribute of an <see cref="XmlTreeElement"/>, namespace declarations included, with the names and value the parser
/// reported (the value is already attribute-value normalized).
/// </summary>
/// <param name="NamespaceUri">The attribute's namespace URI; empty for an unprefixed attribute; the XMLNS namespace for a declaration.</param>
/// <param name="LocalName">The local name; for <c>xmlns:p</c> it is <c>p</c>, for a default declaration <c>xmlns</c>.</param>
/// <param name="Prefix">The prefix as written: <c>xmlns</c> for a prefix declaration, empty for an unprefixed attribute.</param>
/// <param name="Value">The value.</param>
/// <param name="Line">The 1-based line of the attribute's name; 0 when unknown.</param>
/// <param name="Position">The 1-based position of the attribute's name in that line; 0 when unknown.</param>
internal sealed record XmlTreeAttribute(string NamespaceUri, string LocalName, string Prefix, string Value, int Line, int Position)
{
    /// <summary>The namespace of namespace declarations (<c>xmlns</c> and <c>xmlns:p</c>), fixed by Namespaces in XML.</summary>
    public const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";

    /// <summary>Whether this is a namespace declaration, default (<c>xmlns</c>) or prefixed (<c>xmlns:p</c>).</summary>
    public bool IsNamespaceDeclaration => NamespaceUri == XmlnsNamespace;

    /// <summary>Whether this declares a prefix (<c>xmlns:p</c>): <see cref="LocalName"/> is the prefix and <see cref="Value"/> its URI.</summary>
    public bool IsPrefixDeclaration => IsNamespaceDeclaration && Prefix == "xmlns";

    /// <summary>Whether the attribute has this namespace URI (empty for none) and local name.</summary>
    public bool Is(string namespaceUri, string localName) => NamespaceUri == namespaceUri && LocalName == localName;
}
