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
    Func<string, Regex?>? compile = null,
    Func<Regex, ReadOnlySpan<char>, bool>? match = null,
    int cacheBudgetBytes = 16 * 1024 * 1024,
    int entryBudgetBytes = 256 * 1024,
    Func<long>? readAllocatedBytes = null)
{
    // Covers the string header, result handle, entry, LRU node and share of dictionary storage.
    private const int EntryOverheadBytes = 256;
    private const int MaxPatternLength = 4096;

    private readonly object _gate = new();
    private readonly Dictionary<string, LinkedListNode<Entry>> _results = new(StringComparer.Ordinal);
    private readonly LinkedList<Entry> _recent = new();
    private readonly Dictionary<string, TaskCompletionSource<FlightResult>> _flights = new(StringComparer.Ordinal);
    private readonly int _maxRetainableEntryBytes = Math.Min(cacheBudgetBytes, entryBudgetBytes);
    private long _retainedBytes;

    private static bool Supports(string pattern, string whole)
    {
        try
        {
            // The wrapper can make an invalid standalone pattern syntactically valid.
            _ = new Regex(pattern, RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);
            // Finite timeouts with NonBacktracking are not reliable on .NET 10.0.16.
            // Use it only as a construction gate, never to match a value.
            _ = new Regex(whole, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, Regex.InfiniteMatchTimeout);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    internal Matcher? Get(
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
                return hit.Value.Matcher;
            }

            // Preserve cold-read observation for owners and waiters. The hook is outside the cache
            // lock and pattern timer: callers may do their own accounting or cancel here.
            observeOptText(pattern);
        }

        return budget.RunPattern(remaining => GetOrCompile(pattern, remaining, budget.PatternClock, cancellationToken),
            cancellationToken);
    }

    internal bool IsMatch(
        string pattern, Matcher matcher, string value, TemplateValidationWorkBudget budget, CancellationToken cancellationToken)
    {
        var regex = matcher.Regex;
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
                        return match is null ? regex.IsMatch(value.AsSpan()) : match(regex, value.AsSpan());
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
                ChargeMatch(pattern, matcher, allocated);
            }
        }
    }

    private Matcher? GetOrCompile(
        string pattern, TimeSpan remaining, TimeProvider clock, CancellationToken cancellationToken)
    {
        TaskCompletionSource<FlightResult> flight;
        bool ownsFlight;
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Touch(pattern) is { } hit)
            {
                return hit.Value.Matcher;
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

            if (result.Fault is { } fault)
            {
                ExceptionDispatchInfo.Throw(fault);
            }

            return result.Matcher;
        }

        Matcher? matcher = null;
        Exception? failure = null;
        try
        {
            (matcher, var allocated) = Prepare(pattern);
            lock (_gate)
            {
                Admit(pattern, matcher, allocated);
            }

            return matcher;
        }
        catch (Exception error)
        {
            failure = error;
            throw;
        }
        finally
        {
            // Publish even if admission or eviction failed, so joiners cannot be left on this flight.
            lock (_gate)
            {
                _flights.Remove(pattern);
                flight.SetResult(failure is null ? new(matcher, null) : new(null, failure));
            }
        }
    }

    private (Matcher? Matcher, long Allocated) Prepare(string pattern)
    {
        var whole = @"\A(?:" + pattern + @")\z";
        if (compile is null && !Supports(pattern, whole))
        {
            return (null, 0);
        }

        var start = ReadAllocatedBytes();
        var regex = compile is null
            ? new Regex(whole, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1))
            : compile(pattern);
        if (regex is null)
        {
            return (null, 0);
        }

        var allocated = ReadAllocatedBytes() - start;
        // Each flight needs its own identity, even if an injected compiler reuses the Regex.
        return (new Matcher(regex), allocated);
    }

    private void Admit(string pattern, Matcher? matcher, long allocated)
    {
        var keyWeight = EntryOverheadBytes + sizeof(char) * pattern.Length;
        if (allocated > _maxRetainableEntryBytes - keyWeight)
        {
            return;
        }

        var weight = keyWeight + allocated;
        var entry = new LinkedListNode<Entry>(new Entry(pattern, matcher, weight));
        // Make room before publishing so a fault during eviction cannot leave a cached result
        // for a flight that reported failure.
        TrimToBudget(weight);
        _results.Add(pattern, entry);
        _recent.AddFirst(entry);
        _retainedBytes += weight;
    }

    private long ReadAllocatedBytes() => readAllocatedBytes?.Invoke() ?? GC.GetAllocatedBytesForCurrentThread();

    private void ChargeMatch(string pattern, Matcher matcher, long allocated)
    {
        lock (_gate)
        {
            if (!_results.TryGetValue(pattern, out var entry) || !ReferenceEquals(entry.Value.Matcher, matcher))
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

    private void TrimToBudget(long incomingWeight = 0)
    {
        while (_retainedBytes > cacheBudgetBytes - incomingWeight)
        {
            Remove(_recent.Last!);
        }
    }

    internal sealed class Matcher(Regex regex)
    {
        internal Regex Regex { get; } = regex;
    }

    private sealed class Entry(string pattern, Matcher? matcher, long weight)
    {
        internal string Pattern { get; } = pattern;

        internal Matcher? Matcher { get; } = matcher;

        internal long Weight { get; set; } = weight;
    }

    private readonly record struct FlightResult(Matcher? Matcher, Exception? Fault);
}
