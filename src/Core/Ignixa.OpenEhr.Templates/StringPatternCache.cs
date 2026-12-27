// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using static Ignixa.OpenEhr.Templates.TemplateValidationWorkBudget;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// Shares synchronous construction by pattern text and retains a byte-weighted LRU of completed results.
/// In-progress construction is tracked separately so eviction cannot split a flight.
/// </summary>
internal sealed class StringPatternCache(
    Func<string, StringPatternCache.Matchers?> compile,
    Func<Regex, string, bool>? match = null,
    int cacheBudgetBytes = 512 * 1024 * 1024,
    int entryBudgetBytes = 32 * 1024 * 1024,
    Func<long>? readAllocatedBytes = null)
{
    // Covers the string header, result handle, entry, LRU node and share of dictionary storage.
    private const int EntryOverheadBytes = 256;
    private const int MaxPatternLength = 4096;
    private const int MaxNonBacktrackingValueLength = 65536;

    private readonly object _gate = new();
    private readonly Dictionary<string, LinkedListNode<Entry>> _results = new(StringComparer.Ordinal);
    private readonly LinkedList<Entry> _recent = new();
    private readonly Dictionary<string, TaskCompletionSource<FlightResult>> _flights = new(StringComparer.Ordinal);
    private readonly int _maxRetainableEntryBytes = Math.Min(cacheBudgetBytes, entryBudgetBytes);
    private long _retainedBytes;

    internal static Matchers? Compile(string pattern)
    {
        try
        {
            // The wrapper can make an invalid standalone pattern syntactically valid.
            _ = new Regex(pattern, RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);
            var whole = @"\A(?:" + pattern + @")\z";
            return new Matchers(
                new Regex(whole, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, Regex.InfiniteMatchTimeout),
                new Regex(whole, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    internal Matchers? Get(
        string pattern, TemplateValidationWorkBudget budget, CancellationToken cancellationToken, Action<string>? observeOptText = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (pattern.Length > MaxPatternLength)
        {
            // Never retain oversized keys, even for a deterministic refusal.
            observeOptText?.Invoke(pattern);
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }

        if (observeOptText is not null)
        {
            var hit = budget.RunPattern(_ =>
            {
                lock (_gate)
                {
                    return Touch(pattern);
                }
            }, cancellationToken);
            if (hit is not null)
            {
                return hit.Value.Matchers;
            }

            // Preserve cold-read observation for owners and waiters. The hook is outside the cache
            // lock and pattern timer: callers may do their own accounting or cancel here.
            observeOptText(pattern);
        }

        return budget.RunPattern(remaining => GetOrCompile(pattern, remaining, budget.PatternClock, cancellationToken),
            cancellationToken);
    }

    internal bool IsMatch(
        string pattern, Matchers matchers, string value, TemplateValidationWorkBudget budget, CancellationToken cancellationToken)
    {
        var regex = value.Length <= MaxNonBacktrackingValueLength ? matchers.ShortValue : matchers.LongValue;
        long allocated = 0;
        try
        {
            return budget.RunPattern(_ =>
            {
                try
                {
                    var start = ReadAllocatedBytes();
                    try
                    {
                        return match is null ? regex.IsMatch(value) : match(regex, value);
                    }
                    finally
                    {
                        allocated = ReadAllocatedBytes() - start;
                    }
                }
                catch (RegexMatchTimeoutException)
                {
                    // Do not pass through the engine's exception: it carries the pattern and value.
                    throw new PatternLimitExceededException();
                }
            }, cancellationToken);
        }
        finally
        {
            // Charge even when the budget or cancellation unwinds after the engine ran.
            if (allocated > 0)
            {
                ChargeMatch(pattern, matchers, allocated);
            }
        }
    }

    private Matchers? GetOrCompile(
        string pattern, TimeSpan remaining, TimeProvider clock, CancellationToken cancellationToken)
    {
        TaskCompletionSource<FlightResult> flight;
        bool ownsFlight;
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Touch(pattern) is { } hit)
            {
                return hit.Value.Matchers;
            }

            ownsFlight = !_flights.TryGetValue(pattern, out flight!);
            if (ownsFlight)
            {
                flight = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _flights.Add(pattern, flight);
            }
        }

        if (!ownsFlight)
        {
            FlightResult result;
            try
            {
                result = flight.Task.WaitAsync(remaining, clock, cancellationToken).GetAwaiter().GetResult();
            }
            catch (TimeoutException)
            {
                throw new PatternLimitExceededException();
            }

            result.Fault?.Throw();
            return result.Matchers;
        }

        Matchers? matchers;
        long allocated;
        try
        {
            var start = ReadAllocatedBytes();
            var compiled = compile(pattern);
            allocated = ReadAllocatedBytes() - start;
            // Each flight gets its own identity, even if the compiler supplies a shared pair.
            matchers = compiled is null ? null : new Matchers(compiled.ShortValue, compiled.LongValue);
        }
        catch (Exception error)
        {
            lock (_gate)
            {
                _flights.Remove(pattern);
                flight.SetResult(new(null, ExceptionDispatchInfo.Capture(error)));
            }

            throw;
        }

        lock (_gate)
        {
            var keyWeight = EntryOverheadBytes + sizeof(char) * pattern.Length;
            if (allocated <= _maxRetainableEntryBytes - keyWeight)
            {
                var weight = keyWeight + allocated;
                _results.Add(pattern, _recent.AddFirst(new Entry(pattern, matchers, weight)));
                _retainedBytes += weight;
                TrimToBudget();
            }

            _flights.Remove(pattern);
            flight.SetResult(new(matchers, null));
        }

        return matchers;
    }

    private long ReadAllocatedBytes() => readAllocatedBytes?.Invoke() ?? GC.GetAllocatedBytesForCurrentThread();

    private void ChargeMatch(string pattern, Matchers matchers, long allocated)
    {
        lock (_gate)
        {
            if (!_results.TryGetValue(pattern, out var entry) || !ReferenceEquals(entry.Value.Matchers, matchers))
            {
                return;
            }

            if (allocated > _maxRetainableEntryBytes - entry.Value.Weight)
            {
                Remove(entry);
                return;
            }

            entry.Value.Weight += allocated;
            _retainedBytes += allocated;
            TrimToBudget();
        }
    }

    private LinkedListNode<Entry>? Touch(string pattern)
    {
        if (!_results.TryGetValue(pattern, out var entry))
        {
            return null;
        }

        _recent.Remove(entry);
        _recent.AddFirst(entry);
        return entry;
    }

    private void Remove(LinkedListNode<Entry> entry)
    {
        _retainedBytes -= entry.Value.Weight;
        _results.Remove(entry.Value.Pattern);
        _recent.Remove(entry);
    }

    private void TrimToBudget()
    {
        while (_retainedBytes > cacheBudgetBytes)
        {
            Remove(_recent.Last!);
        }
    }

    internal sealed class Matchers(Regex shortValue, Regex longValue)
    {
        internal Regex ShortValue { get; } = shortValue;

        internal Regex LongValue { get; } = longValue;
    }

    private sealed class Entry(string pattern, Matchers? matchers, long weight)
    {
        internal string Pattern { get; } = pattern;

        internal Matchers? Matchers { get; } = matchers;

        internal long Weight { get; set; } = weight;
    }

    private readonly record struct FlightResult(Matchers? Matchers, ExceptionDispatchInfo? Fault);
}
