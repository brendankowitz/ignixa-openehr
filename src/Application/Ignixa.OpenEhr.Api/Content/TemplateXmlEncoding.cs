// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Net.Http.Headers;

namespace Ignixa.OpenEhr.Api.Content;

/// <summary>
/// Turns OPT XML bytes into text on upload and text into bytes on read, so the XML declaration, the bytes and the
/// <c>charset</c> never contradict each other. Only the encodings .NET has built in are supported (UTF-8, UTF-16, UTF-32,
/// US-ASCII, ISO-8859-1 and their aliases); a stored text is kept exactly as uploaded, and the Application parses it as
/// text, ignoring the encoding its declaration names.
/// </summary>
/// <remarks>
/// <para>
/// <b>Decoding</b> (upload) picks the encoding from, in order: a byte order mark (UTF-8, UTF-16 and UTF-32 in either byte
/// order; the mark is not part of the text); the <c>charset</c> of the <c>Content-Type</c>; the encoding the XML
/// declaration names, read as ASCII (an encoding that could not have written that ASCII declaration, such as UTF-16
/// without a mark, is refused); otherwise UTF-8, the XML default. Bytes that are not valid in that encoding, and an unknown
/// or unsupported encoding, fail with a fixed message.
/// </para>
/// <para>
/// <b>Encoding</b> (read, and <c>return=representation</c> on upload) writes the text, without a leading U+FEFF, in the
/// encoding its XML declaration names, with that name as the <c>charset</c>; only the byte-order-neutral <c>UTF-16</c> and
/// <c>UTF-32</c> get a byte order mark, which XML requires of them. With no declaration, or none naming an encoding, it is
/// UTF-8. When the named encoding is unsupported or cannot encode the text (a character ISO-8859-1 lacks), the
/// declaration's encoding is rewritten to <c>UTF-8</c> and the text is served as UTF-8. A text that no encoding can
/// write (an unpaired surrogate, which upload never stores) throws <see cref="EncoderFallbackException"/>.
/// </para>
/// </remarks>
public static partial class TemplateXmlEncoding
{
    /// <summary>The message when the template's encoding is unknown or unsupported.</summary>
    public const string UnsupportedEncodingMessage =
        "The template's character encoding is not supported; send UTF-8, UTF-16, UTF-32, US-ASCII or ISO-8859-1.";

    /// <summary>The message when the template's bytes are not valid in its encoding.</summary>
    public const string InvalidBytesMessage = "The template's bytes are not valid in its character encoding.";

    private const char ByteOrderMark = '\uFEFF';
    private const string Utf8Name = "UTF-8";
    private const string Utf8Charset = "utf-8";

