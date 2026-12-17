// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Xml;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// Writes RM object graphs as canonical XML (openEHR ITS-XML), driven only by <see cref="RmTypeRegistry"/> metadata, its
/// generated accessors and the <see cref="RmXmlObjectLayout"/> of each type (no reflection, no schemas).
/// </summary>
/// <remarks>
/// <para>
/// The walk mirrors <see cref="RmJsonWriter"/>: each object has a runtime closure (whose accessors read it) and a
/// <em>logical</em> type, the closure the reader resolves from the bare generic name in that slot, and every value is
/// checked against its slot's logical RM type, so whatever is written, the reader accepts.
/// </para>
/// <para>
/// <c>xsi:type</c> is written on the root always, and on a nested RM object exactly when its bare generic name differs
/// from the type the element declares (<see cref="RmXmlMember.DeclaredTypeName"/>). A primitive in an <c>Any</c> slot carries
/// an XSD built-in type (<c>xs:string</c>, <c>xs:int</c>), with <c>xs</c> declared on that element.
/// </para>
/// <para>
/// Every element counts one level toward <see cref="RmXml.MaxDepth"/>, primitive ones included, exactly as the reader
/// counts them. Errors are <see cref="OpenEhrXmlException"/>s with fixed reasons that never contain a value; the output
/// is abandoned.
/// </para>
/// </remarks>
internal sealed class RmXmlWriter
{
    private const string Hash = "Hash";
    private const string Any = "Any";

    private const string InvalidCharacter =
        "The text contains a character XML 1.0 cannot carry (a control character other than tab, line feed and carriage return, U+FFFE, U+FFFF or an unpaired surrogate)";

    private readonly XmlWriter _writer;
    private readonly string _namespace;

    private RmXmlWriter(XmlWriter writer, string ns)
    {
        _writer = writer;
        _namespace = ns;
    }

