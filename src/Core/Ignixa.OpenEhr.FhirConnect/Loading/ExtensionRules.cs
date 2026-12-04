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
    /// <summary>The longest target selector (an appendTo, or an overwrite name) accepted, in characters.</summary>
    public const int MaxSelectorLength = 1024;

    private static readonly HashSet<string> AppendKeys = new(StringComparer.Ordinal) { "name", "extension", "appendTo", "followedBy" };

    /// <param name="root">The schema-valid extension document.</param>
    /// <param name="issues">Receives the issues.</param>
    /// <param name="maxSegments">The most dot-separated segments a target selector may have (<see cref="FhirConnectLoadOptions.MaxDepth"/>).</param>
    public static void Check(JsonObject root, IssueCollector issues, int maxSegments)
    {
        if (root["spec"] is JsonObject spec && !spec.ContainsKey("extends"))
        {
            issues.Fatal(FhirConnectIssueCodes.MissingKey, "/spec", "an extension must name the model it extends ('spec.extends')");
        }

        // The merge applies an extension's mappings, not its header, and an overwrite would already have dropped the
        // model's own mapping; a file-wide direction on an extension would therefore be silently lost.
        if (root["spec"] is JsonObject extensionSpec && extensionSpec.ContainsKey("unidirectional"))
        {
            issues.Fatal(
                FhirConnectIssueCodes.InvalidValue,
                "/spec/unidirectional",
                "spec.unidirectional is not supported on extensions in v0.1; put unidirectional on the mappings");
        }

        // The effective spec is the extended model's; the spec defines no meaning for an extension's own archetype or
        // structure definition, so either key would be kept and silently ignored.
        foreach (var key in (string[])["openEhrConfig", "fhirConfig"])
        {
            if (root["spec"] is JsonObject configSpec && configSpec.ContainsKey(key))
            {
                issues.Fatal(
                    FhirConnectIssueCodes.InvalidValue,
                    JsonPointerText.Append("/spec", key),
                    $"spec.{key} is not supported on extensions in v0.1; the extended model's spec applies");
            }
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
                CheckMapping(mapping, JsonPointerText.Append("/mappings", i), issues, maxSegments);
            }
        }
    }

    private static void CheckMapping(JsonObject mapping, string pointer, IssueCollector issues, int maxSegments)
    {
        var name = MessageText.Excerpt(Text(mapping, "name") ?? string.Empty);
        if (!mapping.ContainsKey("extension"))
        {
            issues.Fatal(FhirConnectIssueCodes.ExtensionMerge, pointer, $"extension mapping '{name}' must declare 'extension' (add, append or overwrite)");
            return;
        }

        var method = Text(mapping, "extension");
        if (method is "append" or "overwrite")
        {
            CheckSelector(mapping, pointer, method == "append" ? "appendTo" : "name", issues, maxSegments);
        }

        if (method != "append")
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

    /// <summary>
    /// Caps a target selector before it is ever looked up: the lookup tries the selector at each dot, so its work grows
    /// with length times segments. Both are bounded here (a path deeper than MaxDepth could match nothing anyway).
    /// </summary>
    private static void CheckSelector(JsonObject mapping, string pointer, string key, IssueCollector issues, int maxSegments)
    {
        if (Text(mapping, key) is not { } selector)
        {
            return;
        }

        var keyPointer = JsonPointerText.Append(pointer, key);
        var segments = selector.AsSpan().Count('.') + 1;
        if (selector.Length > MaxSelectorLength)
        {
            issues.Fatal(FhirConnectIssueCodes.InvalidValue, keyPointer, $"the target selector '{MessageText.Excerpt(selector)}' is {selector.Length} characters, over the limit of {MaxSelectorLength}");
        }
        else if (segments > maxSegments)
        {
            issues.Fatal(
                FhirConnectIssueCodes.InvalidValue,
                keyPointer,
                $"the target selector '{MessageText.Excerpt(selector)}' has {segments} dot-separated segments, over the MaxDepth limit of {maxSegments}");
        }
    }

    private static string? Text(JsonObject obj, string key) =>
        obj[key] is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
}
