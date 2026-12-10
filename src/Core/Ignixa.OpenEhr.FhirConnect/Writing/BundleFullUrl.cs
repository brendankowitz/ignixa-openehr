// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>Retains the original claim for omission cleanup; only a validated candidate may be published.</summary>
internal sealed partial class BundleFullUrl
{
    private static readonly SearchValues<char> Ipv6Characters = SearchValues.Create("0123456789ABCDEFabcdef:.");

    private BundleFullUrl(string claim, bool valid) => (Claim, Candidate) = (claim, valid ? claim : null);

    public string Claim { get; }
    public string? Candidate { get; }

    public static BundleFullUrl? CleanupOnly(string? claim) => claim is null ? null : new(claim, valid: false);

    public static BundleFullUrl? Validate(string? claim, FhirWriteOrigin origin, ICollection<FhirConnectIssue> issues)
    {
        if (claim is null)
        {
            return null;
        }

        var uri = Parse(claim);
        var problem = uri is null ? "is not a well-formed absolute URI as written" : FullUrlProblem(claim, uri);
        if (problem is not null)
        {
            issues.Add(WriteFailure.InvalidValue($"the fullUrl {problem}, so the entry gets no fullUrl")
                .ToIssue(FhirConnectIssueSeverity.Warning, origin, "Bundle.entry.fullUrl"));
        }

        return new(claim, valid: problem is null);
    }

    private static Uri? Parse(string text)
    {
        if (!UriSpellingPattern().IsMatch(text) || !HasPlainIpLiteral(text))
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

            // System.Uri decodes %5C and %2F in a file path into separators and then calls the original
            // ill-formed. They are path data (RFC 3986 §2.2); show the parser another escaped octet instead.
            parserText = parserText.Replace("%5C", "%25", StringComparison.OrdinalIgnoreCase)
                .Replace("%2F", "%25", StringComparison.OrdinalIgnoreCase);
        }

        if (!Uri.TryCreate(parserText, UriKind.Absolute, out var uri)
            || (uri.IsFile && !isFile)
            || !uri.IsWellFormedOriginalString())
        {
            return null;
        }

        return uri;
    }

    private static string? FullUrlProblem(string claim, Uri uri)
    {
        // R4 bdl-8 is fullUrl.contains('/_history/') on the whole text, query and fragment included. An escaped
        // unreserved character (%5Fhistory, _%68istory) spells the same text; dot segments cannot remove it from
        // the written spelling. Reserved escapes such as %2F are not separators, so they do not spell it.
        const string History = "/_history/";
        if (claim.Contains(History, StringComparison.Ordinal)
            || UriIdentity.WithCanonicalEscapes(claim).Contains(History, StringComparison.Ordinal))
        {
            return "is version-specific (/_history/), but a fullUrl must be version-independent";
        }

        var path = uri.AbsolutePath;

        if (uri.Scheme != "urn")
        {
            return null;
        }

        // The scheme and namespace are case-insensitive, not the R4 lexical form of the identifier.
        return path.StartsWith("uuid:", StringComparison.OrdinalIgnoreCase) && !UuidUrnPattern().IsMatch(uri.OriginalString) ? "is not a valid urn:uuid (lower-case hyphenated UUID)"
            : path.StartsWith("oid:", StringComparison.OrdinalIgnoreCase) && !OidUrnPattern().IsMatch(uri.OriginalString) ? "is not a valid urn:oid"
            : null;
    }

    [GeneratedRegex(@"\A(?i:urn:uuid:)[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex UuidUrnPattern();

    [GeneratedRegex(@"\A(?i:urn:oid:)[0-2](\.(0|[1-9][0-9]*))+\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex OidUrnPattern();

    // Admission and reference resolution use the same definition of an HTTP(S) REST identity. A query or
    // fragment, even an empty one, names something other than the resource, so it has no REST identity or base.
    public static (string Base, string Relative)? RestParts(Uri? uri) =>
        uri is null || uri.OriginalString.AsSpan().ContainsAny('?', '#') ? null : RestPathParts(uri);

    // The REST base and Type/id that an HTTP(S) path names, whatever follows it. Admission refuses a fullUrl
    // whose path names another resource, even when a query or fragment denies it a REST identity.
    public static (string Base, string Relative)? RestPathParts(Uri? uri)
    {
        if (uri is null || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        // The base is compared with UriIdentity.Canonical identities, so its escapes take the same canonical case.
        var path = uri.AbsolutePath;
        var tail = RestfulTailPattern().Match(path);
        return tail.Success && R4Schema.IsConcreteResource(tail.Groups["type"].Value)
            ? (UriIdentity.WithCanonicalEscapes(uri.GetLeftPart(UriPartial.Authority) + path[..(tail.Index + 1)]), path[(tail.Index + 1)..]) : null;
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

    // RFC 3986 §3.2.2: an IP-literal holds only an IPv6 address (IPvFuture is not supported). System.Uri also
    // accepts a prefix length or a zone id inside the brackets and drops it from the host, so the published
    // spelling would name another authority than the parsed one. System.Uri validates the address itself.
    private static bool HasPlainIpLiteral(string text)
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
        return close > open + 1 && !authority[(open + 1)..close].ContainsAnyExcept(Ipv6Characters);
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
