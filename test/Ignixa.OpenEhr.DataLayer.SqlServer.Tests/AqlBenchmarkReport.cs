// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>The raw figures of a benchmark run: environment and fixture notes, then every series with all its samples.</summary>
internal sealed class AqlBenchmarkReport(string? outputPath = null)
{
    /// <summary>When set to a path, <see cref="PublishAsync"/> also writes the report there.</summary>
    public const string OutputFileVariable = "IGNIXA_OPENEHR_BENCHMARK_OUTPUT";

    /// <summary>When set, its value is printed at the top of the report, so a run is labelled as the baseline or the fixed compiler.</summary>
    public const string LabelVariable = "IGNIXA_OPENEHR_BENCHMARK_LABEL";

    private readonly List<string> _notes = [];
    private readonly List<AqlBenchmarkSeries> _series = [];

    public IReadOnlyList<AqlBenchmarkSeries> Series => _series;

    public void Note(string line)
    {
        _notes.Add(line);
        Checkpoint();
    }

    // Keep the most recent completed work even if the test host dies during a multi-hour trial.
    public void Checkpoint()
    {
        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            File.WriteAllText(outputPath, ToText());
        }
    }

    public AqlBenchmarkSeries Add(AqlBenchmarkSeries series)
    {
        _series.Add(series);
        return series;
    }

    public string ToText()
    {
        var text = new StringBuilder();
        text.AppendLine("AQL benchmark (ADR 2613 Decision 2); latencies are milliseconds of one SqlServerAqlExecutor.ExecuteAsync call unless a series says otherwise.");
        if (Environment.GetEnvironmentVariable(LabelVariable) is { Length: > 0 } label)
        {
            text.AppendLine("run label: " + label);
        }
        foreach (string note in _notes)
        {
            text.AppendLine(note);
        }

        foreach (AqlBenchmarkSeries series in _series)
        {
            double[] sorted = [.. series.SamplesMilliseconds.Order()];
            text.AppendLine();
            text.AppendLine(CultureInfo.InvariantCulture, $"[{series.Name}] warmups={series.WarmupMilliseconds.Count}/{series.Warmups} samples={sorted.Length}/{series.SampleCount}");
            if (!series.IsComplete)
            {
                text.AppendLine("  incomplete: no percentile or verdict");
            }
            else
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  min={sorted[0]:F3} median={series.MedianMilliseconds:F3} p95(nearest-rank)={series.P95Milliseconds:F3} max={sorted[^1]:F3}");
                text.AppendLine(series.Gates
                    ? FormattableString.Invariant($"  GATE: p95 < {series.TargetMilliseconds:F0} ms => {(series.MeetsTarget ? "PASS" : "FAIL")}")
                    : "  control: reported only");
            }
            if (series.Timeout is { } timeout)
            {
                string kind = timeout.IsWarmup ? "warmup" : "sample";
                text.AppendLine(CultureInfo.InvariantCulture, $"  TIMEOUT (not a measured latency): execution {timeout.Execution} ({kind}) hit the SQL command timeout after {timeout.Milliseconds:F0} ms; the series stopped there");
            }

            text.AppendLine("  warmups in run order: " + string.Join(' ', series.WarmupMilliseconds.Select(s => s.ToString("R", CultureInfo.InvariantCulture))));
            text.AppendLine("  samples in run order: " + string.Join(' ', series.SamplesMilliseconds.Select(s => s.ToString("R", CultureInfo.InvariantCulture))));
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
        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            await File.WriteAllTextAsync(outputPath, text);
        }
    }
}
