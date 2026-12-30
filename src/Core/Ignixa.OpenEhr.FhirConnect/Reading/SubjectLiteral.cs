// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>The written forms allowed to provide positive subject identity. The general reference resolver is more permissive.</summary>
internal static partial class SubjectLiteral
{
    private const string HostLabel = @"[a-z0-9_~!$&'()*+,=\-]+";
    private const string NamedHost = HostLabel + @"(?:\." + HostLabel + @")*";
    private const string RestBase = @"(?<authority>https?://(?:" + NamedHost + @"|\[[a-f0-9:.]+\])(?::[0-9]*)?/)(?:[A-Za-z0-9.\-_~!$&'()*+,=:@]+/)*";
    private static readonly SearchValues<char> IdCharacters = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-.");

    internal static bool TryIdentify(string text, out Match? conditional)
    {
        conditional = null;
        if (text.StartsWith('#', StringComparison.Ordinal))
        {
            return IsId(text.AsSpan(1));
        }

        if (text.Contains('?', StringComparison.Ordinal))
        {
            var search = SearchPattern().Match(text);
            if (!search.Success || !R4Schema.IsConcreteResource(search.Groups["type"].Value))
            {
                return false;
            }

            conditional = search;
            return true;
        }

        if (IsCanonicalUrn(text))
        {
            return true;
        }

        var rest = RestPattern().Match(text);
        if (!rest.Success || !R4Schema.IsConcreteResource(rest.Groups["type"].Value) || !IsId(rest.Groups["id"].ValueSpan)
            || (rest.Groups["version"] is { Success: true } version && !IsId(version.ValueSpan)))
        {
            return false;
        }

        // Validate the authority, not a normalized path. The pattern consumed the entire original spelling:
        // only nonempty pchar segments (minus ';' and escapes) can precede Type/id.
        return rest.Groups["authority"] is not { Success: true } authority || ValidAuthorityAndPath(text, authority);
    }

    internal static bool IsCanonicalUrn(string text) =>
        (text.StartsWith("urn:uuid:", StringComparison.Ordinal) || text.StartsWith("urn:oid:", StringComparison.Ordinal))
        && BundleFullUrl.IsValid(text);

    // Keys are already versionless, established URI or root-namespace facts. Do not normalize
    // them again or infer a REST base for a fallback. Only a proven absolute Patient address wins.
    internal static FhirSubjectIdentity? PreferredPatientAddress(IEnumerable<string> keys)
    {
        FhirSubjectIdentity? local = null;
        foreach (var key in keys)
        {
            var slash = key.LastIndexOf('/', StringComparison.Ordinal);
            if (slash < 1 || !IsId(key.AsSpan(slash + 1)))
            {
                continue;
            }

            var start = key.LastIndexOf('/', slash - 1, StringComparison.Ordinal) + 1;
            if (key.AsSpan(start, slash - start) is not "Patient")
            {
                continue;
            }

            if (start != 0)
            {
                return new("Patient", key[(slash + 1)..], key[..start]);
            }

            local ??= new("Patient", key[(slash + 1)..], null);
        }

        return local;
    }

    // Validate the written base first. Its boundary must also be the effective REST boundary: a dot segment
    // in the apparent Type/id tail can move that boundary even when the prefix itself looks valid.
    internal static bool IsStrictBase(string written, string effective) =>
        BasePattern().Match(written) is { Success: true } match && ValidAuthorityAndPath(written, match.Groups["authority"])
        && (written == effective || UriIdentity.Canonical(written) == effective);

    private static bool ValidAuthorityAndPath(string text, Group authority) =>
        !text.Contains("/./", StringComparison.Ordinal) && !text.Contains("/../", StringComparison.Ordinal)
        && Uri.TryCreate(authority.Value, UriKind.Absolute, out var uri) && uri.Host.Length != 0 && uri.IsWellFormedOriginalString();

    private static bool IsId(ReadOnlySpan<char> id) =>
        id.Length is >= 1 and <= 64 && id is not "." and not ".." && !id.ContainsAnyExcept(IdCharacters);

    // A rooted host is not subject grammar, but the general Bundle index can have a claim under it. Remember
    // the corresponding undotted key only to distinguish an uncertain subject from a supported, unclaimed name.
    internal static string? UndottedClaimKey(string canonicalKey) =>
        RootedHostPattern().Match(canonicalKey) is { Success: true } match
            ? UriIdentity.Canonical(canonicalKey.Remove(match.Groups["dot"].Index, 1)) : null;

    [GeneratedRegex(@"\Ahttps?://" + NamedHost + @"(?<dot>\.)(?::[0-9]*)?/", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex RootedHostPattern();

    [GeneratedRegex(@"\A/?(?<type>[A-Z][A-Za-z]+)\?identifier=(?<system>[^|&?#%,+\\]+)\|(?<value>[^|&?#%,+\\]+)\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SearchPattern();

    [GeneratedRegex(@"\A" + RestBase + @"\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex BasePattern();

    [GeneratedRegex(@"\A(?:" + RestBase + @")?(?<type>[A-Z][A-Za-z]+)/(?<id>[A-Za-z0-9.\-]+)(?:/_history/(?<version>[A-Za-z0-9.\-]+))?\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex RestPattern();
}
