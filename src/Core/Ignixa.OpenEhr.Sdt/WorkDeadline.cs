// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// The elapsed-time safety net and cancellation of one operation, shared by the format ledger and the web template
/// budget. The start is read from the work clock on creation. <see cref="Charge"/> checks the tokens on every call, then
/// reads the clock on the first call and on every 64th call (calls 1, 64, 128, …, counted in calls, not work units); <see cref="Poll"/>
/// always reads it. No timer or task: running work is never interrupted, only refused at its next poll. Call-local and
/// not thread-safe.
/// </summary>
internal sealed class WorkDeadline
{
    private const long PollMask = 63;

    private readonly TimeProvider _clock;
    private readonly TimeSpan _maxElapsedTime;
    private readonly CancellationToken _operationToken;
    private readonly CancellationToken _optionsToken;
    private readonly long _start;
    private long _charges;

    /// <summary>
    /// Starts the budget. <paramref name="operationToken"/>, an operation's own token, is checked before
    /// <paramref name="optionsToken"/>, so when both are canceled the exception carries the operation's.
    /// </summary>
    public WorkDeadline(TimeProvider clock, TimeSpan maxElapsedTime, CancellationToken optionsToken, CancellationToken operationToken = default)
    {
        _clock = clock;
        _maxElapsedTime = maxElapsedTime;
        _optionsToken = optionsToken;
        _operationToken = operationToken;
        _start = clock.GetTimestamp();
    }

    /// <summary>Checks the tokens, then on the first call and every 64th call (1, 64, 128, …) whether the time has run out.</summary>
    /// <returns><see langword="true"/> when this call polled and the elapsed time reached the limit.</returns>
    /// <exception cref="OperationCanceledException">A token is canceled.</exception>
    public bool Charge()
    {
        ThrowIfCanceled();
        long call = ++_charges;
        return (call == 1 || (call & PollMask) == 0) && HasExpired();
    }

    /// <summary>Checks the tokens, then whether the time has run out, whatever the number of charges.</summary>
    /// <returns><see langword="true"/> when the elapsed time reached the limit.</returns>
    /// <exception cref="OperationCanceledException">A token is canceled.</exception>
    public bool Poll()
    {
        ThrowIfCanceled();
        return HasExpired();
    }

    /// <summary>Throws when either token is canceled, carrying the operation's token first.</summary>
    /// <exception cref="OperationCanceledException">A token is canceled.</exception>
    public void ThrowIfCanceled()
    {
        _operationToken.ThrowIfCancellationRequested();
        _optionsToken.ThrowIfCancellationRequested();
    }

    /// <summary>Time left at a timestamp already read from the work clock.</summary>
    internal TimeSpan RemainingAt(long timestamp) => _maxElapsedTime - _clock.GetElapsedTime(_start, timestamp);

    private bool HasExpired() => RemainingAt(_clock.GetTimestamp()) <= TimeSpan.Zero;
}
