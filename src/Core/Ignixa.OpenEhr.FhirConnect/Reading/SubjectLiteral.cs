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
    private static readonly SearchValues<char> IdCharacters = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-.");

    internal static bool TryIdentify(string text, out Match? conditional)
    {
        conditional = null;
        if (text.StartsWith('#'))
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

        if (text.StartsWith("urn:uuid:", StringComparison.Ordinal) || text.StartsWith("urn:oid:", StringComparison.Ordinal))
        {
            return BundleFullUrl.IsValid(text); // R4's lowercase UUID and OID productions.
        }

        var rest = RestPattern().Match(text);
        if (!rest.Success || !R4Schema.IsConcreteResource(rest.Groups["type"].Value) || !IsId(rest.Groups["id"].ValueSpan)
            || (rest.Groups["version"] is { Success: true } version && !IsId(version.ValueSpan)))
        {
            return false;
        }

        // Validate the authority, not a normalized path. The pattern consumed the entire original spelling:
        // only nonempty pchar segments (minus ';' and escapes) can precede Type/id.
        return rest.Groups["authority"] is not { Success: true } authority
            || (!text.Contains("/./", StringComparison.Ordinal) && !text.Contains("/../", StringComparison.Ordinal)
                && Uri.TryCreate(authority.Value, UriKind.Absolute, out var uri) && uri.Host.Length != 0 && uri.IsWellFormedOriginalString());
    }

    private static bool IsId(ReadOnlySpan<char> id) =>
        id.Length is >= 1 and <= 64 && id is not "." and not ".." && !id.ContainsAnyExcept(IdCharacters);

    [GeneratedRegex(@"\A/?(?<type>[A-Z][A-Za-z]+)\?identifier=(?<system>[^|&?#%,+]+)\|(?<value>[^|&?#%,+]+)\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SearchPattern();

    [GeneratedRegex(@"\A(?:(?<authority>https?://[a-z0-9.\-_:~!$&'()*+,=\[\]]+/)(?:[A-Za-z0-9.\-_~!$&'()*+,=:@]+/)*)?(?<type>[A-Z][A-Za-z]+)/(?<id>[A-Za-z0-9.\-]+)(?:/_history/(?<version>[A-Za-z0-9.\-]+))?\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex RestPattern();
}
