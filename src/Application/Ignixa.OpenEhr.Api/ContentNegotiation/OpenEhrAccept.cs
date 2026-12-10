// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Ignixa.OpenEhr.Api.ContentNegotiation;

/// <summary>Evaluates a request's <c>Accept</c> header against one concrete media type (RFC 9110 section 12.5.1).</summary>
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

        return StringValues.IsNullOrEmpty(request.Headers.Accept) || IsAccepted(request.GetTypedHeaders().Accept, mediaType);
    }

    private static bool IsAccepted(IList<MediaTypeHeaderValue> ranges, string produced)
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

        return quality > 0;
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
