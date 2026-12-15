// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Content;

/// <summary>
/// A FHIR JSON answer (<c>application/fhir+json</c>, or <c>application/json</c> for a client that accepts only that; see
/// <see cref="FhirConnectContent.ResponseContentType"/>) written by one of the Application's FHIR writers. The body is
/// written in full, into pooled segments, when the result executes and before anything is sent: a writer that throws
/// (which the writers document for a view the handlers never make) leaves its partial document in the discarded buffer
/// and reaches the exception middleware with the response not started. The complete body gives the <c>Content-Length</c>.
/// </summary>
internal sealed class FhirJsonResult(int statusCode, string contentType, Action<Utf8JsonWriter> write) : IResult
{
    /// <inheritdoc />
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        using var written = new PooledSegmentBufferWriter();
        using (var writer = new Utf8JsonWriter(written))
        {
            write(writer);
        }

        HttpResponse response = httpContext.Response;
        response.StatusCode = statusCode;
        response.ContentType = contentType;
        response.ContentLength = written.WrittenSequence.Length;
        foreach (ReadOnlyMemory<byte> segment in written.WrittenSequence)
        {
            await response.Body.WriteAsync(segment, httpContext.RequestAborted);
        }
    }
}
