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
/// (<see cref="ExceptionDescription"/>). No exception leaves this middleware, not even a fresh one of fixed text: the
/// server, the developer exception page and the host's diagnostic listeners record what escapes with its stack, whose
/// frames name source files. When no error body can be written, the request is aborted (<see cref="HttpContext.Abort"/>),
/// which the server ends as a reset connection or stream, so the client sees a failed response rather than a truncated one:
/// after a client abort (whatever the failure, a cancellation included) with the client-closed status if nothing was sent
/// and only a Debug entry of its types and the trace id; once the response has started, after the Error entry.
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
            // Nothing can reach the client. An escaping exception, even a cancellation, would reach the host's diagnostic
            // listeners (and, but for a cancellation, Kestrel's log) with its stack; the request is ended without one.
            logger.LogDebug(
                "The request was aborted during a failure; trace id {TraceId}. Exception types: {ExceptionTypes}.",
                context.TraceIdentifier,
                ExceptionDescription.TypeNames(exception));
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            }

            context.Abort();
        }
        catch (Exception exception) when (ExceptionDescription.InvolvesDatabase(exception))
        {
            await HandleDatabaseFailureAsync(context, exception);
        }
        catch (Exception exception)
        {
            if (context.Response.HasStarted)
            {
                logger.LogError(
                    "Unhandled exception after the response started; trace id {TraceId}. Exception types: {ExceptionTypes}. Stack frames:{StackFrames}",
                    context.TraceIdentifier,
                    ExceptionDescription.TypeNames(exception),
                    ExceptionDescription.StackFrames(exception));
                context.Abort();

                return;
            }

            await WriteErrorAsync(context, exception);
        }
    }

    // A client that has gone away cannot receive an error body, whatever the failure looks like (cancellation, I/O reset).
    private static bool IsClientAbort(HttpContext context) => context.RequestAborted.IsCancellationRequested;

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
            context.Abort();

            return Task.CompletedTask;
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
