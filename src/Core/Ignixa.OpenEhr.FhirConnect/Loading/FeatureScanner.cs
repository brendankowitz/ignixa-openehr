// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Reports every occurrence of a construct v0.1 rejects (<see cref="FhirConnectFeatures"/>), positioned at
/// its key. It walks the JSON tree, not the typed model, so it also reports constructs in files that
/// fail other checks.
/// </summary>
internal static class FeatureScanner
{
    private const string ContextVariable = "$context";

    /// <summary>Reports an unsupported grammar once, at <c>/grammar</c>. A missing or non-string grammar is left to the schema.</summary>
    /// <returns>False when the grammar is a string other than <see cref="FhirConnectFeatures.SupportedGrammar"/>.</returns>
    public static bool CheckGrammar(JsonObject root, IssueCollector issues)
    {
        if (root["grammar"] is not JsonValue value || value.GetValueKind() != JsonValueKind.String)
        {
            return true;
        }

        var grammar = value.GetValue<string>();
        if (grammar == FhirConnectFeatures.SupportedGrammar)
        {
            return true;
        }

        issues.Fatal(
            FhirConnectIssueCodes.UnsupportedFeature,
            "/grammar",
            $"grammar '{MessageText.Excerpt(grammar)}' is not supported; expected {FhirConnectFeatures.SupportedGrammar}",
            FhirConnectFeatures.Grammar);
        return false;
    }

    /// <summary>Reports every rejected construct.</summary>
    /// <returns>
    /// The (pointer, key) of every rejected feature reported as a key, so a schema "unknown key" error for
    /// exactly that key can be recognized as the same problem.
    /// </returns>
    public static IReadOnlySet<(string Pointer, string Key)> Scan(JsonObject root, IssueCollector issues)
    {
        var reportedKeys = new HashSet<(string Pointer, string Key)>();
        if (root["spec"] is JsonObject spec && spec.ContainsKey(FhirConnectFeatures.ConceptMap))
        {
            ReportKey(issues, reportedKeys, FhirConnectFeatures.ConceptMap, "/spec", FhirConnectFeatures.ConceptMap, "ConceptMap translation ('conceptmap') is not supported");
        }

        if (root["context"] is JsonObject context && context.ContainsKey(FhirConnectFeatures.Operational))
        {
            ReportKey(issues, reportedKeys, FhirConnectFeatures.Operational, "/context", FhirConnectFeatures.Operational, "operational mappings ('operational') are not supported");
        }

        ScanMappings(root["mappings"], "/mappings", issues, reportedKeys);
        ScanContextVariables(root, issues);
        return reportedKeys;
    }

    private static void ScanMappings(JsonNode? mappings, string pointer, IssueCollector issues, HashSet<(string Pointer, string Key)> reportedKeys)
    {
        if (mappings is not JsonArray array)
        {
            return;
        }

        for (var i = 0; i < array.Count; i++)
        {
            if (array[i] is JsonObject mapping)
            {
                ScanMapping(mapping, JsonPointerText.Append(pointer, i), issues, reportedKeys);
            }
        }
    }

    private static void ScanMapping(JsonObject mapping, string pointer, IssueCollector issues, HashSet<(string Pointer, string Key)> reportedKeys)
    {
        if (mapping.ContainsKey(FhirConnectFeatures.Link))
        {
            ReportKey(issues, reportedKeys, FhirConnectFeatures.Link, pointer, FhirConnectFeatures.Link, "linked mappings ('link') are not supported");
        }

        if (mapping.ContainsKey(FhirConnectFeatures.MappingCode))
        {
            ReportKey(issues, reportedKeys, FhirConnectFeatures.MappingCode, pointer, FhirConnectFeatures.MappingCode, "programmed mappings ('mappingCode') are not supported");
        }

        if (mapping.ContainsKey(FhirConnectFeatures.ConceptMap))
        {
            ReportKey(issues, reportedKeys, FhirConnectFeatures.ConceptMap, pointer, FhirConnectFeatures.ConceptMap, "ConceptMap translation ('conceptmap') is not supported");
        }

        ScanDosage(mapping, pointer, issues);
        if (mapping["with"] is JsonObject with)
        {
            ScanDosage(with, JsonPointerText.Append(pointer, "with"), issues);
        }

        if (mapping["manual"] is JsonArray manual)
        {
            for (var i = 0; i < manual.Count; i++)
            {
                if (manual[i] is JsonObject item && item.ContainsKey(FhirConnectFeatures.Link))
                {
                    var itemPointer = JsonPointerText.Append(JsonPointerText.Append(pointer, "manual"), i);
                    ReportKey(issues, reportedKeys, FhirConnectFeatures.Link, itemPointer, FhirConnectFeatures.Link, "linked mappings ('link') are not supported");
                }
            }
        }

        foreach (var nested in (string[])["followedBy", "reference"])
        {
            if (mapping[nested] is JsonObject container)
            {
                ScanMappings(container["mappings"], $"{JsonPointerText.Append(pointer, nested)}/mappings", issues, reportedKeys);
            }
        }
    }

    private static void ScanDosage(JsonObject obj, string pointer, IssueCollector issues)
    {
        if (obj["type"] is JsonValue type && type.GetValueKind() == JsonValueKind.String
            && string.Equals(type.GetValue<string>(), "DOSAGE", StringComparison.OrdinalIgnoreCase))
        {
            Report(issues, FhirConnectFeatures.TypeDosage, JsonPointerText.Append(pointer, "type"), "the DOSAGE mapping type is not supported");
        }
    }

    /// <summary>Finds every string value that uses the <c>$context</c> variable, anywhere in the document (iteratively, so depth cannot exhaust the stack).</summary>
    private static void ScanContextVariables(JsonObject root, IssueCollector issues)
    {
        var pending = new Stack<(JsonNode Node, PointerPath Path)>();
        pending.Push((root, PointerPath.Root));
        while (pending.TryPop(out var current))
        {
            switch (current.Node)
            {
                case JsonObject obj:
                    foreach (var (key, child) in obj)
                    {
                        if (child is not null)
                        {
                            pending.Push((child, current.Path.Property(key)));
                        }
                    }

                    break;
                case JsonArray array:
                    for (var i = 0; i < array.Count; i++)
                    {
                        if (array[i] is { } item)
                        {
                            pending.Push((item, current.Path.Item(i)));
                        }
                    }

                    break;
                case JsonValue value when value.GetValueKind() == JsonValueKind.String && UsesContextVariable(value.GetValue<string>()):
                    Report(issues, FhirConnectFeatures.Operational, current.Path.ToString(), "the $context variable (operational mappings) is not supported");
                    break;
            }
        }
    }

    private static bool UsesContextVariable(string text) =>
        text.StartsWith(ContextVariable, StringComparison.Ordinal)
        && (text.Length == ContextVariable.Length || !(char.IsLetterOrDigit(text[ContextVariable.Length]) || text[ContextVariable.Length] == '_'));

    private static void ReportKey(
        IssueCollector issues,
        HashSet<(string Pointer, string Key)> reportedKeys,
        string featureId,
        string parentPointer,
        string key,
        string message)
    {
        var pointer = JsonPointerText.Append(parentPointer, key);
        reportedKeys.Add((pointer, key));
        Report(issues, featureId, pointer, message);
    }

    private static void Report(IssueCollector issues, string featureId, string pointer, string message) =>
        issues.Fatal(FhirConnectIssueCodes.UnsupportedFeature, pointer, message, featureId);
}
