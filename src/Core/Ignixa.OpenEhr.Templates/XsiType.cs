// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml.Linq;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// Resolves <c>xsi:type</c> attributes to openEHR type names. Besides the XML Schema instance
/// namespace, the malformed namespace URI <c>http //www.w3.org/2001/XMLSchema-instance</c> (missing
/// colon) is accepted because CNF valid templates declare it.
/// </summary>
internal static class XsiType
{
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    private static readonly XNamespace MalformedXsi = "http //www.w3.org/2001/XMLSchema-instance";

    private static readonly HashSet<string> OpenEhrNamespaces = new(StringComparer.Ordinal)
    {
        string.Empty,
        "http://schemas.openehr.org/v1",
        "http://schemas.openehr.org/v2",
    };

    /// <summary>Returns the raw <c>xsi:type</c> value, or <see langword="null"/> when absent.</summary>
    public static string? Find(XElement element) =>
        (element.Attribute(Xsi + "type") ?? element.Attribute(MalformedXsi + "type"))?.Value;

    /// <summary>Returns the openEHR type name, failing when it is absent or not an openEHR type.</summary>
    public static string Resolve(XElement element) =>
        Find(element) is not { } raw
            ? throw OptElement.Error(element, $"missing xsi:type on '{OptElement.Name(element)}'")
            : TryResolve(element)
                ?? throw OptElement.Error(element, $"xsi:type '{raw}' on '{OptElement.Name(element)}' is not an openEHR type");

    /// <summary>
    /// Returns the openEHR type name, or <see langword="null"/> when <c>xsi:type</c> is absent, uses an
    /// undeclared prefix, or names a type outside the openEHR namespaces (such as <c>xs:string</c>).
    /// </summary>
    public static string? TryResolve(XElement element)
    {
        if (Find(element) is not { } raw)
        {
            return null;
        }

        var value = raw.Trim();
        var colon = value.IndexOf(':', StringComparison.Ordinal);
        var ns = colon < 0 ? element.GetDefaultNamespace() : element.GetNamespaceOfPrefix(value[..colon]);
        return ns is not null && OpenEhrNamespaces.Contains(ns.NamespaceName) ? value[(colon + 1)..] : null;
    }
}
