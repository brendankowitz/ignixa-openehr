// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>The original spelling for FHIR output and equality, and the parsed URI for resource identity checks.</summary>
internal sealed partial record BundleFullUrl(string Text, Uri Parsed)
{
    public static BundleFullUrl? Parse(string text)
    {
        if (!UriSpellingPattern().IsMatch(text))
        {
            return null;
        }

        const string FileScheme = "file:";
        var parserText = text;
        var isFile = text.StartsWith(FileScheme, StringComparison.OrdinalIgnoreCase);
        if (isFile)
        {
            var hierarchy = text.AsSpan(FileScheme.Length);
            if (!IsFileHierarchy(hierarchy))
            {
                return null;
            }

            // System.Uri expects an authority for local files. Supply an empty one only to the parser.
            if (!hierarchy.StartsWith("//", StringComparison.Ordinal))
            {
                parserText = text.Insert(FileScheme.Length, "//");
            }
        }

        if (!Uri.TryCreate(parserText, UriKind.Absolute, out var uri)
            || (uri.IsFile && !isFile)
            || !uri.IsWellFormedOriginalString())
        {
            return null;
        }

        return new BundleFullUrl(text, uri);
    }

    // Admission and reference resolution use the same definition of an HTTP(S) REST identity.
    public static (string Base, string Relative)? RestParts(Uri? uri)
    {
        if (uri is null || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        var path = uri.AbsolutePath;
        var tail = RestfulTailPattern().Match(path);
        return tail.Success && R4Schema.IsConcreteResource(tail.Groups["type"].Value)
            ? (uri.GetLeftPart(UriPartial.Authority) + path[..(tail.Index + 1)], path[(tail.Index + 1)..]) : null;
    }

    [GeneratedRegex(@"/(?<type>[A-Z][A-Za-z]+)/[A-Za-z0-9\-\.]{1,64}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex RestfulTailPattern();

    // RFC 8089 §2: [ "//" [ host ] ] path-absolute, with no query or fragment. Check the original
    // characters: UriSpellingPattern has validated %HH, so %3F and %23 are path data, not delimiters.
    private static bool IsFileHierarchy(ReadOnlySpan<char> path)
    {
        if (path.ContainsAny('?', '#'))
        {
            return false;
        }

        if (path.StartsWith("//", StringComparison.Ordinal))
        {
            var authorityAndPath = path[2..];
            var slash = authorityAndPath.IndexOf('/');
            if (slash < 0 || !IsFileHost(authorityAndPath[..slash]))
            {
                return false;
            }

            path = authorityAndPath[slash..];
        }

        // path-absolute starts with a single slash; later segments may be empty.
        return path is ['/', ..] and not ['/', '/', ..] && !path.ContainsAny('[', ']');
    }

    // A file authority has neither userinfo nor a port. Brackets enclose an IP literal,
    // which System.Uri parses on the unchanged authority.
    private static bool IsFileHost(ReadOnlySpan<char> host) => host is ['[', .. var literal, ']']
        ? !literal.IsEmpty && !literal.ContainsAny("[]@%")
        : !host.ContainsAny("[]@:");

    // RFC 3986: an explicit scheme, then only unreserved characters, reserved delimiters and %HH octets.
    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9+.-]*:(?:[A-Za-z0-9._~:/?#\[\]@!$&'()*+,;=-]|%[0-9A-Fa-f]{2})*\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex UriSpellingPattern();
}
