// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;

namespace Ignixa.OpenEhr.Api.ContentNegotiation;

/// <summary>
/// Enforces the endpoint's media types: 406 when no <c>Accept</c> range (with q &gt; 0) matches a produced type (not
/// checked for an endpoint without representation), and 415 when a request body has a content type the endpoint does not
/// consume, or, for an endpoint that consumes nothing, any request body (<see cref="NoBodyAccepted"/>). Media type
/// parameters are ignored.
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

        // An endpoint without representation produces nothing to negotiate, so any Accept is fine.
        if (mediaTypes.Produces.Count > 0 && !IsAcceptable(http.Request, mediaTypes.Produces))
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

    // The server tells us whether the request can carry a body (Content-Length > 0 or chunked, per protocol version).
    // Hosts without the feature fall back to a declared content length.
    private static bool HasBody(HttpRequest request) =>
        request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody ?? request.ContentLength > 0;

    private static bool IsConsumed(HttpRequest request, IReadOnlyList<string> consumes) =>
        MediaTypeHeaderValue.TryParse(request.ContentType, out MediaTypeHeaderValue? contentType)
        && consumes.Any(consumed => contentType.MediaType.Equals(consumed, StringComparison.OrdinalIgnoreCase));
}
