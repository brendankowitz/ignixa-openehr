// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// Reads canonical XML (openEHR ITS-XML) into RM objects, driven only by <see cref="RmTypeRegistry"/> metadata, its
/// generated factories and accessors and the <see cref="RmXmlObjectLayout"/> of each type (no reflection, no schemas). The
/// input is a parsed <see cref="XElement"/> tree, built under the budgets of <see cref="DepthLimitedXmlReader"/>, so
/// recursion is bounded by <see cref="RmXml.MaxDepth"/>.
/// </summary>
/// <remarks>
/// <para>
/// The rules mirror <see cref="RmJsonReader"/>: each value is read against the <em>logical</em> attribute (its RM type
/// decides conformance) and the <em>storage</em> attribute (its CLR property is set), and <c>xsi:type</c> plays the role of
/// <c>_type</c>. A missing <c>xsi:type</c> means the type the element declares: the XSD type where the layout has the element
/// and that type is a concrete RM type the slot accepts (exactly the type the writer omits <c>xsi:type</c> for), otherwise the
/// RM attribute's declared type, which must then be concrete.
/// </para>
/// <para>
/// Every element must be in the root's openEHR namespace. Element order is not enforced; repeated elements of a container
/// may be interleaved with others and are appended in document order. Every error message is fixed text that names at
/// most registered RM vocabulary; input text (unmatched names, values, unregistered <c>xsi:type</c> values, hash keys) is
/// never quoted.
/// </para>
/// </remarks>
internal sealed class RmXmlReader
{
    private const string Any = "Any";
    private const string Hash = "Hash";

    private static readonly XNamespace Xsi = RmXml.XsiNamespace;
    private static readonly XName XsiType = Xsi + "type";
    private static readonly XName XsiNil = Xsi + "nil";
    private static readonly XName XsiSchemaLocation = Xsi + "schemaLocation";
    private static readonly XName XsiNoNamespaceSchemaLocation = Xsi + "noNamespaceSchemaLocation";
    private static readonly XName ArchetypeNodeId = RmXml.ArchetypeNodeIdAttribute;
    private static readonly XName HashKey = RmXml.HashKeyAttribute;
    private static readonly char[] XmlWhitespace = [' ', '\t', '\r', '\n'];

    private readonly XNamespace _namespace;

    /// <summary>
    /// The in-scope namespace bindings of the element being read: prefix to the stack of URIs its enclosing declarations bind,
    /// innermost last. Kept along the walk (<see cref="EnterScope"/>, <see cref="ExitScope"/>) so an <c>xsi:type</c> prefix resolves in
    /// constant time; walking the ancestors' attributes for every lookup would make a document with many declarations and many
    /// typed descendants quadratic within every budget.
    /// </summary>
    private readonly Dictionary<string, List<string>> _bindings = new(StringComparer.Ordinal);

    private RmXmlReader(XNamespace ns)
    {
        _namespace = ns;
    }

    /// <summary>How an element is reached, which decides the XML attributes it may carry besides namespace declarations and <c>xsi:type</c>.</summary>
    private enum Role
    {
        /// <summary>The document element: may also carry <c>xsi:schemaLocation</c> and <c>xsi:noNamespaceSchemaLocation</c> (ignored).</summary>
        Root,

        /// <summary>The element of a single-valued attribute or a List or Set item.</summary>
        Value,

        /// <summary>A <c>Hash</c> entry: carries its key in <c>id</c>.</summary>
        HashEntry,
    }

    /// <exception cref="OpenEhrXmlException">The tree does not describe a value of <paramref name="staticType"/>.</exception>
    public static object Read(XElement root, RmTypeInfo staticType)
    {
        var path = RmXmlPath.Root(RmXml.RootElementName(staticType));
        if (!RmXml.IsOpenEhrNamespace(root.Name.NamespaceName))
        {
            throw Error(
                $"The root element is not in an openEHR namespace ({OpenEhrXml.V2NamespaceUri} or {OpenEhrXml.V1NamespaceUri})",
                path,
                root);
        }

        var reader = new RmXmlReader(root.Name.Namespace);
        reader.EnterScope(root);
        return staticType.IsEnumeration
            ? reader.ReadRootEnumeration(root, staticType, path)
            : reader.ReadObject(root, RmObjectSlot.ForRoot(staticType), null, Role.Root, path);
    }

