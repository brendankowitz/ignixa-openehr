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
    private static readonly string HypertensiveCount = "SELECT COUNT(*) FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + BloodPressure
        + "] WHERE o/" + ItemPath("at0004") + "/value/magnitude >= 140";

    [SqlServerFact]
    public async Task GivenAMissingLatestOrUnloadedDatabase_WhenPreparingToTimeAnUpgrade_ThenItIsRefused()
    {
        await Should.ThrowAsync<InvalidOperationException>(() => SqlServerTestDatabases.OpenExistingAsync("IgnixaOpenEhr_NoSuchDatabase"));
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, SchemaDeployer.LatestVersion - 1, CancellationToken.None);
        (await Should.ThrowAsync<InvalidOperationException>(() => SqlServerEhrWriteBenchmarkTests.RequireUpgradeFixtureAsync(database)))
            .Message.ShouldContain("untouched 1M fixture");
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        (await Should.ThrowAsync<InvalidOperationException>(() => SqlServerEhrWriteBenchmarkTests.RequireUpgradeFixtureAsync(database)))
            .Message.ShouldContain("already at the latest schema");
    }

    [SqlServerFact]
    public async Task GivenAChangedDatabase_WhenRequiringTheFixture_ThenItIsRefused()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        var ehr = Guid.NewGuid();
        await NewEhrAsync(store, new TenantId(AqlBenchmarkModel.TenantId), ehr);
        await CommitAsync(store, new TenantId(AqlBenchmarkModel.TenantId), ehr, Guid.NewGuid(), Composition("c", BloodPressureObservation(("2026-03-01T10:00:00Z", 120d, 80d))));
        await AqlBenchmarkFixture.RequireTrustedAsync(database);
        (await Should.ThrowAsync<InvalidOperationException>(() => AqlBenchmarkFixture.RequireRowsAsync(database))).Message.ShouldContain("(Ehr, 1)");

        await TestSql.ExecuteAsync(database, "UPDATE v SET NumericFactsTrusted = 0 FROM dbo.ObjectVersion v JOIN dbo.VersionedObject o ON o.TenantId = v.TenantId AND o.EhrId = v.EhrId AND o.ObjectUid = v.ObjectUid WHERE o.Kind = 1;");
        (await Should.ThrowAsync<InvalidOperationException>(() => AqlBenchmarkFixture.RequireTrustedAsync(database))).Message.ShouldStartWith("1 live compositions");

        await AqlBenchmarkFixture.MarkSetupAsync(database);
        (await Should.ThrowAsync<InvalidOperationException>(() => AqlBenchmarkFixture.RequireRowsAsync(database))).Message.ShouldStartWith("A candidate's setup");
    }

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

    [SqlServerFact]
    public async Task GivenAnUntrustedVersion_WhenVerifyingTheFirstExecution_ThenTheFallbackIsNamed()
    {
        AqlBenchmarkDataset dataset = await AqlBenchmarkDataset.CreateAsync(databases, output.WriteLine, CancellationToken.None, ehrs: 1);
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(Parse(HypertensiveCount), new Dictionary<string, object?>(), 1, 0, 1001);
        await TestSql.ExecuteAsync(dataset.Database, "UPDATE TOP (1) dbo.ObjectVersion SET NumericFactsTrusted = 0 WHERE NumericFactsComplete = 1;");
        await QueryAsync(dataset.Database, HypertensiveCount);

        InvalidOperationException error = await Should.ThrowAsync<InvalidOperationException>(() => AqlBenchmarkPlan.VerifyIndexedAsync(dataset.Database, compiled, 1));

        error.Message.ShouldBe("The indexed execution ran the JSON fallback.");
        IReadOnlyList<string> plan = await AqlBenchmarkPlan.DescribeAsync(
            dataset.Database, compiled with { JsonControl = null }, "fallback", TimeSpan.FromSeconds(60), CancellationToken.None);
        plan[^1].ShouldBe("  OPENJSON executed: yes");
    }

    [SqlServerTheory]
    [InlineData(20, -1, "SELECT 2;")]
    [InlineData(20, 34, "SELECT 2")]
    [InlineData(0, 16, "SELECT 1;")]
    public async Task GivenStatementOffsets_WhenReadingItsText_ThenMinusOneIsTheEndOfTheBatch(int start, int end, string expected)
    {
        string text = await TestSql.ScalarAsync<string>(SqlServerTestConnection.Required,
            $"SELECT {AqlBenchmarkPlan.StatementText} FROM (SELECT @start AS statement_start_offset, @end AS statement_end_offset) AS s CROSS JOIN (SELECT CONVERT(nvarchar(max), N'SELECT 1; SELECT 2;') AS text) AS t;",
            ("@start", start), ("@end", end));

        text.ShouldBe(expected);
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
    public async Task GivenALoadInterruptedBeforeItsProgressRow_WhenResuming_ThenItStartsFromTheFirstComposition()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        await TestSql.ExecuteAsync(database, AqlBenchmarkSql.PrepareCurrentLoad + " DELETE dbo.BenchmarkLoad;");

        AqlBenchmarkDataset dataset = await AqlBenchmarkDataset.ResumeCurrentAsync(databases, database, output.WriteLine, CancellationToken.None, ehrs: 1);

        (await dataset.CountAsync(CancellationToken.None)).ShouldBe(new AqlBenchmarkDataset.Counts(1, 10, 1, 110));
    }

    [SqlServerFact]
    public async Task GivenInterruptedCurrentSchemaLoad_WhenResuming_ThenEveryRowMatchesTheUpgradedLoad()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await AqlBenchmarkDataset.ResumeCurrentAsync(databases, database, output.WriteLine, CancellationToken.None, ehrs: 1);
        AqlBenchmarkDataset resumed = await AqlBenchmarkDataset.ResumeCurrentAsync(databases, database, output.WriteLine, CancellationToken.None, ehrs: 3);
        AqlBenchmarkDataset upgraded = await AqlBenchmarkDataset.CreateAsync(databases, output.WriteLine, CancellationToken.None, ehrs: 3);
        await SchemaDeployer.DeployAsync(upgraded.Database, CancellationToken.None);

        (await resumed.CountAsync(CancellationToken.None)).ShouldBe(new AqlBenchmarkDataset.Counts(3, 30, 3, 330));
        string path = "/content[" + BloodPressure + "]/" + ItemPath("at0004");
        (await resumed.CountFactsAsync(path, CancellationToken.None)).ShouldBe(new AqlBenchmarkDataset.FactCounts(30, 120, 0, 120, 60, 23, 19));

        // Path ids are database-local, so facts compare by path text. Audits and the EHR_STATUS uid come from separate templates.
        string other = new SqlConnectionStringBuilder(upgraded.Database).InitialCatalog;
        (string Name, string Select, int Rows)[] tables =
        [
            ("NumericFact", "SELECT f.EhrId, f.ObjectUid, f.TrunkVersion, f.AnchorOrdinal, f.LeafOrdinal, f.ExactValue, p.Path, p.PathHash FROM {0}.dbo.NumericFact f JOIN {0}.dbo.NumericPath p ON p.TenantId = f.TenantId AND p.PathId = f.PathId", 120),
            ("Node", "SELECT EhrId, ObjectUid, TrunkVersion, Ordinal, ParentOrdinal, AncestorPath, ArchetypeNodeId, RmType, ArchetypePath, JsonFragment FROM {0}.dbo.Node", 330),
            ("CompositionTemplateReference", "SELECT EhrId, ObjectUid, TrunkVersion, TemplateId FROM {0}.dbo.CompositionTemplateReference", 30),
            ("ObjectVersion", "SELECT EhrId, ObjectUid, TrunkVersion, VersionUid, ContributionUid, IsLatest, NumericFactsComplete, ISNULL(NumericFactsTrusted, 1) AS Trusted, DataJson FROM {0}.dbo.ObjectVersion", 33),
        ];
        foreach ((string name, string select, int rows) in tables)
        {
            string mine = select.Replace("{0}.", string.Empty, StringComparison.Ordinal);
            string theirs = select.Replace("{0}", "[" + other + "]", StringComparison.Ordinal);
            (await TestSql.ScalarAsync<int>(database, $"SELECT COUNT(*) FROM ({mine} INTERSECT {theirs}) AS same;")).ShouldBe(rows, name);
            (await TestSql.ScalarAsync<int>(database, $"SELECT COUNT(*) FROM dbo.{name};")).ShouldBe(rows, name);
        }

        RowsOf(await QueryAsync(database, HypertensiveCount)).ShouldBe([[19L]]);
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(Parse(HypertensiveCount), new Dictionary<string, object?>(), 1, 0, 1001);
        (await AqlBenchmarkPlan.VerifyIndexedAsync(database, compiled, 1)).ShouldContain("JSON/OPENJSON executions=0");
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
