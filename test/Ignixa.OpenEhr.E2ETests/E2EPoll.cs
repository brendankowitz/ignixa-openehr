// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// A bounded wait for what the stack does on its own schedule (the FHIR sync job runs every few seconds). There is no
/// fixed sleep: the condition is asked again every half second until it holds or the bound is reached.
/// </summary>
internal static class E2EPoll
{
    /// <summary>How long a scenario waits for the sync job: a write reaches openEHR in about 6 s and a failed receipt in about 10 s.</summary>
    public static readonly TimeSpan SyncBound = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Asks <paramref name="probe"/> until it returns a value and returns it. The probe gets a token that is canceled at
    /// the bound, so a request in flight then is abandoned rather than outliving it.
    /// </summary>
    /// <param name="awaited">What is awaited, as the failure names it: "the EHR of Patient p1", say.</param>
    /// <param name="probe">Answers the value once the condition holds, else null.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <exception cref="TimeoutException">The bound (<see cref="SyncBound"/>) was reached first; the message names <paramref name="awaited"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was canceled first (a scenario's own timeout, say); the message names <paramref name="awaited"/>,
    /// the original cancellation is the inner exception, and <see cref="OperationCanceledException.CancellationToken"/> is the caller's.
    /// </exception>
    public static async Task<T> UntilAsync<T>(string awaited, Func<CancellationToken, Task<T?>> probe, CancellationToken cancellationToken)
        where T : class
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(SyncBound);
        try
        {
            while (true)
            {
                if (await probe(deadline.Token) is { } value)
                {
                    return value;
                }

                await Task.Delay(Pause, deadline.Token);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Gave up after {SyncBound.TotalSeconds} s waiting for {awaited}.");
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException($"The caller canceled the wait for {awaited}.", exception, cancellationToken);
        }
    }
}
