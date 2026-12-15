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
/// or stack trace to the response, and never logs an exception's messages or the exception itself (a provider would
/// render every message and, with symbols deployed, source file names): a failure is logged as the type of every
/// exception in its chain, its stack frames as method signatures and, for a database failure (a <see cref="DbException"/>
/// anywhere in the chain, whose messages can name the server, database or login), its error numbers instead of the frames
/// (<see cref="ExceptionDescription"/>). No failure leaves this middleware as itself, since the server logs what escapes:
/// after a client abort (whatever the failure, a cancellation included) it leaves as a fresh
/// <see cref="OperationCanceledException"/> of the request, with no body and only a Debug entry of its types and the trace
/// id; once the response has started, as an <see cref="InvalidOperationException"/> of fixed text without an inner one.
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
        catch (Exception exception) when (IsClientAbort(context))
        {
            // Kestrel (or the developer exception page in Development) logs an escaping non-cancellation failure with its messages.
            // Replacing a failure after an abort also keeps the original text from downstream diagnostic listeners and exporters.
            logger.LogDebug(
                "The request was aborted during a failure; trace id {TraceId}. Exception types: {ExceptionTypes}.",
                context.TraceIdentifier,
                ExceptionDescription.TypeNames(exception));
            throw new OperationCanceledException(context.RequestAborted);
        }
        catch (Exception exception) when (ExceptionDescription.InvolvesDatabase(exception))
        {
            await HandleDatabaseFailureAsync(context, exception);
        }
        catch (Exception exception)
        {
            if (context.Response.HasStarted)
            {
                string traceId = context.TraceIdentifier;
                logger.LogError(
                    "Unhandled exception after the response started; trace id {TraceId}. Exception types: {ExceptionTypes}. Stack frames:{StackFrames}",
                    traceId,
                    ExceptionDescription.TypeNames(exception),
                    ExceptionDescription.StackFrames(exception));
                throw new InvalidOperationException($"An unhandled exception occurred after the response started; trace id {traceId}.");
            }

            await WriteErrorAsync(context, exception);
        }
    }

    // A client that has gone away cannot receive an error body, whatever the failure looks like (cancellation, I/O reset).
    private static bool IsClientAbort(HttpContext context) => context.RequestAborted.IsCancellationRequested;

    // Whatever the failure leaves as is logged by the server with its message and inner exceptions, so once the response
    // has started it leaves as an exception of fixed text without an inner one, which aborts the response.
    private Task HandleDatabaseFailureAsync(HttpContext context, Exception exception)
    {
        string traceId = context.TraceIdentifier;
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
            logger.LogError(
                "A stored template could not be read; trace id {TraceId}. Exception types: {ExceptionTypes}. Stack frames:{StackFrames}",
                context.TraceIdentifier,
                ExceptionDescription.TypeNames(exception),
                ExceptionDescription.StackFrames(exception));

            return OpenEhrErrors.WriteAsync(
                context,
                StatusCodes.Status500InternalServerError,
                $"A stored template could not be read. Trace id: {context.TraceIdentifier}",
                context.RequestAborted);
        }

        logger.LogError(
            "Unhandled exception; trace id {TraceId}. Exception types: {ExceptionTypes}. Stack frames:{StackFrames}",
            context.TraceIdentifier,
            ExceptionDescription.TypeNames(exception),
            ExceptionDescription.StackFrames(exception));

        return WriteUnexpectedErrorAsync(context);
    }

    private static Task WriteUnexpectedErrorAsync(HttpContext context) =>
        OpenEhrErrors.WriteAsync(
            context,
            StatusCodes.Status500InternalServerError,
            $"An unexpected error occurred. Trace id: {context.TraceIdentifier}",
            context.RequestAborted);
}
