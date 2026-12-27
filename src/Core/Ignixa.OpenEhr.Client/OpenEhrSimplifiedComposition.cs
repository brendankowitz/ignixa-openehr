// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// A COMPOSITION in a simplified format (FLAT or STRUCTURED): an immutable snapshot of its UTF-8 JSON, sent byte for byte as
/// given and read back as the server sent it. The client checks only that it is one JSON object the server can parse; its
/// keys and values are the format's and the template's, and only the server judges them.
/// </summary>
/// <remarks>
/// The JSON is refused unless it is one well-formed JSON object in valid UTF-8, without comments or trailing commas, nested at
/// most 128 levels deep (the server's limit), whose strings and property names are all valid Unicode. Duplicate properties are
/// kept: the server refuses them, with a reason. The snapshot is a private copy, so the caller's text or buffer can change
/// afterwards without effect, and it is safe to share between threads.
/// </remarks>
public sealed class OpenEhrSimplifiedComposition
{
    private const string Refusal = "The JSON is not one well-formed JSON object in valid UTF-8, nested at most 128 levels deep.";

    private readonly byte[] _utf8;

    private OpenEhrSimplifiedComposition(OpenEhrSimplifiedFormat format, byte[] utf8)
    {
        Format = format;
        _utf8 = utf8;
    }

    /// <summary>The format the JSON is in, which decides the media type it is sent and asked for as.</summary>
    public OpenEhrSimplifiedFormat Format { get; }

    /// <summary>A snapshot of <paramref name="json"/>, encoded as UTF-8.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="format"/> is not a defined format.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="json"/> is not one JSON object as described above, or holds an unpaired surrogate. The message is fixed and
    /// never quotes the JSON, which can carry patient data.
    /// </exception>
    public static OpenEhrSimplifiedComposition FromJson(OpenEhrSimplifiedFormat format, string json)
    {
        RequireDefined(format);
        ArgumentNullException.ThrowIfNull(json);
        byte[] utf8;
        try
        {
            utf8 = Utf8Text.Strict.GetBytes(json);
        }
        catch (EncoderFallbackException)
        {
            throw new ArgumentException(Refusal, nameof(json));
        }

        return Checked(format, utf8, nameof(json));
    }

    /// <summary>A snapshot of <paramref name="utf8Json"/>, copied; a byte order mark is refused, as the server refuses it.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="format"/> is not a defined format.</exception>
    /// <exception cref="ArgumentException"><paramref name="utf8Json"/> is not one JSON object as described above. The message is fixed.</exception>
    public static OpenEhrSimplifiedComposition FromUtf8Json(OpenEhrSimplifiedFormat format, ReadOnlySpan<byte> utf8Json)
    {
        RequireDefined(format);
        return Checked(format, utf8Json.ToArray(), nameof(utf8Json));
    }

    /// <summary>The JSON text, exactly as given or as the server sent it.</summary>
    public string ToJsonString() => Encoding.UTF8.GetString(_utf8);

    /// <summary>The JSON as a new element detached from any document; each call returns its own.</summary>
    public JsonElement ToJsonElement() => JsonObjectBody.ParseDetached(_utf8);

    /// <summary>The media type of <paramref name="format"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="format"/> is not a defined format.</exception>
    internal static string MediaTypeOf(OpenEhrSimplifiedFormat format) => format switch
    {
        OpenEhrSimplifiedFormat.Flat => "application/openehr.wt.flat+json",
        OpenEhrSimplifiedFormat.Structured => "application/openehr.wt.structured+json",
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    /// <summary>A response body, which the client owns, read as a composition in <paramref name="format"/>.</summary>
    /// <exception cref="JsonException">The body is not one JSON object as described above.</exception>
    internal static OpenEhrSimplifiedComposition Read(OpenEhrSimplifiedFormat format, byte[] body)
    {
        JsonObjectBody.Validate(body);
        return new OpenEhrSimplifiedComposition(format, body);
    }

    /// <summary>The snapshot's bytes, for the client to send; never handed to callers.</summary>
    internal ReadOnlySpan<byte> Utf8Json => _utf8;

    private static void RequireDefined(OpenEhrSimplifiedFormat format) => _ = MediaTypeOf(format);

    private static OpenEhrSimplifiedComposition Checked(OpenEhrSimplifiedFormat format, byte[] utf8, string paramName)
    {
        try
        {
            JsonObjectBody.Validate(utf8);
        }
        catch (JsonException)
        {
            // The parser's message is dropped: it can quote the JSON.
            throw new ArgumentException(Refusal, paramName);
        }

        return new OpenEhrSimplifiedComposition(format, utf8);
    }
}
