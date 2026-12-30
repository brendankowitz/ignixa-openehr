// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

public sealed class AqlBenchmarkHarnessTests
{
    [Fact]
    public async Task GivenUnavailableProbeConnection_WhenSampling_ThenReportFailureWithoutInventingLogUsage()
    {
        var report = new AqlBenchmarkReport();
        var usage = new AqlBenchmarkLog(report.Note);
        await usage.SampleAsync(string.Empty);
        usage.Summary.ShouldContain("failed probes=1");
        usage.Summary.ShouldContain("peak used=unobserved");
        report.ToText().ShouldContain("unavailable");
    }

    [Fact]
    public void GivenChangingReservations_WhenReporting_ThenTheCombinedPeakComesFromOneSample()
    {
        var report = new AqlBenchmarkReport();
        var usage = new AqlBenchmarkLog(report.Note);
        usage.Record(800, 790, 100, 0, 0, 0);
        usage.Summary.ShouldContain("peak transaction used+reserved=unobserved");
        usage.Record(800, 790, 600, 42, 100, 410);
        usage.Record(900, 890, 580, 42, 300, 90);
        usage.Summary.ShouldContain("peak allocated=900");
        usage.Summary.ShouldContain("peak used=600");
        usage.Summary.ShouldContain("peak transaction used+reserved=510");
        report.ToText().ShouldContain("transaction=42 used=100 reserved=410");
    }

    [Fact]
    public void GivenAV4Ledger_WhenCheckingTheSeed_ThenSchemaAndDatabaseOptionsMustAlsoMatch()
    {
        var valid = new AqlBenchmarkSeed.Schema(4, false, false, false, "SIMPLE", 160, true);
        valid.Validate();
        foreach (var invalid in new[]
        {
            valid with { Version = 5 }, valid with { HasFacts = true }, valid with { HasPaths = true },
            valid with { HasCoverage = true }, valid with { Recovery = "FULL" }, valid with { Compatibility = 150 },
            valid with { Rcsi = false },
        })
        {
            Should.Throw<InvalidDataException>(invalid.Validate);
        }
    }

    [Fact]
    public async Task GivenSlowControl_WhenMeasuring_ThenEveryResultIsVerified()
    {
        var series = new AqlBenchmarkSeries("control", 0, 1, 3, gates: false);
        List<int> verified = [];
        await series.RunAsync(Task.FromResult, (_, result) => verified.Add(result));

        verified.ShouldBe([0, 1, 2, 3]);
        series.IsComplete.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, false)]
    public async Task GivenTheExecutorReportsItsTimeLimit_WhenMeasuring_ThenTheSeriesEndsAsATimeoutAndNothingIsVerified(int timedOut, bool isWarmup)
    {
        var report = new AqlBenchmarkReport();
        AqlBenchmarkSeries series = report.Add(new AqlBenchmarkSeries("indexed", 2000, 1, 3));
        List<int> verified = [];
        await series.RunAsync(
            i => Task.FromResult<AqlExecutionResult>(i == timedOut ? new AqlExecutionResult.TimedOut() : new AqlExecutionResult.Rows([], [])),
            (i, _) => verified.Add(i));

        verified.ShouldBe(Enumerable.Range(0, timedOut));
        AqlBenchmarkSeries.TimeoutInfo timeout = series.Timeout.ShouldNotBeNull();
        (timeout.Execution, timeout.IsWarmup).ShouldBe((timedOut + 1, isWarmup));
        series.IsComplete.ShouldBeFalse();
        series.P95Milliseconds.ShouldBeNull();
        report.ToText().ShouldContain($"TIMEOUT (not a measured latency): execution {timedOut + 1} ");
    }

    [Fact]
    public async Task GivenFailedVerification_WhenReporting_ThenPartialSamplesHaveNoPercentile()
    {
        var report = new AqlBenchmarkReport();
        AqlBenchmarkSeries series = report.Add(new AqlBenchmarkSeries("indexed", 2000, 0, 2));
        await Should.ThrowAsync<InvalidOperationException>(() => series.RunAsync(
            Task.FromResult, (_, result) =>
            {
                if (result != 0)
                {
                    throw new InvalidOperationException("wrong count");
                }
            }));

        series.SamplesMilliseconds.Count.ShouldBe(1);
        series.P95Milliseconds.ShouldBeNull();
        report.ToText().ShouldContain("incomplete");
        report.ToText().ShouldNotContain("p95(nearest-rank)=");
    }
}
