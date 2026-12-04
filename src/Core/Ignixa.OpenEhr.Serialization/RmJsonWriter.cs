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
internal static class RmJsonWriter
{
    private const string Hash = "Hash";

    /// <exception cref="ArgumentException">The CLR type of <paramref name="value"/> is not registered.</exception>
    /// <exception cref="OpenEhrJsonException">A nested value cannot be written as canonical JSON.</exception>
    /// <remarks>
    /// Depth is counted from the writer's current depth, so when an RM object is written inside a containing
    /// document (through <see cref="OpenEhrJson.Options"/>) the enclosing levels count toward the limit.
    /// </remarks>
    public static void WriteRoot(Utf8JsonWriter writer, object value)
    {
        if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var info))
        {
            throw new ArgumentException($"{value.GetType()} is not a registered RM type.", nameof(value));
        }

        WriteRegistered(writer, info, value, RmJsonPath.Root, writer.CurrentDepth);
    }

    private static void WriteValue(Utf8JsonWriter writer, object value, RmJsonPath path, int depth)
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
            case byte[] octets:
                writer.WriteBase64StringValue(octets);
                break;
            default:
                if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var info))
                {
                    throw new OpenEhrJsonException($"A value of CLR type {value.GetType()} is neither an RM primitive nor a registered RM type", path.ToString());
                }

                WriteRegistered(writer, info, value, path, depth);
                break;
        }
    }

    private static void WriteRegistered(Utf8JsonWriter writer, RmTypeInfo info, object value, RmJsonPath path, int depth)
    {
        if (info.IsEnumeration)
        {
            WriteEnumeration(writer, info, value, path);
        }
        else
        {
            WriteObject(writer, info, value, path, depth);
        }
    }

    private static void WriteReal(Utf8JsonWriter writer, double real, RmJsonPath path)
    {
        if (!double.IsFinite(real))
        {
            throw new OpenEhrJsonException($"The Real value {real.ToString(CultureInfo.InvariantCulture)} has no JSON representation", path.ToString());
        }

        // Utf8JsonWriter formats doubles in the shortest form that round-trips (120 -> 120, 0.1 -> 0.1).
        writer.WriteNumberValue(real);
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

    private static void WriteObject(Utf8JsonWriter writer, RmTypeInfo info, object value, RmJsonPath path, int depth)
    {
        depth = Enter(depth, path);
        writer.WriteStartObject();
        writer.WriteString(RmJson.TypeProperty, info.RmGenericName);
        foreach (var attribute in info.Attributes)
        {
            var attributeValue = attribute.Get(value);
            if (attributeValue is null || (attribute.IsContainer && attributeValue is ICollection { Count: 0 }))
            {
                continue;
            }

            var attributePath = path.Property(attribute.Name);
            writer.WritePropertyName(attribute.Name);
            switch (attributeValue)
            {
                case IDictionary hash when attribute.ContainerType == Hash:
                    WriteHash(writer, hash, attributePath, depth);
                    break;
                case IEnumerable list and not byte[] and not string when attribute.IsContainer:
                    WriteList(writer, list, attributePath, depth);
                    break;
                default:
                    WriteValue(writer, attributeValue, attributePath, depth);
                    break;
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteList(Utf8JsonWriter writer, IEnumerable list, RmJsonPath path, int depth)
    {
        depth = Enter(depth, path);
        writer.WriteStartArray();
        var index = 0;
        foreach (var element in list)
        {
            var elementPath = path.Index(index++);
            WriteValue(writer, element ?? throw NullElement(elementPath), elementPath, depth);
        }

        writer.WriteEndArray();
    }

    private static void WriteHash(Utf8JsonWriter writer, IDictionary hash, RmJsonPath path, int depth)
    {
        depth = Enter(depth, path);
        writer.WriteStartObject();
        foreach (DictionaryEntry entry in hash)
        {
            var key = (string)entry.Key;

            // A bad key is reported at the hash, as the reader does: the key itself cannot be shown in a path.
            RequireValidUnicode(key, path);
            var entryPath = path.Key(key);
            writer.WritePropertyName(key);
            WriteValue(writer, entry.Value ?? throw NullElement(entryPath), entryPath, depth);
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
