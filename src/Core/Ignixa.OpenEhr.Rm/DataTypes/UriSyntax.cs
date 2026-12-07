// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// A platform-independent lexical check for the absolute URIs of <c>DV_URI</c> (RFC 3986), without <see cref="Uri"/>,
/// whose parsing of implicit file paths differs by operating system.
/// </summary>
internal static partial class UriSyntax
{
    /// <summary>
    /// Whether <paramref name="text"/> is a scheme (a letter, then letters, digits, <c>+</c>, <c>-</c> or <c>.</c>), a
    /// <c>:</c>, and then only RFC 3986 URI characters, with every <c>%</c> starting a two-digit hexadecimal escape. This is
    /// a lexical check, not a parse of the hierarchical part: non-ASCII text (an IRI) must be percent-encoded first.
    /// </summary>
    internal static bool IsAbsoluteUri(string text) => AbsoluteUriRegex().IsMatch(text);

    /// <summary>The scheme of an absolute URI: the text before its first <c>:</c>.</summary>
    internal static ReadOnlySpan<char> Scheme(string absoluteUri) => absoluteUri.AsSpan(0, absoluteUri.IndexOf(':', StringComparison.Ordinal));

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9+.-]*:(?:[A-Za-z0-9._~:/?#\\[\\]@!$&'()*+,;=-]|%[0-9A-Fa-f]{2})*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex AbsoluteUriRegex();
}
