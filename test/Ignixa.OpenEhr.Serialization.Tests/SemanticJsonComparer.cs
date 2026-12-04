// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// Compares a JSON document read from a golden fixture (<c>input</c>) with the canonical JSON the serializer
/// wrote from it (<c>output</c>), reporting the first difference with its JSON path.
/// </summary>
/// <remarks>
/// <para>
/// The comparison is a JSON-tree comparison, never a text comparison, and allows exactly these
/// normalisations. Every other difference is a finding about the serializer, so none may be added here to
/// make a fixture pass.
/// </para>
/// <list type="number">
/// <item>
/// <b>Property order is ignored.</b> JSON objects are unordered; the writer emits <c>_type</c> first and the
/// attributes in RM order (ADR 2612 decision 2), while fixtures use whatever order their producer chose.
/// Arrays are ordered.
/// </item>
/// <item>
/// <b>The output may add <c>_type</c> where the input has none, and only the inferred type.</b> Decision 2
/// is "always emit <c>_type</c>", and the reader treats a missing <c>_type</c> (or <c>null</c>) as the slot's
/// static type. The comparer follows the registry metadata down the tree: the static type of the root is the
/// one the caller names; the static type of a nested object is the declared RM type of the attribute that
/// holds it (the element type for a list, set or hash value). An added <c>_type</c> must equal the generic
/// name of that static type, so a registered subtype such as <c>DV_CODED_TEXT</c> in a <c>DV_TEXT</c> slot is
/// a difference. Where the input has a <c>_type</c>, it is resolved against the slot exactly as the reader
/// does and selects the attributes of the next level; it must then be equal in the output. An input property
/// the resolved type does not have is a difference.
/// </item>
/// <item>
/// <b>Input properties whose value is <c>null</c>, or an empty container of an optional attribute of that shape
/// (<c>[]</c> for a List, Set or Array other than <c>Array&lt;Octet&gt;</c>; <c>{}</c> for a <c>Hash</c>; <c>""</c>, the
/// empty base64 string, for an <c>Array&lt;Octet&gt;</c>), count as absent,
/// and only for attributes the resolved RM type has: an unknown property is a difference whatever its value.</b> The writer omits null attributes and empty optional
/// containers (C-JSON@1), and the reader treats a <c>null</c> property as absent, so nothing is lost. An empty
/// <em>mandatory</em> container is written as <c>[]</c> or <c>{}</c> (omitting it would turn a valid value into a
/// missing attribute), so it is compared like any value. This applies to input only: the output never contains a
/// null or an empty optional container, so one there is an added property even where the input had the same
/// value. Whether <c>{}</c> is a Hash, and whether a container is mandatory, is decided by the registry, never by
/// the JSON: an empty input object in any other attribute is an RM object like any other (the output may add only
/// its inferred <c>_type</c>), so omitting it is a difference. An output property is never ignored.
/// </item>
/// <item>
/// <b>Numbers compare by exact decimal value, not text</b> (<c>120</c> equals <c>120.0</c> and <c>1.2e2</c>;
/// <c>-0.0</c> equals <c>0</c>). The sign, mantissa digits and exponent of the raw token are normalised with
/// string and <see cref="BigInteger"/> arithmetic, so no floating-point or decimal rounding can make two
/// different numbers equal. A number never equals a string.
/// </item>
/// </list>
/// <para>
/// Strings are compared by their decoded value, ordinally, so a different escape sequence for the same text
/// is not a difference here. <see cref="TemporalTextComparer"/> covers that for temporal values, where the
/// exact bytes matter. Booleans compare exactly. Hash keys are not attributes: each hash value is compared
/// against the hash's value type.
/// </para>
/// </remarks>
internal static class SemanticJsonComparer
{
    private const string TypeProperty = "_type";

    /// <summary>
    /// Returns the first difference as <c>"$.path: reason"</c>, or null when the documents are equivalent.
    /// </summary>
    /// <param name="input">The fixture.</param>
    /// <param name="output">What the serializer wrote from it.</param>
    /// <param name="rmTypeName">The registered static RM type the fixture was read as (<c>COMPOSITION</c>).</param>
    public static string? FirstDifference(JsonElement input, JsonElement output, string rmTypeName) =>
        CompareValue(input, output, "$", Slot.Root(RmTypeRegistry.Get(rmTypeName)));

    private static string? CompareValue(JsonElement input, JsonElement output, string path, Slot slot)
    {
        if (input.ValueKind != output.ValueKind)
        {
            return $"{path}: expected {Describe(input)} but the output has {Describe(output)}";
        }

        return input.ValueKind switch
        {
            JsonValueKind.Object => CompareObjects(input, output, path, slot),
            JsonValueKind.Array => CompareArrays(input, output, path, slot),
            JsonValueKind.String => input.GetString() == output.GetString()
                ? null
                : $"{path}: expected {Describe(input)} but the output has {Describe(output)}",
            JsonValueKind.Number => NumbersEqual(input, output)
                ? null
                : $"{path}: expected {Describe(input)} but the output has {Describe(output)}",
            _ => null,
        };
    }

