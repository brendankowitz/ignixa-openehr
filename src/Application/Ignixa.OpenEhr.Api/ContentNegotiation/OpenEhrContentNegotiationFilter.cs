// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Headers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Ignixa.OpenEhr.Api.ContentNegotiation;

/// <summary>
/// Enforces the endpoint's media types: 406 when no <c>Accept</c> range (with q &gt; 0) matches a produced type (not
/// checked for a response without representation on routes that opt out or require <c>return=representation</c>),
/// and 415 when a request body has a content type the endpoint does not
/// consume, or, for an endpoint that consumes nothing, any request body (<see cref="NoBodyAccepted"/>). Media type
/// parameters are ignored. An endpoint that produces more than one media type answers with <c>Vary: Accept</c>, its
/// negotiation errors included.
/// </summary>
public sealed class OpenEhrContentNegotiationFilter : IEndpointFilter
{
    /// <summary>The fixed 415 message for a request body sent to an endpoint that declares no request content type.</summary>
    public const string NoBodyAccepted = "This resource accepts no request body.";

    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        HttpContext http = context.HttpContext;
        OpenEhrMediaTypesMetadata mediaTypes = http.GetEndpoint()?.Metadata.GetMetadata<OpenEhrMediaTypesMetadata>()
            ?? OpenEhrMediaTypesMetadata.Default;

        // With more than one representation the answer, errors included, depends on Accept, so a cache must key on it.
        if (mediaTypes.Produces.Count > 1)
        {
            VaryByAccept(http.Response);
        }

        bool negotiateAccept = mediaTypes.Produces.Count > 0
            && (!mediaTypes.AcceptOnlyForReturnRepresentation
                || OpenEhrPrefer.From(http.Request).Return == OpenEhrReturnPreference.Representation);
        if (negotiateAccept && !IsAcceptable(http.Request, mediaTypes.Produces))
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
            // An endpoint that consumes nothing has no media type to name: any body is refused.
            string message = mediaTypes.Consumes.Count == 0
                ? NoBodyAccepted
                : $"The request content type is not supported; this resource consumes {string.Join(", ", mediaTypes.Consumes)}.";
            await OpenEhrErrors.WriteAsync(http, StatusCodes.Status415UnsupportedMediaType, message, http.RequestAborted);

            return Results.Empty;
        }

        return await next(context);
    }

    private static bool IsAcceptable(HttpRequest request, IReadOnlyList<string> produces) =>
        produces.Any(produced => OpenEhrAccept.Allows(request, produced));

    // Keeps any Vary an earlier component set and names Accept once at most: not when Accept (any case) or "*" is already
    // named.
    private static void VaryByAccept(HttpResponse response)
    {
        StringValues vary = response.Headers.Vary;
        bool named = vary
            .SelectMany(value => (value ?? string.Empty).Split(','))
            .Select(token => token.Trim())
            .Any(token => token == "*" || token.Equals(HeaderNames.Accept, StringComparison.OrdinalIgnoreCase));

        if (!named)
        {
            response.Headers.Vary = StringValues.Concat(vary, HeaderNames.Accept);
        }
    }

    // The server tells us whether the request can carry a body (Content-Length > 0 or chunked, per protocol version).
    // Hosts without the feature fall back to a declared content length.
    private static bool HasBody(HttpRequest request) =>
        request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody ?? request.ContentLength > 0;

    private static bool IsConsumed(HttpRequest request, IReadOnlyList<string> consumes) =>
        MediaTypeHeaderValue.TryParse(request.ContentType, out MediaTypeHeaderValue? contentType)
        && consumes.Any(consumed => contentType.MediaType.Equals(consumed, StringComparison.OrdinalIgnoreCase));
}
