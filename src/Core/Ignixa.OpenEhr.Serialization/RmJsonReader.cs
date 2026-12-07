// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// Reads canonical JSON into RM objects, driven only by <see cref="RmTypeRegistry"/> metadata and its
/// generated factories and accessors (no reflection). The input is a parsed <see cref="JsonElement"/>, so
/// <c>_type</c> can be found wherever it appears in an object before the object is created.
/// </summary>
/// <remarks>
/// Each value is read against two views of its slot: the <em>logical</em> attribute, from the RM type the
/// enclosing value has (it carries the narrow constraint, e.g. <c>DV_INTERVAL&lt;DV_QUANTITY&gt;.lower</c>
/// is a <c>DV_QUANTITY</c>), and the <em>storage</em> attribute, from the closure actually instantiated
/// (<c>DV_INTERVAL&lt;DV_ORDERED&gt;.lower</c>, a <c>DvOrdered</c> property). <c>_type</c> is checked against
/// the logical view and the instance is created and set through the storage view. Recursion depth is
/// bounded by the parser's maximum depth.
/// </remarks>
internal static class RmJsonReader
{
    private const string Any = "Any";
    private const string InvalidUnicode = "is not valid Unicode (an unpaired surrogate or invalid UTF-8)";

    /// <exception cref="OpenEhrJsonException">The JSON does not describe a value of <paramref name="staticType"/>.</exception>
    public static object Read(JsonElement root, RmTypeInfo staticType) =>
        staticType.IsEnumeration
            ? ReadEnumeration(root, staticType, RmJsonPath.Root)
            : ReadObject(root, ObjectSlot.ForRoot(staticType), RmJsonPath.Root);

    private static object ReadObject(JsonElement element, ObjectSlot slot, RmJsonPath path)
    {
        RequireKind(element, JsonValueKind.Object, "a JSON object", path);
        var properties = ReadProperties(element, path);

        // default(JsonElement) is Undefined, which ResolveType treats like an absent _type.
        var typeElement = properties.FirstOrDefault(p => p.Name == RmJson.TypeProperty).Value;
        var (logical, storage) = ResolveType(typeElement, slot, path);
        var instance = storage.Create();
        foreach (var (name, value) in properties)
        {
            if (name == RmJson.TypeProperty)
            {
                continue;
            }

            var propertyPath = path.Property(name);
            var storageAttribute = storage.FindAttribute(name);
            var logicalAttribute = ReferenceEquals(logical, storage) ? storageAttribute : logical.FindAttribute(name);
            if (logicalAttribute is null || storageAttribute is null)
            {
                throw new OpenEhrJsonException($"Unknown property '{name}' for RM type {logical.RmName}", propertyPath.ToString());
            }

            // A known attribute set to null is absent; an unknown one is an error either way (above).
            if (value.ValueKind != JsonValueKind.Null)
            {
                storageAttribute.Set(instance, ReadAttribute(value, logicalAttribute, storageAttribute, propertyPath));
            }
        }

        RequireNonNullableAttributes(properties, logical, storage, path);
        return instance;
    }

    /// <summary>
    /// The one mandatory rule the reader enforces. An attribute whose CLR property cannot represent absence
    /// (a non-nullable value type, <see cref="RmAttributeInfo.AcceptsNull"/> false: <c>DV_QUANTITY.magnitude</c>,
    /// <c>DV_BOOLEAN.value</c>) would otherwise keep the CLR default (0, false), which neither the caller nor
    /// <c>RmValidator</c> could tell from a real value. Every other mandatory attribute is left to the validator.
    /// </summary>
    private static void RequireNonNullableAttributes(List<(string Name, JsonElement Value)> properties, RmTypeInfo logical, RmTypeInfo storage, RmJsonPath path)
    {
        foreach (var attribute in storage.Attributes)
        {
            if (!attribute.AcceptsNull && !properties.Exists(p => p.Name == attribute.Name && p.Value.ValueKind != JsonValueKind.Null))
            {
                throw new OpenEhrJsonException(
                    $"The mandatory attribute '{attribute.Name}' of RM type {logical.RmName} is missing or null, and its value type cannot represent absence",
                    path.Property(attribute.Name).ToString());
            }
        }
    }

    /// <summary>
    /// Decodes each property name of an object once, in document order, rejecting duplicates, so
    /// <c>_type</c> can be found wherever it appears before the object is created.
    /// </summary>
    private static List<(string Name, JsonElement Value)> ReadProperties(JsonElement element, RmJsonPath path)
    {
        var properties = new List<(string Name, JsonElement Value)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            var name = ReadName(property, path);
            if (!seen.Add(name))
            {
                throw new OpenEhrJsonException($"Duplicate property '{name}'", path.Property(name).ToString());
            }

            properties.Add((name, property.Value));
        }

