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
/// primitive a string. Values must match the R4 lexical rules (see LexicalRules); numbers must be finite and the
/// integer types within 32 bits. A decimal keeps its exact text, so no precision is lost.
/// </summary>
internal static class PrimitiveText
{
    /// <summary>
    /// The R4 lexical rules: the regular expressions of the R4 datatypes page (https://hl7.org/fhir/R4/datatypes.html),
    /// anchored to the whole value; uri, url, canonical and markdown need at least one character, because FHIR JSON does
    /// not allow empty strings. base64Binary is checked by decoding instead (see IsBase64), and xhtml is never written
    /// (narrative is refused in v0.1). The expressions run on the non-backtracking engine, so matching is linear in the
    /// value's length whatever the input.
    /// </summary>
    private static readonly Dictionary<FhirPrimitive, Regex> LexicalRules = new()
    {
        [FhirPrimitive.Boolean] = Anchored("true|false"),
        [FhirPrimitive.Integer] = Anchored("[0]|[-+]?[1-9][0-9]*"),
        [FhirPrimitive.Integer64] = Anchored("[0]|[-+]?[1-9][0-9]*"),
        [FhirPrimitive.UnsignedInt] = Anchored("[0]|([1-9][0-9]*)"),
        [FhirPrimitive.PositiveInt] = Anchored(@"\+?[1-9][0-9]*"),
        [FhirPrimitive.Decimal] = Anchored(@"-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?"),
        [FhirPrimitive.Date] = Anchored("([0-9]([0-9]([0-9][1-9]|[1-9]0)|[1-9]00)|[1-9]000)(-(0[1-9]|1[0-2])(-(0[1-9]|[1-2][0-9]|3[0-1]))?)?"),
        [FhirPrimitive.DateTime] = Anchored(@"([0-9]([0-9]([0-9][1-9]|[1-9]0)|[1-9]00)|[1-9]000)(-(0[1-9]|1[0-2])(-(0[1-9]|[1-2][0-9]|3[0-1])(T([01][0-9]|2[0-3]):[0-5][0-9]:([0-5][0-9]|60)(\.[0-9]+)?(Z|(\+|-)((0[0-9]|1[0-3]):[0-5][0-9]|14:00)))?)?)?"),
        [FhirPrimitive.Instant] = Anchored(@"([0-9]([0-9]([0-9][1-9]|[1-9]0)|[1-9]00)|[1-9]000)-(0[1-9]|1[0-2])-(0[1-9]|[1-2][0-9]|3[0-1])T([01][0-9]|2[0-3]):[0-5][0-9]:([0-5][0-9]|60)(\.[0-9]+)?(Z|(\+|-)((0[0-9]|1[0-3]):[0-5][0-9]|14:00))"),
        [FhirPrimitive.Time] = Anchored(@"([01][0-9]|2[0-3]):[0-5][0-9]:([0-5][0-9]|60)(\.[0-9]+)?"),
        [FhirPrimitive.String] = Anchored(@"[ \r\n\t\S]+"),
        [FhirPrimitive.Markdown] = Anchored(@"[ \r\n\t\S]+"),
        [FhirPrimitive.Code] = Anchored(@"[^\s]+(\s[^\s]+)*"),
        [FhirPrimitive.Id] = Anchored(@"[A-Za-z0-9\-\.]{1,64}"),
        [FhirPrimitive.Oid] = Anchored(@"urn:oid:[0-2](\.(0|[1-9][0-9]*))+"),
        [FhirPrimitive.Uuid] = Anchored("urn:uuid:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}"),
        [FhirPrimitive.Uri] = Anchored(@"\S+"),
        [FhirPrimitive.Url] = Anchored(@"\S+"),
        [FhirPrimitive.Canonical] = Anchored(@"\S+"),
    };
    public static bool IsValidId(string text) => IsLexical(FhirPrimitive.Id, text);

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

        var kind = KindOf(value);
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
            if (IsNonFiniteNumber(value))
            {
                return false;
            }