    private static string? CompareObjects(JsonElement input, JsonElement output, string path, Slot slot)
    {
        var (logical, typeProblem) = ResolveLogicalType(input, path, slot);
        if (logical is null)
        {
            return typeProblem;
        }

        foreach (var property in input.EnumerateObject())
        {
            if (IsAbsent(property, logical))
            {
                continue;
            }

            var propertyPath = $"{path}.{property.Name}";
            if (!output.TryGetProperty(property.Name, out var outputValue))
            {
                return $"{propertyPath}: expected {Describe(property.Value)} but the output omits it";
            }

            var difference = property.Name == TypeProperty
                ? CompareValue(property.Value, outputValue, propertyPath, slot)
                : CompareAttribute(property, outputValue, propertyPath, logical);
            if (difference is not null)
            {
                return difference;
            }
        }

        return CompareOutputOnlyProperties(input, output, path, logical);
    }

    private static string? CompareAttribute(JsonProperty input, JsonElement output, string path, RmTypeInfo owner)
    {
        var attribute = owner.FindAttribute(input.Name);
        if (attribute is null)
        {
            return $"{path}: the input has a property that RM type {owner.RmName} does not have";
        }

        var slot = Slot.For(attribute);
        if (!attribute.IsContainer || attribute.ClrType == typeof(byte[]))
        {
            return CompareValue(input.Value, output, path, slot);
        }

        if (input.Value.ValueKind != output.ValueKind)
        {
            return $"{path}: expected {Describe(input.Value)} but the output has {Describe(output)}";
        }

        return attribute.ContainerType == "Hash"
            ? CompareHash(input.Value, output, path, slot)
            : CompareArrays(input.Value, output, path, slot);
    }

    /// <summary>An output property the input does not carry as a value must be the inferred <c>_type</c>.</summary>
    private static string? CompareOutputOnlyProperties(JsonElement input, JsonElement output, string path, RmTypeInfo logical)
    {
        foreach (var property in output.EnumerateObject())
        {
            var propertyPath = $"{path}.{property.Name}";
            if (input.EnumerateObject().Any(p => p.Name == property.Name && !IsAbsent(p, logical)))
            {
                continue;
            }

            if (property.Name != TypeProperty)
            {
                return $"{propertyPath}: the output adds {Describe(property.Value)} that the input does not have";
            }

            if (property.Value.ValueKind != JsonValueKind.String || property.Value.GetString() != logical.RmGenericName)
            {
                return $"{propertyPath}: the output adds {Describe(property.Value)} but the inferred type is \"{logical.RmGenericName}\"";
            }
        }

        return null;
    }

    /// <summary>The RM type of the object: the input <c>_type</c> resolved in the slot, else the slot's static type.</summary>
    private static (RmTypeInfo? Logical, string? Problem) ResolveLogicalType(JsonElement input, string path, Slot slot)
    {
        var typePath = $"{path}.{TypeProperty}";
        if (!input.TryGetProperty(TypeProperty, out var type) || type.ValueKind == JsonValueKind.Null)
        {
            return slot.Declared is { IsAbstract: false } declared
                ? (declared, null)
                : (null, $"{path}: the input has no _type and the static type {slot.Declared?.RmName ?? "(not an RM type)"} is not concrete");
        }

        if (type.ValueKind != JsonValueKind.String)
        {
            return (null, $"{typePath}: expected a string but the input has {Describe(type)}");
        }

        var logical = slot.Resolve(type.GetString()!);
        return logical is null
            ? (null, $"{typePath}: {Describe(type)} does not fit the static type {slot.Declared?.RmName ?? "(not an RM type)"}")
            : (logical, null);
    }

    private static string? CompareArrays(JsonElement input, JsonElement output, string path, Slot slot)
    {
        var inputLength = input.GetArrayLength();
        var outputLength = output.GetArrayLength();
        if (inputLength != outputLength)
        {
            return $"{path}: expected an array of {inputLength} items but the output has {outputLength}";
        }

        for (var index = 0; index < inputLength; index++)
        {
            var difference = CompareValue(input[index], output[index], $"{path}[{index}]", slot);
            if (difference is not null)
            {
                return difference;
            }
        }

        return null;
    }

