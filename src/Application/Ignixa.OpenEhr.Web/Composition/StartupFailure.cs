// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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
internal static class StartupFailure
{
    /// <summary>
    /// Returns a task that completes when <paramref name="start"/> completes with no failure, is canceled with
    /// <paramref name="cancellationToken"/> when <paramref name="start"/> is canceled and that token is, and is faulted
    /// with an <see cref="InvalidOperationException"/> of fixed text and no inner exception otherwise: the failure
    /// message <paramref name="start"/> returned or, if it faulted or was canceled without the start token (it is
    /// expected to log and return its failures, so only a programmer error gets here), <paramref name="unexpectedFailure"/>.
    /// </summary>
    /// <param name="start">The start, returning null when it succeeded and a fixed failure message when it did not.</param>
    /// <param name="unexpectedFailure">The fixed message for a fault of <paramref name="start"/> itself.</param>
    /// <param name="cancellationToken">The host's start token, which <paramref name="start"/> observes.</param>
    public static Task Surface(Task<string?> start, string unexpectedFailure, CancellationToken cancellationToken) =>
        start.ContinueWith(
            completed => Outcome(completed, unexpectedFailure, cancellationToken),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default).Unwrap();

    private static Task Outcome(Task<string?> completed, string unexpectedFailure, CancellationToken cancellationToken)
    {
        switch (completed.Status)
        {
            case TaskStatus.RanToCompletion:
#pragma warning disable CA1849 // The task has run to completion: Result does not block.
                return completed.Result is { } failure ? Failed(failure) : Task.CompletedTask;
#pragma warning restore CA1849
            case TaskStatus.Canceled:
                // Not the canceled start itself: awaiting it would rethrow the cancellation thrown in our code, frames and all.
                return cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Failed(unexpectedFailure);
            default:
                // Observes the fault, whose text and frames the fixed failure replaces, so it is not reported unobserved.
                _ = completed.Exception;
                return Failed(unexpectedFailure);
        }
    }

    private static Task Failed(string message) => Task.FromException(new InvalidOperationException(message));
}