            var text = value.ToJsonString();
            return IsLexical(primitive, text) && InRange(primitive, text) && (primitive != FhirPrimitive.Decimal || IsComparableDecimal(text));
        }

        // A JSON string may be backed by a CLR type other than string (DateTimeOffset, Guid); only string text is accepted.
        return KindOf(value) != JsonValueKind.String || (TryGetText(value, out var stringText) && IsLexical(primitive, stringText));
    }

    // Parsed JSON can escape a lone surrogate ("\uD800"), which System.Text.Json refuses to unescape: not text either.
    private static bool TryGetText(JsonValue value, [NotNullWhen(true)] out string? text)
    {
        try
        {
            return value.TryGetValue(out text);
        }
        catch (InvalidOperationException)
        {
            text = null;
            return false;
        }
    }

    /// <summary>Names the JSON kind primitive <paramref name="type"/> is written with, for messages.</summary>
    public static string JsonKindName(string type) => R4Schema.PrimitiveOf(type) switch
    {
        FhirPrimitive.Boolean => "boolean",
        var primitive when IsNumeric(primitive) => "number",
        _ => "string",
    };

    /// <summary>Names the JSON kind of <paramref name="value"/>, for messages that must not echo the value itself.</summary>
    public static string KindName(JsonNode value) => KindOf(value) switch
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

    /// <summary>
    /// Returns whether <paramref name="value"/> holds a CLR double, float or Half that is NaN or infinite. JSON cannot
    /// represent those: serializing them throws, and so does GetValueKind for Half, which writes and re-reads them. A
    /// CLR decimal is always finite.
    /// </summary>
    internal static bool IsNonFiniteNumber(JsonValue value) =>
        (value.TryGetValue<double>(out var number) && !double.IsFinite(number))
        || (value.TryGetValue<float>(out var single) && !float.IsFinite(single))
        || (value.TryGetValue<Half>(out var half) && !Half.IsFinite(half));

    /// <summary>Returns the JSON kind of <paramref name="value"/> without serializing a non-finite CLR number (reported as a number).</summary>
    private static JsonValueKind KindOf(JsonNode value) =>
        value is JsonValue primitive && IsNonFiniteNumber(primitive) ? JsonValueKind.Number : value.GetValueKind();

    private static bool IsNumeric(FhirPrimitive primitive) =>
        primitive is FhirPrimitive.Integer or FhirPrimitive.UnsignedInt or FhirPrimitive.PositiveInt or FhirPrimitive.Integer64 or FhirPrimitive.Decimal;

    private static bool IsLexical(FhirPrimitive primitive, string text)
    {
        // A lone surrogate is not text: it would serialize as U+FFFD, a different value, and compare equal to one.
        if (!IsWellFormedUtf16(text))
        {
            return false;
        }

        if (primitive == FhirPrimitive.Base64Binary)
        {
            return IsBase64(text);
        }

        if (LexicalRules.TryGetValue(primitive, out var rule) && !rule.IsMatch(text))
        {
            return false;
        }

        // Check only the complete date prefix: partial dates and leap seconds use the FHIR grammar above.
        return primitive is not (FhirPrimitive.Date or FhirPrimitive.DateTime or FhirPrimitive.Instant) || text.Length < 10
            || DateOnly.TryParseExact(text.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    internal static bool IsWellFormedUtf16(string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (char.IsHighSurrogate(text[index]))
            {
                if (++index == text.Length || !char.IsLowSurrogate(text[index]))
                {
                    return false;
                }
            }
            else if (char.IsLowSurrogate(text[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Returns whether <paramref name="text"/> is base64 (with '+', '/' and correct padding) once the whitespace the
    /// R4 expression allows between groups is removed; it must not be empty.
    /// </summary>
    private static bool IsBase64(string text)
    {
        var compact = string.Concat(text.Where(character => character is not (' ' or '\t' or '\r' or '\n')));
        return compact.Length > 0 && Convert.TryFromBase64String(compact, new byte[((compact.Length / 4) + 1) * 3], out _);
    }

    private static Regex Anchored(string pattern) => new($@"\A(?:{pattern})\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static bool InRange(FhirPrimitive primitive, string text) => primitive switch
    {
        FhirPrimitive.Integer or FhirPrimitive.UnsignedInt or FhirPrimitive.PositiveInt => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _),
        FhirPrimitive.Integer64 => long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _),
        _ => true,
    };
}
