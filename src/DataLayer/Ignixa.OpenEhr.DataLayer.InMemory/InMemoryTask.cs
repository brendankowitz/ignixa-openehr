// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.InMemory;

/// <summary>
/// Runs the synchronous in-memory work behind a <see cref="Task{TResult}"/>-returning port. Failures, including
/// argument errors, are delivered through the returned task, as an asynchronous (SQL) implementation delivers them,
/// so callers see one behaviour whichever store is configured.
/// </summary>
internal static class InMemoryTask
{
    public static Task<T> Run<T>(Func<T> operation, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }

        try
        {
            return Task.FromResult(operation());
        }
        catch (Exception exception)
        {
            // Not swallowed: the exception is rethrown when the task is awaited.
            return Task.FromException<T>(exception);
        }
    }
}