    private static OpenEhrXmlException Error(string reason, RmXmlPath path, XObject location)
    {
        IXmlLineInfo lineInfo = location;
        return lineInfo.HasLineInfo()
            ? new OpenEhrXmlException(reason, path.ToString(), lineInfo.LineNumber, lineInfo.LinePosition)
            : new OpenEhrXmlException(reason, path.ToString());
    }

    private static bool IsXmlWhitespace(string text) => text.AsSpan().IndexOfAnyExcept(XmlWhitespace) < 0;

    private static bool IsNCName(string name)
    {
        if (name.Length == 0 || !XmlConvert.IsStartNCNameChar(name[0]))
        {
            return false;
        }

        foreach (var character in name.AsSpan(1))
        {
            if (!XmlConvert.IsNCNameChar(character))
            {
                return false;
            }
        }

        return true;
    }

    private static Type PrimitiveClrType(string rmTypeName) => rmTypeName switch
    {
        "Real" or "Double" => typeof(double),
        "Integer" => typeof(int),
        "Integer64" => typeof(long),
        "Boolean" => typeof(bool),
        "Character" => typeof(char),
        _ => typeof(string),
    };

    /// <summary>The CLR type of a primitive whose <c>Any</c> slot names it by an XSD built-in type, as the writer emits them.</summary>
    private static Type? XsdBuiltInClrType(string localName) => localName switch
    {
        "string" => typeof(string),
        "boolean" => typeof(bool),
        "int" => typeof(int),
        "long" => typeof(long),
        "double" => typeof(double),
        _ => null,
    };

    /// <summary>The primitive CLR type a typed CLR property holds (nullable or not); null for RM objects and enumerations.</summary>
    private static Type? PrimitiveOf(Type clrType) => (Nullable.GetUnderlyingType(clrType) ?? clrType) switch
    {
        var type when type == typeof(string) || type == typeof(bool) || type == typeof(int) || type == typeof(long)
            || type == typeof(double) || type == typeof(char) => type,
        _ => null,
    };

    private static object ParsePrimitive(string text, Type clrType, RmXmlPath path, XElement element)
    {
        if (clrType == typeof(string))
        {
            return text;
        }

        // Every XSD primitive except xs:string collapses whitespace, so surrounding XML whitespace is ignored.
        var trimmed = text.Trim(XmlWhitespace);
        if (clrType == typeof(bool))
        {
            return trimmed switch
            {
                "true" or "1" => true,
                "false" or "0" => false,
                _ => throw Error("The text is not a Boolean (true, false, 1 or 0)", path, element),
            };
        }

        if (clrType == typeof(int))
        {
            return int.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer)
                ? integer
                : throw Error("The text is not an Integer (a 32-bit integer)", path, element);
        }

