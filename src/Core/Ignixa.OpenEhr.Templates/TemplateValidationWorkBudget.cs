// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>Cumulative work-unit and pattern-time limits for a sequence of composition validations.</summary>
/// <remarks>Use one instance per batch. Do not share it between concurrent calls.</remarks>
public sealed class TemplateValidationWorkBudget
{
    private readonly Func<long, TimeSpan>? _remainingOperationTime;
    private TimeSpan _remainingPatternTime = TimeSpan.FromSeconds(10);
    private int _remaining;

    /// <summary>Creates a budget with a positive number of work units.</summary>
    public TemplateValidationWorkBudget(int maxWorkUnits)
        : this(maxWorkUnits, TimeProvider.System)
    {
    }

    // An outer operation may narrow the window for each pattern step, using timestamps from the same clock.
    internal TemplateValidationWorkBudget(int maxWorkUnits, TimeProvider patternClock, Func<long, TimeSpan>? remainingOperationTime = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxWorkUnits);
        _remaining = maxWorkUnits;
        PatternClock = patternClock;
        _remainingOperationTime = remainingOperationTime;
    }

    internal TimeProvider PatternClock { get; }

    internal bool TrySpend(long units)
    {
        if (units > _remaining)
        {
            _remaining = 0;
            return false;
        }

        _remaining -= (int)units;
        return true;
    }

    internal T RunPattern<T>(
        Func<TimeSpan, T> operation, CancellationToken cancellationToken, Action<TimeSpan>? observeElapsed = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_remainingPatternTime <= TimeSpan.Zero)
        {
            throw new PatternLimitExceededException();
        }

        var start = PatternClock.GetTimestamp();
        var remaining = _remainingPatternTime;
        if (_remainingOperationTime is { } operationTime)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var outerRemaining = operationTime(start);
            remaining = outerRemaining < remaining ? outerRemaining : remaining;
            // Don't start expired work or pass a negative timeout to WaitAsync.
            if (remaining <= TimeSpan.Zero)
            {
                throw new PatternLimitExceededException();
            }
        }

        T result;
        long end;
        try
        {
            result = operation(remaining);
        }
        finally
        {
            end = PatternClock.GetTimestamp();
            var elapsed = PatternClock.GetElapsedTime(start, end);
            _remainingPatternTime -= elapsed;
            observeElapsed?.Invoke(elapsed);
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (_remainingPatternTime <= TimeSpan.Zero || _remainingOperationTime?.Invoke(end) <= TimeSpan.Zero)
        {
            throw new PatternLimitExceededException();
        }

        return result;
    }

#pragma warning disable CA1064 // Internal unwind translated to a fixed refusal by validation callers.
    internal sealed class PatternLimitExceededException : Exception;
#pragma warning restore CA1064
}
