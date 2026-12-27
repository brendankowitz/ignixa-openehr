// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Headers;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Ignixa.OpenEhr.Api.ContentNegotiation;

/// <summary>Evaluates a request's <c>Accept</c> header against concrete media types (RFC 9110 section 12.5.1).</summary>
public static class OpenEhrAccept
{
    /// <summary>
    /// Returns whether <paramref name="request"/> accepts <paramref name="mediaType"/>: true without an <c>Accept</c>
    /// header or with an empty one; otherwise the most specific valid matching range decides, and q=0 means "not acceptable". Ranges with
    /// invalid or repeated q parameters are ignored, as are parameters other than q.
    /// </summary>
    public static bool Allows(HttpRequest request, string mediaType)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrEmpty(mediaType);

        var accept = request.Headers.Accept;
        return accept.All(string.IsNullOrEmpty) || Preference(ParseRanges(accept), mediaType).Quality > 0;
    }

    /// <summary>
    /// Returns whether <paramref name="request"/>'s <c>Accept</c> header rules <paramref name="mediaType"/> out: a valid
    /// range matches it, and the most specific matching one gives q=0. Unlike a false <see cref="Allows"/>, this is false
    /// when no range names or covers the media type.
    /// </summary>
    internal static bool Excludes(HttpRequest request, string mediaType) =>
        Preference(ParseRanges(request.Headers.Accept), mediaType) is { Quality: 0, Specificity: > 0 };

    /// <summary>
    /// Selects the representation of <paramref name="produced"/> that <paramref name="request"/> prefers, or null when it
    /// accepts none. With an absent or empty <c>Accept</c> header the first is selected. Otherwise each media type is weighted as
    /// <see cref="Allows"/> does (the most specific matching range gives its quality), and the highest quality wins, then
    /// the more specific range that gave it (so <c>application/xml, */*</c> selects XML over JSON), then the order of
    /// <paramref name="produced"/>, which is the server's preference.
    /// </summary>
    public static string? Select(HttpRequest request, IReadOnlyList<string> produced)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(produced);

        var accept = request.Headers.Accept;
        if (accept.All(string.IsNullOrEmpty))
        {
            return produced.Count == 0 ? null : produced[0];
        }

        (MediaTypeHeaderValue MediaType, int Quality)[] ranges = ParseRanges(accept).ToArray();
        string? selected = null;
        (int Quality, int Specificity) best = (0, 0);
        foreach (string mediaType in produced)
        {
            (int Quality, int Specificity) preference = Preference(ranges, mediaType);
            if (preference.Quality > 0
                && (preference.Quality > best.Quality || (preference.Quality == best.Quality && preference.Specificity > best.Specificity)))
            {
                selected = mediaType;
                best = preference;
            }
        }

        return selected;
    }

    // The quality the most specific matching ranges give produced (the highest among equally specific ones), and that
    // specificity; (0, 0) when no range matches.
    private static (int Quality, int Specificity) Preference(IEnumerable<(MediaTypeHeaderValue MediaType, int Quality)> ranges, string produced)
    {
        int bestSpecificity = 0;
        int quality = 0;

        foreach ((MediaTypeHeaderValue range, int rangeQuality) in ranges)
        {
            int specificity = Specificity(range, produced);
            if (specificity == 0 || specificity < bestSpecificity)
            {
                continue;
            }

            quality = specificity > bestSpecificity ? rangeQuality : Math.Max(quality, rangeQuality);
            bestSpecificity = specificity;
        }

        return (quality, bestSpecificity);
    }

    private static IEnumerable<(MediaTypeHeaderValue MediaType, int Quality)> ParseRanges(IEnumerable<string?> lines)
    {
        foreach (string? line in lines)
        {
            foreach (string member in HeaderValueText.SplitComplete(line ?? string.Empty, ','))
            {
                // The platform list parser may recover a range from inside a malformed member. Parse each whole member
                // instead, after checking the weight spacing that the single-value parser would normalize.
                if (Quality(member) is int quality && MediaTypeHeaderValue.TryParse(member, out MediaTypeHeaderValue? mediaType))
                {
                    yield return (mediaType, quality);
                }
            }
        }
    }

    private static int? Quality(string member)
    {
        int? quality = null;
        foreach (string rawParameter in HeaderValueText.SplitComplete(member, ';').Skip(1))
        {
            ReadOnlySpan<char> parameter = rawParameter.AsSpan().Trim(" \t");
            int equals = parameter.IndexOf('=');
            ReadOnlySpan<char> name = equals < 0 ? parameter : parameter[..equals].TrimEnd(" \t");
            if (!name.Equals("q", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (quality.HasValue || equals != 1 || !TryParseQuality(parameter[2..], out int parsed))
            {
                return null;
            }

            quality = parsed;
        }

        return quality ?? 1000;
    }

    // RFC 9110 qvalue, represented exactly in thousandths. Quoted values are not qvalues.
    private static bool TryParseQuality(ReadOnlySpan<char> text, out int quality)
    {
        quality = 0;
        if (text.IsEmpty || text.Length > 5 || text[0] is not ('0' or '1') || (text.Length > 1 && text[1] != '.'))
        {
            return false;
        }

        bool isOne = text[0] == '1';
        quality = isOne ? 1000 : 0;
        int place = 100;
        for (int i = 2; i < text.Length; i++)
        {
            int digit = text[i] - '0';
            if (digit is < 0 or > 9 || (isOne && digit != 0))
            {
                return false;
            }

            quality += digit * place;
            place /= 10;
        }

        return true;
    }

    // 0 = no match, 1 = */*, 2 = type/*, 3 = type/subtype.
    private static int Specificity(MediaTypeHeaderValue range, string produced)
    {
        if (range.MatchesAllTypes)
        {
            return 1;
        }

        int separator = produced.IndexOf('/', StringComparison.Ordinal);
        if (!range.Type.AsSpan().Equals(produced.AsSpan(0, separator), StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (range.MatchesAllSubTypes)
        {
            return 2;
        }

        return range.SubType.AsSpan().Equals(produced.AsSpan(separator + 1), StringComparison.OrdinalIgnoreCase) ? 3 : 0;
    }
}
