// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using System.Xml;
using Ignixa.OpenEhr.Rm;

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
/// ITEM_STRUCTURE), <c>extract</c>, <c>extract_request</c> or <c>versioned_object</c> (any X_VERSIONED_OBJECT) for those types,
/// otherwise the bare RM type name in lower case (<c>ehr_status</c>).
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
/// <b>Reading</b> is strict and treats the document as untrusted. DTDs are refused (so no entity is declared or expanded),
/// nothing is resolved, and documents are budgeted (<see cref="OpenEhrXmlReaderOptions"/>: size, elements, XML attributes and
/// text nodes; nesting is fixed at 256 elements and attributes at 64 per element). The root may be in either namespace, and every
/// RM element must be in the root's. Element order
/// is not enforced; unknown elements and XML attributes, a repeated single-valued element, text inside an RM object, child
/// elements inside a primitive, <c>xsi:nil</c>, wrong lexical forms, out-of-range numbers, non-finite Reals and unknown
/// enumeration values are errors. <c>xsi:type</c> is a QName resolved against the element's in-scope namespaces; without it, an
/// element has the type it declares (the XSD's where that is a concrete RM type the slot accepts, else the RM's, which must then
/// be concrete), and <c>Any</c> slots require it. An absent mandatory container is read as an empty one. Mandatory attributes
/// are otherwise not enforced (use <c>RmValidator.CheckMandatory</c>), except those whose CLR property cannot represent absence.
/// Every input error is an <see cref="OpenEhrXmlException"/> with a fixed message that never quotes the input.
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
    /// Reads canonical XML whose static type is <typeparamref name="T"/>: the root <c>xsi:type</c>, if present, must conform to
    /// it, and is required when <typeparamref name="T"/> is abstract. The document may use either openEHR namespace.
    /// </summary>
    /// <param name="xml">The document. Its length is checked against <see cref="OpenEhrXmlReaderOptions.MaxDocumentSize"/> (characters) before parsing.</param>
    /// <param name="options">Reading budgets; <see cref="OpenEhrXmlReaderOptions.Default"/> unless given.</param>
    /// <exception cref="ArgumentNullException"><paramref name="xml"/> is null.</exception>
    /// <exception cref="ArgumentException"><typeparamref name="T"/> is not a registered RM type.</exception>
    /// <exception cref="OpenEhrXmlException">
    /// The input is not canonical XML for a <typeparamref name="T"/>, or exceeds a budget. The message is fixed text that never
    /// quotes the input; <see cref="OpenEhrXmlException.XmlPath"/> locates the value and <see cref="XmlException.LineNumber"/> and
    /// <see cref="XmlException.LinePosition"/> the text where known.
    /// </exception>
    public static T Deserialize<T>(string xml, OpenEhrXmlReaderOptions? options = null)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(xml);
        var staticType = RegisteredType(typeof(T));
        return (T)RmXmlReader.Read(Load(xml, options ?? OpenEhrXmlReaderOptions.Default), staticType);
    }

    /// <summary>
    /// Reads canonical XML whose static type is <typeparamref name="T"/> from <paramref name="xml"/>, as
    /// <see cref="Deserialize{T}(string, OpenEhrXmlReaderOptions?)"/> does. The encoding is detected from the byte order mark or
    /// XML declaration (UTF-8 by default); the stream is read forward only and not disposed.
    /// </summary>
    /// <param name="xml">
    /// The document. At most <see cref="OpenEhrXmlReaderOptions.MaxDocumentSize"/> bytes are read, counted while reading, so an
    /// oversized stream is rejected without being buffered; the decoded characters are bounded by the same number.
    /// </param>
    /// <param name="options">Reading budgets; <see cref="OpenEhrXmlReaderOptions.Default"/> unless given.</param>
    /// <exception cref="ArgumentNullException"><paramref name="xml"/> is null.</exception>
    /// <exception cref="ArgumentException"><typeparamref name="T"/> is not a registered RM type.</exception>
    /// <exception cref="OpenEhrXmlException">
    /// The input is not canonical XML for a <typeparamref name="T"/>, or exceeds a budget. The message is fixed text that never
    /// quotes the input; <see cref="OpenEhrXmlException.XmlPath"/> locates the value and <see cref="XmlException.LineNumber"/> and
    /// <see cref="XmlException.LinePosition"/> the text where known.
    /// </exception>
    public static T Deserialize<T>(Stream xml, OpenEhrXmlReaderOptions? options = null)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(xml);
        var staticType = RegisteredType(typeof(T));
        return (T)RmXmlReader.Read(Load(xml, options ?? OpenEhrXmlReaderOptions.Default), staticType);
    }

    /// <summary>
    /// Reads canonical XML whose static type is the RM type <paramref name="rmTypeName"/> (<c>COMPOSITION</c>,
    /// <c>ORIGINAL_VERSION</c>, <c>ORIGINAL_VERSION&lt;COMPOSITION&gt;</c>, or an enumeration such as <c>PROPORTION_KIND</c>); a bare
    /// generic name means its default closure.
    /// </summary>
    /// <param name="xml">The document. Its length is checked against <see cref="OpenEhrXmlReaderOptions.MaxDocumentSize"/> (characters) before parsing.</param>
    /// <param name="rmTypeName">The static RM type of the document's root.</param>
    /// <param name="options">Reading budgets; <see cref="OpenEhrXmlReaderOptions.Default"/> unless given.</param>
    /// <exception cref="ArgumentNullException"><paramref name="xml"/> or <paramref name="rmTypeName"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="rmTypeName"/> is not registered.</exception>
    /// <exception cref="OpenEhrXmlException">
    /// The input is not canonical XML for that type, or exceeds a budget. The message is fixed text that never quotes the input;
    /// <see cref="OpenEhrXmlException.XmlPath"/> locates the value and <see cref="XmlException.LineNumber"/> and
    /// <see cref="XmlException.LinePosition"/> the text where known.
    /// </exception>
    public static object Deserialize(string xml, string rmTypeName, OpenEhrXmlReaderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var staticType = RegisteredType(rmTypeName);
        return RmXmlReader.Read(Load(xml, options ?? OpenEhrXmlReaderOptions.Default), staticType);
    }

    /// <summary>
    /// Reads canonical XML whose static type is the RM type <paramref name="rmTypeName"/> from <paramref name="xml"/>, as
    /// <see cref="Deserialize(string, string, OpenEhrXmlReaderOptions?)"/> does. The encoding is detected from the byte order mark or
    /// XML declaration (UTF-8 by default); the stream is read forward only and not disposed.
    /// </summary>
    /// <param name="xml">
    /// The document. At most <see cref="OpenEhrXmlReaderOptions.MaxDocumentSize"/> bytes are read, counted while reading, so an
    /// oversized stream is rejected without being buffered; the decoded characters are bounded by the same number.
    /// </param>
    /// <param name="rmTypeName">The static RM type of the document's root.</param>
    /// <param name="options">Reading budgets; <see cref="OpenEhrXmlReaderOptions.Default"/> unless given.</param>
    /// <exception cref="ArgumentNullException"><paramref name="xml"/> or <paramref name="rmTypeName"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="rmTypeName"/> is not registered.</exception>
    /// <exception cref="OpenEhrXmlException">
    /// The input is not canonical XML for that type, or exceeds a budget. The message is fixed text that never quotes the input;
    /// <see cref="OpenEhrXmlException.XmlPath"/> locates the value and <see cref="XmlException.LineNumber"/> and
    /// <see cref="XmlException.LinePosition"/> the text where known.
    /// </exception>
    public static object Deserialize(Stream xml, string rmTypeName, OpenEhrXmlReaderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var staticType = RegisteredType(rmTypeName);
        return RmXmlReader.Read(Load(xml, options ?? OpenEhrXmlReaderOptions.Default), staticType);
    }

    private static RmTypeInfo RegisteredType(Type clrType) =>
        RmTypeRegistry.TryGetByClrType(clrType, out var info)
            ? info
            : throw new ArgumentException($"{clrType} is not a registered RM type.", nameof(clrType));

    private static RmTypeInfo RegisteredType(string rmTypeName)
    {
        ArgumentNullException.ThrowIfNull(rmTypeName);
        return RmTypeRegistry.TryGet(rmTypeName, out var info)
            ? info
            : throw new ArgumentException($"RM type '{rmTypeName}' is not registered.", nameof(rmTypeName));
    }

    private static XmlTreeElement Load(string xml, OpenEhrXmlReaderOptions options)
    {
        if (xml.Length > options.MaxDocumentSize)
        {
            throw new OpenEhrXmlException(
                string.Create(CultureInfo.InvariantCulture, $"The document is longer than the maximum of {options.MaxDocumentSize} characters"),
                RmXmlPath.Document.ToString());
        }

        using var text = new StringReader(xml);
        return Parse(settings => XmlReader.Create(text, settings), options);
    }

    private static XmlTreeElement Load(Stream xml, OpenEhrXmlReaderOptions options)
    {
        // Both budgets apply: the stream counts bytes, the parser counts decoded characters.
        using var budgeted = new SizeLimitedReadStream(xml, options.MaxDocumentSize);
        return Parse(settings => XmlReader.Create(budgeted, settings), options);
    }

    /// <summary>
    /// Creates the parser and builds the <see cref="XmlTreeElement"/> tree through <see cref="DepthLimitedXmlReader"/>, keeping line
    /// information and whitespace (string values are read exactly). No LINQ to XML tree is built: <c>XDocument.Load</c> would intern
    /// every element, attribute and <c>xmlns</c> prefix name of untrusted input in process-wide name tables. Creation is inside the same handler as loading, since <see cref="XmlReader.Create(Stream, XmlReaderSettings)"/>
    /// already reads the start of a stream to detect its encoding. A parser error (malformed text, a DTD, an entity reference,
    /// invalid characters or an unsupported encoding) becomes the one fixed malformed error with only its line and position, since
    /// its own message quotes the input; the budget errors of the wrapper and the size-limited stream are already
    /// <see cref="OpenEhrXmlException"/>s and propagate unchanged.
    /// </summary>
    private static XmlTreeElement Parse(Func<XmlReaderSettings, XmlReader> createReader, OpenEhrXmlReaderOptions options)
    {
        try
        {
            using var reader = createReader(CreateReaderSettings(options));
            using var limited = new DepthLimitedXmlReader(reader, options);
            return XmlTreeBuilder.Load(limited);
        }
        catch (XmlException ex) when (ex is not OpenEhrXmlException)
        {
            throw new OpenEhrXmlException(
                "The XML is not well-formed, or uses a DTD or entity reference, which is not allowed",
                RmXmlPath.Document.ToString(),
                ex.LineNumber,
                ex.LinePosition);
        }
    }

    /// <summary>
    /// The parser for untrusted input, shared by string and stream input: DTDs are refused outright (so no entity can be declared
    /// or expanded), nothing is ever resolved, comments and processing instructions are skipped, whitespace is kept, characters are
    /// checked and at most <see cref="OpenEhrXmlReaderOptions.MaxDocumentSize"/> decoded characters are read.
    /// <see cref="XmlReaderSettings.NameTable"/> stays null, so every reader gets its own name table, collected with it; a shared
    /// one would intern the names of every untrusted document for its lifetime.
    /// </summary>
    internal static XmlReaderSettings CreateReaderSettings(OpenEhrXmlReaderOptions options) => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        IgnoreWhitespace = false,
        CheckCharacters = true,
        CloseInput = false,
        MaxCharactersInDocument = options.MaxDocumentSize,
    };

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
