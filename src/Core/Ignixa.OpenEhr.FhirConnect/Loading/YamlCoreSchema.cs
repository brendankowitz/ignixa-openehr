// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Scalar resolution by the YAML 1.2 core schema (https://yaml.org/spec/1.2.2/#1023-core-schema),
/// producing JSON values. YAML 1.1 forms such as <c>yes</c>, <c>on</c>, <c>1_000</c> or dates stay strings.
/// </summary>
internal static partial class YamlCoreSchema
{
    public const string TagPrefix = "tag:yaml.org,2002:";

    /// <summary>Resolves an untagged plain scalar.</summary>
    /// <returns>False when the scalar is a number with no JSON representation (.inf, .nan, out of range); <paramref name="error"/> says why.</returns>
    public static bool TryResolvePlain(string text, out JsonNode? value, out string? error)
    {
        error = null;
        if (IsNull(text))
        {
            value = null;
            return true;
        }

        if (TryBool(text, out var boolean))
        {
            value = JsonValue.Create(boolean);
            return true;
        }

        if (IsNumber(text))
        {
            return TryNumber(text, out value, out error);
        }

        value = JsonValue.Create(text);
        return true;
    }

    /// <summary>Resolves a scalar carrying an explicit core tag (the part after <see cref="TagPrefix"/>).</summary>
    /// <returns>False when the text is not a valid value of the tag; <paramref name="error"/> says why.</returns>
    public static bool TryResolveTagged(string coreTag, string text, out JsonNode? value, out string? error)
    {
        value = null;
        error = null;
        switch (coreTag)
        {
            case "str":
                value = JsonValue.Create(text);
                return true;
            case "null" when IsNull(text):
                return true;
            case "bool" when TryBool(text, out var boolean):
                value = JsonValue.Create(boolean);
                return true;
            case "int" when IntDecimal().IsMatch(text) || IntOctal().IsMatch(text) || IntHex().IsMatch(text):
            case "float" when IsNumber(text):
                return TryNumber(text, out value, out error);
            default:
                error = $"the scalar is not a valid !!{coreTag} value";
                return false;
        }
    }

    private static bool IsNull(string text) => text is "" or "~" or "null" or "Null" or "NULL";

    private static bool TryBool(string text, out bool value)
    {
        value = text is "true" or "True" or "TRUE";
        return value || text is "false" or "False" or "FALSE";
    }

    private static bool IsNumber(string text) =>
        IntDecimal().IsMatch(text) || IntOctal().IsMatch(text) || IntHex().IsMatch(text) || Float().IsMatch(text)
        || Infinity().IsMatch(text) || NotANumber().IsMatch(text);

    private static bool TryNumber(string text, out JsonNode? value, out string? error)
    {
        value = null;
        error = null;
        if (Infinity().IsMatch(text) || NotANumber().IsMatch(text))
        {
            error = "infinity and NaN have no JSON representation";
            return false;
        }

        if (IntOctal().IsMatch(text) || IntHex().IsMatch(text))
        {
            return TryRadixInteger(text, out value, out error);
        }

        if (IntDecimal().IsMatch(text))
        {
            // Decimal integers are normalized textually (no BigInteger), so arbitrarily long digit runs stay linear.
            var negative = text[0] == '-';
            var digits = text.TrimStart('-', '+').TrimStart('0');
            value = JsonNode.Parse((negative ? "-" : string.Empty) + (digits.Length == 0 ? "0" : digits));
            return true;
        }

        if (JsonNumber().IsMatch(text))
        {
            // Already valid JSON: keep the exact text (1.10 stays 1.10).
            value = JsonNode.Parse(text);
            return true;
        }

        var number = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (!double.IsFinite(number))
        {
            error = "the number is out of range";
            return false;
        }

        value = JsonValue.Create(number);
        return true;
    }

    private static bool TryRadixInteger(string text, out JsonNode? value, out string? error)
    {
        var radix = text[1] == 'x' ? 16 : 8;
        ulong result = 0;
        foreach (var digit in text.AsSpan(2))
        {
            var digitValue = (ulong)(char.IsAsciiDigit(digit) ? digit - '0' : char.ToLowerInvariant(digit) - 'a' + 10);
            if (result > (ulong.MaxValue - digitValue) / (ulong)radix)
            {
                value = null;
                error = "the integer is out of range";
                return false;
            }

            result = (result * (ulong)radix) + digitValue;
        }

        value = JsonValue.Create(result);
        error = null;
        return true;
    }

    [GeneratedRegex(@"^[-+]?[0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex IntDecimal();

    [GeneratedRegex(@"^0o[0-7]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex IntOctal();

    [GeneratedRegex(@"^0x[0-9a-fA-F]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex IntHex();

    [GeneratedRegex(@"^[-+]?(\.[0-9]+|[0-9]+(\.[0-9]*)?)([eE][-+]?[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Float();

    [GeneratedRegex(@"^[-+]?(\.inf|\.Inf|\.INF)\z", RegexOptions.CultureInvariant)]
    private static partial Regex Infinity();

    [GeneratedRegex(@"^(\.nan|\.NaN|\.NAN)\z", RegexOptions.CultureInvariant)]
    private static partial Regex NotANumber();

    [GeneratedRegex(@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][-+]?[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex JsonNumber();
}
