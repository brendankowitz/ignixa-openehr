// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// One timed query: its warmup and sample counts, the target, and the latencies recorded so far. Latencies are added as
/// they are taken, so a series that times out or stops early still reports what it measured. A series stops, without
/// failing the run, when its verdict can no longer change (see <see cref="StoppedEarly"/>) or when one execution reaches
/// the SQL command timeout (see <see cref="Timeout"/>); only a wrong result throws.
/// </summary>
internal sealed class AqlBenchmarkSeries(string name, double targetMilliseconds, int warmups, int sampleCount, bool gates = true)
{
    // A warmup this many times over the target means every sample would be as slow, and the series is not worth running.
    private const double WarmupStopFactor = 10;

    /// <summary>The SQL command timeout that ended a series.</summary>
    /// <param name="Execution">The 1-based execution (warmups first) that timed out.</param>
    /// <param name="IsWarmup">Whether that execution was a warmup.</param>
    /// <param name="Milliseconds">How long the call ran before the timeout.</param>
    public sealed record TimeoutInfo(int Execution, bool IsWarmup, double Milliseconds);

    public string Name { get; } = name;

    /// <summary>The p95 must be below this, in milliseconds.</summary>
    public double TargetMilliseconds { get; } = targetMilliseconds;

    /// <summary>
    /// Whether this series decides the benchmark verdict. A gating series takes every warmup and sample unless a command
    /// times out, so its full distribution is recorded; a reported series may stop as soon as a warmup is hopeless or its
    /// target can no longer be met. An infinite target means there is nothing to compare against and the series only reports.
    /// </summary>
    public bool Gates { get; } = gates;

    public int Warmups { get; } = warmups;

    public int SampleCount { get; } = sampleCount;

    public List<double> WarmupMilliseconds { get; } = [];

    public List<double> SamplesMilliseconds { get; } = [];

    /// <summary>Set when a SQL command timeout ended the series; reported apart from a measured miss.</summary>
    public TimeoutInfo? Timeout { get; private set; }

    /// <summary>Why the series stopped before taking every sample, when it did so without a timeout.</summary>
    public string? StoppedEarly { get; private set; }

    /// <summary>Diagnostics attached after the run, such as the compiled SQL and plan of a series that missed.</summary>
    public List<string> Details { get; } = [];

    public bool IsComplete => SamplesMilliseconds.Count == SampleCount;

    /// <summary>The nearest-rank 95th percentile: the sample at 1-based rank <c>ceil(0.95 * n)</c> of the sorted samples.</summary>
    public double? P95Milliseconds
    {
        get
        {
            if (SamplesMilliseconds.Count == 0)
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
    /// <remarks>
    /// A reported (non-gating) series passes the p95 only while at most <c>SampleCount - ceil(0.95 * SampleCount)</c> samples
    /// reach the target, so it stops as soon as one more would make a miss certain; the figures taken up to then are the evidence.
    /// </remarks>
    public async Task RunAsync<TResult>(Func<int, Task<TResult>> execute, Action<int, TResult> verify)
    {
        int allowedSlowSamples = SampleCount - Rank(SampleCount);
        for (int i = 0; i < Warmups + SampleCount; i++)
        {
            bool isWarmup = i < Warmups;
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
            verify(i, result);
            if (isWarmup)
            {
                WarmupMilliseconds.Add(milliseconds);
                if (!Gates && milliseconds > TargetMilliseconds * WarmupStopFactor)
                {
                    StoppedEarly = FormattableString.Invariant($"warmup {i + 1} took {milliseconds:F0} ms, over {WarmupStopFactor:F0}x the target, so no samples were taken");
                    return;
                }

                continue;
            }

            SamplesMilliseconds.Add(milliseconds);
            if (!Gates && SamplesMilliseconds.Count(s => s >= TargetMilliseconds) > allowedSlowSamples)
            {
                StoppedEarly = FormattableString.Invariant($"after {SamplesMilliseconds.Count} samples more than {allowedSlowSamples} reached the target, so the p95 target is missed whatever follows");
                return;
            }
        }
    }
}
