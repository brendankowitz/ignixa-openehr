// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// The structure of a <c>DV_URI</c> value: an absolute RFC 3986 URI, where the BMM also permits "plain-text" URIs that hold
/// characters RFC 3986 forbids, on the basis that they are encoded before machine use: anything printable in the path,
/// query and fragment (spaces, non-ASCII, a bare <c>%</c>), and internationalized host names. Implemented without
/// <see cref="Uri"/>, whose parsing of implicit file paths differs by operating system, and without changing the value.
/// </summary>
internal static partial class UriSyntax
{
    private const char MiddleDot = '\u00B7';

    // unreserved and sub-delims punctuation allowed in an RFC 3986 reg-name, besides ASCII letters and digits.
    private static readonly SearchValues<char> RegisteredNameSymbols = SearchValues.Create("-._~!$&'()*+,;=");

    // The full stops UTS #46 maps to '.': ideographic (U+3002), fullwidth (U+FF0E) and halfwidth ideographic (U+FF61).
    private static readonly SearchValues<char> FullStopVariants = SearchValues.Create("\u3002\uFF0E\uFF61");

    /// <summary>
    /// Whether <paramref name="text"/> is an absolute URI: a scheme (a letter, then letters, digits, <c>+</c>, <c>-</c> or
    /// <c>.</c>) and <c>:</c>; when <c>//</c> follows, an authority <c>[userinfo@]host[:port]</c> up to the next <c>/</c>,
    /// <c>?</c> or <c>#</c>, whose host is a registered name (possibly internationalized), an IPv4 address, or a bracketed
    /// IPv6 or IPvFuture literal, and whose port is digits; then any path, query and fragment. The scheme and authority keep
    /// RFC 3986's ASCII characters, except that a host may hold non-ASCII letters, marks and digits; control characters are
    /// rejected everywhere. A relative reference (no scheme) is not absolute.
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
            if (!IsRegisteredName(host))
            {
                return false;
            }
        }

        return afterHost.IsEmpty || PortRegex().IsMatch(afterHost);
    }

    // reg-name = *( unreserved / pct-encoded / sub-delims ), may be empty (file:///), and an IPv4 address is one too. The
    // BMM's plain-text allowance extends it to internationalized names: a non-ASCII letter, mark or digit is accepted as it
    // would be encodable (IDNA / percent-encoding), so https://例え.jp/ passes like its xn-- form. ASCII is held to RFC 3986.
    // On top of that allowlist come two IDN rules: the UTS #46 full-stop variants separate labels, and U+00B7 follows the
    // IDNA2008 CONTEXTO rule. System.Globalization.IdnMapping is deliberately not used: its result differs between ICU, NLS
    // and invariant globalization (transitional vs non-transitional mapping of ß and ς, normalization, joiners) and it
    // enforces no CONTEXTO rule in any mode, so it cannot give the same answer on every host. Limitation: this is a
    // character-level approximation, not full IDNA2008/UTS #46 processing; the other contextual rules (ZWJ/ZWNJ, Greek
    // keraia, Hebrew geresh/gershayim, katakana middle dot, Arabic-Indic digit mixing), bidi rules, normalization and label
    // length limits are not checked, and characters UTS #46 maps or disallows (symbols such as € are already rejected) are
    // judged only by Unicode category.
    private static bool IsRegisteredName(ReadOnlySpan<char> host)
    {
        for (var i = 0; i < host.Length;)
        {
            var c = host[i];
            if (c == '%')
            {
                if (i + 2 >= host.Length || !char.IsAsciiHexDigit(host[i + 1]) || !char.IsAsciiHexDigit(host[i + 2]))
                {
                    return false;
                }

                i += 3;
            }
            else if (char.IsAscii(c))
            {
                if (!char.IsAsciiLetterOrDigit(c) && !RegisteredNameSymbols.Contains(c))
                {
                    return false;
                }

                i++;
            }
            else if (FullStopVariants.Contains(c))
            {
                // UTS #46 maps these to '.', so they separate labels exactly as an ASCII dot does.
                i++;
            }
            else if (c == MiddleDot)
            {
                // IDNA2008 CONTEXTO (RFC 5892, appendix A.3): U+00B7 only between two 'l's (Catalan l·l). UTS #46 maps 'L'
                // to 'l' before the rule applies, so either case is accepted.
                if (i == 0 || i + 1 >= host.Length || host[i - 1] is not ('l' or 'L') || host[i + 1] is not ('l' or 'L'))
                {
                    return false;
                }

                i++;
            }
            else
            {
                if (Rune.DecodeFromUtf16(host[i..], out var rune, out var length) != OperationStatus.Done || !IsInternationalNameCharacter(rune))
                {
                    return false;
                }

                i += length;
            }
        }

        return true;
    }

    private static bool IsInternationalNameCharacter(Rune rune) => Rune.GetUnicodeCategory(rune) is
        UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
        or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
        or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
        or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber;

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

    // ":" port, port = *DIGIT
    [GeneratedRegex("^:[0-9]*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex PortRegex();

    // IPvFuture = "v" 1*HEXDIG "." 1*( unreserved / sub-delims / ":" )
    [GeneratedRegex("^[vV][0-9A-Fa-f]+\\.[A-Za-z0-9._~!$&'()*+,;=:-]+\\z", RegexOptions.CultureInvariant)]
    private static partial Regex IpvFutureRegex();

    [GeneratedRegex("^[0-9A-Fa-f:.]+\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Ipv6CharactersRegex();
}
