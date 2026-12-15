// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Hands the host the outcome of a lifecycle service's start without a stack frame of this repository's code.
/// </summary>
/// <remarks>
/// The host logs the exception a starting service fails with ("Hosting failed to start") with its stack trace. An
/// exception thrown in our code records our frames, and with the embedded symbols each names its source file, build path
/// and line. The failure is therefore an <see cref="InvalidOperationException"/> that is never thrown: the returned task
/// is faulted with it, so its stack trace starts where the host awaits the task, in framework code.
/// </remarks>
internal static class StartupFailure
{
    /// <summary>
    /// Returns a task that completes when <paramref name="start"/> completes with no failure, is canceled when it is
    /// canceled, and is faulted with an <see cref="InvalidOperationException"/> of fixed text and no inner exception
    /// otherwise: the failure message <paramref name="start"/> returned or, if it faulted (it is expected to log and
    /// return its failures, so only a programmer error gets here), <paramref name="unexpectedFailure"/>.
    /// </summary>
    /// <param name="start">The start, returning null when it succeeded and a fixed failure message when it did not.</param>
    /// <param name="unexpectedFailure">The fixed message for a fault of <paramref name="start"/> itself.</param>
    public static Task Surface(Task<string?> start, string unexpectedFailure) =>
        start.ContinueWith(
            completed => Outcome(completed, unexpectedFailure),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default).Unwrap();

    private static Task Outcome(Task<string?> completed, string unexpectedFailure)
    {
        switch (completed.Status)
        {
            case TaskStatus.RanToCompletion:
#pragma warning disable CA1849 // The task has run to completion: Result does not block.
                return completed.Result is { } failure ? Failed(failure) : Task.CompletedTask;
#pragma warning restore CA1849
            case TaskStatus.Canceled:
                return completed;
            default:
                // Observes the fault, whose text and frames the fixed failure replaces, so it is not reported unobserved.
                _ = completed.Exception;
                return Failed(unexpectedFailure);
        }
    }

    private static Task Failed(string message) => Task.FromException(new InvalidOperationException(message));
}
