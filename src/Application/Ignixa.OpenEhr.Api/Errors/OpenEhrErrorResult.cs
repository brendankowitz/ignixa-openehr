// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Errors;

/// <summary>
/// An openEHR error response: the status, the <c>{message, code, errors[]}</c> body and, for a stale precondition or a
/// delete of a version that is not the latest, the latest version's weak <c>ETag</c>. Built by
/// <see cref="OpenEhrProblemResults"/>.
/// </summary>
public sealed class OpenEhrErrorResult : IResult
{
    internal OpenEhrErrorResult(OpenEhrErrorResponse body, string? eTag)
    {
        Body = body;
        ETag = eTag;
    }

    /// <summary>An error the Api itself detects (no <see cref="Application.OpenEhrProblem"/>): a status and a fixed message.</summary>
    internal static OpenEhrErrorResult Of(int status, string message) => new(new OpenEhrErrorResponse(message, status, []), eTag: null);

    /// <summary>Gets the HTTP status, which is also the body's <c>code</c>.</summary>
    public int StatusCode => Body.Code;

    /// <summary>Gets the error body.</summary>
    public OpenEhrErrorResponse Body { get; }

    /// <summary>Gets the <c>ETag</c> header value, or null when the response carries none.</summary>
    public string? ETag { get; }

    /// <inheritdoc />
    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        if (ETag is not null)
        {
            httpContext.Response.Headers.ETag = ETag;
        }

        return OpenEhrErrors.WriteAsync(httpContext, Body, httpContext.RequestAborted);
    }
}
