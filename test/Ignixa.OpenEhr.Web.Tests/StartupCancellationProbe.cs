// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Hosting;

namespace Ignixa.OpenEhr.Web.Tests;

internal sealed class StartupCancellationProbe
{
    private static readonly TimeSpan Budget = TimeSpan.FromMinutes(2);

    private readonly Stopwatch _elapsed = new();
    private readonly ConcurrentQueue<string> _milestones = new();
    private readonly TaskCompletionSource<IHostApplicationLifetime> _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationToken _cleanupToken;
    private RecordingLoggerProvider? _logs;

    public async Task WaitForHostCancellationAsync(IHostApplicationLifetime lifetime, CancellationToken cancellationToken)
    {
        using CancellationTokenSource release = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cleanupToken);
        await using CancellationTokenRegistration registration = cancellationToken.Register(() => Mark("host startup token canceled"));

        Mark("service entered");
        _entered.SetResult(lifetime);
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, release.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
    }

    public async Task RunAsync(Func<WebFactory> createFactory, Action<WebFactory, Exception> assert, CancellationToken cancellationToken)
    {
        using CancellationTokenSource cleanup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _cleanupToken = cleanup.Token;
        _elapsed.Start();
        Task deadline = Task.Delay(Budget, _cleanupToken);
        Task scenario = Task.Run(() => RunScenarioAsync(createFactory, assert), CancellationToken.None);
        try
        {
            Task completed = await Task.WhenAny(scenario, deadline);
            cancellationToken.ThrowIfCancellationRequested();
            if (completed == deadline || _elapsed.Elapsed >= Budget)
            {
                throw DeadlineExceeded();
            }

            await scenario;
        }
        finally
        {
            await cleanup.CancelAsync();
            // The scenario still owns the factory on timeout; don't dispose it on a competing thread.
            if (!scenario.IsCompletedSuccessfully)
            {
                ObserveLateFault(scenario);
            }
        }
    }

    private async Task RunScenarioAsync(Func<WebFactory> createFactory, Action<WebFactory, Exception> assert)
    {
        _cleanupToken.ThrowIfCancellationRequested();
        await using WebFactory factory = createFactory();
        Volatile.Write(ref _logs, factory.Logs);
        Task starting = Task.Run(() => factory.CreateClient().Dispose(), _cleanupToken);
        await Task.WhenAny(_entered.Task, starting);
        if (!_entered.Task.IsCompleted)
        {
            await starting;
            throw new InvalidOperationException("Host startup completed without entering the expected startup service.");
        }

        IHostApplicationLifetime lifetime = await _entered.Task;
        Mark("test resumed");
        _cleanupToken.ThrowIfCancellationRequested();
        Mark("StopApplication called");
        lifetime.StopApplication();
        Exception exception = await Should.ThrowAsync<Exception>(starting);
        _cleanupToken.ThrowIfCancellationRequested();
        assert(factory, exception);
    }

    private TimeoutException DeadlineExceeded()
    {
        RecordingLoggerProvider? logs = Volatile.Read(ref _logs);
        string[] events = logs is null ? [] : [.. logs.Entries.TakeLast(20).Select(entry =>
            $"{entry.Level} {entry.Category} event {entry.EventId.Id}")];
        string progress = events.Length == 0 ? "(no entries)" : string.Join(Environment.NewLine, events);
        string timeline = string.Join(Environment.NewLine, _milestones);
        return new TimeoutException(
            $"Startup cancellation test exceeded {Budget.TotalSeconds} seconds. Milestones (missing = not observed):"
            + $"{Environment.NewLine}{timeline}{Environment.NewLine}Recent host events:{Environment.NewLine}{progress}");
    }

    private void Mark(string stage) => _milestones.Enqueue($"{_elapsed.ElapsedMilliseconds} ms: {stage}");

    private static void ObserveLateFault(Task scenario) => _ = ObserveCompletionAsync(scenario);

    private static async Task ObserveCompletionAsync(Task scenario) =>
        await scenario.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
}
