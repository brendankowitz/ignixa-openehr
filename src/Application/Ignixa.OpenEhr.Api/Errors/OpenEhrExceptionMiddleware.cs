// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Api.Errors;

/// <summary>
/// Outermost Api middleware: turns exceptions into openEHR error bodies. It never writes an exception message, type
/// or stack trace to the response; those go to the log only.
/// </summary>
public sealed class OpenEhrExceptionMiddleware(RequestDelegate next, ILogger<OpenEhrExceptionMiddleware> logger)
{
    /// <summary>Runs the rest of the pipeline and converts failures into error responses.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            await next(context);
        }
        catch (Exception exception) when (!IsClientAbort(exception, context))
        {
            if (context.Response.HasStarted)
            {
                logger.LogError(exception, "Unhandled exception after the response started; trace id {TraceId}.", context.TraceIdentifier);
                throw;
            }

            await WriteErrorAsync(context, exception);
        }
    }

    private static bool IsClientAbort(Exception exception, HttpContext context) =>
        exception is OperationCanceledException && context.RequestAborted.IsCancellationRequested;

    private Task WriteErrorAsync(HttpContext context, Exception exception)
    {
        // The pipeline may have set partial headers for a body it never wrote.
        context.Response.ContentLength = null;
        context.Response.ContentType = null;

        if (exception is BadHttpRequestException badRequest)
        {
            logger.LogDebug("Rejected a malformed request with status {StatusCode}; trace id {TraceId}.", badRequest.StatusCode, context.TraceIdentifier);

            return OpenEhrErrors.WriteAsync(context, badRequest.StatusCode, OpenEhrErrors.GenericMessage(badRequest.StatusCode), context.RequestAborted);
        }

        logger.LogError(exception, "Unhandled exception; trace id {TraceId}.", context.TraceIdentifier);

        return OpenEhrErrors.WriteAsync(
            context,
            StatusCodes.Status500InternalServerError,
            $"An unexpected error occurred. Trace id: {context.TraceIdentifier}",
            context.RequestAborted);
    }
}
