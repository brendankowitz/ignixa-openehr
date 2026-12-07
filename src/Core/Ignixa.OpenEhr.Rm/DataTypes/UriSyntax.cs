// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// The structure of a <c>DV_URI</c> value: an absolute RFC 3986 URI, where the BMM also permits "plain-text" URIs whose
/// path, query and fragment hold characters RFC 3986 forbids (spaces, non-ASCII, a bare <c>%</c>), on the basis that they
/// are encoded before machine use. Implemented without <see cref="Uri"/>, whose parsing of implicit file paths differs by
/// operating system, and without changing the value.
/// </summary>
internal static partial class UriSyntax
{
    /// <summary>
    /// Whether <paramref name="text"/> is an absolute URI: a scheme (a letter, then letters, digits, <c>+</c>, <c>-</c> or
    /// <c>.</c>) and <c>:</c>; when <c>//</c> follows, an authority <c>[userinfo@]host[:port]</c> up to the next <c>/</c>,
    /// <c>?</c> or <c>#</c>, whose host is a registered name, an IPv4 address, or a bracketed IPv6 or IPvFuture literal, and
    /// whose port is digits; then any path, query and fragment. Only the scheme and authority are held to RFC 3986 characters;
    /// control characters are rejected everywhere. A relative reference (no scheme) is not absolute.
    /// </summary>
    internal static bool IsAbsoluteUri(string text)
    {
        var scheme = SchemeRegex().Match(text);
        if (!scheme.Success || text.Any(char.IsControl))
        {
            return false;
        }

        var rest = text.AsSpan(scheme.Length);
        if (!rest.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        var hierarchy = rest[2..];
        var end = hierarchy.IndexOfAny('/', '?', '#');
        return IsAuthority(end < 0 ? hierarchy : hierarchy[..end]);
    }

    /// <summary>The scheme of an absolute URI: the text before its first <c>:</c>.</summary>
    internal static ReadOnlySpan<char> Scheme(string absoluteUri) => absoluteUri.AsSpan(0, absoluteUri.IndexOf(':', StringComparison.Ordinal));

    // authority = [ userinfo "@" ] host [ ":" port ]; userinfo cannot contain '@', so the last one ends it.
    private static bool IsAuthority(ReadOnlySpan<char> authority)
    {
        var at = authority.LastIndexOf('@');
        if (at >= 0 && !UserInfoRegex().IsMatch(authority[..at]))
        {
            return false;
        }

        var hostAndPort = authority[(at + 1)..];
        ReadOnlySpan<char> host;
        ReadOnlySpan<char> afterHost;
        if (hostAndPort.StartsWith("[", StringComparison.Ordinal))
        {
            var close = hostAndPort.IndexOf(']');
            if (close < 0 || !IsIpLiteral(hostAndPort[1..close]))
            {
                return false;
            }

            host = hostAndPort[..(close + 1)];
            afterHost = hostAndPort[(close + 1)..];
        }
        else
        {
            // A registered name (which includes IPv4 addresses) never contains ':'.
            var colon = hostAndPort.IndexOf(':');
            host = colon < 0 ? hostAndPort : hostAndPort[..colon];
            afterHost = colon < 0 ? [] : hostAndPort[colon..];
            if (!RegisteredNameRegex().IsMatch(host))
            {
                return false;
            }
        }

        return afterHost.IsEmpty || PortRegex().IsMatch(afterHost);
    }

    // IP-literal = "[" ( IPv6address / IPvFuture ) "]". IPv6 is checked by IPAddress, after its characters, so that a zone
    // ('%') or a prefix length ('/') it might tolerate is excluded.
    private static bool IsIpLiteral(ReadOnlySpan<char> literal) =>
        literal.Length > 0 && (literal[0] is 'v' or 'V'
            ? IpvFutureRegex().IsMatch(literal)
            : Ipv6CharactersRegex().IsMatch(literal)
                && IPAddress.TryParse(literal, out var address)
                && address.AddressFamily == AddressFamily.InterNetworkV6);

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9+.-]*:", RegexOptions.CultureInvariant)]
    private static partial Regex SchemeRegex();

    // userinfo = *( unreserved / pct-encoded / sub-delims / ":" )
    [GeneratedRegex("^(?:[A-Za-z0-9._~!$&'()*+,;=:-]|%[0-9A-Fa-f]{2})*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex UserInfoRegex();

    // reg-name = *( unreserved / pct-encoded / sub-delims ); an IPv4 address is one too, and may be empty (file:///).
    [GeneratedRegex("^(?:[A-Za-z0-9._~!$&'()*+,;=-]|%[0-9A-Fa-f]{2})*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex RegisteredNameRegex();

    // ":" port, port = *DIGIT
    [GeneratedRegex("^:[0-9]*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex PortRegex();

    // IPvFuture = "v" 1*HEXDIG "." 1*( unreserved / sub-delims / ":" )
    [GeneratedRegex("^[vV][0-9A-Fa-f]+\\.[A-Za-z0-9._~!$&'()*+,;=:-]+\\z", RegexOptions.CultureInvariant)]
    private static partial Regex IpvFutureRegex();

    [GeneratedRegex("^[0-9A-Fa-f:.]+\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Ipv6CharactersRegex();
}
