// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Aql.Ast;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Errors;

/// <summary>
/// The one mapping from an <see cref="OpenEhrProblem"/> to the HTTP answer, following the endpoint table on
/// <see cref="OpenEhrProblem"/> except that an endpoint whose ITS-REST response set lists no 422 answers
/// <see cref="OpenEhrProblem.Unprocessable"/> 400 (<see cref="OpenEhrProblemContext.UnprocessableAsBadRequest"/>). Every
/// endpoint answers a problem through <see cref="ToResult"/>.
/// </summary>
/// <remarks>
/// <list type="table">
/// <listheader><term>Problem</term><description>Status, message and headers</description></listheader>
/// <item><term>EhrNotFound</term><description>404, fixed message.</description></item>
/// <item><term>NotFound</term><description>404, the handler's message.</description></item>
/// <item><term>AlreadyExists</term><description>409, the handler's message.</description></item>
/// <item><term>VersionConflict</term><description>412 and <c>ETag</c> for <see cref="OpenEhrProblemContext.IfMatchUpdate"/>, else 409; the handler's message.</description></item>
/// <item><term>NotLatest</term><description>409; <c>ETag</c> for <see cref="OpenEhrProblemContext.DirectDelete"/>; the handler's message.</description></item>
/// <item><term>NotModifiable</term><description>409, fixed message.</description></item>
/// <item><term>Invalid</term><description>400, fixed message, <c>errors[]</c> from the problem (bounded, see below).</description></item>
/// <item><term>Unprocessable</term><description>422, or 400 for <see cref="OpenEhrProblemContext.UnprocessableAsBadRequest"/> (an endpoint whose ITS-REST response set lists no 422); either way the same fixed message and <c>errors[]</c> from the problem (bounded, see below).</description></item>
/// <item><term>NotSupported</term><description>501, the handler's message.</description></item>
/// <item><term>ServiceUnavailable</term><description>503, the handler's message, <c>Retry-After: 1</c>.</description></item>
/// <item><term>QueryTimeout</term><description>408, the handler's message, no <c>Retry-After</c>.</description></item>
/// <item><term>AqlUnsupported</term><description>400, fixed message, one fixed error per reason code, optional defined <c>unsupportedFeature</c> name.</description></item>
/// </list>
/// The handlers' messages and errors never quote client values (the Application contract), so they are written as they
/// are. Each error becomes a <c>DV_CODED_TEXT</c> in the <c>local</c> terminology whose code is the status. At most the
/// first 100 errors, and at most 64 KiB of their UTF-8 text, are written; when any is left out, one more item,
/// <see cref="ErrorsOmittedMessage"/>, says so.
/// </remarks>
public static class OpenEhrProblemResults
{
    /// <summary>The message of <see cref="OpenEhrProblem.EhrNotFound"/>.</summary>
    public const string EhrNotFoundMessage = "The EHR was not found.";

    /// <summary>The message of <see cref="OpenEhrProblem.NotModifiable"/>.</summary>
    public const string NotModifiableMessage = "The EHR is not modifiable, so its compositions cannot be changed.";

    /// <summary>The message of <see cref="OpenEhrProblem.Invalid"/>.</summary>
    public const string InvalidMessage = "The request is not valid.";

    /// <summary>
    /// The message of <see cref="OpenEhrProblem.Unprocessable"/>, whether it is answered 422 or, where the endpoint lists no
    /// 422, 400: it names the error a content error, which the status alone then does not.
    /// </summary>
    public const string UnprocessableMessage = "The request content is not acceptable openEHR content.";

    /// <summary>The item written after the errors kept when a problem has more than the bounds allow.</summary>
    public const string ErrorsOmittedMessage = "Further errors were omitted.";

    // The Retry-After of ServiceUnavailable. The store's refusal is transient admission pressure (it waits a fraction of a
    // second for a slot before refusing), so one second is a short, fixed back-off that does not invite a retry storm.
    private const int RetryAfterSeconds = 1;

    // Bounds on the errors[] of Invalid and Unprocessable. A problem's errors grow with the request (one per bad version or
    // content node), so the answer is bounded whatever the request: the first errors in order, at most MaxErrorItems of
    // them and at most MaxErrorTextBytes of their UTF-8 text together, then ErrorsOmittedMessage when any was left out.
    // Endpoints bound their input too (a contribution's versions); this is the backstop for every problem.
    private const int MaxErrorItems = 100;
    private const int MaxErrorTextBytes = 64 * 1024;

