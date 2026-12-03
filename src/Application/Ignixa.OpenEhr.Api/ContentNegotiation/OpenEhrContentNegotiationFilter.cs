// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Errors;
using Microsoft.AspNetCore.Http;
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

        return request.GetTypedHeaders().Accept.Any(range => (range.Quality ?? 1.0) > 0 && produces.Any(produced => Matches(range, produced)));
    }

    private static bool Matches(MediaTypeHeaderValue range, string produced)
    {
        if (range.MatchesAllTypes)
        {
            return true;
        }

        int separator = produced.IndexOf('/', StringComparison.Ordinal);
        ReadOnlySpan<char> producedType = produced.AsSpan(0, separator);
        ReadOnlySpan<char> producedSubType = produced.AsSpan(separator + 1);

        return range.Type.AsSpan().Equals(producedType, StringComparison.OrdinalIgnoreCase)
            && (range.MatchesAllSubTypes || range.SubType.AsSpan().Equals(producedSubType, StringComparison.OrdinalIgnoreCase));
    }

    private static bool HasBody(HttpRequest request) =>
        request.ContentLength > 0
        || request.Headers.TransferEncoding.ToString().Contains("chunked", StringComparison.OrdinalIgnoreCase);

    private static bool IsConsumed(HttpRequest request, IReadOnlyList<string> consumes) =>
        MediaTypeHeaderValue.TryParse(request.ContentType, out MediaTypeHeaderValue? contentType)
        && consumes.Any(consumed => contentType.MediaType.Equals(consumed, StringComparison.OrdinalIgnoreCase));
}
