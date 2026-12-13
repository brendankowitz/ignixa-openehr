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
/// fail other checks. It visits only the known mapping structure, so its pointers are built from short,
/// fixed keys and indexes.
/// </summary>
internal static class FeatureScanner
{
    private const string ContextVariable = "$context";
    private const string ContextMessage = "the $context variable (operational mappings) is not supported";

    private static readonly string[] WithExpressionKeys = ["fhir", "openehr", "value"];
    private static readonly string[] ConditionExpressionKeys = ["targetRoot", "targetAttribute", "targetAttributes", "criteria", "criterias"];
    private static readonly string[] ConditionKeys = ["fhirCondition", "openehrCondition"];
    private static readonly string[] WithValueExclusiveKeys = ["reference", "slotArchetype", "slotContext", "manual"];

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

        // The spec marks an operational model by what is missing: a type: model whose spec has no openEhrConfig.
        if (IsModel(root) && root["spec"] is JsonObject modelSpec && !modelSpec.ContainsKey("openEhrConfig"))
        {
            Report(issues, FhirConnectFeatures.Operational, "/spec", "a model without spec.openEhrConfig is an operational mapping, which is not supported");
        }

        ScanPreprocessor(root["preprocessor"] as JsonObject, issues);
        ScanMappings(root["mappings"], "/mappings", issues, reportedKeys);
        return reportedKeys;
    }

    private static bool IsModel(JsonObject root) =>
        root["type"] is JsonValue type && type.GetValueKind() == JsonValueKind.String && type.GetValue<string>() == "model";

    private static void ScanPreprocessor(JsonObject? preprocessor, IssueCollector issues)
    {
        if (preprocessor is null)
        {
            return;
        }

        ScanConditions(preprocessor, "/preprocessor", issues);
        if (preprocessor["hierarchy"] is not JsonObject hierarchy)
        {
            return;
        }

        if (hierarchy["with"] is JsonObject with)
        {
            ScanExpressions(with, "/preprocessor/hierarchy/with", WithExpressionKeys, issues);
        }

        if (hierarchy["split"] is JsonObject split)
        {
            foreach (var side in (string[])["fhir", "openehr"])
            {
                if (split[side] is JsonObject sideObject)
                {
                    ScanExpressions(sideObject, $"/preprocessor/hierarchy/split/{side}", ["path", "unique"], issues);
                }
            }
        }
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
            var withPointer = JsonPointerText.Append(pointer, "with");
            ScanDosage(with, withPointer, issues);
            ScanExpressions(with, withPointer, WithExpressionKeys, issues);
            ScanWithValueCombination(mapping, with, withPointer, issues);
        }

        ScanConditions(mapping, pointer, issues);
        if (mapping["manual"] is JsonArray manual)
        {
            ScanManual(manual, JsonPointerText.Append(pointer, "manual"), issues, reportedKeys);
        }

        foreach (var nested in (string[])["followedBy", "reference"])
        {
            if (mapping[nested] is JsonObject container)
            {
                ScanMappings(container["mappings"], $"{JsonPointerText.Append(pointer, nested)}/mappings", issues, reportedKeys);
            }
        }
    }

    private static void ScanManual(JsonArray manual, string pointer, IssueCollector issues, HashSet<(string Pointer, string Key)> reportedKeys)
    {
        for (var i = 0; i < manual.Count; i++)
        {
            if (manual[i] is not JsonObject item)
            {
                continue;
            }

            var itemPointer = JsonPointerText.Append(pointer, i);
            if (item.ContainsKey(FhirConnectFeatures.Link))
            {
                ReportKey(issues, reportedKeys, FhirConnectFeatures.Link, itemPointer, FhirConnectFeatures.Link, "linked mappings ('link') are not supported");
            }

            ScanExpressions(item, itemPointer, ["value"], issues);
            ScanConditions(item, itemPointer, issues);
            foreach (var side in (string[])["fhir", "openehr"])
            {
                var sidePointer = JsonPointerText.Append(itemPointer, side);
                switch (item[side])
                {
                    case JsonObject entry:
                        ScanExpressions(entry, sidePointer, ["path", "value"], issues);
                        break;
                    case JsonArray entries:
                        for (var e = 0; e < entries.Count; e++)
                        {
                            if (entries[e] is JsonObject listed)
                            {
                                ScanExpressions(listed, JsonPointerText.Append(sidePointer, e), ["path", "value"], issues);
                            }
                        }

                        break;
                }
            }
        }
    }

    private static void ScanConditions(JsonObject owner, string pointer, IssueCollector issues)
    {
        foreach (var key in ConditionKeys)
        {
            if (owner[key] is JsonObject condition)
            {
                ScanExpressions(condition, JsonPointerText.Append(pointer, key), ConditionExpressionKeys, issues);
            }
        }
    }

    /// <summary>
    /// Reports a <c>with.value</c> on a mapping that also has a reference, a slot or manual items: those write the mapping's
    /// target themselves, so the engine would discard the constant. Reported once, at <c>with/value</c>, naming each key.
    /// </summary>
    private static void ScanWithValueCombination(JsonObject mapping, JsonObject with, string withPointer, IssueCollector issues)
    {
        if (!with.ContainsKey("value"))
        {
            return;
        }

        var keys = WithValueExclusiveKeys.Where(mapping.ContainsKey).ToList();
        if (keys.Count > 0)
        {
            Report(
                issues,
                FhirConnectFeatures.WithValueCombination,
                JsonPointerText.Append(withPointer, "value"),
                $"with.value together with {string.Join(", ", keys.Select(key => $"'{key}'"))} is not supported: the constant would be discarded");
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

    /// <summary>Reports the <c>$context</c> variable in the given path or expression fields (a string, or each string of a list).</summary>
    private static void ScanExpressions(JsonObject obj, string pointer, string[] keys, IssueCollector issues)
    {
        foreach (var key in keys)
        {
            var keyPointer = JsonPointerText.Append(pointer, key);
            switch (obj[key])
            {
                case JsonValue value when UsesContextVariable(value):
                    Report(issues, FhirConnectFeatures.Operational, keyPointer, ContextMessage);
                    break;
                case JsonArray items:
                    for (var i = 0; i < items.Count; i++)
                    {
                        if (items[i] is JsonValue item && UsesContextVariable(item))
                        {
                            Report(issues, FhirConnectFeatures.Operational, JsonPointerText.Append(keyPointer, i), ContextMessage);
                        }
                    }

                    break;
            }
        }
    }

    /// <summary>True for any path or expression value that starts with <c>$context</c> (ordinal prefix rule).</summary>
    private static bool UsesContextVariable(JsonValue value) =>
        value.GetValueKind() == JsonValueKind.String && value.GetValue<string>().StartsWith(ContextVariable, StringComparison.Ordinal);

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
