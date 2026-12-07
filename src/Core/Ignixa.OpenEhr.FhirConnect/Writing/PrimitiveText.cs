// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>The JSON form of FHIR primitives: booleans and the numeric types are JSON booleans and numbers, every other primitive a string.</summary>
internal static class PrimitiveText
{
    private const NumberStyles IntegerStyle = NumberStyles.AllowLeadingSign;
    private const NumberStyles DecimalStyle = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;

    /// <summary>Converts manual constant text to the JSON value of primitive <paramref name="type"/>; a decimal keeps its written scale.</summary>
    public static bool TryConvert(string type, string text, [NotNullWhen(true)] out JsonValue? value, [NotNullWhen(false)] out string? reason)
    {
        var primitive = R4Schema.PrimitiveOf(type);
        value = primitive switch
        {
            FhirPrimitive.Boolean => text switch
            {
                "true" => JsonValue.Create(true),
                "false" => JsonValue.Create(false),
                _ => null,
            },
            FhirPrimitive.Integer => TryInteger(text, int.MinValue),
            FhirPrimitive.UnsignedInt => TryInteger(text, 0),
            FhirPrimitive.PositiveInt => TryInteger(text, 1),
            FhirPrimitive.Integer64 => long.TryParse(text, IntegerStyle, CultureInfo.InvariantCulture, out var integer64) ? JsonValue.Create(integer64) : null,
            FhirPrimitive.Decimal => decimal.TryParse(text, DecimalStyle, CultureInfo.InvariantCulture, out var number) ? JsonValue.Create(number) : null,
            _ => JsonValue.Create(text),
        };

        reason = value is null ? $"the text is not a valid {type}" : null;
        return value is not null;
    }

    /// <summary>Returns whether <paramref name="value"/> has the JSON kind primitive <paramref name="type"/> is written with.</summary>
    public static bool HasJsonKind(string type, JsonNode value)
    {
        if (value is not JsonValue)
        {
            return false;
        }

        var kind = value.GetValueKind();
        return R4Schema.PrimitiveOf(type) switch
        {
            FhirPrimitive.Boolean => kind is JsonValueKind.True or JsonValueKind.False,
            FhirPrimitive.Integer or FhirPrimitive.UnsignedInt or FhirPrimitive.PositiveInt or FhirPrimitive.Integer64 or FhirPrimitive.Decimal => kind == JsonValueKind.Number,
            _ => kind == JsonValueKind.String,
        };
    }

    /// <summary>Names the JSON kind primitive <paramref name="type"/> is written with, for messages.</summary>
    public static string JsonKindName(string type) => R4Schema.PrimitiveOf(type) switch
    {
        FhirPrimitive.Boolean => "boolean",
        FhirPrimitive.Integer or FhirPrimitive.UnsignedInt or FhirPrimitive.PositiveInt or FhirPrimitive.Integer64 or FhirPrimitive.Decimal => "number",
        _ => "string",
    };

    /// <summary>Names the JSON kind of <paramref name="value"/>, for messages that must not echo the value itself.</summary>
    public static string KindName(JsonNode value) => value.GetValueKind() switch
    {
        JsonValueKind.Object => "object",
        JsonValueKind.Array => "array",
        JsonValueKind.String => "string",
        JsonValueKind.Number => "number",
        JsonValueKind.True or JsonValueKind.False => "boolean",
        _ => "null",
    };

    private static JsonValue? TryInteger(string text, int minimum) =>
        int.TryParse(text, IntegerStyle, CultureInfo.InvariantCulture, out var integer) && integer >= minimum ? JsonValue.Create(integer) : null;
}
