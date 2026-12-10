// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// The syntax-based canonical form of an absolute URI (RFC 3986 §6.2.2, RFC 8141 §3.1, RFC 8089 §2), used only to
/// compare identities and never published. It folds what is case-insensitive or equivalent by syntax, and never
/// decodes a reserved octet such as <c>%2F</c> or <c>%5C</c> into structure.
/// </summary>
internal static class UriIdentity
{
    /// <summary>Whether <paramref name="text"/> starts with an RFC 3986 scheme, so it can only be an absolute reference.</summary>
    public static bool HasScheme(string text) => SchemeLength(text) > 0;

    /// <summary>
    /// Returns <paramref name="text"/> with a lower-case scheme, unreserved escapes decoded and other escapes in upper
    /// case, a lower-case URN namespace or host (an IPv6 literal in its RFC 5952 form) and dot segments removed.
    /// <c>file:/path</c> and <c>file://localhost/path</c> become <c>file:///path</c>. HTTP(S) keeps the System.Uri
    /// form, which also removes a default port. Text without a scheme is returned unchanged.
    /// </summary>
    public static string Canonical(string text)
    {
        var length = SchemeLength(text);
        if (length == 0)
        {
            return text;
        }

        var scheme = AsciiLower(text[..length]);
        if (scheme is "http" or "https" && Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            // System.Uri keeps the hex case of the escapes it does not decode.
            return WithCanonicalEscapes(uri.AbsoluteUri);
        }

        var rest = WithCanonicalEscapes(text.AsSpan(length + 1));
        if (scheme == "urn")
        {
            var nid = rest.IndexOf(':', StringComparison.Ordinal);
            return "urn:" + (nid > 0 ? AsciiLower(rest[..nid]) + rest[nid..] : AsciiLower(rest));
        }

        if (scheme == "file" && rest.StartsWith('/') && !rest.StartsWith("//", StringComparison.Ordinal))
        {
            rest = "//" + rest;
        }

        var end = rest.IndexOfAny(['?', '#']);
        var hierarchy = end < 0 ? rest : rest[..end];
        var tail = end < 0 ? string.Empty : rest[end..];
        var authority = string.Empty;
        if (hierarchy.StartsWith("//", StringComparison.Ordinal))
        {
            var slash = hierarchy.IndexOf('/', 2);
            var raw = slash < 0 ? hierarchy[2..] : hierarchy[2..slash];
            authority = "//" + CanonicalAuthority(raw, scheme == "file");
            hierarchy = slash < 0 ? string.Empty : hierarchy[slash..];
        }

        return scheme + ":" + authority + (hierarchy.StartsWith('/') ? WithoutDotSegments(hierarchy) : hierarchy) + tail;
    }

    // RFC 3986 §3.1: ALPHA *( ALPHA / DIGIT / "+" / "-" / "." ) ":". Returns the scheme length, or 0.
    private static int SchemeLength(string text)
    {
        if (text.Length == 0 || !char.IsAsciiLetter(text[0]))
        {
            return 0;
        }

        for (var i = 1; i < text.Length; i++)
        {
            var c = text[i];
            if (c == ':')
            {
                return i;
            }

            if (!char.IsAsciiLetterOrDigit(c) && c is not ('+' or '-' or '.'))
            {
                return 0;
            }
        }

        return 0;
    }

    /// <summary>RFC 3986 §6.2.2.1-2: returns <paramref name="text"/> with unreserved escapes decoded and other escapes in upper case.</summary>
    public static string WithCanonicalEscapes(ReadOnlySpan<char> text)
    {
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '%' && i + 2 < text.Length
                && byte.TryParse(text.Slice(i + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var octet))
            {
                var c = (char)octet;
                if (char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~')
                {
                    result.Append(c);
                }
                else
                {
                    result.Append('%').Append(octet.ToString("X2", CultureInfo.InvariantCulture));
                }

                i += 2;
            }
            else
            {
                result.Append(text[i]);
            }
        }

        return result.ToString();
    }

    // Userinfo is case-sensitive; the host is not, and an empty port is no port. A file "localhost" is the empty host.
    private static string CanonicalAuthority(string authority, bool file)
    {
        var at = authority.LastIndexOf('@');
        var userinfo = authority[..(at + 1)];
        var hostAndPort = authority[(at + 1)..];
        string host, port;
        var close = hostAndPort.IndexOf(']', StringComparison.Ordinal);
        if (hostAndPort.StartsWith('[') && close > 0)
        {
            host = IPAddress.TryParse(hostAndPort.AsSpan(1, close - 1), out var address) && address.AddressFamily == AddressFamily.InterNetworkV6
                ? "[" + address + "]" : AsciiLower(hostAndPort[..(close + 1)]);
            port = hostAndPort[(close + 1)..];
        }
        else
        {
            var colon = hostAndPort.LastIndexOf(':');
            host = AsciiLower(colon < 0 ? hostAndPort : hostAndPort[..colon]);
            port = colon < 0 ? string.Empty : hostAndPort[colon..];
        }

        port = port == ":" ? string.Empty : port;
        return file && userinfo.Length == 0 && port.Length == 0 && host == "localhost" ? string.Empty : userinfo + host + port;
    }

    // RFC 3986 §6.2.2.1: case-insensitive components are compared in ASCII lower case.
    private static string AsciiLower(string text) => string.Create(text.Length, text, static (span, source) =>
    {
        for (var i = 0; i < source.Length; i++)
        {
            span[i] = char.IsAsciiLetterUpper(source[i]) ? (char)(source[i] | 0x20) : source[i];
        }
    });

    // RFC 3986 §5.2.4 for an absolute path.
    private static string WithoutDotSegments(string path)
    {
        var segments = path.Split('/');
        List<string> output = [];
        for (var i = 1; i < segments.Length; i++)
        {
            var last = i == segments.Length - 1;
            switch (segments[i])
            {
                case ".":
                    break;
                case "..":
                    if (output.Count > 0)
                    {
                        output.RemoveAt(output.Count - 1);
                    }

                    break;
                default:
                    output.Add(segments[i]);
                    continue;
            }

            if (last)
            {
                output.Add(string.Empty);
            }
        }

        return "/" + string.Join('/', output);
    }
}
