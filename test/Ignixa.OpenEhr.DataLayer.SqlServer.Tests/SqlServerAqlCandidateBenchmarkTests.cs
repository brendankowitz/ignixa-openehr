// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Microsoft.Data.SqlClient;
using Xunit.Abstractions;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Compares hand-written alternatives to the numeric population statement, before any of them is put in the compiler. Opt-in:
/// <see cref="DirectoryVariable"/> names a directory of <c>*.sql</c> statements. In each, <c>{comparison}</c> stands for the
/// compiled operator and operand and <c>{json}</c> for the compiled JSON fallback. A file that starts with <c>CURRENT</c> is
/// the compiled batch itself, with the rest of the file added to the options of its counting statement. An optional <c>name.setup</c> beside
/// <c>name.sql</c> is an idempotent script for the schema or data the candidate needs.
/// </summary>
[Trait("Category", "BenchmarkCandidates")]
[Collection(SqlServerBenchmarkSuites.Name)]
public sealed class SqlServerAqlCandidateBenchmarkTests(SqlServerTestDatabases databases, ITestOutputHelper output) : IClassFixture<SqlServerTestDatabases>
{
    private const string DirectoryVariable = "IGNIXA_OPENEHR_BENCHMARK_CANDIDATES";
    private const string DatabaseVariable = "IGNIXA_OPENEHR_BENCHMARK_DATABASE";
    private const string Population = "SELECT COUNT(*) FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure
        + "] WHERE o/" + EventPath + "/data[at0003]/items[at0004]/value/magnitude ";

    private const string Refused = "refused: ";

    private static readonly TenantId Tenant = new(1);
    private static readonly string[] Comparisons = [">= 140", "> 150", "< 140", "<= 139", "= 150", "!= 140", ">= 1000"];

    [SqlServerBenchmarkFact]
    public async Task GivenEveryVisibilityAndFallbackCase_WhenComparing_ThenEachCandidateAnswersAsTheCurrentStatement()
    {
        IReadOnlyList<AqlBenchmarkCandidate> candidates = Candidates();
        (string State, Func<string, SqlServerOpenEhrStore, Guid, Task> Arrange)[] states =
        [
            ("clean", (_, _, _) => Task.CompletedTask),
            ("unsupported number", (_, store, ehr) => CommitAsync(store, Tenant, ehr, Guid.NewGuid(), Composition("marker", Reading(1e30, 160)))),
            ("incomplete version", (database, _, ehr) => AnomalyAsync(database, ehr, "UPDATE dbo.ObjectVersion SET NumericFactsComplete = 0, NumericFactsTrusted = 0 WHERE TenantId = 1 AND EhrId = @ehr AND " + SiblingsOnly
                + " DELETE dbo.NumericFact WHERE TenantId = 1 AND EhrId = @ehr AND " + SiblingsOnly)),
            ("root is not COMPOSITION", (database, _, ehr) => AnomalyAsync(database, ehr, Untrusted + "UPDATE dbo.Node SET RmType = N'COM POSITION' WHERE TenantId = 1 AND EhrId = @ehr AND Ordinal = 0 AND " + SiblingsOnly)),
            ("nested COMPOSITION", (database, _, ehr) => AnomalyAsync(database, ehr, Untrusted + "UPDATE dbo.Node SET RmType = N'COMPOSITION' WHERE TenantId = 1 AND EhrId = @ehr AND RmType = N'SECTION' AND " + SiblingsOnly)),
            ("padded OBSERVATION", (database, _, ehr) => AnomalyAsync(database, ehr, Untrusted + """
                DECLARE @anchors TABLE (ObjectUid uniqueidentifier, TrunkVersion int, Ordinal int);
                UPDATE dbo.Node SET RmType = N'OBSERVATION ' OUTPUT inserted.ObjectUid, inserted.TrunkVersion, inserted.Ordinal INTO @anchors
                WHERE TenantId = 1 AND EhrId = @ehr AND RmType = N'OBSERVATION' AND
                """ + " " + SiblingsOnly + """

                DELETE f FROM dbo.NumericFact f JOIN @anchors a ON a.ObjectUid = f.ObjectUid AND a.TrunkVersion = f.TrunkVersion AND a.Ordinal = f.AnchorOrdinal
                WHERE f.TenantId = 1 AND f.EhrId = @ehr;
                """)),
        ];

        foreach ((string state, Func<string, SqlServerOpenEhrStore, Guid, Task> arrange) in states)
        {
            string? unchanged = null;
            foreach (AqlBenchmarkCandidate candidate in candidates)
            {
                // A setup stays in place, so a candidate that has one gets a database of its own.
                string database = candidate.Setup is null ? unchanged ??= await ArrangedAsync(arrange) : await ArrangedAsync(arrange);
                await RunSetupAsync(database, candidate);

                List<string> answers = [];
                foreach (string comparison in Comparisons)
                {
                    CompiledAqlQuery current = Compile(comparison);
                    (string expected, string currentBranch) = await AnswerWithBranchAsync(database, current.Sql, current);
                    // Otherwise the state would not compare what its name says.
                    (currentBranch == "facts").ShouldBe(state == "clean", $"The current statement answered {state}, {comparison} from {currentBranch}.");
                    (string answer, string branch) = await AnswerWithBranchAsync(database, candidate.For(current, comparison), current);
                    answer.ShouldBe(expected, $"{candidate.Name}: {state}, {comparison}");
                    answers.Add($"{expected} (current from {currentBranch}, candidate from {branch})");
                }

                output.WriteLine($"{candidate.Name}: {state}: same as current for {string.Join("; ", Comparisons.Zip(answers, (c, a) => $"{c} => {a}"))}");
            }
        }

        async Task<string> ArrangedAsync(Func<string, SqlServerOpenEhrStore, Guid, Task> arrange)
        {
            (string database, SqlServerOpenEhrStore store, Guid ehr) = await VisibilityFixtureAsync();
            await arrange(database, store, ehr);
            return database;
        }
    }