        if (clrType == typeof(long))
        {
            return long.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer64)
                ? integer64
                : throw Error("The text is not an Integer64 (a 64-bit integer)", path, element);
        }

        if (clrType == typeof(double))
        {
            // NumberStyles.Float also accepts "Infinity" and "NaN", and an overflowing exponent parses as infinity: all rejected.
            return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var real) && double.IsFinite(real)
                ? real
                : throw Error("The text is not a finite Real", path, element);
        }

        return text.Length == 1 ? text[0] : throw Error("The text is not a single Character", path, element);
    }

    /// <summary>
    /// Decodes base64 straight from the element text: <see cref="Convert.TryFromBase64Chars"/> skips the XML whitespace characters
    /// itself, and one counting pass sizes the destination to the significant characters, so whitespace-heavy input allocates
    /// nothing per fragment and no buffer larger than the decoded value needs.
    /// </summary>
    private static byte[] ParseOctets(string text, RmXmlPath path, XElement element)
    {
        var significant = text.Length;
        foreach (var character in text)
        {
            if (character is ' ' or '\t' or '\r' or '\n')
            {
                significant--;
            }
        }

        var buffer = new byte[significant / 4 * 3];
        if (!Convert.TryFromBase64Chars(text, buffer, out var written))
        {
            throw Error("The text is not base64 for an Array<Octet>", path, element);
        }

        return written == buffer.Length ? buffer : buffer[..written];
    }

    private object ReadRootEnumeration(XElement root, RmTypeInfo enumeration, RmXmlPath path)
    {
        if (root.Attribute(XsiType) is { } typeAttribute)
        {
            var (isXmlSchema, localName) = ResolveXsiType(typeAttribute, path);
            if (isXmlSchema || localName != enumeration.RmName)
            {
                throw Error($"The xsi:type of the root does not name the RM enumeration {enumeration.RmName}", path, typeAttribute);
            }
        }

        return ReadEnumeration(root, enumeration, Role.Root, allowXsiType: true, path);
    }

    /// <summary>
    /// Reads an RM object element. <paramref name="xsdTypeName"/> is the XSD type the layout declares for the element (null at
    /// the root, for <c>xs:anyType</c>, simple types and attributes the XSD lacks); it is the default when <c>xsi:type</c> is absent.
    /// </summary>
    private object ReadObject(XElement element, RmObjectSlot slot, string? xsdTypeName, Role role, RmXmlPath path)
    {
        var (logical, storage) = ResolveType(element, slot, xsdTypeName, path);
        var layout = RmXmlObjectLayout.For(storage);
        var instance = storage.Create();
        ReadXmlAttributes(element, logical, layout, instance, role, path);
        var present = ReadChildElements(element, logical, storage, layout, instance, path);
        CompleteAbsentAttributes(element, logical, layout, instance, present, path);
        return instance;
    }

    private (RmTypeInfo Logical, RmTypeInfo Storage) ResolveType(XElement element, RmObjectSlot slot, string? xsdTypeName, RmXmlPath path)
    {
        if (element.Attribute(XsiType) is not { } typeAttribute)
        {
            return ResolveDeclaredType(element, slot, xsdTypeName, path);
        }

        var (isXmlSchema, localName) = ResolveXsiType(typeAttribute, path);
        if (isXmlSchema)
        {
            throw Error("An XML Schema type in xsi:type is allowed only for a primitive in an Any slot", path, typeAttribute);
        }

        if (!RmTypeRegistry.TryGet(localName, out var registered))
        {
            throw Error("The xsi:type names no registered RM type", path, typeAttribute);
        }

        if (!slot.TryResolve(localName, out var resolution))
        {
            throw Error($"RM type {registered.RmGenericName} does not conform to {slot.DeclaredRmTypeName}", path, typeAttribute);
        }

        return resolution.Storage.IsAbstract || resolution.Storage.IsEnumeration
            ? throw Error($"RM type {registered.RmGenericName} is abstract or an enumeration and cannot be read as an object", path, typeAttribute)
            : resolution;
    }

    /// <summary>
    /// The type an element without <c>xsi:type</c> has: the XSD's declared type when it is a concrete RM type the slot accepts
    /// (what the writer compares against), else the slot's declared RM type, as a missing JSON <c>_type</c> means.
    /// </summary>
    private static (RmTypeInfo Logical, RmTypeInfo Storage) ResolveDeclaredType(XElement element, RmObjectSlot slot, string? xsdTypeName, RmXmlPath path)
    {
        if (xsdTypeName is not null
            && RmTypeRegistry.TryGet(xsdTypeName, out var xsdType)
            && !xsdType.IsAbstract
            && slot.TryResolve(xsdTypeName, out var fromXsd)
            && !fromXsd.Storage.IsAbstract)
        {
            return fromXsd;
        }

        var declared = slot.DeclaredRmTypeName;
        if (declared == Any)
        {
            throw Error("xsi:type is required in an Any slot", path, element);
        }

        if (!RmTypeRegistry.TryGet(declared, out var declaredType) || declaredType.IsAbstract)
        {
            throw Error($"xsi:type is required for the abstract type {declared}", path, element);
        }

        return slot.TryResolve(declared, out var resolution)
            ? resolution
            : throw Error($"The declared RM type {declared} cannot be stored in this attribute", path, element);
    }

    /// <summary>
    /// Resolves an <c>xsi:type</c> QName against the in-scope namespaces of the element being read (<see cref="_bindings"/>): an unprefixed name, or one whose prefix maps
    /// to the document's openEHR namespace, names an RM type; one in the XML Schema namespace names a built-in type.
    /// </summary>
    private (bool IsXmlSchema, string LocalName) ResolveXsiType(XAttribute typeAttribute, RmXmlPath path)
    {
        var text = typeAttribute.Value.Trim(XmlWhitespace);
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        var prefix = colon < 0 ? string.Empty : text[..colon];
        var localName = colon < 0 ? text : text[(colon + 1)..];
        if (!IsNCName(localName) || (colon >= 0 && !IsNCName(prefix)))
        {
            throw Error("The xsi:type value is not a QName", path, typeAttribute);
        }

        if (colon < 0)
        {
            return (false, localName);
        }

        var ns = LookupNamespace(prefix) ?? throw Error("The xsi:type prefix is not declared", path, typeAttribute);
        if (ns == _namespace.NamespaceName)
        {
            return (false, localName);
        }

        return ns == RmXml.XsNamespace
            ? (true, localName)
            : throw Error("The xsi:type is in neither the document's openEHR namespace nor the XML Schema namespace", path, typeAttribute);
    }

    /// <summary>The URI a prefix is bound to where the current element is read; <c>xml</c> is bound implicitly.</summary>
    private string? LookupNamespace(string prefix) =>
        _bindings.TryGetValue(prefix, out var uris) && uris.Count > 0 ? uris[^1]
        : prefix == "xml" ? XNamespace.Xml.NamespaceName
        : null;

    /// <summary>Binds the prefixes an element declares, shadowing outer bindings of the same prefixes.</summary>
    private void EnterScope(XElement element)
    {
        foreach (var attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration && attribute.Name.Namespace == XNamespace.Xmlns)
            {
                if (!_bindings.TryGetValue(attribute.Name.LocalName, out var uris))
                {
                    _bindings.Add(attribute.Name.LocalName, uris = []);
                }

                uris.Add(attribute.Value);
            }
        }
    }

    /// <summary>Unbinds what <see cref="EnterScope"/> bound for the same element, restoring the outer bindings.</summary>
    private void ExitScope(XElement element)
    {
        foreach (var attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration && attribute.Name.Namespace == XNamespace.Xmlns)
            {
                var uris = _bindings[attribute.Name.LocalName];
                uris.RemoveAt(uris.Count - 1);
            }
        }
    }

    private static void ReadXmlAttributes(XElement element, RmTypeInfo logical, RmXmlObjectLayout layout, object instance, Role role, RmXmlPath path)
    {
        foreach (var attribute in element.Attributes())
        {
            if (attribute.Name == XsiNil)
            {
                throw Error("xsi:nil is not allowed", path, attribute);
            }

            if (IsAlwaysAllowed(attribute, role))
            {
                continue;
            }

            if (attribute.Name == ArchetypeNodeId && layout.ArchetypeNodeId is { } archetypeNodeId)
            {
                archetypeNodeId.Set(instance, attribute.Value);
                continue;
            }

            throw Error($"An XML attribute is not allowed on an element of RM type {logical.RmName}", path, attribute);
        }
    }

    /// <summary>Namespace declarations, <c>xsi:type</c>, a hash entry's <c>id</c> and the root's schema locations (ignored metadata, never resolved).</summary>
    private static bool IsAlwaysAllowed(XAttribute attribute, Role role) =>
        attribute.IsNamespaceDeclaration
            || attribute.Name == XsiType
            || (role == Role.HashEntry && attribute.Name == HashKey)
            || (role == Role.Root && (attribute.Name == XsiSchemaLocation || attribute.Name == XsiNoNamespaceSchemaLocation));

    /// <summary>Reads the child elements into the attributes they carry; returns the members that were present.</summary>
    private HashSet<RmXmlMember> ReadChildElements(XElement element, RmTypeInfo logical, RmTypeInfo storage, RmXmlObjectLayout layout, object instance, RmXmlPath path)
    {
        var groups = new Dictionary<RmXmlMember, List<XElement>>(ReferenceEqualityComparer.Instance);
        foreach (var node in element.Nodes())
        {
            switch (node)
            {
                case XElement child:
                    if (child.Name.Namespace != _namespace)
                    {
                        throw Error("An element is not in the document's openEHR namespace", path, child);
                    }

                    var member = layout.FindMember(child.Name.LocalName)
                        ?? throw Error($"Unknown element for RM type {logical.RmName}", path, child);
                    if (!groups.TryGetValue(member, out var elements))
                    {
                        groups.Add(member, elements = []);
                    }

                    elements.Add(child);
                    break;
                case XText text when !IsXmlWhitespace(text.Value):
                    throw Error($"Text content is not allowed in an element of RM type {logical.RmName}", path, text);
            }
        }

        foreach (var (member, elements) in groups)
        {
            var storageAttribute = member.Attribute;
            var logicalAttribute = ReferenceEquals(logical, storage) ? storageAttribute : logical.FindAttribute(storageAttribute.Name)!;
            storageAttribute.Set(instance, ReadAttribute(elements, member, logicalAttribute, path));
        }

        return [.. groups.Keys];
    }

    /// <summary>
    /// Attributes no element carried: a non-nullable value type is an error (its CLR default could not be told from a value),
    /// and an absent mandatory container becomes an empty one, since XML cannot write an empty container. Every other absent
    /// attribute stays null; mandatory ones are left to <c>RmValidator</c>.
    /// </summary>
    private static void CompleteAbsentAttributes(XElement element, RmTypeInfo logical, RmXmlObjectLayout layout, object instance, HashSet<RmXmlMember> present, RmXmlPath path)
    {
        foreach (var member in layout.Members)
        {
            var attribute = member.Attribute;
            if (present.Contains(member))
            {
                continue;
            }

            if (!attribute.AcceptsNull)
            {
                throw Error(
                    $"The mandatory attribute '{attribute.Name}' of RM type {logical.RmName} is missing, and its value type cannot represent absence",
                    path.Element(member.XmlName),
                    element);
            }

            if (attribute.IsContainer && attribute.IsMandatory)
            {
                attribute.Set(instance, attribute.ClrType == typeof(byte[]) ? Array.Empty<byte>() : attribute.CreateContainer());
            }
        }
    }

    private object ReadAttribute(List<XElement> elements, RmXmlMember member, RmAttributeInfo logical, RmXmlPath parentPath)
    {
        var storage = member.Attribute;
        var xsdTypeName = member.Xsd?.XsdTypeName;
        if (!logical.IsContainer || storage.ClrType == typeof(byte[]))
        {
            var path = parentPath.Element(member.XmlName);
            if (elements.Count > 1)
            {
                throw Error($"The element of the single-valued attribute '{storage.Name}' is repeated", path, elements[1]);
            }

            return storage.ClrType == typeof(byte[])
                ? ParseOctets(PrimitiveText(elements[0], Role.Value, allowXsiType: false, path), path, elements[0])
                : ReadSingle(elements[0], logical, storage, xsdTypeName, Role.Value, path);
        }

        if (logical.ContainerType == Hash)
        {
            var hash = (IDictionary)storage.CreateContainer();
            for (var index = 0; index < elements.Count; index++)
            {
                var entryPath = parentPath.Element(member.XmlName, index);
                var key = elements[index].Attribute(HashKey)?.Value ?? throw Error("A Hash entry has no id attribute", entryPath, elements[index]);
                if (hash.Contains(key))
                {
                    throw Error("Two Hash entries have the same id", entryPath.Attribute(RmXml.HashKeyAttribute), elements[index]);
                }

                hash.Add(key, ReadSingle(elements[index], logical, storage, xsdTypeName, Role.HashEntry, entryPath));
            }

            return hash;
        }

        var list = (IList)storage.CreateContainer();
        for (var index = 0; index < elements.Count; index++)
        {
            list.Add(ReadSingle(elements[index], logical, storage, xsdTypeName, Role.Value, parentPath.Element(member.XmlName, index)));
        }

        return list;
    }

    /// <summary>
    /// Reads one value of an attribute (one element, for containers), with the element's namespace declarations in scope for it
    /// and its descendants. Errors abandon the whole read, so the scope needs no unwinding on failure.
    /// </summary>
    private object ReadSingle(XElement element, RmAttributeInfo logical, RmAttributeInfo storage, string? xsdTypeName, Role role, RmXmlPath path)
    {
        EnterScope(element);
        var value = ReadValue(element, logical, storage, xsdTypeName, role, path);
        ExitScope(element);
        return value;
    }

    private object ReadValue(XElement element, RmAttributeInfo logical, RmAttributeInfo storage, string? xsdTypeName, Role role, RmXmlPath path)
    {
        var clrType = storage.ElementClrType;
        if (clrType == typeof(object))
        {
            return ReadUntyped(element, logical, storage, xsdTypeName, role, path);
        }

        if (PrimitiveOf(clrType) is { } primitive)
        {
            return ParsePrimitive(PrimitiveText(element, role, allowXsiType: false, path), primitive, path, element);
        }

        return RmTypeRegistry.TryGetByClrType(clrType, out var enumeration) && enumeration.IsEnumeration
            ? ReadEnumeration(element, enumeration, role, allowXsiType: false, path)
            : ReadObject(element, RmObjectSlot.ForAttribute(logical, storage), xsdTypeName, role, path);
    }

    /// <summary>
    /// An <c>object</c> CLR property: the logical RM type decides. <c>Any</c> requires <c>xsi:type</c>, naming an RM type (an
    /// object) or an XSD built-in type (a primitive); a registered RM type is an object; a primitive RM type
    /// (<c>DV_AMOUNT.accuracy: Real</c>) is read as that primitive.
    /// </summary>
    private object ReadUntyped(XElement element, RmAttributeInfo logical, RmAttributeInfo storage, string? xsdTypeName, Role role, RmXmlPath path)
    {
        var rmTypeName = logical.RmTypeName;
        if (rmTypeName == Any && element.Attribute(XsiType) is { } typeAttribute)
        {
            var (isXmlSchema, localName) = ResolveXsiType(typeAttribute, path);
            if (isXmlSchema)
            {
                var primitive = XsdBuiltInClrType(localName)
                    ?? throw Error("The xsi:type names an XML Schema type that is not read in an Any slot", path, typeAttribute);
                return ParsePrimitive(PrimitiveText(element, role, allowXsiType: true, path), primitive, path, element);
            }
        }

        return rmTypeName == Any || RmTypeRegistry.TryGet(rmTypeName, out _)
            ? ReadObject(element, RmObjectSlot.ForAttribute(logical, storage), xsdTypeName, role, path)
            : ParsePrimitive(PrimitiveText(element, role, allowXsiType: false, path), PrimitiveClrType(rmTypeName), path, element);
    }

    private static object ReadEnumeration(XElement element, RmTypeInfo enumeration, Role role, bool allowXsiType, RmXmlPath path)
    {
        var text = PrimitiveText(element, role, allowXsiType, path);
        object? rmValue = enumeration.EnumerationItems[0].RmValue is int
            ? (int.TryParse(text.Trim(XmlWhitespace), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer) ? integer : null)
            : text;
        var item = enumeration.EnumerationItems.FirstOrDefault(i => i.RmValue.Equals(rmValue))
            ?? throw Error($"The text is not a value of the RM enumeration {enumeration.RmName}", path, element);
        return item.ClrValue;
    }

    /// <summary>
    /// The text of a primitive element: its text and CDATA content concatenated exactly. It may carry no child element and
    /// no XML attribute except namespace declarations, its <see cref="Role"/>'s attributes and, where allowed, <c>xsi:type</c>.
    /// </summary>
    private static string PrimitiveText(XElement element, Role role, bool allowXsiType, RmXmlPath path)
    {
        foreach (var attribute in element.Attributes())
        {
            if (attribute.Name == XsiNil)
            {
                throw Error("xsi:nil is not allowed", path, attribute);
            }

            if (attribute.Name == XsiType ? !allowXsiType : !IsAlwaysAllowed(attribute, role))
            {
                throw Error("An XML attribute is not allowed on a primitive value element", path, attribute);
            }
        }

        // Usually one text node, whose value is returned as is; only split text (CDATA beside text) is concatenated.
        string? single = null;
        StringBuilder? text = null;
        foreach (var node in element.Nodes())
        {
            switch (node)
            {
                case XElement child:
                    throw Error("Element content is not allowed in a primitive value", path, child);
                case XText content when single is null && text is null:
                    single = content.Value;
                    break;
                case XText content:
                    (text ??= new StringBuilder(single)).Append(content.Value);
                    break;
            }
        }

        return text?.ToString() ?? single ?? string.Empty;
    }
}
