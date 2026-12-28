// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// Resolves <c>xsi:type</c> attributes to openEHR type names. Besides the XML Schema instance
/// namespace, the malformed namespace URI <c>http //www.w3.org/2001/XMLSchema-instance</c> (missing
/// colon) is accepted because CNF valid templates declare it.
/// </summary>
internal static class XsiType
{
    private const string Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    private const string MalformedXsi = "http //www.w3.org/2001/XMLSchema-instance";

    /// <summary>Returns the raw <c>xsi:type</c> value, or <see langword="null"/> when absent.</summary>
    public static string? Find(TemplateXmlElement element) => FindAttribute(element)?.Value;

    /// <summary>Returns the <c>xsi:type</c> attribute, or <see langword="null"/> when absent.</summary>
    public static TemplateXmlAttribute? FindAttribute(TemplateXmlElement element) =>
        element.FindAttribute(Xsi, "type") ?? element.FindAttribute(MalformedXsi, "type");

    /// <summary>Returns the openEHR type name, failing when it is absent, malformed or not an openEHR type.</summary>
    public static string Resolve(TemplateXmlElement element) =>
        Find(element) is not { } raw
            ? throw OptElement.Error(element, $"missing xsi:type on '{OptElement.Name(element)}'")
            : Resolve(element, raw, spaceSeparatesPrefix: false)
                ?? throw OptElement.Error(element, $"xsi:type '{raw}' on '{OptElement.Name(element)}' is not an openEHR type");

    /// <summary>
    /// Returns the openEHR type name of an <c>EXPR_LEAF</c> item, or <see langword="null"/> when
    /// <c>xsi:type</c> is absent, uses an undeclared prefix, or names a type outside the openEHR namespaces
    /// (such as <c>xs:string</c>). A single space in place of the colon (<c>xs string</c>) is read as the
    /// colon: CNF valid templates write it, with the same corruption as the malformed xsi namespace URI.
    /// </summary>
    /// <exception cref="OperationalTemplateParseException">The value is not a QName, such as <c>:T</c> or <c>a:b:c</c>.</exception>
    public static string? TryResolveLeafItem(TemplateXmlElement element) =>
        Find(element) is { } raw ? Resolve(element, raw, spaceSeparatesPrefix: true) : null;

    private static string? Resolve(TemplateXmlElement element, string raw, bool spaceSeparatesPrefix)
    {
        var value = raw.Trim();
        var separator = value.IndexOf(':', StringComparison.Ordinal);
        if (separator < 0 && spaceSeparatesPrefix)
        {
            separator = value.IndexOf(' ', StringComparison.Ordinal);
        }

        var prefix = separator < 0 ? null : value[..separator];
        var localName = value[(separator + 1)..];
        if (!IsNcName(localName) || (prefix is not null && !IsNcName(prefix)))
        {
            throw OptElement.Error(element, $"malformed xsi:type '{raw}' on '{OptElement.Name(element)}'");
        }

        var ns = ParseScope.Of(element).NamespaceName(prefix);
        return ns is not null && IsOpenEhrNamespace(ns) ? localName : null;
    }

    private static bool IsNcName(string name)
    {
        try
        {
            return name.Length > 0 && XmlConvert.VerifyNCName(name) == name;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    // Compared with string equality, which checks lengths first, rather than hashed: a resolved namespace name can be as
    // long as the document allows, and it is resolved once per xsi:type, not once per document.
    private static bool IsOpenEhrNamespace(string namespaceUri) =>
        namespaceUri is "" or "http://schemas.openehr.org/v1" or "http://schemas.openehr.org/v2";
}
