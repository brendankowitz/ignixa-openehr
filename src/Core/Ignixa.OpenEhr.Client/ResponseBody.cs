// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net.Http.Headers;
using System.Text.Json;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// Decodes a success body by the media type the server labelled it with, never by what the client asked for: JSON
/// (<c>application/json</c> or <c>+json</c>) or, for RM objects, canonical XML (<c>application/xml</c>, <c>text/xml</c> or
/// <c>+xml</c>). The simplified formats and the Web Template are read only from their own media type. Any other or missing
/// media type, and any body its decoder refuses, throws <see cref="JsonException"/> or
/// <see cref="System.Xml.XmlException"/> with a fixed message, which the client reports as an unreadable body.
/// </summary>
internal static class ResponseBody
{
    public const string WebTemplateMediaType = "application/openehr.wt+json";

    /// <summary>An RM object in canonical JSON or canonical XML, in either XML namespace.</summary>
    /// <param name="maxDocumentSize">
    /// The XML reader's size budget, in decoded characters: the client's body limit in bytes. It is a backstop the byte limit
    /// already enforces: the body was refused as too large before it got here, and no decoding of that many bytes yields more
    /// characters, so this budget is never the one that trips. DTDs are refused and nothing is resolved (<see cref="OpenEhrXml"/>).
    /// </param>
    public static T ReadRm<T>(byte[] body, MediaTypeHeaderValue? contentType, long maxDocumentSize)
        where T : class
    {
        string? mediaType = contentType?.MediaType;
        if (IsJsonMediaType(mediaType))
        {
            return OpenEhrJson.Deserialize<T>(body);
        }

        if (XmlText.IsXmlMediaType(mediaType))
        {
            return OpenEhrXml.Deserialize<T>(XmlText.Decode(body, contentType), new OpenEhrXmlReaderOptions { MaxDocumentSize = maxDocumentSize });
        }

        throw UnsupportedMediaType();
    }

    /// <summary>A REST API shape that only exists as JSON, read by <paramref name="parse"/>.</summary>
    public static T ReadJson<T>(byte[] body, MediaTypeHeaderValue? contentType, Func<byte[], T> parse)
        => IsJsonMediaType(contentType?.MediaType) ? parse(body) : throw UnsupportedMediaType();

    /// <summary>
    /// The string value of <paramref name="name"/> when the body is JSON and an object that has one, as answered to
    /// <c>Prefer: return=identifier</c>; otherwise null.
    /// </summary>
    public static string? TryReadIdentifier(byte[] body, MediaTypeHeaderValue? contentType, string name)
        => IsJsonMediaType(contentType?.MediaType) ? RestJson.TryReadIdentifier(body, name) : null;

    /// <summary>
    /// The identifier a write answers with under <c>Prefer: return=identifier</c>: a <c>{"uid": "..."}</c> object, only from exactly
    /// <c>application/json</c> (parameters aside). A <c>+json</c> type is some other representation, so a <c>uid</c> inside it is
    /// not an identifier.
    /// </summary>
    public static string ReadIdentifier(byte[] body, MediaTypeHeaderValue? contentType, string name)
        => IsMediaType(contentType, "application/json") && RestJson.TryReadIdentifier(body, name) is { } identifier
            ? identifier
            : throw UnsupportedMediaType();

    /// <summary>
    /// A COMPOSITION in <paramref name="format"/>, only from that format's own media type: a FLAT body is never read as
    /// STRUCTURED, nor canonical JSON as either, though all are JSON.
    /// </summary>
    public static OpenEhrSimplifiedComposition ReadSimplified(byte[] body, MediaTypeHeaderValue? contentType, OpenEhrSimplifiedFormat format)
        => IsMediaType(contentType, OpenEhrSimplifiedComposition.MediaTypeOf(format))
            ? OpenEhrSimplifiedComposition.Read(format, body)
            : throw UnsupportedMediaType();

    /// <summary>A Web Template, only from <c>application/openehr.wt+json</c>, as a detached JSON object.</summary>
    public static JsonElement ReadWebTemplate(byte[] body, MediaTypeHeaderValue? contentType)
        => IsMediaType(contentType, WebTemplateMediaType) ? JsonObjectBody.ParseWebTemplate(body) : throw UnsupportedMediaType();

    /// <summary>Whether <paramref name="contentType"/> names exactly <paramref name="mediaType"/>, parameters aside.</summary>
    public static bool IsMediaType(MediaTypeHeaderValue? contentType, string mediaType)
        => string.Equals(contentType?.MediaType, mediaType, StringComparison.OrdinalIgnoreCase);

    private static bool IsJsonMediaType(string? mediaType)
        => mediaType is not null
            && (mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
                || mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase));

    private static JsonException UnsupportedMediaType() => new("The body's media type is not one this response can be read from.");
}
