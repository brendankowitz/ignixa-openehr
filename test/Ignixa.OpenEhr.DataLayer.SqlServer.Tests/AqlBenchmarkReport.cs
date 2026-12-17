// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>The raw figures of a benchmark run: environment and fixture notes, then every series with all its samples.</summary>
internal sealed class AqlBenchmarkReport
{
    /// <summary>When set to a path, <see cref="PublishAsync"/> also writes the report there.</summary>
    public const string OutputFileVariable = "IGNIXA_OPENEHR_BENCHMARK_OUTPUT";

    private readonly List<string> _notes = [];
    private readonly List<AqlBenchmarkSeries> _series = [];

    public IReadOnlyList<AqlBenchmarkSeries> Series => _series;

    public void Note(string line) => _notes.Add(line);

    public AqlBenchmarkSeries Add(AqlBenchmarkSeries series)
    {
        _series.Add(series);
        return series;
    }

    public string ToText()
    {
        var text = new StringBuilder();
        text.AppendLine("AQL benchmark (ADR 2613 Decision 2); latencies are milliseconds of one SqlServerAqlExecutor.ExecuteAsync call.");
        foreach (string note in _notes)
        {
            text.AppendLine(note);
        }

        foreach (AqlBenchmarkSeries series in _series)
        {
            double[] sorted = [.. series.SamplesMilliseconds.Order()];
            text.AppendLine();
            text.AppendLine(CultureInfo.InvariantCulture, $"[{series.Name}] warmups={series.WarmupMilliseconds.Count}/{series.Warmups} samples={sorted.Length}/{series.SampleCount}");
            if (sorted.Length > 0)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  min={sorted[0]:F1} median={sorted[sorted.Length / 2]:F1} p95(nearest-rank)={series.P95Milliseconds:F1} max={sorted[^1]:F1}");
            }

            string verdict = series.MeetsTarget ? "PASS" : "FAIL";
            string incomplete = series.IsComplete ? string.Empty : " (incomplete)";
            text.AppendLine(CultureInfo.InvariantCulture, $"  target: p95 < {series.TargetMilliseconds:F0} ms => {verdict}{incomplete}");
            if (series.Timeout is { } timeout)
            {
                string kind = timeout.IsWarmup ? "warmup" : "sample";
                text.AppendLine(CultureInfo.InvariantCulture, $"  TIMEOUT (not a measured latency): execution {timeout.Execution} ({kind}) hit the SQL command timeout after {timeout.Milliseconds:F0} ms; the series stopped there");
            }

            if (series.StoppedEarly is { } stopped)
            {
                text.AppendLine("  stopped early: " + stopped);
            }

            text.AppendLine("  warmups in run order: " + string.Join(' ', series.WarmupMilliseconds.Select(s => s.ToString("F1", CultureInfo.InvariantCulture))));
            text.AppendLine("  samples in run order: " + string.Join(' ', series.SamplesMilliseconds.Select(s => s.ToString("F1", CultureInfo.InvariantCulture))));
            foreach (string detail in series.Details)
            {
                text.AppendLine(detail);
            }
        }

        return text.ToString();
    }

    /// <summary>Writes the report to <paramref name="write"/> and, when <see cref="OutputFileVariable"/> names a path, to that file.</summary>
    public async Task PublishAsync(Action<string> write)
    {
        string text = ToText();
        write(text);
        string? path = Environment.GetEnvironmentVariable(OutputFileVariable);
        if (!string.IsNullOrWhiteSpace(path))
        {
            await File.WriteAllTextAsync(path, text);
        }
    }
}