    [SqlServerBenchmarkFact]
    public async Task GivenOneMillionCompositions_WhenTimingEachCandidate_ThenTheReportHoldsEverySample()
    {
        IReadOnlyList<AqlBenchmarkCandidate> candidates = Candidates();
        AqlBenchmarkCandidate.RequireComparableTimings(candidates);
        CancellationToken cancellationToken = CancellationToken.None;
        string name = Environment.GetEnvironmentVariable(DatabaseVariable).ShouldNotBeNull();
        var report = new AqlBenchmarkReport(Environment.GetEnvironmentVariable(AqlBenchmarkReport.OutputFileVariable));
        AqlBenchmarkDataset dataset = await AqlBenchmarkDataset.ResumeCurrentAsync(
            databases, await SqlServerTestDatabases.OpenPersistentAsync(name, cancellationToken), report.Note, cancellationToken);
        await SqlServerAqlBenchmarkTests.VerifyFixtureAsync(dataset, report, cancellationToken);
        const string Comparison = ">= 140";
        CompiledAqlQuery current = Compile(Comparison);
        foreach (AqlBenchmarkCandidate candidate in candidates)
        {
            if (candidate.Setup is not null)
            {
                long start = Stopwatch.GetTimestamp();
                await RunSetupAsync(dataset.Database, candidate);
                report.Note(FormattableString.Invariant($"{candidate.Name}: setup took {Stopwatch.GetElapsedTime(start)}"));
            }

            string sql = candidate.For(current, Comparison);
            AqlBenchmarkSeries series = report.Add(new AqlBenchmarkSeries("candidate " + candidate.Name, 2000, 20, 100, gates: false));
            await series.RunAsync(
                _ => AnswerAsync(dataset.Database, sql, current),
                (_, answer) => answer.ShouldBe("714285"),
                before: _ =>
                {
                    report.Checkpoint();
                    return Task.CompletedTask;
                });
            if (series.IsComplete)
            {
                series.Details.AddRange(await AqlBenchmarkPlan.DescribeAsync(dataset.Database,
                    Compile(Comparison) with { Sql = sql, JsonControl = null }, "candidate-" + candidate.Name, TimeSpan.FromMinutes(5), cancellationToken));
            }

            report.Checkpoint();
        }

        await report.PublishAsync(output.WriteLine);
        report.Series.Where(x => !x.IsComplete).Select(x => x.Name).ShouldBeEmpty("These series timed out, so they have no percentile.");
    }

