// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Typed access to the JSON tree for the typed mapper. Every accessor reports a fatal issue for a
/// missing required key or a value of the wrong JSON type and returns null (or an empty list), so the
/// mapper never throws on untrusted shapes. Absent keys and YAML nulls are both "absent".
/// </summary>
internal sealed class JsonFieldReader(IssueCollector issues)
{
    public string? String(JsonObject obj, string pointer, string key, bool required = false)
    {
        var node = Child(obj, pointer, key, required);
        if (node is null)
        {
            return null;
        }

        if (node is JsonValue value && value.GetValueKind() == JsonValueKind.String)
        {
            return value.GetValue<string>();
        }

        issues.Fatal(FhirConnectIssueCodes.InvalidValue, JsonPointerText.Append(pointer, key), $"'{key}' must be a string");
        return null;
    }

    /// <summary>Reads a string, number or boolean as its text (253 becomes "253", 1.10 stays "1.10").</summary>
    public string? ScalarText(JsonObject obj, string pointer, string key, bool required = false)
    {
        var node = Child(obj, pointer, key, required);
        if (node is null)
        {
            return null;
        }

        var text = TextOf(node);
        if (text is null)
        {
            issues.Fatal(FhirConnectIssueCodes.InvalidValue, JsonPointerText.Append(pointer, key), $"'{key}' must be a scalar");
        }

        return text;
    }

    public bool? Boolean(JsonObject obj, string pointer, string key)
    {
        var node = Child(obj, pointer, key, required: false);
        if (node is null)
        {
            return null;
        }

        if (node is JsonValue value && value.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
        {
            return value.GetValue<bool>();
        }

        issues.Fatal(FhirConnectIssueCodes.InvalidValue, JsonPointerText.Append(pointer, key), $"'{key}' must be true or false");
        return null;
    }

    public JsonObject? Object(JsonObject obj, string pointer, string key, bool required = false)
    {
        var node = Child(obj, pointer, key, required);
        if (node is null or JsonObject)
        {
            return (JsonObject?)node;
        }

        issues.Fatal(FhirConnectIssueCodes.InvalidValue, JsonPointerText.Append(pointer, key), $"'{key}' must be a mapping");
        return null;
    }

    public JsonArray? Array(JsonObject obj, string pointer, string key, bool required = false)
    {
        var node = Child(obj, pointer, key, required);
        if (node is null or JsonArray)
        {
            return (JsonArray?)node;
        }

        issues.Fatal(FhirConnectIssueCodes.InvalidValue, JsonPointerText.Append(pointer, key), $"'{key}' must be a list");
        return null;
    }

    /// <summary>Reads a list of strings; non-string items are reported and skipped.</summary>
    public IReadOnlyList<string> StringList(JsonObject obj, string pointer, string key) =>
        Items(obj, pointer, key, node => node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null, "a string");

    /// <summary>Reads a list of scalars as their text; non-scalar items are reported and skipped.</summary>
    public IReadOnlyList<string> ScalarTextList(JsonObject obj, string pointer, string key) =>
        Items(obj, pointer, key, TextOf, "a scalar");

    /// <summary>Reports every key of <paramref name="obj"/> outside <paramref name="allowed"/>, except <paramref name="tolerated"/> (reported elsewhere).</summary>
    public void RejectUnknownKeys(JsonObject obj, string pointer, IReadOnlySet<string> allowed, string? tolerated = null)
    {
        foreach (var (key, _) in obj)
        {
            if (!allowed.Contains(key) && key != tolerated)
            {
                issues.Fatal(FhirConnectIssueCodes.UnknownKey, JsonPointerText.Append(pointer, key), $"unknown key '{MessageText.Excerpt(key)}'");
            }
        }
    }

    private static string? TextOf(JsonNode? node) =>
        node is JsonValue value
            ? value.GetValueKind() switch
            {
                JsonValueKind.String => value.GetValue<string>(),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.ToJsonString(),
                _ => null,
            }
            : null;

    private IReadOnlyList<string> Items(JsonObject obj, string pointer, string key, Func<JsonNode?, string?> convert, string expected)
    {
        var array = Array(obj, pointer, key);
        if (array is null)
        {
            return [];
        }

        var items = new List<string>(array.Count);
        for (var i = 0; i < array.Count; i++)
        {
            if (convert(array[i]) is { } item)
            {
                items.Add(item);
            }
            else
            {
                issues.Fatal(FhirConnectIssueCodes.InvalidValue, JsonPointerText.Append(JsonPointerText.Append(pointer, key), i), $"each item of '{key}' must be {expected}");
            }
        }

        return items;
    }

    private JsonNode? Child(JsonObject obj, string pointer, string key, bool required)
    {
        if (obj.TryGetPropertyValue(key, out var node) && node is not null)
        {
            return node;
        }

        if (required)
        {
            issues.Fatal(FhirConnectIssueCodes.MissingKey, pointer, $"missing required key '{key}'");
        }

        return null;
    }
}
