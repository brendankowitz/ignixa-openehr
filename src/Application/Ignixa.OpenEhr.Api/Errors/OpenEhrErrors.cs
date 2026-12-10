// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

namespace Ignixa.OpenEhr.Api.Errors;

/// <summary>Writes openEHR error bodies. Every error the host produces goes through <see cref="WriteAsync"/>.</summary>
public static class OpenEhrErrors
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Writes an openEHR error body with the given status; the error code is the HTTP status code.</summary>
    public static Task WriteAsync(HttpContext context, int status, string message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        return WriteAsync(context, new OpenEhrErrorResponse(message, status, []), cancellationToken);
    }

    /// <summary>Writes <paramref name="body"/> with its <see cref="OpenEhrErrorResponse.Code"/> as the HTTP status.</summary>
    public static Task WriteAsync(HttpContext context, OpenEhrErrorResponse body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(body);

        context.Response.StatusCode = body.Code;

        return context.Response.WriteAsJsonAsync(
            body,
            SerializerOptions,
            "application/json; charset=utf-8",
            cancellationToken);
    }

    /// <summary>Returns the fixed, caller-safe message for a status; it never carries request or exception details.</summary>
    public static string GenericMessage(int status) => status switch
    {
        StatusCodes.Status400BadRequest => "The request is not valid.",
        StatusCodes.Status401Unauthorized => "Authentication is required to access this resource.",
        StatusCodes.Status403Forbidden => "You are not authorized to access this resource.",
        StatusCodes.Status404NotFound => "The requested resource was not found.",
        StatusCodes.Status405MethodNotAllowed => "The method is not allowed for this resource.",
        StatusCodes.Status406NotAcceptable => "The requested media type is not supported.",
        StatusCodes.Status415UnsupportedMediaType => "The request content type is not supported.",
        _ => ReasonPhrases.GetReasonPhrase(status),
    };
}
