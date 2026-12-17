// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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

    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ns"/> is not a defined profile.</exception>
    public static string NamespaceUri(OpenEhrXmlNamespace ns) => ns switch
    {
        OpenEhrXmlNamespace.V2 => OpenEhrXml.V2NamespaceUri,
        OpenEhrXmlNamespace.V1 => OpenEhrXml.V1NamespaceUri,
        _ => throw new ArgumentOutOfRangeException(nameof(ns), ns, "Not a defined openEHR XML namespace profile."),
    };
}