    /// <summary>Maps <paramref name="problem"/> as the endpoint described by <paramref name="context"/> answers it.</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The problem is of a kind this mapping does not know: the closed hierarchy grew without the Api (a programmer error).
    /// </exception>
    public static OpenEhrErrorResult ToResult(OpenEhrProblem problem, OpenEhrProblemContext context)
    {
        ArgumentNullException.ThrowIfNull(problem);

        return problem switch
        {
            OpenEhrProblem.EhrNotFound => Error(StatusCodes.Status404NotFound, EhrNotFoundMessage),
            OpenEhrProblem.NotFound notFound => Error(StatusCodes.Status404NotFound, notFound.Message),
            OpenEhrProblem.AlreadyExists exists => Error(StatusCodes.Status409Conflict, exists.Message),
            OpenEhrProblem.VersionConflict conflict when context.HasFlag(OpenEhrProblemContext.IfMatchUpdate) =>
                Error(StatusCodes.Status412PreconditionFailed, conflict.Message, eTag: OpenEhrETag.Weak(conflict.LatestVersionUid.ToString())),
            OpenEhrProblem.VersionConflict conflict => Error(StatusCodes.Status409Conflict, conflict.Message),
            OpenEhrProblem.NotLatest notLatest when context.HasFlag(OpenEhrProblemContext.DirectDelete) =>
                Error(StatusCodes.Status409Conflict, notLatest.Message, eTag: OpenEhrETag.Weak(notLatest.LatestVersionUid.ToString())),
            OpenEhrProblem.NotLatest notLatest => Error(StatusCodes.Status409Conflict, notLatest.Message),
            OpenEhrProblem.NotModifiable => Error(
                StatusCodes.Status409Conflict,
                context.HasFlag(OpenEhrProblemContext.DirectoryChange)
                    ? "The EHR is not modifiable, so its directory cannot be changed."
                    : NotModifiableMessage),
            OpenEhrProblem.Invalid invalid => Error(StatusCodes.Status400BadRequest, InvalidMessage, invalid.Errors),
            OpenEhrProblem.Unprocessable unprocessable when context.HasFlag(OpenEhrProblemContext.UnprocessableAsBadRequest) =>
                Error(StatusCodes.Status400BadRequest, UnprocessableMessage, unprocessable.Errors),
            OpenEhrProblem.Unprocessable unprocessable => Error(StatusCodes.Status422UnprocessableEntity, UnprocessableMessage, unprocessable.Errors),
            OpenEhrProblem.NotSupported notSupported => Error(StatusCodes.Status501NotImplemented, notSupported.Message),
            OpenEhrProblem.ServiceUnavailable unavailable =>
                Error(StatusCodes.Status503ServiceUnavailable, unavailable.Message, retryAfterSeconds: RetryAfterSeconds),
            OpenEhrProblem.QueryTimeout timeout => Error(StatusCodes.Status408RequestTimeout, timeout.Message),
            OpenEhrProblem.AqlUnsupported unsupported => Error(
                StatusCodes.Status400BadRequest, InvalidMessage, [unsupported.Detail], unsupportedFeature: unsupported.Feature),
            OpenEhrProblem.NotAcceptable => Error(StatusCodes.Status406NotAcceptable, OpenEhrErrors.GenericMessage(StatusCodes.Status406NotAcceptable)),
            _ => throw new ArgumentOutOfRangeException(nameof(problem), problem.GetType().Name, "The Api does not map this kind of problem."),
        };
    }

    private static OpenEhrErrorResult Error(
        int status, string message, IReadOnlyList<string>? errors = null, string? eTag = null, int? retryAfterSeconds = null,
        AqlFeature? unsupportedFeature = null)
    {
        string code = status.ToString(CultureInfo.InvariantCulture);
        OpenEhrErrorItem[] items = errors is null ? [] : Items(errors, code);

        var body = new OpenEhrErrorResponse(message, status, items)
        {
            UnsupportedFeature = unsupportedFeature is { } feature ? Enum.GetName(feature) : null,
        };
        return new OpenEhrErrorResult(body, eTag, retryAfterSeconds);
    }

    private static OpenEhrErrorItem[] Items(IReadOnlyList<string> errors, string code)
    {
        List<OpenEhrErrorItem> items = new(Math.Min(errors.Count, MaxErrorItems + 1));
        long textBytes = 0;
        foreach (string error in errors)
        {
            textBytes += Encoding.UTF8.GetByteCount(error);
            if (items.Count == MaxErrorItems || textBytes > MaxErrorTextBytes)
            {
                items.Add(OpenEhrErrorItem.Local(ErrorsOmittedMessage, code));
                break;
            }

            items.Add(OpenEhrErrorItem.Local(error, code));
        }

        return [.. items];
    }
}
