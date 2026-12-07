// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// The JSON form of FHIR R4 primitives: booleans and the numeric types are JSON booleans and numbers, every other
/// primitive a string. Values must match the R4 lexical rules (the regular expressions of the R4 datatypes page) for
/// boolean, integer, positiveInt, unsignedInt, decimal, date, dateTime, instant and time; numbers must be finite and
/// the integer types within 32 bits. A decimal keeps its exact text, so no precision is lost.
/// </summary>
internal static partial class PrimitiveText
{
    /// <summary>Converts manual constant text to the JSON value of primitive <paramref name="type"/>.</summary>
    public static bool TryConvert(string type, string text, [NotNullWhen(true)] out JsonValue? value, [NotNullWhen(false)] out string? reason)
    {
        var primitive = R4Schema.PrimitiveOf(type);
        value = null;
        if (IsLexical(primitive, text) && InRange(primitive, text) && (primitive != FhirPrimitive.Decimal || IsComparableDecimal(text)))
        {
            value = primitive switch
            {
                FhirPrimitive.Boolean => JsonValue.Create(text == "true"),
                FhirPrimitive.Integer or FhirPrimitive.UnsignedInt or FhirPrimitive.PositiveInt => JsonValue.Create(int.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)),
                FhirPrimitive.Integer64 => JsonValue.Create(long.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)),

                // The decimal lexical form is a JSON number; parsing the text keeps it exactly (1e-29, 0.10).
                FhirPrimitive.Decimal => JsonNode.Parse(text)!.AsValue(),
                _ => JsonValue.Create(text),
            };
        }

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
        return IsNumeric(R4Schema.PrimitiveOf(type)) ? kind == JsonValueKind.Number
            : R4Schema.PrimitiveOf(type) == FhirPrimitive.Boolean ? kind is JsonValueKind.True or JsonValueKind.False
            : kind == JsonValueKind.String;
    }

    /// <summary>
    /// Returns whether a value of the right JSON kind (see <see cref="HasJsonKind"/>) also meets the lexical rules of
    /// <paramref name="type"/>: a finite number, integral and in range for the integer types, and a well-formed date,
    /// dateTime, instant or time.
    /// </summary>
    public static bool IsLexicallyValid(string type, JsonValue value)
    {
        var primitive = R4Schema.PrimitiveOf(type);
        if (IsNumeric(primitive))
        {
            // A CLR double or float may be NaN or infinite, which JSON cannot represent; check before writing it as text.
            if ((value.TryGetValue<double>(out var number) && !double.IsFinite(number)) || (value.TryGetValue<float>(out var single) && !float.IsFinite(single)))
            {
                return false;
            }

            var text = value.ToJsonString();
            return IsLexical(primitive, text) && InRange(primitive, text) && (primitive != FhirPrimitive.Decimal || IsComparableDecimal(text));
        }

        // A JSON string may be backed by a CLR type other than string (DateTimeOffset, Guid); only string text is accepted.
        return value.GetValueKind() != JsonValueKind.String || (value.TryGetValue<string>(out var stringText) && IsLexical(primitive, stringText));
    }

    /// <summary>Names the JSON kind primitive <paramref name="type"/> is written with, for messages.</summary>
    public static string JsonKindName(string type) => R4Schema.PrimitiveOf(type) switch
    {
        FhirPrimitive.Boolean => "boolean",
        var primitive when IsNumeric(primitive) => "number",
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

    /// <summary>
    /// Returns whether a decimal stays within what System.Text.Json can compare: a finite double magnitude and a 32-bit
    /// exponent (JsonNode.DeepEquals throws for larger exponents).
    /// </summary>
    private static bool IsComparableDecimal(string text)
    {
        var exponent = text.IndexOfAny(['e', 'E']);
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
            && (exponent < 0 || int.TryParse(text.AsSpan(exponent + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _));
    }

    private static bool IsNumeric(FhirPrimitive primitive) =>
        primitive is FhirPrimitive.Integer or FhirPrimitive.UnsignedInt or FhirPrimitive.PositiveInt or FhirPrimitive.Integer64 or FhirPrimitive.Decimal;

    private static bool IsLexical(FhirPrimitive primitive, string text) => primitive switch
    {
        FhirPrimitive.Boolean => text is "true" or "false",
        FhirPrimitive.Integer or FhirPrimitive.Integer64 => IntegerPattern().IsMatch(text),
        FhirPrimitive.UnsignedInt => UnsignedIntPattern().IsMatch(text),
        FhirPrimitive.PositiveInt => PositiveIntPattern().IsMatch(text),
        FhirPrimitive.Decimal => DecimalPattern().IsMatch(text),
        FhirPrimitive.Date => DatePattern().IsMatch(text),
        FhirPrimitive.DateTime => DateTimePattern().IsMatch(text),
        FhirPrimitive.Instant => InstantPattern().IsMatch(text),
        FhirPrimitive.Time => TimePattern().IsMatch(text),
        _ => true,
    };

    private static bool InRange(FhirPrimitive primitive, string text) => primitive switch
    {
        FhirPrimitive.Integer or FhirPrimitive.UnsignedInt or FhirPrimitive.PositiveInt => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _),
        FhirPrimitive.Integer64 => long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _),
        _ => true,
    };

    [GeneratedRegex(@"\A(?:[0]|[-+]?[1-9][0-9]*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex IntegerPattern();

    [GeneratedRegex(@"\A(?:[0]|[1-9][0-9]*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex UnsignedIntPattern();

    [GeneratedRegex(@"\A\+?[1-9][0-9]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PositiveIntPattern();

    [GeneratedRegex(@"\A-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DecimalPattern();

    [GeneratedRegex(@"\A(?:[0-9](?:[0-9](?:[0-9][1-9]|[1-9]0)|[1-9]00)|[1-9]000)(?:-(?:0[1-9]|1[0-2])(?:-(?:0[1-9]|[1-2][0-9]|3[0-1]))?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"\A(?:[0-9](?:[0-9](?:[0-9][1-9]|[1-9]0)|[1-9]00)|[1-9]000)(?:-(?:0[1-9]|1[0-2])(?:-(?:0[1-9]|[1-2][0-9]|3[0-1])(?:T(?:[01][0-9]|2[0-3]):[0-5][0-9]:(?:[0-5][0-9]|60)(?:\.[0-9]+)?(?:Z|[+-](?:(?:0[0-9]|1[0-3]):[0-5][0-9]|14:00)))?)?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DateTimePattern();

    [GeneratedRegex(@"\A(?:[0-9](?:[0-9](?:[0-9][1-9]|[1-9]0)|[1-9]00)|[1-9]000)-(?:0[1-9]|1[0-2])-(?:0[1-9]|[1-2][0-9]|3[0-1])T(?:[01][0-9]|2[0-3]):[0-5][0-9]:(?:[0-5][0-9]|60)(?:\.[0-9]+)?(?:Z|[+-](?:(?:0[0-9]|1[0-3]):[0-5][0-9]|14:00))\z", RegexOptions.CultureInvariant)]
    private static partial Regex InstantPattern();

    [GeneratedRegex(@"\A(?:[01][0-9]|2[0-3]):[0-5][0-9]:(?:[0-5][0-9]|60)(?:\.[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();
}
