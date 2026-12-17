// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Xml;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// openEHR canonical XML (contract C-XML@1, openEHR ITS-XML) for the RM types in <c>Ignixa.OpenEhr.Rm</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Namespaces.</b> Two profiles, chosen per call (<see cref="OpenEhrXmlNamespace"/>): <see cref="V2NamespaceUri"/>, the
/// namespace of the ITS-XML Release-2.0.0 schemas for RM 1.1.0 and the default, and <see cref="V1NamespaceUri"/>, the namespace
/// EHRbase, Archie and the openEHR conformance fixtures use. Both write the same elements; only the URI differs. The openEHR
/// namespace is the default namespace of the document and <c>xsi</c> is declared on the root.
/// </para>
/// <para>
/// <b>Shape.</b> One element per RM attribute, named by the attribute, in the order of the type's XSD sequence (which
/// differs from RM order: LOCATABLE writes <c>name</c> before <c>uid</c>, OBJECT_REF writes <c>id</c> first); attributes a
/// type's XSD lacks follow in RM order, and types with no XSD complexType are in RM order. <c>archetype_node_id</c> is an XML
/// attribute on every LOCATABLE's element. Containers repeat their element once per item, without a wrapper; null and empty
/// containers (mandatory ones included) write nothing. A <c>Hash</c> repeats its element once per entry, with the key in an
/// <c>id</c> attribute. The root element is <c>composition</c>, <c>version</c> (any VERSION), <c>items</c> (any
/// ITEM_STRUCTURE), <c>extract</c> or <c>extract_request</c> for those types, otherwise the bare RM type name in lower case
/// (<c>ehr_status</c>).
/// </para>
/// <para>
/// <b>xsi:type</b> is on the root always, and on a nested RM object exactly when its bare RM type name differs from the
/// type the element declares (the XSD's type where the XSD has the element, so a DV_QUANTITY bound of a DV_INTERVAL, declared
/// DV_ORDERED, carries it; always for <c>ORIGINAL_VERSION.data</c>, declared <c>xs:anyType</c>). A primitive in an
/// <c>Any</c> slot carries an XSD built-in type (<c>xs:string</c>, <c>xs:boolean</c>, <c>xs:int</c>, <c>xs:long</c>,
/// <c>xs:double</c>; a Character and a string enumeration value as <c>xs:string</c>, an integer enumeration value as
/// <c>xs:int</c>).
/// </para>
/// <para>
/// <b>Values.</b> Strings are written as held, whitespace included; a carriage return is written as <c>&amp;#xD;</c> so a
/// parser's line-end normalisation cannot change it. Temporal values are the lexical strings the objects hold. Reals use the
/// shortest form that round-trips; NaN and infinities are errors. <c>Array&lt;Octet&gt;</c> is base64; enumerations are
/// their RM value. Every value must conform to the RM type its attribute declares, by the rules of
/// <see cref="OpenEhrJson.Serialize(object)"/>. The output is UTF-8 without a byte order mark, with an XML declaration and no
/// indentation.
/// </para>
/// <para>
/// All members are thread-safe and use no reflection and no XML schemas.
/// </para>
/// </remarks>
public static class OpenEhrXml
{
    /// <summary>The ITS-XML Release-2.0.0 namespace (RM 1.1.0 schemas): <c>http://schemas.openehr.org/v2</c>.</summary>
    public const string V2NamespaceUri = "http://schemas.openehr.org/v2";

    /// <summary>The namespace EHRbase, Archie and the openEHR conformance fixtures use: <c>http://schemas.openehr.org/v1</c>.</summary>
    public const string V1NamespaceUri = "http://schemas.openehr.org/v1";

    /// <summary>Writes <paramref name="value"/>, a registered RM object or enumeration value, as a canonical XML document.</summary>
    /// <param name="value">The root of the document.</param>
    /// <param name="ns">The namespace profile; <see cref="OpenEhrXmlNamespace.V2"/> unless given.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException">The CLR type of <paramref name="value"/> is not registered in <c>RmTypeRegistry</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ns"/> is not a defined profile.</exception>
    /// <exception cref="OpenEhrXmlException">A nested value cannot be written (a value that does not conform to the RM type its attribute declares, a non-finite Real, a string, Character, hash key or <c>archetype_node_id</c> with a character XML 1.0 cannot carry, two hash keys of the same text, a null container element, an unregistered type, or nesting beyond 256 elements).</exception>
    public static string Serialize(object value, OpenEhrXmlNamespace ns = OpenEhrXmlNamespace.V2) =>
        Encoding.UTF8.GetString(SerializeToUtf8Bytes(value, ns));

    /// <inheritdoc cref="Serialize(object, OpenEhrXmlNamespace)"/>
    public static byte[] SerializeToUtf8Bytes(object value, OpenEhrXmlNamespace ns = OpenEhrXmlNamespace.V2)
    {
        ArgumentNullException.ThrowIfNull(value);
        var namespaceUri = RmXml.NamespaceUri(ns);
        using var buffer = new MemoryStream();
        using (var writer = XmlWriter.Create(buffer, CreateWriterSettings()))
        {
            RmXmlWriter.WriteDocument(writer, value, namespaceUri);
        }

        return buffer.ToArray();
    }

    /// <summary>
    /// <see cref="NewLineHandling.Entitize"/> writes a carriage return as <c>&amp;#xD;</c> (and line ends in attributes as
    /// character references), which a parser's line-end and attribute-value normalisation leave alone; the default
    /// <see cref="NewLineHandling.Replace"/> would rewrite them and change the data.
    /// </summary>
    private static XmlWriterSettings CreateWriterSettings() => new()
    {
        Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        OmitXmlDeclaration = false,
        Indent = false,
        NewLineHandling = NewLineHandling.Entitize,
        CheckCharacters = true,
    };
}
