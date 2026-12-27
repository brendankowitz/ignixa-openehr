// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using System.Text.Unicode;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// One JSON object in strict UTF-8, as the server writes and reads its simplified-format bodies and Web Templates: well-formed,
/// without comments or trailing commas, nested no deeper than the limit of its kind, every string and property name valid
/// Unicode. Duplicate properties are kept, as the server keeps them for the format to judge. Anything else throws
/// <see cref="JsonException"/> with a fixed message that never quotes the JSON.
/// </summary>
internal static class JsonObjectBody
{
    /// <summary>The server's nesting limit for a FLAT or STRUCTURED body (<c>ParsedSdtBody.MaxDepth</c>).</summary>
    public const int SimplifiedMaxDepth = 128;

    /// <summary>
    /// The deepest JSON the server writes a Web Template as (<c>WebTemplateJson.MaxJsonDepth</c>): two JSON levels for each of at
    /// most 256 tree levels, plus at most 8 for the template object and the deepest node's inputs. The default tree depth, 128,
    /// already takes about 264.
    /// </summary>
    public const int WebTemplateMaxDepth = (2 * 256) + 8;

    private static readonly JsonDocumentOptions SimplifiedOptions = OptionsFor(SimplifiedMaxDepth);

    private static readonly JsonDocumentOptions WebTemplateOptions = OptionsFor(WebTemplateMaxDepth);

    /// <summary>Checks a FLAT or STRUCTURED body.</summary>
    /// <exception cref="JsonException"><paramref name="utf8"/> is not one such object.</exception>
    public static void Validate(ReadOnlyMemory<byte> utf8)
    {
        using JsonDocument document = Parse(utf8, SimplifiedOptions);
    }

    /// <summary>A FLAT or STRUCTURED body, detached from any document, so it can be handed out and read without throwing.</summary>
    /// <exception cref="JsonException"><paramref name="utf8"/> is not one such object.</exception>
    public static JsonElement ParseDetached(ReadOnlyMemory<byte> utf8) => Detached(utf8, SimplifiedOptions);

    /// <summary>A Web Template, detached from any document, so it can be handed out and read without throwing.</summary>
    /// <exception cref="JsonException"><paramref name="utf8"/> is not one such object.</exception>
    public static JsonElement ParseWebTemplate(ReadOnlyMemory<byte> utf8) => Detached(utf8, WebTemplateOptions);

    private static JsonDocumentOptions OptionsFor(int maxDepth) => new()
    {
        MaxDepth = maxDepth,
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        AllowDuplicateProperties = true,
    };

    private static JsonElement Detached(ReadOnlyMemory<byte> utf8, JsonDocumentOptions options)
    {
        using JsonDocument document = Parse(utf8, options);
        return document.RootElement.Clone();
    }

    private static JsonDocument Parse(ReadOnlyMemory<byte> utf8, JsonDocumentOptions options)
    {
        // The parser does not check every byte of every string, so the whole text is checked first, as the server does.
        if (!Utf8.IsValid(utf8.Span))
        {
            throw new JsonException("The JSON is not valid UTF-8.");
        }

        JsonDocument document = JsonDocument.Parse(utf8, options);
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
