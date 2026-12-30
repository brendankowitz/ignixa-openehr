// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using Ignixa.OpenEhr.Domain.Aql;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// One timed query: its warmup and sample counts, the target, and the latencies recorded so far. Latencies are added as
/// they are verified. A timeout preserves raw evidence but cannot produce a percentile.
/// </summary>
internal sealed class AqlBenchmarkSeries(string name, double targetMilliseconds, int warmups, int sampleCount, bool gates = true)
{
    /// <summary>The SQL command timeout that ended a series.</summary>
    /// <param name="Execution">The 1-based execution (warmups first) that timed out.</param>
    /// <param name="IsWarmup">Whether that execution was a warmup.</param>
    /// <param name="Milliseconds">How long the call ran before the timeout.</param>
    public sealed record TimeoutInfo(int Execution, bool IsWarmup, double Milliseconds);

    public string Name { get; } = name;

    /// <summary>The p95 must be below this, in milliseconds.</summary>
    public double TargetMilliseconds { get; } = targetMilliseconds;

    /// <summary>
    /// Whether latency decides the verdict. Controls must also complete their fixed sample counts.
    /// </summary>
    public bool Gates { get; } = gates;

    public int Warmups { get; } = warmups;

    public int SampleCount { get; } = sampleCount;

    public List<double> WarmupMilliseconds { get; } = [];

    public List<double> SamplesMilliseconds { get; } = [];

    /// <summary>Set when a SQL command timeout ended the series; reported apart from a measured miss.</summary>
    public TimeoutInfo? Timeout { get; private set; }

    /// <summary>Diagnostics attached after the run, such as the compiled SQL and plan of a series that missed.</summary>
    public List<string> Details { get; } = [];

    public bool IsComplete => WarmupMilliseconds.Count == Warmups && SamplesMilliseconds.Count == SampleCount;

    public double? MedianMilliseconds => IsComplete ? Median(SamplesMilliseconds) : null;

    public static double Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }

    /// <summary>The nearest-rank 95th percentile: the sample at 1-based rank <c>ceil(0.95 * n)</c> of the sorted samples.</summary>
    public double? P95Milliseconds
    {
        get
        {
            if (!IsComplete)
            {
                return null;
            }

            double[] sorted = [.. SamplesMilliseconds.Order()];
            return sorted[Rank(sorted.Length) - 1];
        }
    }

    public bool MeetsTarget => IsComplete && P95Milliseconds < TargetMilliseconds;

    private static int Rank(int count) => ((95 * count) + 99) / 100;

    /// <summary>
    /// Runs <paramref name="execute"/> for each warmup and then each sample, timing only the call. <paramref name="verify"/>
    /// checks every result, warmups included, after the clock stops, so correctness is proven without being timed.
    /// </summary>
    public async Task RunAsync<TResult>(Func<int, Task<TResult>> execute, Action<int, TResult> verify,
        Func<int, Task>? before = null, Func<int, Task>? after = null)
    {
        for (int i = 0; i < Warmups + SampleCount; i++)
        {
            bool isWarmup = i < Warmups;
            if (before is not null)
            {
                await before(i);
            }

            long start = Stopwatch.GetTimestamp();
            TResult result;
            try
            {
                result = await execute(i);
            }
            catch (SqlException ex) when (ex.Number == -2)
            {
                // -2 is the client-side command timeout; any other SQL failure is a defect and propagates.
                Timeout = new TimeoutInfo(i + 1, isWarmup, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                return;
            }

            double milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (result is AqlExecutionResult.TimedOut)
            {
                // The executor answers its command timeout instead of throwing the -2 that direct SQL does.
                Timeout = new TimeoutInfo(i + 1, isWarmup, milliseconds);
                return;
            }

            verify(i, result);
            if (after is not null)
            {
                await after(i);
            }

            (isWarmup ? WarmupMilliseconds : SamplesMilliseconds).Add(milliseconds);
        }
    }
}
