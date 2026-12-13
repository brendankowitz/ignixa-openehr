// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data.Common;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Application.Templates;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Api.Errors;

/// <summary>
/// Outermost Api middleware: turns exceptions into openEHR error bodies. It never writes an exception message, type
/// or stack trace to the response; those go to the log only, except for a database failure (a <see cref="DbException"/>
/// anywhere in the exception's chain), whose messages can name the server, database or login: it is logged as its types
/// and error numbers only (<see cref="ExceptionDescription"/>), and never leaves this middleware as itself.
/// </summary>
/// <param name="next">The rest of the pipeline.</param>
/// <param name="logger">The log.</param>
/// <param name="databaseErrors">
/// Reads the provider's error numbers of a database failure; without one, <see cref="DbException.ErrorCode"/> is logged.
/// </param>
public sealed class OpenEhrExceptionMiddleware(
    RequestDelegate next,
    ILogger<OpenEhrExceptionMiddleware> logger,
    IDatabaseErrorDescriber? databaseErrors = null)
{
    /// <summary>Runs the rest of the pipeline and converts failures into error responses.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            await next(context);
        }
        catch (Exception exception) when (ExceptionDescription.InvolvesDatabase(exception))
        {
            await HandleDatabaseFailureAsync(context, exception);
        }
        catch (Exception exception) when (!IsClientAbort(context))
        {
            if (context.Response.HasStarted)
            {
                logger.LogError(exception, "Unhandled exception after the response started; trace id {TraceId}.", context.TraceIdentifier);
                throw;
            }

            await WriteErrorAsync(context, exception);
        }
    }

    // A client that has gone away cannot receive an error body, whatever the failure looks like (cancellation, I/O reset).
    private static bool IsClientAbort(HttpContext context) => context.RequestAborted.IsCancellationRequested;

    // Whatever the failure leaves as is logged by the server with its message and inner exceptions, so it does not leave
    // as itself: when the client has gone it leaves as a cancellation of the request (no body, no Error entry, as for any
    // failure then), and once the response has started as an exception of fixed text without an inner one, which aborts
    // the response.
    private Task HandleDatabaseFailureAsync(HttpContext context, Exception exception)
    {
        string traceId = context.TraceIdentifier;
        if (IsClientAbort(context))
        {
            throw new OperationCanceledException(context.RequestAborted);
        }

        string exceptionTypes = ExceptionDescription.TypeNames(exception);
        string errorNumbers = ExceptionDescription.DatabaseErrorNumbers(exception, databaseErrors);
        if (context.Response.HasStarted)
        {
            logger.LogError(
                "A database operation failed after the response started; trace id {TraceId}. Exception types: {ExceptionTypes}. Database error numbers: {DatabaseErrorNumbers}.",
                traceId,
                exceptionTypes,
                errorNumbers);
            throw new InvalidOperationException($"A database operation failed after the response started; trace id {traceId}.");
        }

        logger.LogError(
            "A database operation failed; trace id {TraceId}. Exception types: {ExceptionTypes}. Database error numbers: {DatabaseErrorNumbers}.",
            traceId,
            exceptionTypes,
            errorNumbers);
        context.Response.Clear();

        return WriteUnexpectedErrorAsync(context);
    }

    private Task WriteErrorAsync(HttpContext context, Exception exception)
    {
        // The pipeline may have set partial headers (Allow, ETag, Location, content type) for a response it never wrote.
        context.Response.Clear();

        if (exception is BadHttpRequestException badRequest)
        {
            logger.LogDebug("Rejected a malformed request with status {StatusCode}; trace id {TraceId}.", badRequest.StatusCode, context.TraceIdentifier);

            return OpenEhrErrors.WriteAsync(context, badRequest.StatusCode, OpenEhrErrors.GenericMessage(badRequest.StatusCode), context.RequestAborted);
        }

        // A stored operational template that no longer parses (the store holds text upload never accepted, or the parser
        // has changed) surfaces from the Application's TemplateCatalog, and one no encoding can write from the template
        // encoder. Both are server faults with fixed messages; the body is fixed too and never carries the reason, which
        // would quote the OPT. Other XML or encoder failures are no evidence of a stored template and are unexpected.
        if (exception is StoredTemplateUnparseableException or StoredTemplateUnencodableException)
        {
            logger.LogError(exception, "A stored template could not be read; trace id {TraceId}.", context.TraceIdentifier);

            return OpenEhrErrors.WriteAsync(
                context,
                StatusCodes.Status500InternalServerError,
                $"A stored template could not be read. Trace id: {context.TraceIdentifier}",
                context.RequestAborted);
        }

        logger.LogError(exception, "Unhandled exception; trace id {TraceId}.", context.TraceIdentifier);

        return WriteUnexpectedErrorAsync(context);
    }

    private static Task WriteUnexpectedErrorAsync(HttpContext context) =>
        OpenEhrErrors.WriteAsync(
            context,
            StatusCodes.Status500InternalServerError,
            $"An unexpected error occurred. Trace id: {context.TraceIdentifier}",
            context.RequestAborted);
}
