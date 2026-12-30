// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The bounded poll honours its caller's cancellation, as a scenario's own timeout: it promptly ends the wait and the probe's
/// request in flight, and is not reported as the poll's bound. These need no stack, so they are not E2E tests and run in CI.
/// </summary>
public sealed class E2EPollTests
{
    // Far below the poll's own bound (E2EPoll.SyncBound), so a wait that ignored its caller would time out here instead.
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task GivenCanceledCallerToken_WhenUntilAsync_ThenThrowsOperationCanceledRatherThanTimeout()
    {
        using var caller = new CancellationTokenSource();
        await caller.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(
            () => E2EPoll.UntilAsync<string>("nothing", _ => Task.FromResult<string?>(null), caller.Token).WaitAsync(Promptly));
    }

    [Fact]
    public async Task GivenProbeWaitingOnItsToken_WhenTheCallerCancels_ThenTheProbeIsCanceledAndTheWaitEndsWithoutTimeout()
    {
        using var caller = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        Task<string> waiting = E2EPoll.UntilAsync<string>(
            "a probe that never answers",
            async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return null;
            },
            caller.Token);

        await Should.ThrowAsync<OperationCanceledException>(() => waiting.WaitAsync(Promptly));
    }

    [Fact]
    public async Task GivenProbeWaitingOnItsToken_WhenTheCallerCancels_ThenTheCancellationNamesWhatWasAwaitedAndKeepsTheOriginalAndTheCallersToken()
    {
        using var caller = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        Task<string> waiting = E2EPoll.UntilAsync<string>(
            "the EHR of Patient p1",
            async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return null;
            },
            caller.Token);

        // Not WaitAsync: it would rethrow its own cancellation and drop the exception under test.
        using var deadline = new CancellationTokenSource();
        Task finished = await Task.WhenAny(waiting, Task.Delay(Promptly, deadline.Token));
        await deadline.CancelAsync();
        finished.ShouldBeSameAs(waiting, "the caller's cancellation must end the wait promptly");

        // Awaited directly: Shouldly's ThrowAsync reports a canceled task as a fresh TaskCanceledException, hiding the exception under test.
        OperationCanceledException? canceled = null;
        try
        {
            await waiting;
        }
        catch (OperationCanceledException exception)
        {
            canceled = exception;
        }

        canceled.ShouldNotBeNull();
        canceled.Message.ShouldContain("the EHR of Patient p1");
        canceled.InnerException.ShouldBeAssignableTo<OperationCanceledException>();
        canceled.CancellationToken.ShouldBe(caller.Token);
    }

    [Fact]
    public async Task GivenProbeAnsweringOnItsThirdCall_WhenUntilAsync_ThenReturnsThatAnswer()
    {
        int calls = 0;

        string answer = await E2EPoll.UntilAsync(
            "the third call",
            _ => Task.FromResult(++calls == 3 ? "ready" : null),
            CancellationToken.None);

        answer.ShouldBe("ready");
        calls.ShouldBe(3);
    }
}