    // Longer than any sensible declaration (the XML 1.0 XMLDecl is a few dozen characters plus whitespace).
    private const int MaxDeclarationBytes = 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // UTF-32 LE before UTF-16 LE: its mark starts with the UTF-16 LE mark.
    private static readonly (byte[] Mark, Encoding Encoding)[] ByteOrderMarks =
    [
        ([0xFF, 0xFE, 0x00, 0x00], new UTF32Encoding(bigEndian: false, byteOrderMark: false, throwOnInvalidCharacters: true)),
        ([0x00, 0x00, 0xFE, 0xFF], new UTF32Encoding(bigEndian: true, byteOrderMark: false, throwOnInvalidCharacters: true)),
        ([0xEF, 0xBB, 0xBF], StrictUtf8),
        ([0xFF, 0xFE], new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true)),
        ([0xFE, 0xFF], new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true)),
    ];

    /// <summary>Decodes an uploaded OPT (see the remarks); on failure <paramref name="error"/> is a fixed message.</summary>
    public static bool TryDecode(
        ReadOnlySpan<byte> bytes,
        string? contentType,
        [NotNullWhen(true)] out string? text,
        [NotNullWhen(false)] out string? error)
    {
        text = null;
        Encoding? encoding = null;
        foreach ((byte[] mark, Encoding markEncoding) in ByteOrderMarks)
        {
            if (bytes.StartsWith(mark))
            {
                encoding = markEncoding;
                bytes = bytes[mark.Length..];
                break;
            }
        }

        if (encoding is null && !TryChooseEncoding(bytes, contentType, out encoding))
        {
            error = UnsupportedEncodingMessage;
            return false;
        }

        try
        {
            text = encoding.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            error = InvalidBytesMessage;
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>Encodes a stored OPT for a response (see the remarks).</summary>
    /// <exception cref="EncoderFallbackException">The text has an unpaired surrogate, so no encoding can write it.</exception>
    public static EncodedTemplate Encode(string optXml)
    {
        ArgumentNullException.ThrowIfNull(optXml);

        string text = optXml.Length > 0 && optXml[0] == ByteOrderMark ? optXml[1..] : optXml;
        Match declaration = Declaration().Match(text);
        if (!declaration.Groups["name"].Success)
        {
            return new EncodedTemplate(StrictUtf8.GetBytes(text), Utf8Charset);
        }

        Group name = declaration.Groups["name"];
        if (EncName().IsMatch(name.Value) && TryGetEncoding(name.Value, out Encoding? encoding))
        {
            try
            {
                byte[] preamble = IsByteOrderNeutral(name.Value) ? encoding.GetPreamble() : [];
                byte[] bytes = [.. preamble, .. encoding.GetBytes(text)];
                return new EncodedTemplate(bytes, name.Value);
            }
            catch (EncoderFallbackException)
            {
                // The declared encoding lacks a character of the text: rewritten to UTF-8 below. An unpaired surrogate
                // throws again there, since no encoding can write it.
            }
        }

        string rewritten = string.Concat(text.AsSpan(0, name.Index), Utf8Name, text.AsSpan(name.Index + name.Length));
        return new EncodedTemplate(StrictUtf8.GetBytes(rewritten), Utf8Charset);
    }

    // Without a byte order mark: the charset, else the declaration read as ASCII, else UTF-8.
    private static bool TryChooseEncoding(ReadOnlySpan<byte> bytes, string? contentType, [NotNullWhen(true)] out Encoding? encoding)
    {
        if (MediaTypeHeaderValue.TryParse(contentType, out MediaTypeHeaderValue? mediaType)
            && HeaderUtilities.RemoveQuotes(mediaType.Charset) is { Length: > 0 } charset)
        {
            return TryGetEncoding(charset.Value!, out encoding);
        }

        string head = Encoding.Latin1.GetString(bytes[..Math.Min(bytes.Length, MaxDeclarationBytes)]);
        Match declaration = Declaration().Match(head);
        if (!declaration.Groups["name"].Success)
        {
            encoding = StrictUtf8;
            return true;
        }

        string name = declaration.Groups["name"].Value;
        encoding = null;

        return EncName().IsMatch(name)
            && TryGetEncoding(name, out encoding)
            && WritesAsRead(encoding, declaration.Value, bytes[..declaration.Length]);
    }

    // Whether the encoding writes the declaration as the bytes that were read as ASCII-compatible text: false for an
    // encoding of another code unit size (UTF-16 or UTF-32 without a byte order mark) or one lacking a character there.
    private static bool WritesAsRead(Encoding encoding, string declaration, ReadOnlySpan<byte> bytes)
    {
        try
        {
            return encoding.GetBytes(declaration).AsSpan().SequenceEqual(bytes);
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    private static bool TryGetEncoding(string name, [NotNullWhen(true)] out Encoding? encoding)
    {
        try
        {
            encoding = Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            return true;
        }
        catch (ArgumentException)
        {
            // Unknown names, and names .NET recognises but no longer supports (UTF-7).
            encoding = null;
            return false;
        }
        catch (NotSupportedException)
        {
            encoding = null;
            return false;
        }
    }

    private static bool IsByteOrderNeutral(string name) =>
        name.Equals("UTF-16", StringComparison.OrdinalIgnoreCase) || name.Equals("UTF-32", StringComparison.OrdinalIgnoreCase);

    // XML 1.0 [23] XMLDecl up to its optional [80] EncodingDecl, at the start of the text; S is [ \t\r\n].
    [GeneratedRegex(
        @"\A<\?xml[ \t\r\n]+version[ \t\r\n]*=[ \t\r\n]*(?:""[^""]*""|'[^']*')(?:[ \t\r\n]+encoding[ \t\r\n]*=[ \t\r\n]*(?:""(?<name>[^""]*)""|'(?<name>[^']*)'))?",
        RegexOptions.CultureInvariant)]
    private static partial Regex Declaration();

    // XML 1.0 [81] EncName.
    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9._-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex EncName();
}