    /// <summary>The production and control commit series, after every candidate's setup, to show what its schema costs a commit.</summary>
    [SqlServerBenchmarkFact]
    public async Task GivenEveryCandidateSetup_WhenTimingCommits_ThenTheReportHoldsEverySample()
    {
        CancellationToken cancellationToken = CancellationToken.None;
        string name = Environment.GetEnvironmentVariable(DatabaseVariable).ShouldNotBeNull();
        var report = new AqlBenchmarkReport(Environment.GetEnvironmentVariable(AqlBenchmarkReport.OutputFileVariable));
        AqlBenchmarkDataset dataset = await AqlBenchmarkDataset.ResumeCurrentAsync(
            databases, await SqlServerTestDatabases.OpenPersistentAsync(name, cancellationToken), report.Note, cancellationToken);
        await SqlServerAqlBenchmarkTests.VerifyFixtureAsync(dataset, report, cancellationToken);
        foreach (AqlBenchmarkCandidate candidate in Candidates().Where(c => c.Setup is not null))
        {
            await RunSetupAsync(dataset.Database, candidate);
            report.Note("setup applied: " + candidate.Name);
        }

        await SqlServerAqlBenchmarkTests.MeasureCommitsAsync(dataset, report, cancellationToken);
        await report.PublishAsync(output.WriteLine);
        report.Series.Where(x => !x.IsComplete).Select(x => x.Name).ShouldBeEmpty("These series timed out, so they have no percentile.");
    }

    // The one composition the anomalies touch; it holds sibling and nested observations.
    private const string SiblingsOnly = "ObjectUid = (SELECT TOP (1) ObjectUid FROM dbo.Node WHERE TenantId = 1 AND EhrId = @ehr AND RmType = N'SECTION');";

    // The writer marks a version with such nodes. Marking every version of the EHR is enough to select the fallback.
    private const string Untrusted = "UPDATE dbo.ObjectVersion SET NumericFactsTrusted = 0 WHERE TenantId = 1 AND EhrId = @ehr AND NumericFactsComplete = 1; ";

    private static IReadOnlyList<AqlBenchmarkCandidate> Candidates()
    {
        string directory = Environment.GetEnvironmentVariable(DirectoryVariable).ShouldNotBeNull($"Set {DirectoryVariable}.");
        AqlBenchmarkCandidate[] candidates =
        [
            .. Directory.GetFiles(directory, "*.sql").Order(StringComparer.Ordinal).Select(path => new AqlBenchmarkCandidate(
                Path.GetFileNameWithoutExtension(path), File.ReadAllText(path),
                Path.ChangeExtension(path, ".setup") is { } setup && File.Exists(setup) ? File.ReadAllText(setup) : null)),
        ];
        candidates.ShouldNotBeEmpty();
        Directory.GetFiles(directory, "*.setup").Select(Path.GetFileNameWithoutExtension).Except(candidates.Select(c => c.Name))
            .ShouldBeEmpty("These setups have no statement beside them, so they would be skipped.");
        return candidates;
    }

    private static CompiledAqlQuery Compile(string comparison)
    {
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(Parse(Population + comparison), new Dictionary<string, object?>(), 1, 0, 1001);
        compiled.JsonControl.ShouldNotBeNull();
        return compiled;
    }

    // Visible, superseded, deleted, non-queryable, later non-queryable and other-tenant data, each with matching magnitudes.
    private async Task<(string Database, SqlServerOpenEhrStore Store, Guid Ehr)> VisibilityFixtureAsync()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await TestSql.ExecuteAsync(database, "ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON;");
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        var store = new SqlServerOpenEhrStore(_ => database);
        Guid ehr = await NewEhrWithAsync(store, Tenant,
            Composition("siblings", Reading(140, 151), Section("nested", Reading(139, 150), Reading(139))),
            Composition("same ordinal", Reading(140)),
            Composition("different path", Observation(BloodPressure, Event(null, Quantity("at0005", "other", 199)))),
            Composition("different id", Observation(Pulse, Event(null, Quantity("at0004", "other", 199)))));
        var updated = Guid.NewGuid();
        await CommitAsync(store, Tenant, ehr, updated, Composition("old", Reading(190)));
        await CommitAsync(store, Tenant, ehr, updated, Composition("new", Reading(130)), trunk: 2);
        var deleted = Guid.NewGuid();
        await CommitAsync(store, Tenant, ehr, deleted, Composition("deleted", Reading(170)));
        await store.CommitAsync(Tenant, TestWrites.DeleteComposition(ehr, deleted, 2, TestRm.At(3)), null, CancellationToken.None);

