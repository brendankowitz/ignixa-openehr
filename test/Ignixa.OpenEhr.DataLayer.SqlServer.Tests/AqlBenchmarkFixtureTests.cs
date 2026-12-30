// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Microsoft.Data.SqlClient;
using Xunit.Abstractions;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Trait("Category", "Integration")]
public sealed class AqlBenchmarkFixtureTests(SqlServerTestDatabases databases, ITestOutputHelper output) : IClassFixture<SqlServerTestDatabases>
{
    [SqlServerFact]
    public async Task GivenActiveWrite_WhenSamplingFromAnotherConnection_ThenReportTheWritersTransaction()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await TestSql.ExecuteAsync(database, "CREATE TABLE dbo.LogProbe (Id int);");
        await using var writer = new SqlConnection(database);
        await writer.OpenAsync();
        await using var transaction = (SqlTransaction)await writer.BeginTransactionAsync();
        await using var insert = new SqlCommand("INSERT dbo.LogProbe VALUES (1); SELECT CURRENT_TRANSACTION_ID();", writer, transaction);
        long id = (long)(await insert.ExecuteScalarAsync())!;
        var report = new AqlBenchmarkReport();
        var usage = new AqlBenchmarkLog(report.Note);
        await usage.SampleAsync(database);
        report.ToText().ShouldContain(FormattableString.Invariant($"transaction={id} used="));
        usage.Summary.ShouldNotContain("unobserved");
        usage.Summary.ShouldContain("failed probes=0");
    }

    [SqlServerFact]
    public async Task GivenWrongSeedShapeOrDatabaseOptions_WhenValidating_ThenUpgradeIsRefused()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await TestSql.ExecuteAsync(database, "ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON; ALTER DATABASE CURRENT SET RECOVERY SIMPLE;");
        await SchemaDeployer.DeployAsync(database, 4, CancellationToken.None);
        await AqlBenchmarkSeed.VerifySchemaAsync(database);
        await TestSql.ExecuteAsync(database, "ALTER DATABASE CURRENT SET RECOVERY FULL;");
        await Should.ThrowAsync<InvalidDataException>(() => AqlBenchmarkSeed.VerifySchemaAsync(database));
        await TestSql.ExecuteAsync(database, "ALTER DATABASE CURRENT SET RECOVERY SIMPLE; ALTER DATABASE CURRENT SET COMPATIBILITY_LEVEL = 150;");
        await Should.ThrowAsync<InvalidDataException>(() => AqlBenchmarkSeed.VerifySchemaAsync(database));
        await TestSql.ExecuteAsync(database, "ALTER DATABASE CURRENT SET COMPATIBILITY_LEVEL = 160; CREATE TABLE dbo.NumericFact (Id int);");
        await Should.ThrowAsync<InvalidDataException>(() => AqlBenchmarkSeed.VerifySchemaAsync(database));
    }

    [SqlServerFact]
    public async Task GivenMatchedCommits_WhenMeasuring_ThenBothSeriesRecordActualWritesAndLogDeltas()
    {
        AqlBenchmarkDataset dataset = await AqlBenchmarkDataset.CreateAsync(databases, output.WriteLine, CancellationToken.None, ehrs: 1);
        var populations = new AqlBenchmarkReport();
        foreach (bool jsonOnly in new[] { false, true })
        {
            await SqlServerAqlBenchmarkTests.MeasurePopulationAsync(dataset, populations, new SqlServerAqlOptions(), jsonOnly, 1, 2, 4, CancellationToken.None);
        }

        populations.Series.ShouldAllBe(s => s.IsComplete);
        populations.Series.Select(s => s.Gates).ShouldBe([true, false]);
        var report = new AqlBenchmarkReport();
        await SqlServerAqlBenchmarkTests.MeasureCommitsAsync(dataset, report, CancellationToken.None, samples: 2);
        report.Series.Count.ShouldBe(2);
        report.Series.ShouldAllBe(s => s.IsComplete);
        report.ToText().ShouldContain("delta");
        output.WriteLine(report.ToText());
        (await TestSql.ScalarAsync<int>(dataset.Database, "SELECT COUNT(*) FROM dbo.NumericFact;")).ShouldBe(68);
        (await TestSql.ScalarAsync<int>(dataset.Database, "SELECT COUNT(*) FROM dbo.Node;")).ShouldBe(264);
    }

    [SqlServerFact]
    public async Task GivenBulkNodes_WhenDeploying_ThenAllMagnitudeOccurrencesAreIndexedUnderRcsi()
    {
        var report = new AqlBenchmarkReport();
        AqlBenchmarkDataset dataset = await AqlBenchmarkDataset.CreateAsync(databases, report.Note, CancellationToken.None, ehrs: 3);
        output.WriteLine(report.ToText());
        report.ToText().ShouldContain("log sample");
        report.ToText().ShouldContain("peak transaction used+reserved");
        (await dataset.CountAsync(CancellationToken.None)).ShouldBe(new AqlBenchmarkDataset.Counts(3, 30, 3, 330));
        (await TestSql.ScalarAsync<int>(dataset.Database, "SELECT COUNT(*) FROM dbo.NumericFact;")).ShouldBe(120);
        (await TestSql.ScalarAsync<int>(dataset.Database, "SELECT COUNT(*) FROM dbo.ObjectVersion WHERE NumericFactsComplete = 1;")).ShouldBe(30);
        (await TestSql.ScalarAsync<bool>(dataset.Database, "SELECT is_read_committed_snapshot_on FROM sys.databases WHERE database_id = DB_ID();")).ShouldBeTrue();
        string path = "/content[" + BloodPressure + "]/" + ItemPath("at0004");
        (await dataset.CountFactsAsync(path, CancellationToken.None)).ShouldBe(new AqlBenchmarkDataset.FactCounts(30, 120, 0, 120, 60, 23, 19));

        string query = "SELECT COUNT(*) FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure
            + "] WHERE o/" + ItemPath("at0004") + "/value/magnitude >= 140";
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(Parse(query), new Dictionary<string, object?>(), 1, 0, 1001);
        for (int i = 1; i <= 2; i++)
        {
            RowsOf(await QueryAsync(dataset.Database, query)).ShouldBe([[19L]]);
            string evidence = await AqlBenchmarkPlan.VerifyIndexedAsync(dataset.Database, compiled, i);
            output.WriteLine(evidence);
            evidence.ShouldContain("JSON/OPENJSON executions=0");
            evidence.ShouldContain("fact rows=23");
        }

        await TestSql.ExecuteAsync(dataset.Database, "UPDATE TOP (1) dbo.ObjectVersion SET NumericFactsTrusted = 0 WHERE NumericFactsComplete = 1;");
        RowsOf(await QueryAsync(dataset.Database, query)).ShouldBe([[19L]]);
        InvalidOperationException error = await Should.ThrowAsync<InvalidOperationException>(() => AqlBenchmarkPlan.VerifyIndexedAsync(dataset.Database, compiled, 3));
        error.Message.ShouldContain("JSON fallback");
        await TestSql.ExecuteAsync(dataset.Database, "UPDATE dbo.ObjectVersion SET NumericFactsTrusted = 1 WHERE ObjectUid IN (SELECT ObjectUid FROM dbo.Node);");
        IReadOnlyList<string> plan = await AqlBenchmarkPlan.DescribeAsync(dataset.Database, compiled, "smoke", TimeSpan.FromSeconds(60), CancellationToken.None);
        output.WriteLine(plan[^1]);
        plan[^1].ShouldContain("fact rows=23");
    }

    // Other tests drop their databases in SINGLE_USER while this lookup runs. Reading the text of a cached trigger opens its
    // database, and every store write of an EHR_STATUS caches one.
    [SqlServerFact]
    public async Task GivenACachedTriggerOfADatabaseThatCannotBeOpened_WhenVerifying_ThenOnlyTheMeasuredDatabaseIsRead()
    {
        AqlBenchmarkDataset dataset = await AqlBenchmarkDataset.CreateAsync(databases, output.WriteLine, CancellationToken.None, ehrs: 1);
        string query = "SELECT COUNT(*) FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure
            + "] WHERE o/" + ItemPath("at0004") + "/value/magnitude >= 140";
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(Parse(query), new Dictionary<string, object?>(), 1, 0, 1001);
        (string other, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrAsync(store, new TenantId(1), Guid.NewGuid());
        await QueryAsync(other, query);
        await QueryAsync(dataset.Database, query);
        await using var only = new SqlConnection(other);
        await only.OpenAsync();
        await using SqlCommand single = only.CreateCommand();
        single.CommandText = "ALTER DATABASE CURRENT SET SINGLE_USER WITH ROLLBACK IMMEDIATE;";
        await single.ExecuteNonQueryAsync();

        string evidence = await AqlBenchmarkPlan.VerifyIndexedAsync(dataset.Database, compiled, 1);

        evidence.ShouldContain("JSON/OPENJSON executions=0");
        evidence.ShouldNotContain("retried");
    }

    [SqlServerFact]
    public async Task GivenWritesDisabled_WhenCommitting_ThenNodesPersistWithoutFactsOrCoverage()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        using var recorder = SqlCommandRecorder.Start(database, disableFactWrites: true);
        await NewEhrWithAsync(store, new TenantId(1), Composition("control", BloodPressureObservation(
            ("2026-03-01T10:00:00Z", 120d, 80d), ("2026-03-01T10:05:00Z", 130d, 85d))));
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.Node;")).ShouldBe(11);
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.NumericFact;")).ShouldBe(0);
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.ObjectVersion WHERE NumericFactsComplete = 1;")).ShouldBe(0);
        (await TestSql.QueryAsync(database, "SELECT NumericFactsTrusted FROM dbo.ObjectVersion WHERE DataJson LIKE N'%COMPOSITION%';", reader => reader.GetBoolean(0)))
            .ShouldBe([false]);
    }
}
