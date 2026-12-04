// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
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
/// <b>The output may add <c>_type</c> where the input omitted it.</b> Decision 2 is "always emit
/// <c>_type</c>", and the reader treats a missing <c>_type</c> as the slot's static type, so the added value
/// is the type the reader inferred. The comparer does not know slot types, so it accepts an added
/// <c>_type</c> only when it names a registered, concrete RM type; the round-trip tests additionally
/// check that the output is stable when read and written again. A <c>_type</c> that is present in both
/// must be equal, and an added <c>_type</c> is the only property the output may add.
/// </item>
/// <item>
/// <b>Input properties whose value is <c>null</c>, <c>[]</c> or <c>{}</c> count as absent.</b> The writer
/// omits null attributes and empty containers (C-JSON@1), and the reader treats a <c>null</c> property as
/// absent, so the information they carry is not lost. This applies to input only: an output property is
/// never ignored, and an empty object that is nested inside another value is not collapsed.
/// </item>
/// <item>
/// <b>Numbers compare by value, not text</b> (<c>120</c> equals <c>120.0</c>, <c>1E2</c> and <c>1.50</c>
/// equals <c>1.5</c>): openEHR defines a Real by value and the writer emits the shortest round-tripping
/// form. They are compared as <see cref="decimal"/>; a value that does not fit a decimal (for example
/// <c>1E+30</c>) is compared as <see cref="double"/>. A number never equals a string.
/// </item>
/// </list>
/// <para>
/// Strings are compared by their decoded value, ordinally, so a different escape sequence for the same text
/// is not a difference here. <see cref="TemporalTextComparer"/> covers that for temporal values, where the
/// exact bytes matter. Booleans and <c>null</c> inside arrays compare exactly.
/// </para>
/// </remarks>
internal static partial class SemanticJsonComparer
{
    /// <summary>Returns the first difference as <c>"$.path: reason"</c>, or null when the documents are equivalent.</summary>
    public static string? FirstDifference(JsonElement input, JsonElement output) => Compare(input, output, "$");

    private static string? Compare(JsonElement input, JsonElement output, string path)
    {
        if (input.ValueKind != output.ValueKind)
        {
            return $"{path}: expected {Describe(input)} but the output has {Describe(output)}";
        }

        return input.ValueKind switch
        {
            JsonValueKind.Object => CompareObjects(input, output, path),
            JsonValueKind.Array => CompareArrays(input, output, path),
            JsonValueKind.String => input.GetString() == output.GetString()
                ? null
                : $"{path}: expected {Describe(input)} but the output has {Describe(output)}",
            JsonValueKind.Number => NumbersEqual(input, output)
                ? null
                : $"{path}: expected number {input.GetRawText()} but the output has {output.GetRawText()}",
            _ => null,
        };
    }

    private static string? CompareObjects(JsonElement input, JsonElement output, string path)
    {
        foreach (var property in input.EnumerateObject())
        {
            if (IsAbsentEquivalent(property.Value))
            {
                continue;
            }

            var propertyPath = Property(path, property.Name);
            if (!output.TryGetProperty(property.Name, out var outputValue))
            {
                return $"{propertyPath}: expected {Describe(property.Value)} but the output omits it";
            }

            var difference = Compare(property.Value, outputValue, propertyPath);
            if (difference is not null)
            {
                return difference;
            }
        }

        foreach (var property in output.EnumerateObject())
        {
            if (input.TryGetProperty(property.Name, out var inputValue))
            {
                // A retained input value was compared above; a null or empty one may only be echoed unchanged.
                var echoDifference = IsAbsentEquivalent(inputValue)
                    ? Compare(inputValue, property.Value, Property(path, property.Name))
                    : null;
                if (echoDifference is not null)
                {
                    return echoDifference;
                }

                continue;
            }

            if (!IsInferredType(property))
            {
                return $"{Property(path, property.Name)}: the output adds {Describe(property.Value)} that the input does not have";
            }
        }

        return null;
    }

    private static string? CompareArrays(JsonElement input, JsonElement output, string path)
    {
        var inputLength = input.GetArrayLength();
        var outputLength = output.GetArrayLength();
        if (inputLength != outputLength)
        {
            return $"{path}: expected an array of {inputLength} items but the output has {outputLength}";
        }

        for (var index = 0; index < inputLength; index++)
        {
            var difference = Compare(input[index], output[index], $"{path}[{index}]");
            if (difference is not null)
            {
                return difference;
            }
        }

        return null;
    }

    // Only reached for an output property the input does not have at all, so a _type here was omitted.
    private static bool IsInferredType(JsonProperty outputProperty) =>
        outputProperty.Name == "_type"
        && outputProperty.Value.ValueKind == JsonValueKind.String
        && RmTypeRegistry.TryGet(outputProperty.Value.GetString()!, out var type)
        && !type.IsAbstract;

    private static bool IsAbsentEquivalent(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => true,
        JsonValueKind.Array => value.GetArrayLength() == 0,
        JsonValueKind.Object => !value.EnumerateObject().MoveNext(),
        _ => false,
    };

    private static bool NumbersEqual(JsonElement input, JsonElement output) =>
        input.TryGetDecimal(out var inputDecimal) && output.TryGetDecimal(out var outputDecimal)
            ? inputDecimal == outputDecimal
            : input.GetDouble() == output.GetDouble();

    private static string Property(string path, string name) =>
        SimpleName().IsMatch(name) ? $"{path}.{name}" : $"{path}['{name}']";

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

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex SimpleName();
}
