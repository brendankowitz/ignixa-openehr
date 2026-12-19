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
/// <c>+xml</c>). Any other or missing media type, and any body its decoder refuses, throws <see cref="JsonException"/> or
/// <see cref="System.Xml.XmlException"/> with a fixed message, which the client reports as an unreadable body.
/// </summary>
internal static class ResponseBody
{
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

    private static bool IsJsonMediaType(string? mediaType)
        => mediaType is not null
            && (mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
                || mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase));

    private static JsonException UnsupportedMediaType() => new("The body's media type is not one this response can be read from.");
}
