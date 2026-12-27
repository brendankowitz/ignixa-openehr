// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using System.Text.Unicode;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// One JSON object in strict UTF-8, as the server reads a simplified-format body: well-formed, without comments or trailing
/// commas, nested at most <see cref="MaxDepth"/> levels, every string and property name valid Unicode. Duplicate properties
/// are kept, as the server keeps them for the format to judge. Anything else throws <see cref="JsonException"/> with a
/// fixed message that never quotes the JSON.
/// </summary>
internal static class JsonObjectBody
{
    /// <summary>The server's nesting limit for a simplified-format body.</summary>
    public const int MaxDepth = 128;

    private static readonly JsonDocumentOptions Options = new()
    {
        MaxDepth = MaxDepth,
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        AllowDuplicateProperties = true,
    };

    /// <exception cref="JsonException"><paramref name="utf8"/> is not one such object.</exception>
    public static void Validate(ReadOnlyMemory<byte> utf8)
    {
        using JsonDocument document = Parse(utf8);
    }

    /// <summary>The object, detached from any document, so it can be handed out and read without throwing.</summary>
    /// <exception cref="JsonException"><paramref name="utf8"/> is not one such object.</exception>
    public static JsonElement ParseDetached(ReadOnlyMemory<byte> utf8)
    {
        using JsonDocument document = Parse(utf8);
        return document.RootElement.Clone();
    }

    private static JsonDocument Parse(ReadOnlyMemory<byte> utf8)
    {
        // The parser does not check every byte of every string, so the whole text is checked first, as the server does.
        if (!Utf8.IsValid(utf8.Span))
        {
            throw new JsonException("The JSON is not valid UTF-8.");
        }

        JsonDocument document = JsonDocument.Parse(utf8, Options);
        try
        {
            RestJson.Object(document.RootElement, "the body");

            // Escapes can still decode to an unpaired surrogate, which a reader of the element would otherwise meet later.
            RestJson.RequireValidStrings(document.RootElement);
            return document;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }
}
