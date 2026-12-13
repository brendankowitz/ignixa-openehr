// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// A synchronization context that records the managed thread id of every thread that posts a continuation to it, as
/// <see cref="SynchronizationContext.Post"/> is called, then runs the continuation on the thread pool with this context
/// current. Code started through <see cref="Run{T}"/> posts its continuations here (an await captures the context current
/// when it suspends). A post made synchronously by the thread completing an awaited task is recorded with that thread's
/// id. An optional probe runs within each post, on the posting thread, before the continuation is queued, to observe what
/// that thread holds as it posts. <see cref="SynchronizationContext.Send"/> is not supported. Thread-safe.
/// </summary>
public sealed class PostRecordingSynchronizationContext(Action? onPost = null) : SynchronizationContext
{
    private readonly ConcurrentQueue<int> _postingThreads = new();

    /// <summary>Gets the managed thread id of the thread that made each post so far, in the order they were made.</summary>
    public IReadOnlyCollection<int> PostingThreads => _postingThreads;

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

    public override void Post(SendOrPostCallback d, object? state)
    {
        _postingThreads.Enqueue(Environment.CurrentManagedThreadId);
        onPost?.Invoke();
        ThreadPool.QueueUserWorkItem(_ => Run(() =>
        {
            d(state);
            return true;
        }));
    }

    public override void Send(SendOrPostCallback d, object? state) =>
        throw new NotSupportedException("The post recording synchronization context only runs posted continuations.");

    public override SynchronizationContext CreateCopy() => this;
}
