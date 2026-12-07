// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests.RiFixtures;

/// <summary>
/// Whole-value comparison of a produced value with its expected fixture. Nothing is deleted from either side:
/// every member the fixture has and the output lacks, every member the output adds, and every value that differs
/// is returned as a <see cref="JsonDifference"/> for the runner to account for case by case.
/// </summary>
/// <remarks>
/// Scalars compare as JavaScript's <c>assert.deepStrictEqual</c> compares parsed JSON (the RI pair gate's
/// comparison): object member order is not significant, and numbers compare by value (<c>5.0</c> equals
/// <c>5</c>, because <c>JSON.parse</c> has already discarded the lexical form). Array order and every string are
/// compared exactly.
/// </remarks>
internal static class RiJson
{
    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Every difference between <paramref name="expected"/> and <paramref name="actual"/>, in document order.</summary>
    public static IReadOnlyList<JsonDifference> Differences(JsonNode? expected, JsonNode? actual)
    {
        List<JsonDifference> found = [];
        Walk(expected, actual, "$", found);
        return found;
    }

    public static bool SemanticEquals(JsonNode? left, JsonNode? right) => (left, right) switch
    {
        (null, null) => true,
        (JsonObject l, JsonObject r) => l.Count == r.Count && l.All(m => r.TryGetPropertyValue(m.Key, out var other) && SemanticEquals(m.Value, other)),
        (JsonArray l, JsonArray r) => l.Count == r.Count && l.Zip(r).All(p => SemanticEquals(p.First, p.Second)),
        (JsonValue l, JsonValue r) when l.GetValueKind() == JsonValueKind.Number && r.GetValueKind() == JsonValueKind.Number => NumberOf(l) == NumberOf(r),
        (JsonValue l, JsonValue r) => l.GetValueKind() == r.GetValueKind() && l.ToJsonString() == r.ToJsonString(),
        _ => false,
    };

    public static string Show(JsonNode? value) => value?.ToJsonString(Relaxed) ?? "(nothing)";

    private static void Walk(JsonNode? expected, JsonNode? actual, string path, List<JsonDifference> found)
    {
        switch (expected, actual)
        {
            case (JsonObject e, JsonObject a):
                foreach (var (name, value) in e)
                {
                    if (a.TryGetPropertyValue(name, out var other))
                    {
                        Walk(value, other, $"{path}.{name}", found);
                    }
                    else
                    {
                        found.Add(new JsonDifference($"{path}.{name}", JsonDifferenceKind.Missing, value, null));
                    }
                }

                foreach (var (name, value) in a.Where(m => !e.ContainsKey(m.Key)))
                {
                    found.Add(new JsonDifference($"{path}.{name}", JsonDifferenceKind.Added, null, value));
                }

                break;
            case (JsonArray e, JsonArray a) when e.Count == a.Count:
                for (var i = 0; i < e.Count; i++)
                {
                    Walk(e[i], a[i], $"{path}[{i}]", found);
                }

                break;
            default:
                if (!SemanticEquals(expected, actual))
                {
                    found.Add(new JsonDifference(path, JsonDifferenceKind.Changed, expected, actual));
                }

                break;
        }
    }

    private static decimal NumberOf(JsonValue value) =>
        decimal.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture);
}
