// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Globalization;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Microsoft.Data.SqlClient;
using Xunit.Abstractions;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// ADR 2613 Decision 2 latency targets, measured through <see cref="SqlServerAqlExecutor"/> over one million compositions:
/// an EHR-scoped query with p95 under 200 ms, which gates, and a population query with one archetype-path predicate, whose
/// p95 under 2 s moved to m1-07b and is reported only. A timed real store commit is reported too. Opt-in only
/// (<see cref="SqlServerBenchmarkFactAttribute"/>) and outside the Integration category, so neither the
/// standard run nor the SQL Server integration run loads the dataset. Run it alone: it needs the server to itself.
/// </summary>
[Trait("Category", "Benchmark")]
public sealed class SqlServerAqlBenchmarkTests(SqlServerTestDatabases databases, ITestOutputHelper output) : IClassFixture<SqlServerTestDatabases>
{
    private const int ScopedWarmups = 100;
    private const int ScopedSamples = 300;
    private const double ScopedTargetMilliseconds = 200;

    private const int PopulationWarmups = 5;
    private const int PopulationSamples = 20;
    private const double PopulationTargetMilliseconds = 2000;

    private const int CommitWarmups = 5;
    private const int CommitSamples = 100;

    // One in 200 EHRs gives 500 distinct ids, enough for the scoped series and its separate plan sample.
    private const int SampleEhrStride = 200;

    private const string EventTime = "o/" + EventPath + "/time/value";
    private const string VisibleCompositionsAql = "SELECT COUNT(*) FROM EHR e CONTAINS COMPOSITION c";

    // Generous so a slow query is measured rather than cancelled; the production default is 30 s (SqlServerAqlOptions).
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(5);

    private static readonly string Systolic = "o/" + ItemPath("at0004") + "/value/magnitude";

    private static readonly string SystolicNodePath = "/content[" + BloodPressure + "]/" + ItemPath("at0004");