    /// <summary>Writes <paramref name="value"/> as a complete document whose openEHR elements are in <paramref name="ns"/>.</summary>
    /// <exception cref="ArgumentException">The CLR type of <paramref name="value"/> is not registered.</exception>
    /// <exception cref="OpenEhrXmlException">A nested value cannot be written as canonical XML.</exception>
    public static void WriteDocument(XmlWriter writer, object value, string ns)
    {
        if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var info))
        {
            throw new ArgumentException($"{value.GetType()} is not a registered RM type.", nameof(value));
        }

        new RmXmlWriter(writer, ns).WriteRoot(info, value);
    }

    /// <summary>
    /// The root element's name: the global element of the ITS-XML document schemas where one exists for the type
    /// (<c>composition</c>, <c>version</c>, <c>items</c>, <c>extract</c>, <c>extract_request</c>), else the bare RM type name
    /// in lower case (<c>ehr_status</c>).
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Root element names are lower-case RM type names by definition; nothing is compared.")]
    private static string RootElementName(RmTypeInfo info) => info.RmGenericName switch
    {
        "COMPOSITION" => "composition",
        "EXTRACT" => "extract",
        "EXTRACT_REQUEST" => "extract_request",
        _ when info.Conforms("VERSION") => "version",
        _ when info.Conforms("ITEM_STRUCTURE") => "items",
        var name => name.ToLowerInvariant(),
    };

    /// <summary>
    /// Whether a primitive in an <c>object</c>-typed slot is one the reader accepts for the slot's logical RM type (the
    /// rule of <see cref="RmJsonWriter"/>): anything except <c>byte[]</c> for <c>Any</c>, a number for <c>Real</c>, never a
    /// primitive where an RM type is declared.
    /// </summary>
    private static bool PrimitiveFits(object value, string rmTypeName) => rmTypeName switch
    {
        Any => value is not byte[],
        "Real" or "Double" => value is double or int or long,
        "Integer" => value is int,
        "Integer64" => value is int or long,
        "Boolean" => value is bool,
        "Character" => value is char,
        "String" => value is string,
        _ => false,
    };

    /// <summary>The XSD built-in type a primitive in an <c>Any</c> slot is written as; it reads back as the JSON reader would read the JSON value.</summary>
    private static string XsdBuiltInType(object value) => value switch
    {
        bool => "boolean",
        int => "int",
        long => "long",
        double => "double",
        _ => "string",
    };

    /// <summary>Whether a long converts to a double without changing value (see <see cref="RmJsonWriter"/>).</summary>
    private static bool IsExactDouble(long value)
    {
        var real = (double)value;
        return real < 9223372036854775808.0 && (long)real == value;
    }

    private static string RealText(double real, RmXmlPath path) =>
        double.IsFinite(real)
            ? real.ToString("R", CultureInfo.InvariantCulture)
            : throw new OpenEhrXmlException("A Real value is not finite, and canonical XML has no representation for it", path.ToString());

    private static object EnumerationValue(RmTypeInfo info, object value, RmXmlPath path) =>
        info.EnumerationItems.FirstOrDefault(i => i.ClrValue.Equals(value))?.RmValue
            ?? throw new OpenEhrXmlException($"The value is not an item of the RM enumeration {info.RmName}", path.ToString());

    private static OpenEhrXmlException NotInSlot(string what, RmAttributeInfo slot, RmXmlPath path) =>
        new($"{what} does not conform to {slot.RmTypeName}, the declared type of '{slot.Name}'", path.ToString());

    private static OpenEhrXmlException NullElement(RmXmlPath path) =>
        new("A null container element has no canonical XML representation", path.ToString());

    /// <summary>
    /// Rejects text XML 1.0 cannot carry, which <see cref="XmlWriter"/> would otherwise reject without a path (or, with
    /// character checking off, write as a document no parser accepts). Surrogate pairs are valid; a lone surrogate is not.
    /// </summary>
    private static void RequireXmlCharacters(ReadOnlySpan<char> text, RmXmlPath path)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (XmlConvert.IsXmlChar(text[i]))
            {
                continue;
            }

            if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i]))
            {
                i++;
                continue;
            }

            throw new OpenEhrXmlException(InvalidCharacter, path.ToString());
        }
    }

    /// <summary>
    /// Counts one element level. RM graphs are trees; the limit turns a cyclic or runaway graph into an error instead of a
    /// stack overflow, and keeps every document the writer emits within what the reader accepts.
    /// </summary>
    private static int Enter(int depth, RmXmlPath path) =>
        depth < RmXml.MaxDepth
            ? depth + 1
            : throw new OpenEhrXmlException($"The maximum depth of {RmXml.MaxDepth} elements is exceeded; the object graph is too deep or cyclic", path.ToString());

    private void WriteRoot(RmTypeInfo info, object value)
    {
        var rootName = RootElementName(info);
        var path = RmXmlPath.Root(rootName);
        var depth = Enter(0, path);
        _writer.WriteStartDocument();
        _writer.WriteStartElement(rootName, _namespace);
        _writer.WriteAttributeString("xmlns", _namespace);
        _writer.WriteAttributeString("xmlns", "xsi", null, RmXml.XsiNamespace);
        WriteXsiType(info.RmGenericName);
        if (info.IsEnumeration)
        {
            WriteText(EnumerationValue(info, value, path), path);
        }
        else
        {
            WriteObjectContent(info, info, value, path, depth);
        }

        _writer.WriteEndElement();
        _writer.WriteEndDocument();
    }

    /// <summary>
    /// Writes the attributes after <c>xsi:type</c> and the child elements of an RM object: <paramref name="runtime"/> is its
    /// registered closure (whose getters read it and whose layout orders it) and <paramref name="logical"/> the closure the
    /// reader will resolve, whose attributes declare the nested slots. Both are closures of the same class.
    /// </summary>
    private void WriteObjectContent(RmTypeInfo runtime, RmTypeInfo logical, object value, RmXmlPath path, int depth)
    {
        var layout = RmXmlObjectLayout.For(runtime);
        if (layout.ArchetypeNodeId?.Get(value) is string archetypeNodeId)
        {
            RequireXmlCharacters(archetypeNodeId, path.Attribute(RmXml.ArchetypeNodeIdAttribute));
            _writer.WriteAttributeString(RmXml.ArchetypeNodeIdAttribute, archetypeNodeId);
        }

        foreach (var member in layout.Members)
        {
            // Null and empty containers, optional or mandatory, write nothing: XML has no empty-container form.
            var attributeValue = member.Attribute.Get(value);
            if (attributeValue is null)
            {
                continue;
            }

            var slot = ReferenceEquals(runtime, logical) ? member.Attribute : logical.FindAttribute(member.Attribute.Name)!;
            var declaredType = member.DeclaredTypeName(slot);
            switch (attributeValue)
            {
                case IDictionary hash when member.Attribute.ContainerType == Hash:
                    WriteHash(member.XmlName, hash, slot, declaredType, path, depth);
                    break;
                case byte[] octets when member.Attribute.ClrType == typeof(byte[]):
                    // A declared Array<Octet>; a byte[] boxed in an object-typed slot is checked against the slot instead.
                    WriteOctets(member.XmlName, octets, path.Element(member.XmlName), depth);
                    break;
                case IEnumerable list and not string when member.Attribute.IsContainer:
                    WriteList(member.XmlName, list, slot, declaredType, path, depth);
                    break;
                default:
                    WriteValue(member.XmlName, null, attributeValue, slot, declaredType, path.Element(member.XmlName), depth);
                    break;
            }
        }
    }

    private void WriteList(string xmlName, IEnumerable list, RmAttributeInfo slot, string? declaredType, RmXmlPath parentPath, int depth)
    {
        var index = 0;
        foreach (var element in list)
        {
            var elementPath = parentPath.Element(xmlName, index++);
            WriteValue(xmlName, null, element ?? throw NullElement(elementPath), slot, declaredType, elementPath, depth);
        }
    }

    private void WriteHash(string xmlName, IDictionary hash, RmAttributeInfo slot, string? declaredType, RmXmlPath parentPath, int depth)
    {
        // The dictionary's own comparer may keep two keys of the same text apart (a reference-equality comparer); the
        // reader compares id attributes by text.
        var written = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (DictionaryEntry entry in hash)
        {
            var entryPath = parentPath.Element(xmlName, index++);
            var key = (string)entry.Key;
            if (!written.Add(key))
            {
                throw new OpenEhrXmlException("Two hash keys have the same text, so their entries could not be told apart", entryPath.Attribute(RmXml.HashKeyAttribute).ToString());
            }

            WriteValue(xmlName, key, entry.Value ?? throw NullElement(entryPath), slot, declaredType, entryPath, depth);
        }
    }

    private void WriteOctets(string xmlName, byte[] octets, RmXmlPath path, int depth)
    {
        // An empty Array<Octet> is an empty container: nothing is written, as for an empty optional one in JSON.
        if (octets.Length == 0)
        {
            return;
        }

        Enter(depth, path);
        _writer.WriteStartElement(xmlName, _namespace);
        _writer.WriteBase64(octets, 0, octets.Length);
        _writer.WriteEndElement();
    }

    /// <summary>
    /// Writes one value of an attribute (one element, for containers and hash entries) whose logical slot is
    /// <paramref name="slot"/>. <paramref name="hashKey"/> is the entry's key for a <c>Hash</c>, written as <c>id</c>.
    /// </summary>
    private void WriteValue(string xmlName, string? hashKey, object value, RmAttributeInfo slot, string? declaredType, RmXmlPath path, int depth)
    {
        depth = Enter(depth, path);
        _writer.WriteStartElement(xmlName, _namespace);
        if (hashKey is not null)
        {
            RequireXmlCharacters(hashKey, path.Attribute(RmXml.HashKeyAttribute));
            _writer.WriteAttributeString(RmXml.HashKeyAttribute, hashKey);
        }

        if (value is string or bool or int or long or double or char or byte[])
        {
            WritePrimitive(value, slot, path);
        }
        else if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var info))
        {
            throw new OpenEhrXmlException($"A value of CLR type {value.GetType()} is neither an RM primitive nor a registered RM type", path.ToString());
        }
        else if (info.IsEnumeration)
        {
            // Written as its RM value, which only an Any slot (or the enumeration itself) reads back.
            if (slot.RmTypeName != Any && slot.RmTypeName != info.RmName)
            {
                throw NotInSlot($"The {info.RmName} value", slot, path);
            }

            var rmValue = EnumerationValue(info, value, path);
            if (slot.RmTypeName == Any)
            {
                WriteXsdBuiltInType(XsdBuiltInType(rmValue));
            }

            WriteText(rmValue, path);
        }
        else
        {
            // The reader resolves the bare generic name in this slot; do the same to get the logical type.
            if (!slot.TryResolveValueType(info.RmGenericName, out var resolution))
            {
                throw NotInSlot($"RM type {info.RmName}", slot, path);
            }

            if (info.RmGenericName != declaredType)
            {
                WriteXsiType(info.RmGenericName);
            }

            WriteObjectContent(info, resolution.Logical, value, path, depth);
        }

        _writer.WriteEndElement();
    }

    private void WritePrimitive(object value, RmAttributeInfo slot, RmXmlPath path)
    {
        // A typed CLR property can only hold its own primitive; an object-typed one (Any, Real, an RM type) can hold anything.
        if (slot.ElementClrType == typeof(object))
        {
            if (!PrimitiveFits(value, slot.RmTypeName))
            {
                throw NotInSlot($"A {value.GetType().Name} value", slot, path);
            }

            if (slot.RmTypeName == Any)
            {
                WriteXsdBuiltInType(XsdBuiltInType(value));
            }
            else if (value is long integer64 && !IsExactDouble(integer64))
            {
                throw new OpenEhrXmlException($"An Integer64 value has no exact Real representation for {slot.RmTypeName} '{slot.Name}'", path.ToString());
            }
            else if (value is int or long)
            {
                // An integer in a Real slot (DV_AMOUNT.accuracy) is written as the Real the reader returns.
                value = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            }
        }

        WriteText(value, path);
    }

    private void WriteText(object value, RmXmlPath path)
    {
        switch (value)
        {
            case string text:
                RequireXmlCharacters(text, path);
                _writer.WriteString(text);
                break;
            case char character:
                RequireXmlCharacters(new ReadOnlySpan<char>(in character), path);
                _writer.WriteString(character.ToString());
                break;
            case bool flag:
                _writer.WriteString(flag ? "true" : "false");
                break;
            case int integer:
                _writer.WriteString(integer.ToString(CultureInfo.InvariantCulture));
                break;
            case long integer64:
                _writer.WriteString(integer64.ToString(CultureInfo.InvariantCulture));
                break;
            case double real:
                _writer.WriteString(RealText(real, path));
                break;
            default:
                // Only a byte[] is left, and PrimitiveFits admits it in no object-typed slot; Array<Octet> is written by WriteOctets.
                throw new UnreachableException($"A {value.GetType()} reached the text writer.");
        }
    }

    private void WriteXsiType(string rmTypeName) => _writer.WriteAttributeString("xsi", "type", RmXml.XsiNamespace, rmTypeName);

    /// <summary>Writes <c>xsi:type="xs:…"</c>, declaring the <c>xs</c> prefix on this element unless an ancestor already has.</summary>
    private void WriteXsdBuiltInType(string localName)
    {
        if (_writer.LookupPrefix(RmXml.XsNamespace) is null)
        {
            _writer.WriteAttributeString("xmlns", "xs", null, RmXml.XsNamespace);
        }

        _writer.WriteAttributeString("xsi", "type", RmXml.XsiNamespace, "xs:" + localName);
    }
}
