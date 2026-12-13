// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>Limits concurrent AQL execution within a shared executor's lifetime.</summary>
internal sealed class AqlAdmissionLimiter
{
    private static readonly TimeSpan MaxTimerWait = TimeSpan.FromMilliseconds(int.MaxValue);
    private static readonly TimeSpan MinTimerWait = TimeSpan.FromMilliseconds(1);
    private readonly Lock _gate = new();
    private readonly Dictionary<int, int> _activeByTenant = [];
    private readonly int _globalLimit;
    private readonly int _perTenantLimit;
    private readonly TimeSpan _waitTimeout;
    private int _active;
    private TaskCompletionSource? _capacityChanged;

    public AqlAdmissionLimiter(int globalLimit, int perTenantLimit, TimeSpan waitTimeout)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(globalLimit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(perTenantLimit);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(waitTimeout, TimeSpan.Zero);

        _globalLimit = globalLimit;
        _perTenantLimit = perTenantLimit;
        _waitTimeout = waitTimeout;
    }

    /// <summary>
    /// Acquires both permits or neither. Returns null on timeout and throws on caller cancellation.
    /// The caller owns a returned lease and must dispose it, even if cancellation follows admission.
    /// Waiters are notified of capacity changes but are not served in FIFO order.
    /// </summary>
    public async ValueTask<IDisposable?> TryAcquireAsync(int tenantId, CancellationToken cancellationToken)
    {
        long? waitStarted = null;
        while (true)
        {
            Task capacityChanged;
            TimeSpan remaining;
            lock (_gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                remaining = waitStarted is long started
                    ? _waitTimeout - Stopwatch.GetElapsedTime(started)
                    : _waitTimeout;
                if (remaining <= TimeSpan.Zero)
                {
                    return null;
                }

                int activeForTenant = _activeByTenant.GetValueOrDefault(tenantId);
                if (_active < _globalLimit && activeForTenant < _perTenantLimit)
                {
                    var lease = new Lease(this, tenantId);
                    _activeByTenant[tenantId] = activeForTenant + 1;
                    _active++;
                    return lease;
                }

                waitStarted ??= Stopwatch.GetTimestamp();
                // Capture the current notification under the same lock as the eligibility check.
                capacityChanged = (_capacityChanged ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
            }

            // Bound each runtime timer, not the overall wait. Sub-millisecond timers otherwise truncate to zero.
            TimeSpan timerWait = remaining > MaxTimerWait ? MaxTimerWait : remaining < MinTimerWait ? MinTimerWait : remaining;
            try
            {
                await capacityChanged.WaitAsync(timerWait, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Recheck the monotonic deadline and caller cancellation, including after a partial timer wait.
            }
        }
    }

    private void Release(int tenantId)
    {
        lock (_gate)
        {
            _active--;
            int activeForTenant = _activeByTenant[tenantId] - 1;
            if (activeForTenant == 0)
            {
                _activeByTenant.Remove(tenantId);
            }
            else
            {
                _activeByTenant[tenantId] = activeForTenant;
            }

            TaskCompletionSource? previous = _capacityChanged;
            _capacityChanged = null;
            previous?.SetResult();
        }
    }

    private sealed class Lease(AqlAdmissionLimiter owner, int tenantId) : IDisposable
    {
        private AqlAdmissionLimiter? _owner = owner;

        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release(tenantId);
    }
}
