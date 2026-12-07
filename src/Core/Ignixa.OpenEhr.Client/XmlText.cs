// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Xml;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// Template XML at the client's boundary. A response body must be nonempty, labelled with an XML media type and a
/// well-formed document without a DTD. It is decoded by its byte order mark, else the declared charset, else strict UTF-8
/// (RFC 7303); the XML declaration's <c>encoding</c> is not consulted. Bytes the encoding cannot decode are rejected rather
/// than replaced. Failures throw <see cref="JsonException"/> with a fixed message, which the client reports as an
/// unreadable body; parser text is never kept, since it quotes the document.
/// </summary>
internal static class XmlText
{
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static string Read(byte[] body, MediaTypeHeaderValue? contentType)
    {
        if (body.Length == 0 || !IsXml(contentType?.MediaType))
        {
            throw new JsonException("Expected a nonempty XML body.");
        }

        (Encoding? marked, int preambleLength) = ByteOrderMark(body);
        Encoding encoding = marked ?? Declared(contentType!.CharSet) ?? StrictUtf8;
        string text;
        try
        {
            text = encoding.GetString(body, preambleLength, body.Length - preambleLength);
        }
        catch (DecoderFallbackException)
        {
            throw new JsonException("The XML body is not valid in its character encoding.");
        }

        return IsWellFormedDocument(text) ? text : throw new JsonException("The XML body is not a well-formed document without a DTD.");
    }

    /// <summary>
    /// Whether <paramref name="xml"/> is exactly one well-formed XML document. DTDs are prohibited and no resolver is set, so
    /// no entity is expanded and nothing outside the text is fetched. Whitespace-only text has no root element and fails.
    /// </summary>
    public static bool IsWellFormedDocument(string xml)
    {
        var settings = new XmlReaderSettings
        {
            ConformanceLevel = ConformanceLevel.Document,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        };
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            while (reader.Read())
            {
            }

            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static bool IsXml(string? mediaType)
        => mediaType is not null
            && (mediaType.Equals("application/xml", StringComparison.OrdinalIgnoreCase)
                || mediaType.Equals("text/xml", StringComparison.OrdinalIgnoreCase)
                || mediaType.EndsWith("+xml", StringComparison.OrdinalIgnoreCase));

    // UTF-32 LE must be checked before UTF-16 LE: its mark starts with the UTF-16 LE mark.
    private static (Encoding? Encoding, int PreambleLength) ByteOrderMark(byte[] body) => body switch
    {
        [0xFF, 0xFE, 0x00, 0x00, ..] => (new UTF32Encoding(bigEndian: false, byteOrderMark: false, throwOnInvalidCharacters: true), 4),
        [0x00, 0x00, 0xFE, 0xFF, ..] => (new UTF32Encoding(bigEndian: true, byteOrderMark: false, throwOnInvalidCharacters: true), 4),
        [0xFF, 0xFE, ..] => (new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true), 2),
        [0xFE, 0xFF, ..] => (new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true), 2),
        [0xEF, 0xBB, 0xBF, ..] => (StrictUtf8, 3),
        _ => (null, 0),
    };

    private static Encoding? Declared(string? charset)
    {
        if (string.IsNullOrWhiteSpace(charset))
        {
            return null;
        }

        try
        {
            return Encoding.GetEncoding(charset.Trim('"'), EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
        catch (ArgumentException)
        {
            throw new JsonException("The XML body declares a charset this runtime does not support.");
        }
    }
}
