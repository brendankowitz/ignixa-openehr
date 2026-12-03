// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Json.Schema;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Evaluates a document against a pinned schema and turns JsonSchema.Net's list output into one readable
/// violation per real problem. Observed with JsonSchema.Net 7.4.0 on the pinned schemas:
/// <list type="bullet">
/// <item><c>additionalProperties: false</c> fails at the offending property's location with an empty keyword (the false schema).</item>
/// <item><c>oneOf</c> reports its own error plus every failing branch under <c>.../oneOf/N</c>; the branches are noise.</item>
/// <item>A failing <c>not</c> carries no error message at all: it shows up only as a <em>valid</em> result for the <c>.../not</c>
/// subschema, while an invalid <c>.../not</c> result (the <c>not</c> holding) carries the inner errors as noise.</item>
/// </list>
/// </summary>
internal static class SchemaValidator
{
    private static readonly EvaluationOptions ListOutput = new() { OutputFormat = OutputFormat.List };

    // The parsed schemas, their raw JSON and the evaluation options are process-wide. JsonNode trees materialize
    // lazily and are not safe for concurrent reads, and JsonSchema.Net 7.4.0 is not verified to be safe for concurrent
    // evaluation, so evaluations are serialized. One load reads its files sequentially; this only orders concurrent loads.
    private static readonly Lock Gate = new();

    // Keywords whose next path segment is a property or definition name, not a keyword.
    private static readonly HashSet<string> NameContainers = new(StringComparer.Ordinal)
    {
        "properties", "patternProperties", "$defs", "definitions", "dependentSchemas",
    };

    public static IReadOnlyList<SchemaViolation> Validate(JsonObject root, FhirConnectSchema schema)
    {
        lock (Gate)
        {
            return ValidateExclusive(root, schema);
        }
    }

    private static IReadOnlyList<SchemaViolation> ValidateExclusive(JsonObject root, FhirConnectSchema schema)
    {
        EvaluationResults results;
        try
        {
            results = schema.Schema.Evaluate(root, ListOutput);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            // JsonSchema.Net reads every JSON number as System.Decimal: a number it cannot convert throws FormatException
            // (JSON text such as 1e400) or OverflowException (a double such as 1e300). That is a property of the input,
            // so it rejects the file with a visible issue. Any other exception is a defect or cancellation and propagates.
            return [new SchemaViolation(FhirConnectIssueCodes.Schema, string.Empty, $"schema validation failed: {ex.GetType().Name}: {MessageText.Excerpt(ex.Message)}")];
        }

        if (results.IsValid)
        {
            return [];
        }

        var violations = new List<SchemaViolation>();
        foreach (var detail in results.Details)
        {
            var path = JsonPointerText.Segments(detail.EvaluationPath.ToString());
            if (IsFailedNot(detail, path))
            {
                violations.Add(ExplainNot(detail, schema));
            }
            else if (detail.Errors is { Count: > 0 } errors && !IsInsideBranch(path, path.Count))
            {
                foreach (var (keyword, message) in errors)
                {
                    violations.AddRange(Explain(root, schema, detail, path, keyword, message));
                }
            }
        }

        return violations;
    }

    private static bool IsFailedNot(EvaluationResults detail, IReadOnlyList<string> path) =>
        detail.IsValid && path.Count > 0 && IsKeyword(path, path.Count - 1, "not") && !IsInsideBranch(path, path.Count - 1);

    /// <summary>True when one of the first <paramref name="count"/> path segments enters a <c>not</c>, <c>oneOf</c> or <c>anyOf</c> branch.</summary>
    private static bool IsInsideBranch(IReadOnlyList<string> path, int count)
    {
        for (var i = 0; i < count; i++)
        {
            if (IsKeyword(path, i, "not") || IsKeyword(path, i, "oneOf") || IsKeyword(path, i, "anyOf"))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsKeyword(IReadOnlyList<string> path, int index, string keyword) =>
        path[index] == keyword && (index == 0 || !NameContainers.Contains(path[index - 1]));

    private static IEnumerable<SchemaViolation> Explain(
        JsonObject root,
        FhirConnectSchema schema,
        EvaluationResults detail,
        IReadOnlyList<string> path,
        string keyword,
        string message)
    {
        var pointer = detail.InstanceLocation.ToString();
        switch (keyword)
        {
            case "" when path.Count > 0 && path[^1] == "additionalProperties":
                var key = JsonPointerText.LastSegment(pointer);
                return [new SchemaViolation(FhirConnectIssueCodes.UnknownKey, pointer, $"unknown key '{MessageText.Excerpt(key)}'", key)];
            case "required" when Names(schema.Fragment(detail.SchemaLocation)?["required"]) is { Count: > 0 } required:
                var instance = JsonPointerText.Resolve(root, pointer) as JsonObject;
                return required
                    .Where(name => instance?.ContainsKey(name) != true)
                    .Select(name => new SchemaViolation(FhirConnectIssueCodes.MissingKey, pointer, $"missing required key '{name}'"));
            case "oneOf" when RequiredAlternatives(schema.Fragment(detail.SchemaLocation)?["oneOf"]) is { Count: > 0 } alternatives:
                var present = JsonPointerText.Resolve(root, pointer) is JsonObject obj ? alternatives.Count(obj.ContainsKey) : 0;
                return [present == 0
                    ? new SchemaViolation(FhirConnectIssueCodes.MissingKey, pointer, $"one of {string.Join(" or ", alternatives)} is required")
                    : new SchemaViolation(FhirConnectIssueCodes.Schema, pointer, $"{string.Join(" and ", alternatives)} are mutually exclusive")];
            default:
                return [new SchemaViolation(FhirConnectIssueCodes.Schema, pointer, pointer.Length == 0 ? message : $"'{JsonPointerText.LastSegment(pointer)}': {message}")];
        }
    }

    private static SchemaViolation ExplainNot(EvaluationResults detail, FhirConnectSchema schema)
    {
        var pointer = detail.InstanceLocation.ToString();
        var forbidden = schema.Fragment(detail.SchemaLocation) is JsonObject { Count: 1 } notSchema ? Names(notSchema["required"]) : [];
        return forbidden.Count > 1
            ? new SchemaViolation(FhirConnectIssueCodes.Schema, pointer, $"{string.Join(" and ", forbidden)} are mutually exclusive")
            : new SchemaViolation(FhirConnectIssueCodes.Schema, pointer, $"the value matches a schema it must not match ({detail.SchemaLocation.Fragment})");
    }

    /// <summary>For a <c>oneOf</c> whose branches are each <c>{ required: [one key] }</c>, returns those keys; otherwise empty.</summary>
    private static IReadOnlyList<string> RequiredAlternatives(JsonNode? oneOf)
    {
        if (oneOf is not JsonArray branches)
        {
            return [];
        }

        var keys = new List<string>(branches.Count);
        foreach (var branch in branches)
        {
            if (branch is not JsonObject { Count: 1 } obj || Names(obj["required"]) is not [var key])
            {
                return [];
            }

            keys.Add(key);
        }

        return keys;
    }

    private static IReadOnlyList<string> Names(JsonNode? required) =>
        required is JsonArray array ? [.. array.Select(n => n?.GetValue<string>()).OfType<string>()] : [];
}
