// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>Cumulative work-unit and pattern-time limits for a sequence of composition validations.</summary>
/// <remarks>Use one instance per batch. Do not share it between concurrent calls.</remarks>
public sealed class TemplateValidationWorkBudget
{
    private TimeSpan _remainingPatternTime = TimeSpan.FromSeconds(10);
    private int _remaining;

    /// <summary>Creates a budget with a positive number of work units.</summary>
    public TemplateValidationWorkBudget(int maxWorkUnits)
        : this(maxWorkUnits, TimeProvider.System)
    {
    }

    internal TemplateValidationWorkBudget(int maxWorkUnits, TimeProvider patternClock)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxWorkUnits);
        _remaining = maxWorkUnits;
        PatternClock = patternClock;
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
        T result;
        try
        {
            result = operation(_remainingPatternTime);
        }
        finally
        {
            var elapsed = PatternClock.GetElapsedTime(start);
            _remainingPatternTime -= elapsed;
            observeElapsed?.Invoke(elapsed);
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (_remainingPatternTime <= TimeSpan.Zero)
        {
            throw new PatternLimitExceededException();
        }

        return result;
    }

#pragma warning disable CA1064 // Internal unwind translated to a fixed refusal by validation callers.
    internal sealed class PatternLimitExceededException : Exception;
#pragma warning restore CA1064
}
