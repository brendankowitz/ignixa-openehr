// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Xunit.Abstractions;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Costs on a loaded database that the latency benchmark does not cover: upgrading its schema, creating an EHR and updating
/// an EHR_STATUS. Opt-in; both tests change the database that <see cref="DatabaseVariable"/> names, so restore it before each.
/// </summary>
[Trait("Category", "BenchmarkEhrWrites")]
[Collection(SqlServerBenchmarkSuites.Name)]
public sealed class SqlServerEhrWriteBenchmarkTests(ITestOutputHelper output)
{
    private const string DatabaseVariable = "IGNIXA_OPENEHR_BENCHMARK_DATABASE";
    private const int Warmups = 5;
    private const int Samples = 100;

    private const string DataUsed = "SELECT SUM(CAST(FILEPROPERTY(name, 'SpaceUsed') AS bigint)) * 8192 FROM sys.database_files WHERE type = 0;";
    private const string LogAllocated = "SELECT SUM(CAST(size AS bigint)) * 8192 FROM sys.database_files WHERE type = 1;";

    private static readonly TenantId Tenant = new(1);

    [SqlServerBenchmarkFact]
    public async Task GivenTheLoadedDatabase_WhenDeployingTheCurrentSchema_ThenTheReportHoldsItsCost()
    {
        (string database, AqlBenchmarkReport report) = await OpenAsync();
        int from = await RequireUpgradeFixtureAsync(database);
        await TestSql.ExecuteAsync(database, "CHECKPOINT;");
        (long log, long data, long allocated) = await SizesAsync(database);
        long start = Stopwatch.GetTimestamp();
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        TimeSpan wall = Stopwatch.GetElapsedTime(start);
        await TestSql.ExecuteAsync(database, "CHECKPOINT;");
        (long logAfter, long dataAfter, long allocatedAfter) = await SizesAsync(database);
        report.Note(FormattableString.Invariant(
            $"deployment from v{from} to v{SchemaDeployer.LatestVersion}: wall={wall}; log bytes written={logAfter - log}; log allocated before={allocated} after={allocatedAfter}; data bytes used growth={dataAfter - data}"));
        await report.PublishAsync(output.WriteLine);
    }

    [SqlServerBenchmarkFact]
    public async Task GivenTheLoadedDatabase_WhenTimingEhrWrites_ThenTheReportHoldsEverySample()
    {
        (string database, AqlBenchmarkReport report) = await OpenAsync();
        var store = new SqlServerOpenEhrStore(_ => database);
        (Guid Ehr, Guid Status)[] ehrs = [.. Enumerable.Range(0, Warmups + Samples).Select(_ => (Guid.NewGuid(), Guid.NewGuid()))];
        // An earlier run on this persistent database leaves its own second versions behind.
        int updatedBefore = await UpdatedStatusesAsync();
        await MeasureAsync("EHR create", [.. ehrs.Select(e => TestWrites.NewEhr(e.Ehr, e.Status, null, TestRm.At(0)))]);
        await MeasureAsync("EHR_STATUS update",
            [.. ehrs.Select(e => TestWrites.Contribution(e.Ehr, TestRm.At(2), [TestWrites.UpdateEhrStatusVersion(e.Status, 2, null, TestRm.At(2))]))]);
        await report.PublishAsync(output.WriteLine);
        report.Series.Where(x => !x.IsComplete).Select(x => x.Name).ShouldBeEmpty("These series timed out, so they have no percentile.");

        (await UpdatedStatusesAsync() - updatedBefore).ShouldBe(ehrs.Length);

        Task<int> UpdatedStatusesAsync() => TestSql.ScalarAsync<int>(database,
            "SELECT COUNT(*) FROM dbo.ObjectVersion v JOIN dbo.Ehr e ON e.TenantId = v.TenantId AND e.EhrId = v.EhrId AND e.EhrStatusUid = v.ObjectUid WHERE v.TenantId = 1 AND v.IsLatest = 1 AND v.TrunkVersion = 2;");

        async Task MeasureAsync(string name, ContributionWrite[] writes)
        {
            AqlBenchmarkSeries series = report.Add(new AqlBenchmarkSeries(name, 200, Warmups, Samples, gates: false));
            await series.RunAsync(
                i => store.CommitAsync(Tenant, writes[i], null, CancellationToken.None),
                (_, result) => result.ShouldBeOfType<CommitResult.Committed>());
            report.Checkpoint();
        }
    }

    /// <summary>
    /// Refuses a database whose upgrade is not the one to time: one already at the latest schema, or not the untouched 1M fixture.
    /// The row counts come from metadata, so the check leaves the buffer pool as it was.
    /// </summary>
    /// <returns>The schema version the upgrade starts from.</returns>
    internal static async Task<int> RequireUpgradeFixtureAsync(string database)
    {
        int version = await TestSql.ScalarAsync<int>(database, "SELECT ISNULL(MAX(Version), 0) FROM dbo.SchemaVersion;");
        if (version >= SchemaDeployer.LatestVersion)
        {
            throw new InvalidOperationException("The database is already at the latest schema, so there is no upgrade to time.");
        }

        (string Table, long Rows)[] rows = [.. await TestSql.QueryAsync(database, """
            SELECT OBJECT_NAME(object_id), SUM(row_count) FROM sys.dm_db_partition_stats
            WHERE index_id IN (0, 1) AND object_id IN (OBJECT_ID(N'dbo.Ehr'), OBJECT_ID(N'dbo.Node'), OBJECT_ID(N'dbo.ObjectVersion'))
            GROUP BY object_id ORDER BY OBJECT_NAME(object_id);
            """, r => (r.GetString(0), r.GetInt64(1)))];
        return rows.SequenceEqual([("Ehr", 100_000L), ("Node", 11_000_000L), ("ObjectVersion", 1_100_000L)])
            ? version
            : throw new InvalidOperationException("The database does not hold the untouched 1M fixture. Found: " + string.Join(", ", rows));
    }

    private static async Task<(string Database, AqlBenchmarkReport Report)> OpenAsync()
    {
        string name = Environment.GetEnvironmentVariable(DatabaseVariable).ShouldNotBeNull($"Set {DatabaseVariable}.");
        return (await SqlServerTestDatabases.OpenExistingAsync(name),
            new AqlBenchmarkReport(Environment.GetEnvironmentVariable(AqlBenchmarkReport.OutputFileVariable)));
    }

    private static async Task<(long Log, long Data, long Allocated)> SizesAsync(string database) =>
        (await TestSql.ScalarAsync<long>(database, AqlBenchmarkSql.LogWritten),
            await TestSql.ScalarAsync<long>(database, DataUsed),
            await TestSql.ScalarAsync<long>(database, LogAllocated));
}
