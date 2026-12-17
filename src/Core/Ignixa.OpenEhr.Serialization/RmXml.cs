// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>Constants shared by the canonical XML writer and reader.</summary>
internal static class RmXml
{
    public const string XsiNamespace = "http://www.w3.org/2001/XMLSchema-instance";

    /// <summary>The XML Schema namespace, whose built-in types (<c>xs:string</c>, <c>xs:int</c>) type primitives in <c>Any</c> slots.</summary>
    public const string XsNamespace = "http://www.w3.org/2001/XMLSchema";

    /// <summary>The one RM attribute written as an XML attribute (no namespace), on the element of every LOCATABLE.</summary>
    public const string ArchetypeNodeIdAttribute = "archetype_node_id";

    /// <summary>The XML attribute (no namespace) carrying a <c>Hash</c> entry's key, as BASE <c>StringDictionaryItem</c> does.</summary>
    public const string HashKeyAttribute = "id";

    /// <summary>
    /// Maximum element nesting read or written; the root element is depth 1 and every element (primitive ones included)
    /// counts. Far above real compositions, and low enough that recursion cannot overflow the stack.
    /// </summary>
    public const int MaxDepth = 256;

    /// <summary>
    /// Maximum XML attributes (namespace declarations included) on one element. A canonical XML element carries at most a handful
    /// (<c>xmlns</c>, <c>xmlns:xsi</c>, <c>xsi:type</c>, <c>archetype_node_id</c>, a schema location); not configurable.
    /// </summary>
    public const int MaxAttributesPerElement = 64;

    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ns"/> is not a defined profile.</exception>
    public static string NamespaceUri(OpenEhrXmlNamespace ns) => ns switch
    {
        OpenEhrXmlNamespace.V2 => OpenEhrXml.V2NamespaceUri,
        OpenEhrXmlNamespace.V1 => OpenEhrXml.V1NamespaceUri,
        _ => throw new ArgumentOutOfRangeException(nameof(ns), ns, "Not a defined openEHR XML namespace profile."),
    };

    /// <summary>Whether <paramref name="namespaceUri"/> is one of the two openEHR namespaces a document may use.</summary>
    public static bool IsOpenEhrNamespace(string namespaceUri) =>
        namespaceUri is OpenEhrXml.V2NamespaceUri or OpenEhrXml.V1NamespaceUri;

    /// <summary>
    /// The root element's name for a type: the global element of the ITS-XML document schemas where one exists for it
    /// (<c>composition</c>, <c>version</c>, <c>items</c>, <c>extract</c>, <c>extract_request</c>, <c>versioned_object</c>), else the bare RM type name
    /// in lower case (<c>ehr_status</c>). The writer names the root by it; the reader names the root of its paths by it.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Root element names are lower-case RM type names by definition; nothing is compared.")]
    public static string RootElementName(RmTypeInfo type) => type.RmGenericName switch
    {
        "COMPOSITION" => "composition",
        "EXTRACT" => "extract",
        "EXTRACT_REQUEST" => "extract_request",
        _ when type.Conforms("VERSION") => "version",
        _ when type.Conforms("ITEM_STRUCTURE") => "items",
        _ when type.Conforms("X_VERSIONED_OBJECT") => "versioned_object",
        var name => name.ToLowerInvariant(),
    };
}
