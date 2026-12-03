// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Checks the shape an extension file needs for its methods to be applied by a context. These rules need no
/// other file, so a malformed extension is rejected once, as a file, rather than once per context using it.
/// Runs on the schema-valid JSON tree, so key presence (not just typed values) is what is checked.
/// </summary>
internal static class ExtensionRules
{
    private static readonly HashSet<string> AppendKeys = new(StringComparer.Ordinal) { "name", "extension", "appendTo", "followedBy" };

    public static void Check(JsonObject root, IssueCollector issues)
    {
        if (root["spec"] is JsonObject spec && !spec.ContainsKey("extends"))
        {
            issues.Fatal(FhirConnectIssueCodes.MissingKey, "/spec", "an extension must name the model it extends ('spec.extends')");
        }

        if (root.ContainsKey("preprocessor"))
        {
            issues.Fatal(FhirConnectIssueCodes.ExtensionMerge, "/preprocessor", "an extension cannot carry a preprocessor; the extended model's preprocessor applies");
        }

        if (root["mappings"] is not JsonArray mappings)
        {
            return;
        }

        for (var i = 0; i < mappings.Count; i++)
        {
            if (mappings[i] is JsonObject mapping)
            {
                CheckMapping(mapping, JsonPointerText.Append("/mappings", i), issues);
            }
        }
    }

    private static void CheckMapping(JsonObject mapping, string pointer, IssueCollector issues)
    {
        var name = MessageText.Excerpt(Text(mapping, "name") ?? string.Empty);
        if (!mapping.ContainsKey("extension"))
        {
            issues.Fatal(FhirConnectIssueCodes.ExtensionMerge, pointer, $"extension mapping '{name}' must declare 'extension' (add, append or overwrite)");
            return;
        }

        if (Text(mapping, "extension") != "append")
        {
            if (mapping.ContainsKey("appendTo"))
            {
                issues.Fatal(FhirConnectIssueCodes.ExtensionMerge, JsonPointerText.Append(pointer, "appendTo"), $"'appendTo' on mapping '{name}' requires 'extension: append'");
            }

            return;
        }

        if (!mapping.ContainsKey("appendTo"))
        {
            issues.Fatal(FhirConnectIssueCodes.ExtensionMerge, pointer, $"append mapping '{name}' must name its target with 'appendTo'");
        }

        if (mapping["followedBy"] is not JsonObject followedBy || followedBy["mappings"] is not JsonArray { Count: > 0 })
        {
            issues.Fatal(FhirConnectIssueCodes.ExtensionMerge, pointer, $"append mapping '{name}' must give the mappings to append in 'followedBy.mappings'");
        }

        foreach (var key in mapping.Select(property => property.Key).Where(key => !AppendKeys.Contains(key)))
        {
            issues.Fatal(
                FhirConnectIssueCodes.ExtensionMerge,
                JsonPointerText.Append(pointer, key),
                $"append mapping '{name}' may only have name, extension, appendTo and followedBy; use overwrite to change '{MessageText.Excerpt(key)}'");
        }
    }

    private static string? Text(JsonObject obj, string key) =>
        obj[key] is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
}