    // A COUNT aggregate has to visit every match, so unlike TOP or a fetch limit it cannot end the scan early.
    private static readonly string PopulationAql =
        "SELECT COUNT(*) FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure + "] WHERE " + Systolic + " >= 140";

    // About 20 rows (10 compositions, 2 events each), far under the default MaxRows of 1000.
    private static readonly string ScopedAql =
        "SELECT " + EventTime + " AS time, " + Systolic + " AS systolic FROM EHR e[ehr_id/value = $ehrId] CONTAINS COMPOSITION c CONTAINS OBSERVATION o["
        + BloodPressure + "] ORDER BY " + EventTime;

    private static readonly Dictionary<string, object?> NoParameters = [];

    private static readonly TenantId Tenant = new(AqlBenchmarkModel.TenantId);

    [SqlServerBenchmarkFact]
    public async Task GivenOneMillionCompositions_WhenQueryingThroughTheExecutor_ThenScopedAndPopulationP95MeetTheAdrTargets()
    {
        CancellationToken cancellationToken = CancellationToken.None;
        var report = new AqlBenchmarkReport();
        try
        {
            AqlBenchmarkDataset dataset = await AqlBenchmarkDataset.CreateAsync(databases, output.WriteLine, cancellationToken);
            report.Note("server: " + await dataset.DescribeServerAsync(cancellationToken));
            report.Note(string.Create(CultureInfo.InvariantCulture, $"fixture: {AqlBenchmarkModel.Compositions:N0} live compositions in {AqlBenchmarkModel.Ehrs:N0} queryable EHRs, {dataset.NodesPerComposition} node rows each, loaded in {dataset.LoadTime:hh\\:mm\\:ss} (statistics updated, warm cache, no path index)"));

            long expectedEvents = await VerifyFixtureAsync(dataset, report, cancellationToken);

            // The executor takes a parsed query, so parsing is outside every timing; compilation and execution are inside.
            var options = new SqlServerAqlOptions { CommandTimeout = CommandTimeout };
            var executor = new SqlServerAqlExecutor(_ => dataset.Database, options);
            await VerifyVisibleCompositionsAsync(executor, report, cancellationToken);

            AqlQuery scopedQuery = Parse(ScopedAql);
            (AqlBenchmarkModel.Ehrs / SampleEhrStride).ShouldBeGreaterThanOrEqualTo(ScopedWarmups + ScopedSamples + 1);
            IReadOnlyList<Guid> ehrIds = await dataset.SampleEhrIdsAsync(SampleEhrStride, cancellationToken);
            ehrIds.Count.ShouldBeGreaterThan(ScopedWarmups + ScopedSamples);

            // The gate: every warmup and sample runs (unless a command times out), so the full distribution is on record.
            AqlBenchmarkSeries scoped = report.Add(new AqlBenchmarkSeries("EHR-scoped", ScopedTargetMilliseconds, ScopedWarmups, ScopedSamples));
            await scoped.RunAsync(
                i => executor.ExecuteAsync(Tenant, scopedQuery, new Dictionary<string, object?> { ["ehrId"] = ehrIds[i] }, null, null, cancellationToken),
                (i, result) => VerifyScopedRows(ehrIds[i], result));

            // The plan is taken after the series, for an EHR none of its executions used, so it never touches a timing.
            scoped.Details.AddRange(await DescribePlanAsync(dataset, scopedQuery, new Dictionary<string, object?> { ["ehrId"] = ehrIds[ScopedWarmups + ScopedSamples] }, options, cancellationToken));

            // Reported, not gating: ADR 2613 Decision 2's population target moved to m1-07b.
            AqlQuery populationQuery = Parse(PopulationAql);
            long expectedCompositions = AqlBenchmarkModel.ExpectedHypertensive().Compositions;
            AqlBenchmarkSeries population = report.Add(new AqlBenchmarkSeries("population one-path predicate", PopulationTargetMilliseconds, PopulationWarmups, PopulationSamples, gates: false));
            await population.RunAsync(
                _ => executor.ExecuteAsync(Tenant, populationQuery, NoParameters, null, null, cancellationToken),
                (_, result) => Count(result).ShouldBe(
                    expectedCompositions,
                    $"The population query counts compositions with at least one systolic >= {AqlBenchmarkModel.SystolicThreshold}; counting each event would give {expectedEvents}."));
            if (!population.MeetsTarget)
            {
                population.Details.AddRange(await DescribePlanAsync(dataset, populationQuery, NoParameters, options, cancellationToken));
            }

            // Last, because it adds compositions: the fixture counts above are already verified and nothing is queried after.
            // It is context, not a gate, so a failure here is recorded rather than allowed to discard the gate's evidence.
            try
            {
                await MeasureCommitsAsync(dataset, report, cancellationToken);
            }
            catch (SqlException ex)
            {
                report.Note("store commit timing skipped: " + ex.Message);
            }
        }
        finally
        {
            await report.PublishAsync(output.WriteLine);
        }

        string[] misses =
        [
            .. report.Series.Where(s => s.Gates && !s.MeetsTarget).Select(s =>
                FormattableString.Invariant($"{s.Name}: p95 {s.P95Milliseconds:F1} ms over {s.SamplesMilliseconds.Count}/{s.SampleCount} samples, target < {s.TargetMilliseconds:F0} ms")
                + (s.Timeout is { } timeout ? FormattableString.Invariant($"; TIMEOUT at execution {timeout.Execution} after {timeout.Milliseconds:F0} ms") : string.Empty)),
        ];
        misses.ShouldBeEmpty("The EHR-scoped target was missed; the raw figures above and in " + AqlBenchmarkReport.OutputFileVariable + " are the evidence.");
    }

    /// <summary>The compiled SQL and the plan SQL Server ran for it, so the report says why a latency is what it is.</summary>
    private static async Task<IReadOnlyList<string>> DescribePlanAsync(
        AqlBenchmarkDataset dataset, AqlQuery query, Dictionary<string, object?> parameters, SqlServerAqlOptions options, CancellationToken cancellationToken) =>
        await AqlBenchmarkPlan.DescribeAsync(
            dataset.Database,
            () => AqlSqlCompiler.Compile(query, parameters, AqlBenchmarkModel.TenantId, 0, options.MaxRows + 1L, options, CancellationToken.None),
            CommandTimeout,
            cancellationToken);

    /// <summary>
    /// Times real store commits of a composition shaped like the fixture's, each into an EHR created beforehand, so the figure
    /// is the commit alone. Reported only: the ADR sets no commit target, and the loader's own commits are not timed.
    /// </summary>
    private static async Task MeasureCommitsAsync(AqlBenchmarkDataset dataset, AqlBenchmarkReport report, CancellationToken cancellationToken)
    {
        var store = new SqlServerOpenEhrStore(_ => dataset.Database);
        Guid[] ehrIds = [.. Enumerable.Range(0, CommitWarmups + CommitSamples).Select(_ => Guid.NewGuid())];
        foreach (Guid ehrId in ehrIds)
        {
            await NewEhrAsync(store, Tenant, ehrId);
        }

        AqlBenchmarkSeries commits = report.Add(new AqlBenchmarkSeries("store commit (composition of 2 events, new EHR)", double.PositiveInfinity, CommitWarmups, CommitSamples, gates: false));
        await commits.RunAsync(
            async i =>
            {
                await AqlTestData.CommitAsync(
                    store,
                    Tenant,
                    ehrIds[i],
                    Guid.NewGuid(),
                    Composition("Benchmark commit", BloodPressureObservation(("2026-03-01T10:00:00Z", 120d, 80d), ("2026-03-01T10:05:00Z", 130d, 85d))));
                return 0;
            },
            (_, _) => { });
    }

    /// <summary>
    /// Proves the loaded rows are the intended fixture before any latency is trusted: counts, then the hypertensive count
    /// computed three independent ways (the C# formulas, a relational query over the loaded nodes, and later the AQL).
    /// Returns the expected number of hypertensive events.
    /// </summary>
    private static async Task<long> VerifyFixtureAsync(AqlBenchmarkDataset dataset, AqlBenchmarkReport report, CancellationToken cancellationToken)
    {
        AqlBenchmarkDataset.Counts counts = await dataset.CountAsync(cancellationToken);
        report.Note(string.Create(CultureInfo.InvariantCulture, $"loaded rows: {counts}"));
        counts.ShouldBe(new AqlBenchmarkDataset.Counts(
            AqlBenchmarkModel.Ehrs,
            AqlBenchmarkModel.Compositions,
            AqlBenchmarkModel.Ehrs,
            (long)dataset.NodesPerComposition * AqlBenchmarkModel.Compositions));

        (long events, long compositions) = AqlBenchmarkModel.ExpectedHypertensive();
        report.Note(string.Create(
            CultureInfo.InvariantCulture,
            $"selectivity of systolic >= {AqlBenchmarkModel.SystolicThreshold}: {events:N0} of {2L * AqlBenchmarkModel.Compositions:N0} events, {compositions:N0} of {AqlBenchmarkModel.Compositions:N0} compositions (formula-defined, not tuned)"));
        events.ShouldBeInRange(1, (2L * AqlBenchmarkModel.Compositions) - 1);
        compositions.ShouldBeInRange(1, AqlBenchmarkModel.Compositions - 1);

        (await dataset.CountHypertensiveAsync(SystolicNodePath, cancellationToken)).ShouldBe((events, compositions));
        return events;
    }

    private static async Task VerifyVisibleCompositionsAsync(SqlServerAqlExecutor executor, AqlBenchmarkReport report, CancellationToken cancellationToken)
    {
        long start = Stopwatch.GetTimestamp();
        AqlExecutionResult result;
        try
        {
            result = await executor.ExecuteAsync(Tenant, Parse(VisibleCompositionsAql), NoParameters, null, null, cancellationToken);
        }
        catch (SqlException ex) when (ex.Number == -2)
        {
            report.Note(string.Create(
                CultureInfo.InvariantCulture,
                $"visibility check (not a target): {VisibleCompositionsAql} TIMED OUT after {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms (command timeout {CommandTimeout.TotalSeconds:F0} s); the AQL visibility count was not verified, the relational counts above were"));
            return;
        }

        report.Note(string.Create(
            CultureInfo.InvariantCulture,
            $"visibility check (not a target): {VisibleCompositionsAql} took {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms"));
        Count(result).ShouldBe(AqlBenchmarkModel.Compositions, "Every composition must be visible to AQL (live version, queryable EHR).");
    }

    private static void VerifyScopedRows(Guid ehrId, AqlExecutionResult result)
    {
        (string, decimal)[] actual =
        [
            .. RowsOf(result).Select(row => (Convert.ToString(row[0], CultureInfo.InvariantCulture)!, Convert.ToDecimal(row[1], CultureInfo.InvariantCulture))),
        ];
        actual.ShouldBe(AqlBenchmarkModel.ExpectedEvents(AqlBenchmarkModel.EhrNumber(ehrId)), "EHR-scoped rows differ for " + ehrId);
    }

    private static long Count(AqlExecutionResult result) =>
        Convert.ToInt64(RowsOf(result).ShouldHaveSingleItem().ShouldHaveSingleItem(), CultureInfo.InvariantCulture);
}
