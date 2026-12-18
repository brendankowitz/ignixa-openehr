// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

public sealed class AqlBenchmarkHarnessTests
{
    [Fact]
    public async Task GivenSlowControl_WhenMeasuring_ThenEveryResultIsVerified()
    {
        var series = new AqlBenchmarkSeries("control", 0, 1, 3, gates: false);
        List<int> verified = [];
        await series.RunAsync(Task.FromResult, (_, result) => verified.Add(result));

        verified.ShouldBe([0, 1, 2, 3]);
        series.IsComplete.ShouldBeTrue();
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
