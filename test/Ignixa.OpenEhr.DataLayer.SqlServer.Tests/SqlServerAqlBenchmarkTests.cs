// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Globalization;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using Microsoft.Data.SqlClient;
using Xunit.Abstractions;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// ADR 2613 Decision 2 scoped, numeric population and production commit gates. Opt-in only
/// (<see cref="SqlServerBenchmarkFactAttribute"/>) and outside the Integration category, so neither the
/// standard run nor the SQL Server integration run loads the dataset. Run it alone: it needs the server to itself.
/// </summary>
[Trait("Category", "Benchmark")]
[Collection(SqlServerBenchmarkSuites.Name)]
public sealed class SqlServerAqlBenchmarkTests(SqlServerTestDatabases databases, ITestOutputHelper output) : IClassFixture<SqlServerTestDatabases>
{
    /// <summary>
    /// Names a database this test creates if absent, loads at the current schema, resumes after an interruption and never drops.
    /// Unset, the test bulk-loads schema 4 into a throwaway database and times its upgrade.
    /// </summary>
    private const string PersistentDatabaseVariable = "IGNIXA_OPENEHR_BENCHMARK_DATABASE";

    private const int ScopedWarmups = 100;
    private const int ScopedSamples = 300;
    private const double ScopedTargetMilliseconds = 200;

    private const int JsonWarmups = 5;
    private const int JsonSamples = 20;
    private const int IndexedWarmups = 20;
    private const int IndexedSamples = 100;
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
        var report = new AqlBenchmarkReport(Environment.GetEnvironmentVariable(AqlBenchmarkReport.OutputFileVariable));
        try
        {
            AqlBenchmarkDataset dataset = Environment.GetEnvironmentVariable(PersistentDatabaseVariable) is { Length: > 0 } name
                ? await AqlBenchmarkDataset.ResumeCurrentAsync(databases, await SqlServerTestDatabases.OpenPersistentAsync(name, cancellationToken), report.Note, cancellationToken)
                : await AqlBenchmarkDataset.CreateAsync(databases, report.Note, cancellationToken, seed: AqlBenchmarkSeed.FromEnvironment());
            report.Note("server: " + await dataset.DescribeServerAsync(cancellationToken));
            await VerifyFixtureAsync(dataset, report, cancellationToken);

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
            CompiledAqlQuery scopedPlan = AqlSqlCompiler.Compile(scopedQuery,
                new Dictionary<string, object?> { ["ehrId"] = ehrIds[ScopedWarmups + ScopedSamples] },
                AqlBenchmarkModel.TenantId, 0, options.MaxRows + 1L, options, cancellationToken);
            await CaptureAsync(dataset, scoped, scopedPlan, "scoped", cancellationToken);
            report.Checkpoint();
            await MeasurePopulationAsync(dataset, report, options, jsonOnly: false, IndexedWarmups, IndexedSamples, 714_285, cancellationToken);
            await MeasurePopulationAsync(dataset, report, options, jsonOnly: true, JsonWarmups, JsonSamples, 714_285, cancellationToken);

            // Last: writes change population visibility, and control versions intentionally lack coverage.
            await MeasureCommitsAsync(dataset, report, cancellationToken);
        }
        catch (Exception ex)
        {
            report.Note($"TRIAL INCOMPLETE: {ex.GetType().Name}" + (ex is SqlException sql ? $" SQL error {sql.Number}" : string.Empty));
            throw;
        }
        finally
        {
            await report.PublishAsync(output.WriteLine);
        }