    private static string? CompareHash(JsonElement input, JsonElement output, string path, Slot slot)
    {
        foreach (var entry in input.EnumerateObject())
        {
            var entryPath = $"{path}['{entry.Name}']";
            if (!output.TryGetProperty(entry.Name, out var outputValue))
            {
                return $"{entryPath}: expected {Describe(entry.Value)} but the output omits it";
            }

            var difference = CompareValue(entry.Value, outputValue, entryPath, slot);
            if (difference is not null)
            {
                return difference;
            }
        }

        foreach (var entry in output.EnumerateObject())
        {
            if (!input.TryGetProperty(entry.Name, out _))
            {
                return $"{path}['{entry.Name}']: the output adds {Describe(entry.Value)} that the input does not have";
            }
        }

        return null;
    }

    /// <summary>
    /// Whether an input property counts as absent. The attribute is resolved first, so an unknown property never is:
    /// <c>null</c> is absent for a known attribute (and for <c>_type</c>); <c>[]</c> only for an optional List, Set or
    /// Array attribute (not <c>Array&lt;Octet&gt;</c>, which is a base64 string); <c>{}</c> only for an optional Hash;
    /// <c>""</c> only for an optional <c>Array&lt;Octet&gt;</c>, where it decodes to an empty array.
    /// The writer keeps empty mandatory containers, and an empty RM object is a value, not absence.
    /// </summary>
    private static bool IsAbsent(JsonProperty property, RmTypeInfo owner)
    {
        if (property.Name == TypeProperty)
        {
            return property.Value.ValueKind == JsonValueKind.Null;
        }

        var attribute = owner.FindAttribute(property.Name);
        return attribute is not null && property.Value.ValueKind switch
        {
            JsonValueKind.Null => true,
            JsonValueKind.Array => property.Value.GetArrayLength() == 0
                && attribute is { IsContainer: true, IsMandatory: false }
                && attribute.ContainerType != "Hash"
                && attribute.ClrType != typeof(byte[]),
            JsonValueKind.Object => !property.Value.EnumerateObject().Any()
                && attribute is { ContainerType: "Hash", IsMandatory: false },

            // An Array<Octet> is a base64 string: "" decodes to an empty array, which the writer omits when optional.
            JsonValueKind.String => property.Value.ValueEquals(string.Empty)
                && attribute is { IsMandatory: false }
                && attribute.ClrType == typeof(byte[]),
            _ => false,
        };
    }

    private static bool NumbersEqual(JsonElement input, JsonElement output) =>
        Normalise(input.GetRawText()) == Normalise(output.GetRawText());

    /// <summary>
    /// Reduces a JSON number token to sign, significant digits without leading or trailing zeros, and the
    /// power of ten of the last digit, so equal values have equal results. Zero has no sign or digits.
    /// </summary>
    private static NormalisedNumber Normalise(string token)
    {
        var rest = token.AsSpan();
        var negative = rest.StartsWith("-");
        if (negative)
        {
            rest = rest[1..];
        }

        BigInteger exponent = 0;
        var exponentAt = rest.IndexOfAny('e', 'E');
        if (exponentAt >= 0)
        {
            exponent = BigInteger.Parse(rest[(exponentAt + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            rest = rest[..exponentAt];
        }

        var pointAt = rest.IndexOf('.');
        string digits;
        if (pointAt >= 0)
        {
            exponent -= rest.Length - pointAt - 1;
            digits = string.Concat(rest[..pointAt], rest[(pointAt + 1)..]);
        }
        else
        {
            digits = rest.ToString();
        }

        var significant = digits.TrimStart('0');
        var trimmed = significant.TrimEnd('0');
        exponent += significant.Length - trimmed.Length;
        return trimmed.Length == 0 ? new NormalisedNumber(false, string.Empty, 0) : new NormalisedNumber(negative, trimmed, exponent);
    }

    private static string Describe(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => $"\"{value.GetString()}\"",
        JsonValueKind.Number => $"number {value.GetRawText()}",
        JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
        JsonValueKind.Null => "null",
        JsonValueKind.Array => $"an array of {value.GetArrayLength().ToString(CultureInfo.InvariantCulture)} items",
        JsonValueKind.Object => "an object",
        _ => value.ValueKind.ToString(),
    };

    private readonly record struct NormalisedNumber(bool Negative, string Digits, BigInteger Exponent);

    /// <summary>Where a value sits: its static RM type, and the attribute that declares it (null at the root).</summary>
    private sealed record Slot(RmTypeInfo? Declared, RmAttributeInfo? Attribute)
    {
        public static Slot Root(RmTypeInfo declared) => new(declared, null);

        public static Slot For(RmAttributeInfo attribute) =>
            new(RmTypeRegistry.TryGet(attribute.RmTypeName, out var declared) ? declared : null, attribute);

        /// <summary>Resolves a <c>_type</c> in this slot by the reader's rules; null when it does not fit.</summary>
        public RmTypeInfo? Resolve(string typeName) => Attribute is null
            ? Declared!.TryResolveValueType(typeName, out var rootResolution) ? rootResolution.Logical : null
            : Attribute.TryResolveValueType(typeName, out var resolution) ? resolution.Logical : null;
    }
}
