// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Errors;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Hands the host the outcome of a lifecycle service's start without a stack frame of this repository's code.
/// </summary>
/// <remarks>
/// The host logs the exception a starting service fails with ("Hosting failed to start") with its stack trace, a
/// cancellation of the start included. An exception thrown in our code records our frames, and with the embedded symbols
/// each names its source file, build path and line. The outcome is therefore never an exception thrown in our code: a
/// failure is an <see cref="InvalidOperationException"/> the returned task is faulted with, and a cancellation is a
/// fresh cancellation of the start token, so the stack trace of what the host awaits starts in framework code.
/// </remarks>
internal static partial class StartupFailure
{
    /// <summary>
    /// Returns a task that completes when <paramref name="start"/> completes with no failure, is canceled with
    /// <paramref name="cancellationToken"/> when <paramref name="start"/> is canceled and that token is, and is faulted
    /// with an <see cref="InvalidOperationException"/> of fixed text and no inner exception otherwise: the failure
    /// message <paramref name="start"/> returned or, if it faulted or was canceled without the start token (it is
    /// expected to log and return its failures, so only a programmer error gets here), <paramref name="unexpectedFailure"/>.
    /// A fault is logged to <paramref name="logger"/> as the type of every exception in it, nothing more (event 4), and so is
    /// a cancellation without the start token (event 5).
    /// </summary>
    /// <param name="start">The start, returning null when it succeeded and a fixed failure message when it did not.</param>
    /// <param name="unexpectedFailure">The fixed message for a fault of <paramref name="start"/> itself.</param>
    /// <param name="logger">The starting service's log.</param>
    /// <param name="cancellationToken">The host's start token, which <paramref name="start"/> observes.</param>
    public static Task Surface(Task<string?> start, string unexpectedFailure, ILogger logger, CancellationToken cancellationToken) =>
        start.ContinueWith(
            completed => Outcome(completed, unexpectedFailure, logger, cancellationToken),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default).Unwrap();

    private static Task Outcome(Task<string?> completed, string unexpectedFailure, ILogger logger, CancellationToken cancellationToken)
    {
        switch (completed.Status)
        {
            case TaskStatus.RanToCompletion:
#pragma warning disable CA1849 // The task has run to completion: Result does not block.
                return completed.Result is { } failure ? Failed(failure) : Task.CompletedTask;
#pragma warning restore CA1849
            case TaskStatus.Canceled:
                // Not the canceled start itself: awaiting it would rethrow the cancellation thrown in our code, frames and all.
                if (cancellationToken.IsCancellationRequested)
                {
                    return Task.FromCanceled(cancellationToken);
                }

                LogCancellation(logger, completed);
                return Failed(unexpectedFailure);
            default:
                // Reading Exception observes the fault, so it is not reported unobserved; its text and frames are replaced.
                LogFault(logger, completed.Exception!);
                return Failed(unexpectedFailure);
        }
    }

    private static Task Failed(string message) => Task.FromException(new InvalidOperationException(message));

    // The fault may be the log failing, so logging it can fail too. That failure is dropped: escaping, it would fault
    // the task the host awaits with an exception thrown here, frames and all, and startup fails with the fixed text anyway.
    private static void LogFault(ILogger logger, AggregateException fault)
    {
        try
        {
            UnexpectedFault(logger, string.Join(", ", fault.InnerExceptions.Select(ExceptionDescription.TypeNames)));
        }
        catch (Exception)
        {
        }
    }

    // A canceled task carries its cancellation only for its awaiter, so it is observed here, never rethrown, and logged as
    // the types of its chain, like a fault; a failure to log it is dropped for the same reason as LogFault's.
    private static void LogCancellation(ILogger logger, Task<string?> canceled)
    {
        try
        {
#pragma warning disable CA1849 // The task has completed (canceled): GetResult does not block, it throws the cancellation.
            canceled.GetAwaiter().GetResult();
#pragma warning restore CA1849
        }
        catch (OperationCanceledException cancellation)
        {
            try
            {
                UnexpectedCancellation(logger, ExceptionDescription.TypeNames(cancellation));
            }
            catch (Exception)
            {
            }
        }
    }

    // Event 4 in the category of the starting service, whose own events are 1 to 3.
    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Error,
        Message = "Starting faulted unexpectedly; the host will not start. Exception types: {ExceptionTypes}.")]
    private static partial void UnexpectedFault(ILogger logger, string exceptionTypes);

    // Event 5, beside event 4: a start that ended canceled although the start token was not canceled.
    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Error,
        Message = "Starting was canceled although the host did not ask it to stop; the host will not start. Exception types: {ExceptionTypes}.")]
    private static partial void UnexpectedCancellation(ILogger logger, string exceptionTypes);
}
