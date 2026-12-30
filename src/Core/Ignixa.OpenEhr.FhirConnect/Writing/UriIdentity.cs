// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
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
    private static readonly SearchValues<char> Ipv6Characters = SearchValues.Create("0123456789ABCDEFabcdef:.");

    [ThreadStatic]
    private static long _authorityScanSteps;

    [ThreadStatic]
    private static long _canonicalizedChars;

    /// <summary>Whether <paramref name="text"/> starts with an RFC 3986 scheme, so it can only be an absolute reference.</summary>
    public static bool HasScheme(string text) => SchemeLength(text) > 0;

    /// <summary>
    /// Whether every bracketed host in the authority of <paramref name="text"/> holds only IPv6 address characters.
    /// RFC 3986 §3.2.2 allows no prefix length or zone id there (IPvFuture is not supported), but System.Uri accepts
    /// both and drops them from the host, so it would name another authority than the text. It validates the rest.
    /// </summary>
    public static bool HasPlainIpLiteral(string text)
    {
        var hierarchy = text.AsSpan(text.IndexOf(':', StringComparison.Ordinal) + 1);
        if (!hierarchy.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        var authority = hierarchy[2..];
        var end = authority.IndexOfAny('/', '?', '#');
        authority = end < 0 ? authority : authority[..end];
        var open = authority.IndexOf('[');
        if (open < 0)
        {
            return true;
        }

        var close = authority.IndexOf(']');
        return close > open + 1 && IsPlainIpv6(authority[(open + 1)..close]);
    }

    /// <summary>
    /// Returns <paramref name="text"/> with a lower-case scheme, unreserved escapes decoded and other escapes in upper
    /// case, a lower-case URN namespace or host (a plain IPv6 literal in its RFC 5952 form; one with a zone id or prefix length verbatim) and dot segments removed.
    /// <c>file:/path</c> and <c>file://localhost/path</c> become <c>file:///path</c>. HTTP(S) keeps the System.Uri
    /// form, which also removes a default port. Text without a scheme is returned unchanged. The work is linear in the
    /// length of <paramref name="text"/>, so supplied text costs what its length is charged: a reference literal one work
    /// step per started KiB of it and of its origin's REST base before it is looked up (each distinct base is
    /// canonicalized once, <c>BundleSourceIndex.KeyInBase</c>), an entry's fullUrl a bounded number of passes within the source cap.
    /// </summary>
    public static string Canonical(string text)
    {
        _canonicalizedChars += text.Length;
        var length = SchemeLength(text);
        if (length == 0)
        {
            return text;
        }

        var scheme = AsciiLower(text[..length]);
        if (scheme is "http" or "https" && HasPlainIpLiteral(text) && Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            // System.Uri keeps the hex case of the escapes it does not decode. It would drop a zone id or prefix
            // length from a bracketed host, so such a host takes the generic form below, kept verbatim.
            return WithCanonicalEscapes(uri.AbsoluteUri);
        }

        var rest = WithCanonicalEscapes(text.AsSpan(length + 1));
        if (scheme == "urn")
        {
            var nid = rest.IndexOf(':', StringComparison.Ordinal);
            return "urn:" + (nid > 0 ? AsciiLower(rest[..nid]) + rest[nid..] : AsciiLower(rest));
        }

        if (scheme == "file" && rest.StartsWith('/', StringComparison.Ordinal) && !rest.StartsWith("//", StringComparison.Ordinal))
        {
            rest = "//" + rest;
        }

        var authority = string.Empty;
        if (rest.StartsWith("//", StringComparison.Ordinal))
        {
            var authorityEnd = AuthorityEnd(rest);
            authority = "//" + CanonicalAuthority(rest[2..authorityEnd], scheme == "file");
            rest = rest[authorityEnd..];
        }

        var end = rest.IndexOfAny(['?', '#']);
        var hierarchy = end < 0 ? rest : rest[..end];
        var tail = end < 0 ? string.Empty : rest[end..];
        return scheme + ":" + authority + (hierarchy.StartsWith('/', StringComparison.Ordinal) ? WithoutDotSegments(hierarchy) : hierarchy) + tail;
    }

    /// <summary>
    /// Gets the characters the authority scan has inspected on the calling thread since it started, so a test can bound
    /// the scan of supplied text by its length. A conversion runs on one thread, so the difference across a call is that
    /// call's.
    /// </summary>
    internal static long AuthorityScanSteps => _authorityScanSteps;

    /// <summary>Gets the characters <see cref="Canonical"/> has been given on the calling thread since it started (see <see cref="AuthorityScanSteps"/>).</summary>
    internal static long CanonicalizedChars => _canonicalizedChars;

    // The authority after "//" ends at the first "/", "?" or "#". A bracketed host is one unit: a prefix length or
    // other text inside it (never admitted, but kept for cleanup) must not end the authority early. The scan is linear:
    // a "]" search skips what it passes, and once one misses no later "[" can close, so it is not searched again.
    private static int AuthorityEnd(string rest)
    {
        var closable = true;
        for (var i = 2; i < rest.Length; i++)
        {
            _authorityScanSteps++;
            switch (rest[i])
            {
                case '/' or '?' or '#':
                    return i;
                case '[' when closable && IsHostStart(rest, i, 2):
                    var close = rest.IndexOf(']', i, StringComparison.Ordinal);
                    _authorityScanSteps += (close < 0 ? rest.Length : close) - i;
                    closable = close >= 0;
                    i = close < 0 ? i : close;
                    break;
            }
        }

        return rest.Length;
    }

    // RFC 3986 §3.2: a host starts the authority or follows the userinfo's "@"; a "[" anywhere else is not a host.
    private static bool IsHostStart(string text, int index, int authorityStart) => index == authorityStart || text[index - 1] == '@';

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
        // The userinfo ends at the last "@" before a bracketed host; text inside the brackets is the host's.
        var bracket = Enumerable.Range(0, authority.Length).FirstOrDefault(i => authority[i] == '[' && IsHostStart(authority, i, 0), -1);
        var at = (bracket < 0 ? authority : authority[..bracket]).LastIndexOf('@', StringComparison.Ordinal);
        var userinfo = authority[..(at + 1)];
        var hostAndPort = authority[(at + 1)..];
        string host, port;
        var close = hostAndPort.IndexOf(']', StringComparison.Ordinal);
        if (hostAndPort.StartsWith('[', StringComparison.Ordinal) && close > 0)
        {
            // Only a plain IPv6 literal takes the RFC 5952 form: IPAddress would also drop a zone id.
            var literal = hostAndPort.AsSpan(1, close - 1);
            host = IsPlainIpv6(literal) && IPAddress.TryParse(literal, out var address) && address.AddressFamily == AddressFamily.InterNetworkV6
                ? "[" + address + "]" : AsciiLower(hostAndPort[..(close + 1)]);
            port = hostAndPort[(close + 1)..];
        }
        else
        {
            var colon = hostAndPort.LastIndexOf(':', StringComparison.Ordinal);
            host = AsciiLower(colon < 0 ? hostAndPort : hostAndPort[..colon]);
            port = colon < 0 ? string.Empty : hostAndPort[colon..];
        }

        port = port == ":" ? string.Empty : port;
        return file && userinfo.Length == 0 && port.Length == 0 && host == "localhost" ? string.Empty : userinfo + host + port;
    }

    private static bool IsPlainIpv6(ReadOnlySpan<char> literal) => !literal.IsEmpty && !literal.ContainsAnyExcept(Ipv6Characters);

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
