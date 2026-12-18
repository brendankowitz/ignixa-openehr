// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Ignixa.OpenEhr.Api.ContentNegotiation;

/// <summary>Evaluates a request's <c>Accept</c> header against concrete media types (RFC 9110 section 12.5.1).</summary>
public static class OpenEhrAccept
{
    /// <summary>
    /// Returns whether <paramref name="request"/> accepts <paramref name="mediaType"/>: true without an <c>Accept</c>
    /// header; otherwise the most specific valid matching range decides, and q=0 means "not acceptable". Ranges with
    /// invalid or repeated q parameters are ignored, as are parameters other than q.
    /// </summary>
    public static bool Allows(HttpRequest request, string mediaType)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrEmpty(mediaType);

        return !request.Headers.ContainsKey(HeaderNames.Accept) || Preference(request.GetTypedHeaders().Accept, mediaType).Quality > 0;
    }

    /// <summary>
    /// Selects the representation of <paramref name="produced"/> that <paramref name="request"/> prefers, or null when it
    /// accepts none. Without an <c>Accept</c> header the first is selected. Otherwise each media type is weighted as
    /// <see cref="Allows"/> does (the most specific matching range gives its quality), and the highest quality wins, then
    /// the more specific range that gave it (so <c>application/xml, */*</c> selects XML over JSON), then the order of
    /// <paramref name="produced"/>, which is the server's preference.
    /// </summary>
    public static string? Select(HttpRequest request, IReadOnlyList<string> produced)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(produced);

        if (!request.Headers.ContainsKey(HeaderNames.Accept))
        {
            return produced.Count == 0 ? null : produced[0];
        }

        IList<MediaTypeHeaderValue> ranges = request.GetTypedHeaders().Accept;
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
    private static (int Quality, int Specificity) Preference(IList<MediaTypeHeaderValue> ranges, string produced)
    {
        int bestSpecificity = 0;
        int quality = 0;

        foreach (MediaTypeHeaderValue range in ranges)
        {
            int specificity = Specificity(range, produced);
            if (specificity == 0 || specificity < bestSpecificity || Quality(range) is not int rangeQuality)
            {
                continue;
            }

            quality = specificity > bestSpecificity ? rangeQuality : Math.Max(quality, rangeQuality);
            bestSpecificity = specificity;
        }

        return (quality, bestSpecificity);
    }

    // The tolerant media-type parser keeps the raw parameter values. Its Quality property cannot distinguish missing
    // q from all malformed q values, nor reject duplicate weights.
    private static int? Quality(MediaTypeHeaderValue range)
    {
        int? quality = null;
        foreach (NameValueHeaderValue parameter in range.Parameters)
        {
            if (!parameter.Name.Equals("q", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (quality.HasValue || !TryParseQuality(parameter.Value.AsSpan(), out int parsed))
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
