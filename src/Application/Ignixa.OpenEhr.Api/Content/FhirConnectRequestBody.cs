// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Ignixa.OpenEhr.Api.Content;

/// <summary>
/// Reads a FHIR Connect request body within its cap (<see cref="Configuration.OpenEhrApiOptions.MaxFhirConnectBodyBytes"/>),
/// enforced at the transport before anything is buffered.
/// </summary>
internal static class FhirConnectRequestBody
{
    /// <summary>
    /// Returns the whole body when it has at most <paramref name="limit"/> bytes, or the server's lower request body
    /// limit (<see cref="IHttpMaxRequestBodySizeFeature"/>) when it reports one. First, when the server lets it be
    /// changed, the server's limit for this request is set to that effective limit, so the server itself stops a longer
    /// body, chunked ones included, as it reads; a feature that is read-only (the body has started to be read, or the
    /// host fixes it) or missing is left as it is. Then the body is read as <see cref="OpenEhrRequestBody.ReadAsync"/>
    /// reads it: a declared <c>Content-Length</c> over the limit is refused unread, and at most the limit plus one byte
    /// is read otherwise.
    /// </summary>
    /// <exception cref="BadHttpRequestException">
    /// The body is over the limit: status 413, as the server reports its own limit, so the answer is the same whichever
    /// of the two notices it.
    /// </exception>
    public static async Task<byte[]> ReadAsync(HttpRequest request, long limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        IHttpMaxRequestBodySizeFeature? server = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        long effective = server?.MaxRequestBodySize is long serverLimit ? Math.Min(limit, serverLimit) : limit;
        if (server is { IsReadOnly: false })
        {
            server.MaxRequestBodySize = effective;
        }

        return await OpenEhrRequestBody.ReadAsync(request, effective, cancellationToken)
            ?? throw new BadHttpRequestException("The request body is larger than the server accepts.", StatusCodes.Status413PayloadTooLarge);
    }
}