        report.Series.Where(s => !s.IsComplete || (s.Gates && !s.MeetsTarget)).Select(s => s.Name)
            .ShouldBeEmpty("Incomplete trial or failed latency gate. See " + AqlBenchmarkReport.OutputFileVariable);
    }

    internal static async Task MeasurePopulationAsync(AqlBenchmarkDataset dataset, AqlBenchmarkReport report,
        SqlServerAqlOptions options, bool jsonOnly, int warmups, int samples, long expected, CancellationToken cancellationToken)
    {
        string name = jsonOnly ? "json" : "indexed";
        AqlQuery query = Parse(PopulationAql);
        var executor = new SqlServerAqlExecutor(_ => dataset.Database, options, jsonOnly);
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(query, NoParameters, AqlBenchmarkModel.TenantId, 0,
            options.MaxRows + 1L, jsonOnly, options, cancellationToken);
        (compiled.JsonControl is null).ShouldBe(jsonOnly);
        AqlBenchmarkSeries series = report.Add(new AqlBenchmarkSeries(name, PopulationTargetMilliseconds, warmups, samples, gates: !jsonOnly));
        await series.RunAsync(
            _ => executor.ExecuteAsync(Tenant, query, NoParameters, null, null, cancellationToken),
            (_, result) => Count(result).ShouldBe(expected),
            before: _ =>
            {
                report.Checkpoint();
                return Task.CompletedTask;
            },
            after: jsonOnly ? null : async i => series.Details.Add(await AqlBenchmarkPlan.VerifyIndexedAsync(dataset.Database, compiled, i + 1)));
        report.Checkpoint();
        await CaptureAsync(dataset, series, compiled, name, cancellationToken);
        report.Checkpoint();
    }

    private static async Task CaptureAsync(AqlBenchmarkDataset dataset, AqlBenchmarkSeries series, CompiledAqlQuery compiled,
        string name, CancellationToken cancellationToken)
    {
        try
        {
            series.Details.AddRange(await AqlBenchmarkPlan.DescribeAsync(dataset.Database, compiled, name, CommandTimeout, cancellationToken));
        }
        catch (SqlException ex) when (ex.Number == -2 && !series.IsComplete)
        {
            series.Details.Add("  ACTUAL plan unavailable: separate execution also timed out.");
        }
    }

    /// <summary>
    /// Times real store commits of a composition shaped like the fixture's, each into an EHR created beforehand, so the figure
    /// is the commit alone. The control retains extraction, payload and round trip but omits SQL fact maintenance.
    /// </summary>
    internal static async Task MeasureCommitsAsync(AqlBenchmarkDataset dataset, AqlBenchmarkReport report, CancellationToken cancellationToken, int samples = CommitSamples)
    {
        (AqlBenchmarkSeries production, double[] writes) = await RunCommitsAsync(dataset, report, samples, false, cancellationToken);
        (AqlBenchmarkSeries control, double[] baseline) = await RunCommitsAsync(dataset, report, samples, true, cancellationToken);
        if (production.IsComplete && control.IsComplete)
        {
            report.Note(FormattableString.Invariant($"commit delta (production - control): median={production.MedianMilliseconds - control.MedianMilliseconds:F3} ms p95={production.P95Milliseconds - control.P95Milliseconds:F3} ms; mean log bytes delta={writes.Average() - baseline.Average():F1}"));
        }
    }

    private static async Task<(AqlBenchmarkSeries Series, double[] Bytes)> RunCommitsAsync(AqlBenchmarkDataset dataset,
        AqlBenchmarkReport report, int samples, bool disabled, CancellationToken cancellationToken)
    {
        string database = dataset.Database;
        var store = new SqlServerOpenEhrStore(_ => database);
        var inputs = new List<(Guid Ehr, Guid Uid, ContributionWrite Write)>();
        for (int i = 0; i < CommitWarmups + samples; i++)
        {
            var ehr = Guid.NewGuid();
            var uid = Guid.NewGuid();
            await NewEhrAsync(store, Tenant, ehr);
            var composition = Composition("Benchmark commit",
                BloodPressureObservation(("2026-03-01T10:00:00Z", 120d, 80d), ("2026-03-01T10:05:00Z", 130d, 85d)));
            composition.Uid = TestRm.VersionId(uid, 1);
            var version = new VersionWrite(VersionedObjectKind.Composition, uid, VersionOperation.Create, TestRm.VersionId(uid, 1),
                null, TestRm.Audit(TestRm.At(1)), OpenEhrTerms.Complete, TestRm.At(1), composition);
            inputs.Add((ehr, uid, TestWrites.Contribution(ehr, TestRm.At(1), [version])));
        }

        var bytes = new double[samples];
        long before = 0;
        string name = disabled ? "store commit (fact writes disabled)" : "store commit (production)";
        AqlBenchmarkSeries series = report.Add(new AqlBenchmarkSeries(name, 200, CommitWarmups, samples, gates: !disabled));
        using var recorder = SqlCommandRecorder.Start(database, disableFactWrites: disabled);
        await series.RunAsync(
            i => store.CommitAsync(Tenant, inputs[i].Write, null, cancellationToken),
            (_, result) => result.ShouldBeOfType<CommitResult.Committed>(),
            before: async _ => before = await TestSql.ScalarAsync<long>(database, AqlBenchmarkSql.LogWritten),
            after: async i =>
            {
                long written = await TestSql.ScalarAsync<long>(database, AqlBenchmarkSql.LogWritten) - before;
                written.ShouldBeGreaterThan(0);
                var counts = (await TestSql.QueryAsync(database, AqlBenchmarkSql.CommitCounts,
                    r => (Covered: r.GetBoolean(0), Nodes: r.GetInt32(1), Facts: r.GetInt32(2), Markers: r.GetInt32(3)),
                    ("@tenantId", AqlBenchmarkModel.TenantId), ("@ehr", inputs[i].Ehr), ("@uid", inputs[i].Uid))).Single();
                counts.ShouldBe((!disabled, 11, disabled ? 0 : 4, 0));
                series.Details.Add(FormattableString.Invariant($"  execution={i + 1} facts={counts.Facts} covered={counts.Covered} log bytes written={written}"));
                if (i >= CommitWarmups)
                {
                    bytes[i - CommitWarmups] = written;
                }
            });
        if (series.IsComplete)
        {
            recorder.Commands.Count(c => c.Text == SqlNumericPathIndex.InsertSql).ShouldBe(inputs.Count);
            series.Details.Add(FormattableString.Invariant($"  sampled log bytes written: mean={bytes.Average():F1} median={AqlBenchmarkSeries.Median(bytes):F1}"));
        }

        report.Checkpoint();
        return (series, bytes);
    }

    /// <summary>
    /// Proves the loaded rows are the intended fixture before any latency is trusted: counts, then the hypertensive count
    /// computed three independent ways (the C# formulas, a relational query over the loaded nodes, and later the AQL).
    /// </summary>
    internal static async Task VerifyFixtureAsync(AqlBenchmarkDataset dataset, AqlBenchmarkReport report, CancellationToken cancellationToken)
    {
        await AqlBenchmarkFixture.RequireRowsAsync(dataset.Database);
        await AqlBenchmarkFixture.RequireTrustedAsync(dataset.Database);
        AqlBenchmarkDataset.Counts counts = await dataset.CountAsync(cancellationToken);
        report.Note(string.Create(CultureInfo.InvariantCulture, $"loaded rows: {counts}"));
        counts.ShouldBe(new AqlBenchmarkDataset.Counts(100_000, 1_000_000, 100_000, 11_000_000));

        (long events, long compositions) = AqlBenchmarkModel.ExpectedHypertensive();
        report.Note(string.Create(
            CultureInfo.InvariantCulture,
            $"selectivity of systolic >= {AqlBenchmarkModel.SystolicThreshold}: {events:N0} of {2L * AqlBenchmarkModel.Compositions:N0} events, {compositions:N0} of {AqlBenchmarkModel.Compositions:N0} compositions (formula-defined, not tuned)"));
        (events, compositions).ShouldBe((901_098L, 714_285L));
        (await dataset.CountHypertensiveAsync(SystolicNodePath, cancellationToken)).ShouldBe((events, compositions));
        AqlBenchmarkDataset.FactCounts facts = await dataset.CountFactsAsync(SystolicNodePath, cancellationToken);
        report.Note($"fact reference: {facts}");
        facts.ShouldBe(new AqlBenchmarkDataset.FactCounts(1_000_000, 4_000_000, 0, 4_000_000, 2_000_000, events, compositions));
    }

    private static async Task VerifyVisibleCompositionsAsync(SqlServerAqlExecutor executor, AqlBenchmarkReport report, CancellationToken cancellationToken)
    {
        long start = Stopwatch.GetTimestamp();
        AqlExecutionResult result = await executor.ExecuteAsync(Tenant, Parse(VisibleCompositionsAql), NoParameters, null, null, cancellationToken);
        if (result is AqlExecutionResult.TimedOut)
        {
            report.Note(string.Create(
                CultureInfo.InvariantCulture,
                $"visibility check (not a target): {VisibleCompositionsAql} TIMED OUT after {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms (command timeout {CommandTimeout.TotalSeconds:F0} s); the AQL visibility count was not verified, the relational counts above were"));
            throw new TimeoutException("The visibility check hit the command timeout.");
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
