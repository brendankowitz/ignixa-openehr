// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Threading.Channels;

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// A synchronization context that holds every continuation posted to it until the test runs it, so a test can act
/// between an awaited task's completion and the code that follows the await, deterministically. Code started through
/// <see cref="Run{T}"/> posts its continuations here (an await captures the context current when it suspends), and
/// each continuation runs with this context current again. <see cref="SynchronizationContext.Send"/> is not supported.
/// Thread-safe.
/// </summary>
public sealed class QueueingSynchronizationContext : SynchronizationContext
{
    private readonly Channel<Action> _posted = Channel.CreateUnbounded<Action>();

    /// <summary>Runs <paramref name="action"/> on the calling thread with this context current, and returns its result.</summary>
    public T Run<T>(Func<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        SynchronizationContext? previous = Current;
        SetSynchronizationContext(this);
        try
        {
            return action();
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }

    /// <summary>
    /// Waits up to <paramref name="guard"/> for the next continuation posted and returns it, unrun: invoking the returned
    /// action runs it on the calling thread with this context current.
    /// </summary>
    /// <exception cref="TimeoutException">Nothing was posted within <paramref name="guard"/>.</exception>
    public async Task<Action> NextAsync(TimeSpan guard)
    {
        using var timeout = new CancellationTokenSource(guard);
        Action continuation;
        try
        {
            continuation = await _posted.Reader.ReadAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException("No continuation was posted to the synchronization context in time.");
        }

        return () => Run(() =>
        {
            continuation();
            return true;
        });
    }

    /// <summary>Runs each continuation posted, as it arrives, until <paramref name="task"/> completes.</summary>
    /// <exception cref="TimeoutException">Nothing was posted within <paramref name="guard"/> while the task was still running.</exception>
    public async Task RunUntilCompletedAsync(Task task, TimeSpan guard)
    {
        ArgumentNullException.ThrowIfNull(task);
        while (!task.IsCompleted)
        {
            (await NextAsync(guard))();
        }
    }

    public override void Post(SendOrPostCallback d, object? state) => _posted.Writer.TryWrite(() => d(state));

    public override void Send(SendOrPostCallback d, object? state) =>
        throw new NotSupportedException("The queueing synchronization context only holds posted continuations.");

    public override SynchronizationContext CreateCopy() => this;
}