        var neverQueryable = Guid.NewGuid();
        await NewEhrAsync(store, Tenant, neverQueryable, isQueryable: false);
        await CommitAsync(store, Tenant, neverQueryable, Guid.NewGuid(), Composition("hidden", Reading(150)));
        Guid hidden = await NewEhrWithAsync(store, Tenant, Composition("hidden later", Reading(170)));
        Guid status = await TestSql.ScalarAsync<Guid>(database, "SELECT EhrStatusUid FROM dbo.Ehr WHERE TenantId = 1 AND EhrId = @ehr;", ("@ehr", hidden));
        VersionWrite change = TestWrites.UpdateEhrStatusVersion(status, 2, null, TestRm.At(2));
        ((EhrStatus)change.Data!).IsQueryable = false;
        await store.CommitAsync(Tenant, TestWrites.Contribution(hidden, TestRm.At(2), [change]), null, CancellationToken.None);

        var other = new TenantId(2);
        await NewEhrAsync(store, other, ehr);
        await CommitAsync(store, other, ehr, updated, Composition("other tenant", Reading(180)));
        return (database, store, ehr);
    }

    private static Observation Reading(params double[] values) =>
        Observation(BloodPressure, [.. values.Select(value => Event(null, Quantity("at0004", "Systolic", value)))]);

    private static async Task AnomalyAsync(string database, Guid ehr, string sql)
    {
        int changed = await TestSql.ScalarAsync<int>(database, sql + " SELECT @@ROWCOUNT;", ("@ehr", ehr));
        changed.ShouldBeGreaterThan(0, sql);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Benchmark-only; the operator who opts in supplies the script.")]
    private static async Task RunSetupAsync(string database, AqlBenchmarkCandidate candidate)
    {
        if (candidate.Setup is null)
        {
            return;
        }

        await AqlBenchmarkFixture.MarkSetupAsync(database);
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        foreach (string batch in candidate.SetupBatches)
        {
            await using var command = new SqlCommand(batch, connection) { CommandTimeout = 3600 };
            await command.ExecuteNonQueryAsync();
        }
    }

    // As AnswerAsync, with the branch that gave the answer. SQL Server sends no plan for a statement that fails.
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Benchmark-only; every value is a bound parameter.")]
    private static async Task<(string Answer, string Branch)> AnswerWithBranchAsync(string database, string sql, CompiledAqlQuery compiled)
    {
        string answer = await AnswerAsync(database, sql, compiled);
        if (answer.StartsWith(Refused, StringComparison.Ordinal))
        {
            return (answer, "a refusal");
        }

        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using (var statistics = new SqlCommand("SET STATISTICS XML ON;", connection))
        {
            await statistics.ExecuteNonQueryAsync();
        }

        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 300 };
        command.Parameters.AddRange([.. compiled.Parameters.Select(p => (SqlParameter)((ICloneable)p).Clone())]);
        List<string> plans = [];
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        do
        {
            while (await reader.ReadAsync())
            {
                if (reader.GetName(0) == AqlBenchmarkPlan.ShowplanColumn)
                {
                    plans.Add(reader.GetString(0));
                }
            }
        }
        while (await reader.NextResultAsync());

        plans.ShouldNotBeEmpty();
        return (answer, AqlBenchmarkPlan.RanOpenJson(plans) ? "JSON" : "facts");
    }

    // The count, or the reason of the refusal the executor would report, so that both statements must refuse alike.
    // A client timeout or any other SQL error is no answer, so it propagates.
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Benchmark-only; every value is a bound parameter.")]
    private static async Task<string> AnswerAsync(string database, string sql, CompiledAqlQuery compiled)
    {
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 300 };
        command.Parameters.AddRange([.. compiled.Parameters.Select(p => (SqlParameter)((ICloneable)p).Clone())]);
        try
        {
            await using SqlDataReader reader = await command.ExecuteReaderAsync();
            (await reader.ReadAsync()).ShouldBeTrue();
            reader.FieldCount.ShouldBe(1);
            string answer = Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture)!;
            (await reader.ReadAsync()).ShouldBeFalse();
            // Reading on surfaces an error raised after the count.
            (await reader.NextResultAsync()).ShouldBeFalse();
            return answer;
        }
        catch (SqlException ex) when (AqlUnsupportedValue.TryGetRefusal(ex, out AqlExecutionResult.NotSupported? refusal))
        {
            return Refused + refusal.Reason;
        }
    }
}
