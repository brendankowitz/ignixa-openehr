// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Globalization;
using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// Writes RM object graphs as canonical JSON, driven only by <see cref="RmTypeRegistry"/> metadata and
/// its generated accessors (no reflection).
/// </summary>
/// <remarks>
/// The walk carries the same two views as <see cref="RmJsonReader"/>: the runtime closure of each object (whose
/// accessors read it) and its <em>logical</em> type, which is what the reader will resolve from the <c>_type</c>
/// written (the bare generic name) in that slot. Every value is checked against its slot's logical RM type
/// (<c>DV_QUANTITY.normal_range</c> is a <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c> even though the CLR property holds a
/// <c>DvInterval&lt;DvOrdered&gt;</c>, so its bounds must be <c>DV_QUANTITY</c>), so whatever is written, the reader
/// accepts.
/// </remarks>
internal static class RmJsonWriter
{
    private const string Hash = "Hash";
    private const string Any = "Any";

    /// <exception cref="ArgumentException">The CLR type of <paramref name="value"/> is not registered.</exception>
    /// <exception cref="OpenEhrJsonException">A nested value cannot be written as canonical JSON.</exception>
    /// <remarks>
    /// The root's logical type is its runtime type. Depth is counted from the writer's current depth, so when an
    /// RM object is written inside a containing document (through <see cref="OpenEhrJsonConverter"/>) the
    /// enclosing levels count toward the limit.
    /// </remarks>
    public static void WriteRoot(Utf8JsonWriter writer, object value)
    {
        if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var info))
        {
            throw new ArgumentException($"{value.GetType()} is not a registered RM type.", nameof(value));
        }

        if (info.IsEnumeration)
        {
            WriteEnumeration(writer, info, value, RmJsonPath.Root);
        }
        else
        {
            WriteObject(writer, info, info, value, RmJsonPath.Root, writer.CurrentDepth);
        }
    }

    /// <summary>Writes one value of an attribute (one element, for containers) whose logical slot is <paramref name="slot"/>.</summary>
    private static void WriteValue(Utf8JsonWriter writer, object value, RmAttributeInfo slot, RmJsonPath path, int depth)
    {
        if (value is string or bool or int or long or double or char or byte[])
        {
            // A typed CLR property can only hold its own primitive; an object-typed one (Any, Real, an RM type) can hold anything.
            if (slot.ElementClrType == typeof(object))
            {
                if (!PrimitiveFits(value, slot.RmTypeName))
                {
                    throw NotInSlot($"A {value.GetType().Name} value", slot, path);
                }

                if (value is double || (value is int or long && slot.RmTypeName is "Real" or "Double"))
                {
                    if (value is long integer64 && !IsExactDouble(integer64))
                    {
                        throw new OpenEhrJsonException(
                            $"The integer {integer64.ToString(CultureInfo.InvariantCulture)} has no exact Real representation for {slot.RmTypeName} '{slot.Name}'",
                            path.ToString());
                    }

                    WriteRealWithFraction(writer, Convert.ToDouble(value, CultureInfo.InvariantCulture), path);
                    return;
                }
            }

            WritePrimitive(writer, value, path);
            return;
        }

        if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var info))
        {
            throw new OpenEhrJsonException($"A value of CLR type {value.GetType()} is neither an RM primitive nor a registered RM type", path.ToString());
        }

        if (info.IsEnumeration)
        {
            // Written as its RM value, which only an Any slot (or the enumeration itself) reads back.
            if (slot.RmTypeName != Any && slot.RmTypeName != info.RmName)
            {
                throw NotInSlot($"The {info.RmName} value", slot, path);
            }

            WriteEnumeration(writer, info, value, path);
            return;
        }

        // The reader resolves the bare generic name written as _type in this slot; do the same to get the logical type.
        if (!slot.TryResolveValueType(info.RmGenericName, out var resolution))
        {
            throw NotInSlot($"RM type {info.RmName}", slot, path);
        }

        WriteObject(writer, info, resolution.Logical, value, path, depth);
    }

    private static void WritePrimitive(Utf8JsonWriter writer, object value, RmJsonPath path)
    {
        switch (value)
        {
            case string text:
                RequireValidUnicode(text, path);
                writer.WriteStringValue(text);
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case int integer:
                writer.WriteNumberValue(integer);
                break;
            case long integer64:
                writer.WriteNumberValue(integer64);
                break;
            case double real:
                WriteReal(writer, real, path);
                break;
            case char character:
                RequireValidUnicode(new ReadOnlySpan<char>(in character), path);
                writer.WriteStringValue(new ReadOnlySpan<char>(in character));
                break;
            default:
                writer.WriteBase64StringValue((byte[])value);
                break;
        }
    }

    /// <summary>
    /// Whether a primitive in an <c>object</c>-typed slot is one the reader accepts for the slot's logical RM
    /// type: anything except <c>byte[]</c> for <c>Any</c>, a number for <c>Real</c>; never a primitive where an RM type is declared.
    /// A <c>byte[]</c> is written as base64 only for a declared <c>Array&lt;Octet&gt;</c> attribute, never in an <c>Any</c> slot,
    /// where the reader would return a string.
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

    private static OpenEhrJsonException NotInSlot(string what, RmAttributeInfo slot, RmJsonPath path) =>
        new($"{what} does not conform to {slot.RmTypeName}, the declared type of '{slot.Name}'", path.ToString());

    private static void WriteReal(Utf8JsonWriter writer, double real, RmJsonPath path)
    {
        RequireFinite(real, path);

        // Utf8JsonWriter formats doubles in the shortest form that round-trips (120 -> 120, 0.1 -> 0.1).
        writer.WriteNumberValue(real);
    }

    /// <summary>
    /// A Real in an <c>object</c>-typed slot. There the JSON token alone decides the CLR type read back (an integer
    /// token becomes an <see cref="int"/>), so an integral double keeps a fraction (<c>1.0</c>, <c>-0.0</c>); exponent
    /// forms (<c>1E+21</c>) already read as a double. Typed Real attributes keep the shortest form.
    /// </summary>
    private static void WriteRealWithFraction(Utf8JsonWriter writer, double real, RmJsonPath path)
    {
        RequireFinite(real, path);
        var text = real.ToString("R", CultureInfo.InvariantCulture);
        writer.WriteRawValue(text.AsSpan().IndexOfAny('.', 'E', 'e') < 0 ? text + ".0" : text);
    }

    /// <summary>
    /// Whether a long converts to a double without changing value (every int does). The conversion rounds, and
    /// 2^63, the one possible result outside the long range, cannot convert back, so it is excluded first.
    /// </summary>
    private static bool IsExactDouble(long value)
    {
        var real = (double)value;
        return real < 9223372036854775808.0 && (long)real == value;
    }

    private static void RequireFinite(double real, RmJsonPath path)
    {
        if (!double.IsFinite(real))
        {
            throw new OpenEhrJsonException($"The Real value {real.ToString(CultureInfo.InvariantCulture)} has no JSON representation", path.ToString());
        }
    }

    private static void WriteEnumeration(Utf8JsonWriter writer, RmTypeInfo info, object value, RmJsonPath path)
    {
        var item = info.EnumerationItems.FirstOrDefault(i => i.ClrValue.Equals(value))
            ?? throw new OpenEhrJsonException($"{value} is not an item of the RM enumeration {info.RmName}", path.ToString());
        if (item.RmValue is int integer)
        {
            writer.WriteNumberValue(integer);
        }
        else
        {
            writer.WriteStringValue((string)item.RmValue);
        }
    }

    /// <summary>
    /// Writes an RM object: <paramref name="runtime"/> is its registered closure (whose getters read it) and
    /// <paramref name="logical"/> the closure the reader will resolve, whose attributes declare the nested slots.
    /// Both are closures of the same class, so they have the same attributes in the same order.
    /// </summary>
    private static void WriteObject(Utf8JsonWriter writer, RmTypeInfo runtime, RmTypeInfo logical, object value, RmJsonPath path, int depth)
    {
        depth = Enter(depth, path);
        writer.WriteStartObject();
        writer.WriteString(RmJson.TypeProperty, runtime.RmGenericName);
        foreach (var attribute in runtime.Attributes)
        {
            var attributeValue = attribute.Get(value);
            var slot = ReferenceEquals(runtime, logical) ? attribute : logical.FindAttribute(attribute.Name)!;

            // Empty optional containers are omitted (ADR 2612 decision 2). An empty mandatory one is written, as [] or
            // {}: omitting it would turn a valid empty value into a missing mandatory attribute on read-back.
            if (attributeValue is null || (attribute.IsContainer && !slot.IsMandatory && attributeValue is ICollection { Count: 0 }))
            {
                continue;
            }

            var attributePath = path.Property(attribute.Name);
            writer.WritePropertyName(attribute.Name);
            switch (attributeValue)
            {
                case IDictionary hash when attribute.ContainerType == Hash:
                    WriteHash(writer, hash, slot, attributePath, depth);
                    break;
                case IEnumerable list and not byte[] and not string when attribute.IsContainer:
                    WriteList(writer, list, slot, attributePath, depth);
                    break;
                case byte[] octets when attribute.ClrType == typeof(byte[]):
                    // A declared Array<Octet>; a byte[] boxed in an object-typed slot is checked against the slot below.
                    writer.WriteBase64StringValue(octets);
                    break;
                default:
                    WriteValue(writer, attributeValue, slot, attributePath, depth);
                    break;
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteList(Utf8JsonWriter writer, IEnumerable list, RmAttributeInfo slot, RmJsonPath path, int depth)
    {
        depth = Enter(depth, path);
        writer.WriteStartArray();
        var index = 0;
        foreach (var element in list)
        {
            var elementPath = path.Index(index++);
            WriteValue(writer, element ?? throw NullElement(elementPath), slot, elementPath, depth);
        }

        writer.WriteEndArray();
    }

    private static void WriteHash(Utf8JsonWriter writer, IDictionary hash, RmAttributeInfo slot, RmJsonPath path, int depth)
    {
        depth = Enter(depth, path);
        writer.WriteStartObject();

        // The dictionary's own comparer may keep two keys of the same text apart (a reference-equality comparer);
        // JSON property names are compared by text, and the reader rejects duplicates.
        var written = new HashSet<string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in hash)
        {
            var key = (string)entry.Key;

            // A bad key is reported at the hash, as the reader does: the key itself cannot be shown in a path.
            RequireValidUnicode(key, path);
            if (!written.Add(key))
            {
                throw new OpenEhrJsonException($"Duplicate key '{key}': two keys of the same text would be one JSON property", path.ToString());
            }

            var entryPath = path.Key(key);
            writer.WritePropertyName(key);
            WriteValue(writer, entry.Value ?? throw NullElement(entryPath), slot, entryPath, depth);
        }

        writer.WriteEndObject();
    }
    /// <summary>
    /// Rejects an unpaired UTF-16 surrogate. <see cref="Utf8JsonWriter"/> would silently write U+FFFD in its
    /// place, so the output would not read back as the value held.
    /// </summary>
    private static void RequireValidUnicode(ReadOnlySpan<char> text, RmJsonPath path)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(text[i]))
            {
                throw new OpenEhrJsonException("The string is not valid Unicode (an unpaired surrogate)", path.ToString());
            }
        }
    }

    private static OpenEhrJsonException NullElement(RmJsonPath path) =>
        new("A null container element has no canonical JSON representation", path.ToString());

    /// <summary>
    /// Counts one JSON nesting level. RM graphs are trees; the limit turns a cyclic or runaway graph into
    /// an error instead of a stack overflow.
    /// </summary>
    private static int Enter(int depth, RmJsonPath path) =>
        depth < RmJson.MaxDepth
            ? depth + 1
            : throw new OpenEhrJsonException($"The maximum depth of {RmJson.MaxDepth} is exceeded; the object graph is too deep or cyclic", path.ToString());
}
