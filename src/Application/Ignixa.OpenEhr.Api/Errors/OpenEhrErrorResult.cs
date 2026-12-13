// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Errors;

/// <summary>
/// An openEHR error response: the status, the <c>{message, code, errors[]}</c> body and, for a stale precondition or a
/// delete of a version that is not the latest, the latest version's weak <c>ETag</c>, or, for a transient refusal, a
/// <c>Retry-After</c> in seconds. Built by <see cref="OpenEhrProblemResults"/>.
/// </summary>
public sealed class OpenEhrErrorResult : IResult
{
    internal OpenEhrErrorResult(OpenEhrErrorResponse body, string? eTag, int? retryAfterSeconds = null)
    {
        Body = body;
        ETag = eTag;
        RetryAfterSeconds = retryAfterSeconds;
    }

    /// <summary>An error the Api itself detects (no <see cref="Application.OpenEhrProblem"/>): a status and a fixed message.</summary>
    internal static OpenEhrErrorResult Of(int status, string message) => new(new OpenEhrErrorResponse(message, status, []), eTag: null);

    /// <summary>Gets the HTTP status, which is also the body's <c>code</c>.</summary>
    public int StatusCode => Body.Code;

    /// <summary>Gets the error body.</summary>
    public OpenEhrErrorResponse Body { get; }

    /// <summary>Gets the <c>ETag</c> header value, or null when the response carries none.</summary>
    public string? ETag { get; }

    /// <summary>Gets the <c>Retry-After</c> header value in seconds, or null when the response carries none.</summary>
    public int? RetryAfterSeconds { get; }

    /// <inheritdoc />
    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        if (ETag is not null)
        {
            httpContext.Response.Headers.ETag = ETag;
        }

        if (RetryAfterSeconds is { } retryAfter)
        {
            httpContext.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
        }

        return OpenEhrErrors.WriteAsync(httpContext, Body, httpContext.RequestAborted);
    }
}
