// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Ignixa.OpenEhr.Api.ContentNegotiation;

/// <summary>Evaluates a request's <c>Accept</c> header against concrete media types (RFC 9110 section 12.5.1).</summary>
public static class OpenEhrAccept
{
    /// <summary>
    /// Returns whether <paramref name="request"/> accepts <paramref name="mediaType"/>: true without an <c>Accept</c>
    /// header; otherwise the most specific matching range decides, and q=0 means "not acceptable". Parameters other than
    /// q are ignored.
    /// </summary>
    public static bool Allows(HttpRequest request, string mediaType)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrEmpty(mediaType);

        return StringValues.IsNullOrEmpty(request.Headers.Accept) || Preference(request.GetTypedHeaders().Accept, mediaType).Quality > 0;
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

        if (StringValues.IsNullOrEmpty(request.Headers.Accept))
        {
            return produced.Count == 0 ? null : produced[0];
        }

        IList<MediaTypeHeaderValue> ranges = request.GetTypedHeaders().Accept;
        string? selected = null;
        (double Quality, int Specificity) best = (0, 0);
        foreach (string mediaType in produced)
        {
            (double Quality, int Specificity) preference = Preference(ranges, mediaType);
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
    private static (double Quality, int Specificity) Preference(IList<MediaTypeHeaderValue> ranges, string produced)
    {
        int bestSpecificity = 0;
        double quality = 0;

        foreach (MediaTypeHeaderValue range in ranges)
        {
            int specificity = Specificity(range, produced);
            if (specificity == 0 || specificity < bestSpecificity)
            {
                continue;
            }

            double rangeQuality = range.Quality ?? 1.0;
            quality = specificity > bestSpecificity ? rangeQuality : Math.Max(quality, rangeQuality);
            bestSpecificity = specificity;
        }

        return (quality, bestSpecificity);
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
