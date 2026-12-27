// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace Ignixa.OpenEhr.Application.Sdt;

/// <summary>
/// An <see cref="SdtBody"/> parsed once into a DOM that every attempt of the command decodes, so a retry reads the very
/// input the first attempt read. The size is checked before parsing (<see cref="MaxBytes"/>, rechecked here although the
/// transport bounds the body), then the UTF-8 of the whole body, and the parser's depth is <see cref="MaxDepth"/>;
/// duplicate properties are kept for the format to refuse. Owns its DOM: dispose it once the command has returned.
/// </summary>
internal sealed class ParsedSdtBody : IDisposable
{
    /// <summary>The most UTF-8 bytes of simplified-format input one command decodes, across its payloads.</summary>
    public const long MaxBytes = 64L * 1024 * 1024;

    /// <summary>The deepest nesting of a body's JSON.</summary>
    public const int MaxDepth = 128;

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        MaxDepth = MaxDepth,
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        AllowDuplicateProperties = true,
    };

    private readonly JsonDocument _document;

    private ParsedSdtBody(SdtBody body, JsonDocument document)
    {
        Body = body;
        _document = document;
    }

    /// <summary>Gets the body as given.</summary>
    public SdtBody Body { get; }

    /// <summary>Gets the root of the parsed body; valid until the body is disposed.</summary>
    public JsonElement Root => _document.RootElement;

    /// <summary>
    /// Parses <paramref name="body"/>, or returns <see cref="OpenEhrProblem.Invalid"/> with
    /// <see cref="SdtRefusals.MalformedBody"/> when it is larger than <see cref="MaxBytes"/>, nested deeper than
    /// <see cref="MaxDepth"/>, or not one well-formed JSON value in UTF-8. The parser's reason, which can quote the body,
    /// is not reported.
    /// </summary>
    public static OpenEhrResult<ParsedSdtBody> Parse(SdtBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        // The parser does not check the UTF-8 of property names and strings, and the formats would refuse a malformed
        // one as content (422): the body is malformed JSON text, so it is checked whole, once, before it is parsed.
        if (body.Length > MaxBytes || !body.IsValidUtf8())
        {
            return new OpenEhrProblem.Invalid([SdtRefusals.MalformedBody]);
        }

        try
        {
            return new ParsedSdtBody(body, body.Parse(ParseOptions));
        }
        catch (JsonException)
        {
            return new OpenEhrProblem.Invalid([SdtRefusals.MalformedBody]);
        }
    }

    public void Dispose() => _document.Dispose();
}
