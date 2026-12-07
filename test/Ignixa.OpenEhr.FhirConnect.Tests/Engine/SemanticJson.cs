// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// Strict semantic JSON comparison for the parity goldens, as openFHIR's JSONAssert strict mode compares them: object
/// key order is ignored, arrays are ordered, numbers compare by exact value (17 equals 17.0, 1e-400 is not 0), nulls equal nulls, and every missing or extra member
/// or item is a difference. Every difference is listed, each with its JSON Pointer.
/// </summary>
internal static class SemanticJson
{
    /// <summary>
    /// Parses a golden file: lines whose first non-whitespace token is <c>//</c> are upstream comments and are removed;
    /// <c>//</c> anywhere else (inside a URL) is content.
    /// </summary>
    public static JsonNode ParseGolden(string text)
    {
        var lines = text.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal));
        return JsonNode.Parse(string.Join('\n', lines))!;
    }

    public static IReadOnlyList<JsonDifference> Compare(JsonNode? expected, JsonNode? actual)
    {
        List<JsonDifference> differences = [];
        Compare(expected, actual, string.Empty, differences);
        return differences;
    }

    private static void Compare(JsonNode? expected, JsonNode? actual, string pointer, List<JsonDifference> differences)
    {
        switch (expected, actual)
        {
            case (JsonObject expectedObject, JsonObject actualObject):
                foreach (var (key, value) in expectedObject)
                {
                    var child = pointer + "/" + Escape(key);
                    if (actualObject.TryGetPropertyValue(key, out var actualValue))
                    {
                        Compare(value, actualValue, child, differences);
                    }
                    else
                    {
                        differences.Add(new JsonDifference(child, Text(value), null));
                    }
                }

                foreach (var (key, value) in actualObject.Where(pair => !expectedObject.ContainsKey(pair.Key)))
                {
                    differences.Add(new JsonDifference(pointer + "/" + Escape(key), null, Text(value)));
                }

                break;
            case (JsonArray expectedArray, JsonArray actualArray):
                for (var index = 0; index < Math.Max(expectedArray.Count, actualArray.Count); index++)
                {
                    var child = pointer + "/" + index.ToString(CultureInfo.InvariantCulture);
                    if (index >= actualArray.Count)
                    {
                        differences.Add(new JsonDifference(child, Text(expectedArray[index]), null));
                    }
                    else if (index >= expectedArray.Count)
                    {
                        differences.Add(new JsonDifference(child, null, Text(actualArray[index])));
                    }
                    else
                    {
                        Compare(expectedArray[index], actualArray[index], child, differences);
                    }
                }

                break;
            default:
                if (!ScalarEquals(expected, actual))
                {
                    differences.Add(new JsonDifference(pointer, Text(expected), Text(actual)));
                }

                break;
        }
    }

    private static bool ScalarEquals(JsonNode? expected, JsonNode? actual)
    {
        if (expected is null || actual is null)
        {
            return expected is null && actual is null;
        }

        if (expected.GetValueKind() == JsonValueKind.Number && actual.GetValueKind() == JsonValueKind.Number)
        {
            return ExactNumber.Parse(expected.ToJsonString()) == ExactNumber.Parse(actual.ToJsonString());
        }

        return expected is JsonValue && actual is JsonValue && JsonNode.DeepEquals(expected, actual);
    }

    private static string Text(JsonNode? node) => node?.ToJsonString() ?? "null";

    private static string Escape(string key) => key.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);

    /// <summary>
    /// The exact value of a JSON number, normalized from its text (no floating point): sign, significant digits without
    /// leading or trailing zeros, and the power of ten they are scaled by. 17, 17.0 and 1.7e1 are equal; 1e-400 is not 0.
    /// </summary>
    private readonly record struct ExactNumber(bool Negative, string Digits, BigInteger Exponent)
    {
        public static ExactNumber Parse(string text)
        {
            var negative = text.StartsWith('-');
            var unsigned = negative ? text[1..] : text;
            var exponentAt = unsigned.IndexOfAny(['e', 'E']);
            var mantissa = exponentAt < 0 ? unsigned : unsigned[..exponentAt];
            var exponent = exponentAt < 0 ? BigInteger.Zero : BigInteger.Parse(unsigned[(exponentAt + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            var point = mantissa.IndexOf('.', StringComparison.Ordinal);
            var fraction = point < 0 ? string.Empty : mantissa[(point + 1)..];
            var digits = ((point < 0 ? mantissa : mantissa[..point]) + fraction).TrimStart('0');
            exponent -= fraction.Length;
            var significant = digits.TrimEnd('0');
            exponent += digits.Length - significant.Length;
            return significant.Length == 0 ? new ExactNumber(false, string.Empty, BigInteger.Zero) : new ExactNumber(negative, significant, exponent);
        }
    }
}
