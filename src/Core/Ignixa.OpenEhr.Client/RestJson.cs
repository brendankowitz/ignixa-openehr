// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// Readers for the REST API's own (non-RM) JSON shapes. A body that breaks the shape throws <see cref="JsonException"/>,
/// which the client reports as an invalid response.
/// </summary>
internal static class RestJson
{
    public static JsonElement Object(JsonElement element, string what)
        => element.ValueKind == JsonValueKind.Object ? element : throw new JsonException($"Expected {what} to be a JSON object.");

    public static JsonElement Array(JsonElement element, string what)
        => element.ValueKind == JsonValueKind.Array ? element : throw new JsonException($"Expected {what} to be a JSON array.");

    public static string RequiredString(JsonElement obj, string name)
        => OptionalString(obj, name) ?? throw new JsonException($"Required property '{name}' is missing.");

    public static string? OptionalString(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : throw new JsonException($"Property '{name}' must be a string.");
    }

    /// <summary>The string value of <paramref name="name"/> when <paramref name="utf8Json"/> is a JSON object that has one; otherwise null.</summary>
    public static string? TryReadIdentifier(byte[] utf8Json, string name)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(utf8Json);
            JsonElement root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
