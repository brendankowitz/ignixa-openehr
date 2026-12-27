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

    public static JsonElement Property(JsonElement obj, string name)
        => obj.TryGetProperty(name, out JsonElement value) ? value : throw new JsonException($"Required property '{name}' is missing.");

    public static string RequiredString(JsonElement obj, string name)
        => OptionalString(obj, name) ?? throw new JsonException($"Required property '{name}' is missing.");

    public static string? OptionalString(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? StringValue(value) : throw new JsonException($"Property '{name}' must be a string.");
    }

    /// <summary>
    /// A required string property holding an RFC 3339 date-time. The offset is required (<c>Z</c> or <c>±hh:mm</c>): the parser
    /// would otherwise fill in the machine's own offset, and the instant would depend on where the client runs.
    /// </summary>
    public static DateTimeOffset RequiredDateTimeOffset(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
        {
            throw new JsonException($"Required property '{name}' is missing or not a string.");
        }

        // Check the string is valid Unicode first, so the date parser never meets a lone surrogate.
        string text = StringValue(value);
        return HasExplicitOffset(text) && value.TryGetDateTimeOffset(out DateTimeOffset time)
            ? time
            : throw new JsonException($"Property '{name}' must be a date-time with an offset.");
    }

    // The parser has already limited the rest of the text to a valid date-time, so only the tail needs looking at.
    private static bool HasExplicitOffset(string text)
        => text.EndsWith('Z') || text.EndsWith('z') || (text.Length >= 6 && (text[^6] is '+' or '-') && text[^3] == ':');

    /// <summary>
    /// The value of a JSON string token. The reader accepts escapes that decode to invalid Unicode (an unpaired surrogate),
    /// and <see cref="JsonElement.GetString"/> then throws <see cref="InvalidOperationException"/>; this reports it as the
    /// malformed body it is. The message is fixed so no server text reaches diagnostics.
    /// </summary>
    public static string StringValue(JsonElement value)
    {
        try
        {
            return value.GetString()!;
        }
        catch (InvalidOperationException)
        {
            throw InvalidUnicode();
        }
    }

    /// <summary>
    /// Decodes every string and property name in <paramref name="element"/>, so elements handed to callers cannot throw on read.
    /// The walk keeps its own stack rather than recursing, so it is safe at any depth the parser allowed.
    /// </summary>
    /// <exception cref="JsonException">A string or property name is not valid Unicode.</exception>
    public static void RequireValidStrings(JsonElement element)
    {
        var pending = new Stack<JsonElement>();
        pending.Push(element);
        while (pending.TryPop(out JsonElement current))
        {
            switch (current.ValueKind)
            {
                case JsonValueKind.String:
                    StringValue(current);
                    break;
                case JsonValueKind.Array:
                    foreach (JsonElement item in current.EnumerateArray())
                    {
                        pending.Push(item);
                    }

                    break;
                case JsonValueKind.Object:
                    foreach (JsonProperty property in current.EnumerateObject())
                    {
                        PropertyName(property);
                        pending.Push(property.Value);
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// The string value of <paramref name="name"/> when <paramref name="utf8Json"/> is a JSON object that has one; otherwise null.
    /// A body that is not JSON has no identifier, but an identifier that is present and not valid Unicode throws <see cref="JsonException"/>.
    /// </summary>
    public static string? TryReadIdentifier(byte[] utf8Json, string name)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8Json);
        }
        catch (JsonException)
        {
            return null;
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? StringValue(value)
                : null;
        }
    }

    private static string PropertyName(JsonProperty property)
    {
        try
        {
            return property.Name;
        }
        catch (InvalidOperationException)
        {
            throw InvalidUnicode();
        }
    }

    private static JsonException InvalidUnicode() => new("A JSON string is not valid Unicode.");
}