        return properties;
    }

    /// <summary>Resolves a present <c>_type</c>, or the slot's declared type when it is absent or null.</summary>
    private static (RmTypeInfo Logical, RmTypeInfo Storage) ResolveType(JsonElement typeElement, ObjectSlot slot, RmJsonPath path)
    {
        var typePath = path.Property(RmJson.TypeProperty);
        if (typeElement.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            var declared = slot.DeclaredRmTypeName;
            if (!RmTypeRegistry.TryGet(declared, out var declaredType) || declaredType.IsAbstract)
            {
                throw new OpenEhrJsonException($"_type is required for abstract type {declared}", path.ToString());
            }

            return slot.TryResolve(declared, out var declaredResolution)
                ? declaredResolution
                : throw new OpenEhrJsonException($"The declared RM type {declared} cannot be stored in this attribute", path.ToString());
        }

        RequireKind(typeElement, JsonValueKind.String, "a JSON string", typePath);
        var typeName = ReadText(typeElement, typePath);
        if (!RmTypeRegistry.TryGet(typeName, out _))
        {
            throw new OpenEhrJsonException($"Unknown RM type '{typeName}'", typePath.ToString());
        }

        if (!slot.TryResolve(typeName, out var resolution))
        {
            throw new OpenEhrJsonException($"RM type '{typeName}' does not conform to {slot.DeclaredRmTypeName}", typePath.ToString());
        }

        if (resolution.Storage.IsAbstract || resolution.Storage.IsEnumeration)
        {
            throw new OpenEhrJsonException($"RM type '{typeName}' is abstract or an enumeration and cannot be read as an object", typePath.ToString());
        }

        return resolution;
    }

    private static object ReadAttribute(JsonElement element, RmAttributeInfo logical, RmAttributeInfo storage, RmJsonPath path)
    {
        if (!logical.IsContainer)
        {
            return ReadSingle(element, logical, storage, path);
        }

        if (storage.ClrType == typeof(byte[]))
        {
            RequireKind(element, JsonValueKind.String, "a base64 JSON string", path);
            return ReadOctets(element, path);
        }

        return logical.ContainerType == "Hash"
            ? ReadHash(element, logical, storage, path)
            : ReadList(element, logical, storage, path);
    }

    private static IList ReadList(JsonElement element, RmAttributeInfo logical, RmAttributeInfo storage, RmJsonPath path)
    {
        RequireKind(element, JsonValueKind.Array, "a JSON array", path);
        var list = (IList)storage.CreateContainer();
        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            var itemPath = path.Index(index++);
            list.Add(ReadContainerElement(item, logical, storage, itemPath));
        }

        return list;
    }

    private static IDictionary ReadHash(JsonElement element, RmAttributeInfo logical, RmAttributeInfo storage, RmJsonPath path)
    {
        RequireKind(element, JsonValueKind.Object, "a JSON object", path);
        var hash = (IDictionary)storage.CreateContainer();
        foreach (var entry in element.EnumerateObject())
        {
            var key = ReadName(entry, path);
            var entryPath = path.Key(key);
            if (hash.Contains(key))
            {
                throw new OpenEhrJsonException($"Duplicate key '{key}'", entryPath.ToString());
            }

            hash.Add(key, ReadContainerElement(entry.Value, logical, storage, entryPath));
        }

        return hash;
    }

    private static object ReadContainerElement(JsonElement element, RmAttributeInfo logical, RmAttributeInfo storage, RmJsonPath path) =>
        element.ValueKind == JsonValueKind.Null
            ? throw new OpenEhrJsonException("A container element cannot be null", path.ToString())
            : ReadSingle(element, logical, storage, path);

    /// <summary>Reads one value of an attribute (one element, for containers).</summary>
    private static object ReadSingle(JsonElement element, RmAttributeInfo logical, RmAttributeInfo storage, RmJsonPath path)
    {
        var clrType = storage.ElementClrType;
        if (clrType == typeof(object))
        {
            return ReadUntyped(element, logical, storage, path);
        }

        if (TryReadPrimitive(element, clrType, path, out var primitive))
        {
            return primitive;
        }

        return RmTypeRegistry.TryGetByClrType(clrType, out var enumeration) && enumeration.IsEnumeration
            ? ReadEnumeration(element, enumeration, path)
            : ReadObject(element, ObjectSlot.ForAttribute(logical, storage), path);
    }

    /// <summary>
    /// An <c>object</c> CLR property: the logical RM type decides. A registered type or <c>Any</c> holding a
    /// JSON object is an RM object; <c>Any</c> otherwise keeps the JSON primitive; a primitive RM type
    /// (<c>DV_AMOUNT.accuracy: Real</c>) is read as that primitive.
    /// </summary>
    private static object ReadUntyped(JsonElement element, RmAttributeInfo logical, RmAttributeInfo storage, RmJsonPath path)
    {
        var rmTypeName = logical.RmTypeName;
        if (RmTypeRegistry.TryGet(rmTypeName, out _) || (rmTypeName == Any && element.ValueKind == JsonValueKind.Object))
        {
            return ReadObject(element, ObjectSlot.ForAttribute(logical, storage), path);
        }

        if (rmTypeName == Any)
        {
            return ReadAnyPrimitive(element, path);
        }

        var clrType = PrimitiveClrType(rmTypeName);
        return TryReadPrimitive(element, clrType, path, out var primitive)
            ? primitive
            : throw new InvalidOperationException($"RM primitive type {rmTypeName} has no canonical JSON reader.");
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

    /// <summary>
    /// A JSON primitive in an <c>Any</c> slot. Numbers become the narrowest of <see cref="int"/>,
    /// <see cref="long"/> and <see cref="double"/> that holds them, because JSON does not say which RM
    /// primitive was written. An integer token (no fraction or exponent) beyond <see cref="long"/> is an
    /// error rather than a rounded <see cref="double"/>; a token with a fraction or exponent is a Real.
    /// </summary>
    private static object ReadAnyPrimitive(JsonElement element, RmJsonPath path) => element.ValueKind switch
    {
        JsonValueKind.String => ReadText(element, path),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number when element.TryGetInt32(out var integer) => integer,
        JsonValueKind.Number when element.TryGetInt64(out var integer64) => integer64,
        JsonValueKind.Number when IsIntegerToken(element) => throw OutOfRange(element, "an Integer64", path),
        JsonValueKind.Number => ReadReal(element, path),
        _ => throw WrongKind(element, "a JSON object, string, number or boolean", path),
    };

    private static bool TryReadPrimitive(JsonElement element, Type clrType, RmJsonPath path, out object value)
    {
        if (clrType == typeof(string))
        {
            RequireKind(element, JsonValueKind.String, "a JSON string", path);
            value = ReadText(element, path);
        }
        else if (clrType == typeof(bool) || clrType == typeof(bool?))
        {
            value = element.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw WrongKind(element, "a JSON boolean", path),
            };
        }
        else if (clrType == typeof(int) || clrType == typeof(int?))
        {
            RequireKind(element, JsonValueKind.Number, "a JSON number", path);
            value = element.TryGetInt32(out var integer) ? integer : throw OutOfRange(element, "an Integer (32-bit)", path);
        }
        else if (clrType == typeof(long) || clrType == typeof(long?))
        {
            RequireKind(element, JsonValueKind.Number, "a JSON number", path);
            value = element.TryGetInt64(out var integer64) ? integer64 : throw OutOfRange(element, "an Integer64", path);
        }
        else if (clrType == typeof(double) || clrType == typeof(double?))
        {
            value = ReadReal(element, path);
        }
        else if (clrType == typeof(char) || clrType == typeof(char?))
        {
            RequireKind(element, JsonValueKind.String, "a JSON string", path);
            var text = ReadText(element, path);
            value = text.Length == 1 ? text[0] : throw new OpenEhrJsonException($"Expected a single Character, found a string of length {text.Length}", path.ToString());
        }
        else
        {
            value = null!;
            return false;
        }

        return true;
    }

    private static bool IsIntegerToken(JsonElement number) => number.GetRawText().AsSpan().IndexOfAny('.', 'e', 'E') < 0;

    private static double ReadReal(JsonElement element, RmJsonPath path)
    {
        RequireKind(element, JsonValueKind.Number, "a JSON number", path);
        return element.TryGetDouble(out var real) && double.IsFinite(real) ? real : throw OutOfRange(element, "a finite Real", path);
    }

    private static object ReadEnumeration(JsonElement element, RmTypeInfo enumeration, RmJsonPath path)
    {
        var isInteger = enumeration.EnumerationItems[0].RmValue is int;
        RequireKind(element, isInteger ? JsonValueKind.Number : JsonValueKind.String, isInteger ? "a JSON number" : "a JSON string", path);
        object? rmValue = isInteger
            ? (element.TryGetInt32(out var integer) ? integer : null)
            : ReadText(element, path);
        var item = enumeration.EnumerationItems.FirstOrDefault(i => i.RmValue.Equals(rmValue))
            ?? throw new OpenEhrJsonException($"{element.GetRawText()} is not a value of the RM enumeration {enumeration.RmName}", path.ToString());
        return item.ClrValue;
    }

    private static void RequireKind(JsonElement element, JsonValueKind kind, string expected, RmJsonPath path)
    {
        if (element.ValueKind != kind)
        {
            throw WrongKind(element, expected, path);
        }
    }

    /// <summary>
    /// Decodes a JSON string. The parser checks structure only, so an unpaired surrogate escape
    /// (<c>"\uD800"</c>) or invalid UTF-8 surfaces here, as <see cref="InvalidOperationException"/>.
    /// </summary>
    private static string ReadText(JsonElement element, RmJsonPath path)
    {
        try
        {
            return element.GetString()!;
        }
        catch (InvalidOperationException ex)
        {
            throw new OpenEhrJsonException($"The string {InvalidUnicode}", path.ToString(), ex);
        }
    }

    /// <summary>Decodes a property name as <see cref="ReadText"/> does; a bad name is reported at its object's path.</summary>
    private static string ReadName(JsonProperty property, RmJsonPath objectPath)
    {
        try
        {
            return property.Name;
        }
        catch (InvalidOperationException ex)
        {
            throw new OpenEhrJsonException($"A property name {InvalidUnicode}", objectPath.ToString(), ex);
        }
    }

    /// <summary>Decodes base64 <c>Array&lt;Octet&gt;</c> text; undecodable text fails like <see cref="ReadText"/>.</summary>
    private static byte[] ReadOctets(JsonElement element, RmJsonPath path)
    {
        bool decoded;
        byte[]? octets;
        try
        {
            decoded = element.TryGetBytesFromBase64(out octets);
        }
        catch (InvalidOperationException ex)
        {
            throw new OpenEhrJsonException($"The string {InvalidUnicode}", path.ToString(), ex);
        }

        return decoded ? octets! : throw new OpenEhrJsonException("Invalid base64 for an Array<Octet>", path.ToString());
    }

    private static OpenEhrJsonException WrongKind(JsonElement element, string expected, RmJsonPath path) =>
        new($"Expected {expected}, found a JSON {KindName(element.ValueKind)}", path.ToString());

    private static string KindName(JsonValueKind kind) => kind switch
    {
        JsonValueKind.Object => "object",
        JsonValueKind.Array => "array",
        JsonValueKind.String => "string",
        JsonValueKind.Number => "number",
        JsonValueKind.True or JsonValueKind.False => "boolean",
        _ => "null",
    };

    private static OpenEhrJsonException OutOfRange(JsonElement element, string expected, RmJsonPath path) =>
        new($"The number {element.GetRawText()} is not {expected}", path.ToString());

    /// <summary>
    /// Where an RM object is read: the document root (static type) or an attribute (logical and storage
    /// views). Resolves a <c>_type</c> into the logical type and the storable closure.
    /// </summary>
    private readonly struct ObjectSlot
    {
        private readonly RmTypeInfo? _staticType;
        private readonly RmAttributeInfo? _logical;
        private readonly RmAttributeInfo? _storage;

        private ObjectSlot(RmTypeInfo? staticType, RmAttributeInfo? logical, RmAttributeInfo? storage)
        {
            _staticType = staticType;
            _logical = logical;
            _storage = storage;
        }

        /// <summary>The logical RM type the value must conform to.</summary>
        public string DeclaredRmTypeName => _staticType?.RmName ?? _logical!.RmTypeName;

        public static ObjectSlot ForRoot(RmTypeInfo staticType) => new(staticType, null, null);

        public static ObjectSlot ForAttribute(RmAttributeInfo logical, RmAttributeInfo storage) => new(null, logical, storage);

        public bool TryResolve(string rmTypeName, out (RmTypeInfo Logical, RmTypeInfo Storage) resolution)
        {
            resolution = default;
            if (_staticType is not null)
            {
                if (!_staticType.TryResolveValueType(rmTypeName, out var root))
                {
                    return false;
                }

                resolution = (root.Logical, root.Storage);
                return true;
            }

            if (!_logical!.TryResolveValueType(rmTypeName, out var logical))
            {
                return false;
            }

            // The logical view decides the RM type; the storage view, whose CLR property is the one set, decides
            // the closure to create (they differ under a widened generic, e.g. DV_INTERVAL<DV_ORDERED>.lower).
            if (ReferenceEquals(_logical, _storage))
            {
                resolution = (logical.Logical, logical.Storage);
                return true;
            }

            if (!_storage!.TryResolveValueType(logical.Logical.RmName, out var storage))
            {
                return false;
            }

            resolution = (logical.Logical, storage.Storage);
            return true;
        }
    }
}
