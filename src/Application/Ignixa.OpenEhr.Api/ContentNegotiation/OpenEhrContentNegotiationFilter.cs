// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Ignixa.OpenEhr.Api.ContentNegotiation;

/// <summary>
/// Enforces the endpoint's media types: 406 when no <c>Accept</c> range (with q &gt; 0) matches a produced type, and 415
/// when a request body has a content type the endpoint does not consume. Media type parameters are ignored.
/// </summary>
public sealed class OpenEhrContentNegotiationFilter : IEndpointFilter
{
    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        HttpContext http = context.HttpContext;
        OpenEhrMediaTypesMetadata mediaTypes = http.GetEndpoint()?.Metadata.GetMetadata<OpenEhrMediaTypesMetadata>()
            ?? OpenEhrMediaTypesMetadata.Default;

        if (!IsAcceptable(http.Request, mediaTypes.Produces))
        {
            await OpenEhrErrors.WriteAsync(
                http,
                StatusCodes.Status406NotAcceptable,
                $"The requested media type is not supported; this resource produces {string.Join(", ", mediaTypes.Produces)}.",
                http.RequestAborted);

            return Results.Empty;
        }

        if (HasBody(http.Request) && !IsConsumed(http.Request, mediaTypes.Consumes))
        {
            await OpenEhrErrors.WriteAsync(
                http,
                StatusCodes.Status415UnsupportedMediaType,
                $"The request content type is not supported; this resource consumes {string.Join(", ", mediaTypes.Consumes)}.",
                http.RequestAborted);

            return Results.Empty;
        }

        return await next(context);
    }

    private static bool IsAcceptable(HttpRequest request, IReadOnlyList<string> produces)
    {
        if (StringValues.IsNullOrEmpty(request.Headers.Accept))
        {
            return true;
        }

        IList<MediaTypeHeaderValue> ranges = request.GetTypedHeaders().Accept;

        return produces.Any(produced => IsAccepted(ranges, produced));
    }

    // RFC 9110 section 12.5.1: the most specific range that matches a media type decides its quality; q=0 means "not acceptable".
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

    // The server tells us whether the request can carry a body (Content-Length > 0 or chunked, per protocol version).
    // Hosts without the feature fall back to a declared content length.
    private static bool HasBody(HttpRequest request) =>
        request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody ?? request.ContentLength > 0;

    private static bool IsConsumed(HttpRequest request, IReadOnlyList<string> consumes) =>
        MediaTypeHeaderValue.TryParse(request.ContentType, out MediaTypeHeaderValue? contentType)
        && consumes.Any(consumed => contentType.MediaType.Equals(consumed, StringComparison.OrdinalIgnoreCase));
}
