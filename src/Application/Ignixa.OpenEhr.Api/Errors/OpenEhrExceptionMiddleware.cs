// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data.Common;
using System.Diagnostics;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application.Templates;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;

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
/// and only a Debug entry of its types and the trace id; once the response has started, after the Error entry; and when
/// writing the error body itself fails, after an Error entry describing that write failure the same way (types, trace id
/// and frames), unless the client aborted during the write, which is handled as any client abort. Only the write itself
/// is guarded; a failure of the logging or header handling around it is not caught. The failure that ends a request in a
/// 500 or an abort (not a malformed request answered with its 4xx) is named by its type, never its message, as the
/// request's <c>error.type</c> on hosting's request metrics and on the current activity, whose status becomes Error. A
/// malformed request the server or an endpoint rejects (<see cref="BadHttpRequestException"/>, such as a body over the
/// limit) keeps the <c>Vary</c> the negotiation filter set, and no other header of the response it replaces.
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
    private const string ErrorTypeTag = "error.type";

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
            EndClientAbortedRequest(context, exception);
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
                TagFailure(context, exception);
                context.Abort();

                return;
            }

            await WriteErrorAsync(context, exception);
        }
    }

    // Hosting tags its request metric (http.server.request.duration) with the type of an exception that leaves the
    // pipeline, as error.type, and tracing instrumentation records such an exception on the request's activity. None
    // leaves this middleware, so it tags the failure it handled on both, by type only (a message can carry values), and
    // sets the activity's status to Error without a description. The first failure handled for the request names it: a
    // failure writing its error body does not replace it. Hosting itself never tags a status; without this tag, only
    // OpenTelemetry's ASP.NET Core instrumentation would, with the status (500) for a 5xx, on the metric (a startup
    // filter) and on the activity, and it does so only when no error.type is there yet.
    private static void TagFailure(HttpContext context, Exception exception)
    {
        string? errorType = exception.GetType().FullName;
        if (context.Features.Get<IHttpMetricsTagsFeature>() is { } metrics && !metrics.Tags.Any(tag => tag.Key == ErrorTypeTag))
        {
            metrics.Tags.Add(new(ErrorTypeTag, errorType));
        }

        if (Activity.Current is { } activity && activity.GetTagItem(ErrorTypeTag) is null)
        {
            activity.SetTag(ErrorTypeTag, errorType);
            activity.SetStatus(ActivityStatusCode.Error);
        }
    }

    // A client that has gone away cannot receive an error body, whatever the failure looks like (cancellation, I/O reset).
    private static bool IsClientAbort(HttpContext context) => context.RequestAborted.IsCancellationRequested;

    // Nothing can reach the client. An escaping exception, even a cancellation, would reach the host's diagnostic
    // listeners (and, but for a cancellation, Kestrel's log) with its stack; the request is ended without one.
    private void EndClientAbortedRequest(HttpContext context, Exception exception)
    {
        logger.LogDebug(
            "The request was aborted during a failure; trace id {TraceId}. Exception types: {ExceptionTypes}.",
            context.TraceIdentifier,
            ExceptionDescription.TypeNames(exception));
        TagFailure(context, exception);
        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
        }

        context.Abort();
    }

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
            TagFailure(context, exception);
            context.Abort();

            return Task.CompletedTask;
        }

        logger.LogError(
            "A database operation failed; trace id {TraceId}. Exception types: {ExceptionTypes}. Database error numbers: {DatabaseErrorNumbers}.",
            traceId,
            exceptionTypes,
            errorNumbers);
        TagFailure(context, exception);
        context.Response.Clear();

        return WriteUnexpectedErrorAsync(context);
    }

    private Task WriteErrorAsync(HttpContext context, Exception exception)
    {
        // The pipeline may have set partial headers (Allow, ETag, Location, content type) for a response it never wrote.
        // Vary is not one of them: the negotiation filter names Accept before the handler runs, and the 413 for a body
        // over the limit is the handler's, so the error still depends on Accept and a cache must keep keying on it.
        StringValues vary = exception is BadHttpRequestException ? context.Response.Headers.Vary : default;
        context.Response.Clear();

        if (exception is BadHttpRequestException badRequest)
        {
            context.Response.Headers.Vary = vary;
            logger.LogDebug("Rejected a malformed request with status {StatusCode}; trace id {TraceId}.", badRequest.StatusCode, context.TraceIdentifier);

            return WriteBodyAsync(context, badRequest.StatusCode, OpenEhrErrors.GenericMessage(badRequest.StatusCode));
        }

        // A stored operational template that no longer parses (the store holds text upload never accepted, or the parser
        // has changed) surfaces from the Application's TemplateCatalog, and one no encoding can write from the template
        // encoder. Both are server faults with fixed messages; the body is fixed too and never carries the reason, which
        // would quote the OPT. Other XML or encoder failures are no evidence of a stored template and are unexpected.
        if (exception is StoredTemplateUnparseableException or StoredTemplateUnencodableException)
        {
            LogStoredTemplateFailure(context, exception);
            TagFailure(context, exception);

            return WriteBodyAsync(
                context,
                StatusCodes.Status500InternalServerError,
                $"A stored template could not be read. Trace id: {context.TraceIdentifier}");
        }

        logger.LogError(
            "Unhandled exception; trace id {TraceId}. Exception types: {ExceptionTypes}. Stack frames:{StackFrames}",
            context.TraceIdentifier,
            ExceptionDescription.TypeNames(exception),
            ExceptionDescription.StackFrames(exception));
        TagFailure(context, exception);

        return WriteUnexpectedErrorAsync(context);
    }

    // An unparseable stored template is named by its tenant and template id, so an operator can find the stored text (for
    // example one a parser upgrade's tighter bounds no longer accept); a template id is unique only within its tenant. The
    // tenant is the one the tenant resolution middleware set on this request, read without throwing (a request that never
    // resolved one has none). The id is the tenant's identifier for the template, not the OPT's content, and never reaches
    // the response. It is client-supplied text, so the exception carries it already escaped and bounded for a log
    // (StoredTemplateUnparseableException.TemplateId).
    private void LogStoredTemplateFailure(HttpContext context, Exception exception)
    {
        if (exception is StoredTemplateUnparseableException unparseable)
        {
            string tenantId = context.Features.Get<TenantContext>() is { } tenant ? tenant.TenantId.ToString() : "unresolved";
            logger.LogError(
                "A stored template could not be read; trace id {TraceId}. Tenant id: {TenantId}. Template id: {TemplateId}. Exception types: {ExceptionTypes}. Stack frames:{StackFrames}",
                context.TraceIdentifier,
                tenantId,
                unparseable.TemplateId,
                ExceptionDescription.TypeNames(exception),
                ExceptionDescription.StackFrames(exception));
            return;
        }

        logger.LogError(
            "A stored template could not be read; trace id {TraceId}. Exception types: {ExceptionTypes}. Stack frames:{StackFrames}",
            context.TraceIdentifier,
            ExceptionDescription.TypeNames(exception),
            ExceptionDescription.StackFrames(exception));
    }

    private Task WriteUnexpectedErrorAsync(HttpContext context) =>
        WriteBodyAsync(context, StatusCodes.Status500InternalServerError, $"An unexpected error occurred. Trace id: {context.TraceIdentifier}");

    // Writing the error body can fail in turn (the body stream fails, the client goes away mid-write). That failure cannot
    // become a body either, and escaping it would hand the host its stack; it is ended like the others without a body.
    private async Task WriteBodyAsync(HttpContext context, int status, string message)
    {
        try
        {
            await OpenEhrErrors.WriteAsync(context, status, message, context.RequestAborted);
        }
        catch (Exception exception) when (IsClientAbort(context))
        {
            EndClientAbortedRequest(context, exception);
        }
        catch (Exception exception)
        {
            logger.LogError(
                "Writing the error response failed; trace id {TraceId}. Exception types: {ExceptionTypes}. Stack frames:{StackFrames}",
                context.TraceIdentifier,
                ExceptionDescription.TypeNames(exception),
                ExceptionDescription.StackFrames(exception));
            TagFailure(context, exception);
            context.Abort();
        }
    }
}
