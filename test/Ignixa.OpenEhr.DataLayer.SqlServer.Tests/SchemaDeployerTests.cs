// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Trait("Category", "Integration")]
public sealed class SchemaDeployerTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string LedgerSql = "SELECT CONCAT(Version, N':', Name) FROM dbo.SchemaVersion ORDER BY Version;";

    private const string StorageTablesSql =
        "SELECT t.name FROM sys.tables AS t WHERE SCHEMA_NAME(t.schema_id) = N'dbo' ORDER BY t.name;";

    [SqlServerFact]
    public async Task GivenEmptyDatabase_WhenDeploying_ThenLedgerRecordsEachMigrationOnceInOrder()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(["1:BaselineStorage", "2:Node"]);
    }

    [SqlServerFact]
    public async Task GivenEmptyDatabase_WhenDeploying_ThenEveryStorageTableAndTheLedgerExist()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, StorageTablesSql)).ShouldBe(
        [
            "Contribution",
            "Ehr",
            "IngestionAssociation",
            "IngestionCheckpoint",
            "IngestionReceipt",
            "Node",
            "ObjectVersion",
            "SchemaVersion",
            "SubjectLink",
            "Template",
            "VersionedObject",
        ]);
    }

    [SqlServerFact]
    public async Task GivenEmptyDatabase_WhenDeployingVersionOne_ThenOnlyBaselineStorageIsApplied()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);

        await SchemaDeployer.DeployAsync(database, 1, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(["1:BaselineStorage"]);
        (await TestSql.StringsAsync(database, StorageTablesSql)).ShouldNotContain("Node");
    }

    [SqlServerFact]
    public async Task GivenVersionOneDatabaseWithData_WhenDeployingLatest_ThenNodeIsAddedAndDataIsKept()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 1, CancellationToken.None);
        var ehrId = Guid.NewGuid();
        var objectUid = Guid.NewGuid();
        await StorageRows.InsertFirstVersionAsync(database, 7, ehrId, objectUid);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(["1:BaselineStorage", "2:Node"]);
        await StorageRows.InsertNodeAsync(database, 7, ehrId, objectUid, 0, null, "/0/");
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.ObjectVersion WHERE TenantId = 7;")).ShouldBe(1);
    }

    [SqlServerFact]
    public async Task GivenDeployedDatabase_WhenDeployingAgain_ThenLedgerRowsAreUnchanged()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        const string LedgerWithTimesSql =
            "SELECT CONCAT(Version, N'@', CONVERT(nvarchar(33), AppliedAtUtc, 126)) FROM dbo.SchemaVersion ORDER BY Version;";
        IReadOnlyList<string> before = await TestSql.StringsAsync(database, LedgerWithTimesSql);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        before.Count.ShouldBe(2);
        (await TestSql.StringsAsync(database, LedgerWithTimesSql)).ShouldBe(before);
    }

    [SqlServerFact]
    public async Task GivenEmptyDatabase_WhenDeploymentsRunConcurrently_ThenAllSucceedAndEachMigrationIsAppliedOnce()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => SchemaDeployer.DeployAsync(database, CancellationToken.None))));

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(["1:BaselineStorage", "2:Node"]);
    }

    [SqlServerFact]
    public async Task GivenLaterMigrationFails_WhenDeploying_ThenEarlierMigrationsInTheSameDeploymentAreRolledBack()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await TestSql.ExecuteAsync(database, "CREATE TABLE dbo.Node (Blocker int NOT NULL);");

        SqlException ex = await Should.ThrowAsync<SqlException>(() => SchemaDeployer.DeployAsync(database, CancellationToken.None));

        ex.Message.ShouldContain("'Node'");
        (await TestSql.StringsAsync(database, StorageTablesSql)).ShouldBe(["Node"]);
    }

    [SqlServerFact]
    public async Task GivenADeployment_WhenItRecordsTheLedger_ThenItRunsWithXactAbortOn()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await XactAbortProbe.InstallAsync(database);

        // The deployer creates the ledger only when it is missing, so a ledger created here, with the same shape and a
        // constraint added, makes the deployer's own ledger inserts observe the session.
        await TestSql.ExecuteAsync(
            database,
            """
            CREATE TABLE dbo.SchemaVersion
            (
                Version      int           NOT NULL,
                Name         nvarchar(128) COLLATE Latin1_General_100_BIN2 NOT NULL,
                AppliedAtUtc datetime2(7)  NOT NULL CONSTRAINT DF_SchemaVersion_AppliedAtUtc DEFAULT SYSUTCDATETIME(),
                CONSTRAINT PK_SchemaVersion PRIMARY KEY CLUSTERED (Version)
            );
            """);
        await XactAbortProbe.RequireOnAsync(database, "dbo.SchemaVersion");

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(["1:BaselineStorage", "2:Node"]);
    }

    [SqlServerFact]
    public async Task GivenDatabaseBelowCompatibilityLevel130_WhenDeploying_ThenItThrowsNamingTheLevelAndAppliesNothing()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SetCompatibilityLevelAsync(database, 120);

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(
            () => SchemaDeployer.DeployAsync(database, CancellationToken.None));

        ex.Message.ShouldContain("compatibility level 120");
        ex.Message.ShouldContain("130");
        (await TestSql.StringsAsync(database, StorageTablesSql)).ShouldBeEmpty();
    }

    [SqlServerFact]
    public async Task GivenConnectionStringWithACommandTimeout_WhenDeploying_ThenEveryDeploymentCommandRunsWithoutATimeout()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        string withTimeout = new SqlConnectionStringBuilder(database) { CommandTimeout = 7 }.ConnectionString;
        using SqlCommandRecorder recorder = SqlCommandRecorder.Start(database);

        await SchemaDeployer.DeployAsync(withTimeout, CancellationToken.None);

        IReadOnlyList<(string Text, int Timeout)> commands = recorder.Commands;
        commands.ShouldContain(c => c.Text.Contains("compatibility_level", StringComparison.Ordinal));
        commands.ShouldContain(c => c.Text.Contains("XACT_ABORT", StringComparison.Ordinal));
        commands.Where(c => c.Timeout != 0).Select(c => c.Text).ShouldBeEmpty();
    }

    // The compatibility check reads the level of the database the connection is in, by name (the form compatible with every
    // supported level); and, like the XACT_ABORT setup, it runs without a timeout. Each is pinned by its own command, since
    // the aggregate test above passes while any one of them regresses next to commands that are correct.
    [SqlServerFact]
    public async Task GivenConnectionStringWithACommandTimeout_WhenDeploying_ThenTheCompatibilityCheckAndXactAbortSetupEachRunWithoutATimeout()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        string withTimeout = new SqlConnectionStringBuilder(database) { CommandTimeout = 7 }.ConnectionString;
        using SqlCommandRecorder recorder = SqlCommandRecorder.Start(database);

        await SchemaDeployer.DeployAsync(withTimeout, CancellationToken.None);

        (string Text, int Timeout) compatibility = recorder.Commands.Single(
            c => c.Text.Contains("compatibility_level", StringComparison.Ordinal));
        compatibility.Text.ShouldContain("name = DB_NAME()");
        compatibility.Text.ShouldNotContain("DB_ID");
        compatibility.Timeout.ShouldBe(0);

        recorder.Commands.Where(c => c.Text.Contains("XACT_ABORT", StringComparison.Ordinal))
            .ShouldAllBe(c => c.Timeout == 0);
        recorder.Commands.ShouldContain(c => c.Text.Contains("XACT_ABORT", StringComparison.Ordinal));
    }

    [SqlServerFact]
    public async Task GivenDatabaseAtCompatibilityLevel130_WhenDeploying_ThenItDeploysEveryMigration()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SetCompatibilityLevelAsync(database, 130);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(["1:BaselineStorage", "2:Node"]);
    }

    // The level changes only the test's own database, which the fixture drops. The database name comes from the
    // connection string the fixture built, and QUOTENAME quotes it server-side.
    private static Task SetCompatibilityLevelAsync(string database, int level) =>
        TestSql.ExecuteAsync(
            database,
            $"""
            DECLARE @sql nvarchar(max) = N'ALTER DATABASE ' + QUOTENAME(DB_NAME()) + N' SET COMPATIBILITY_LEVEL = {level};';
            EXEC sys.sp_executesql @sql;
            """);

    [SqlServerFact]
    public async Task GivenDatabaseAtLatest_WhenDeployingAnOlderVersion_ThenItThrowsAndLeavesTheLedgerUnchanged()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(
            () => SchemaDeployer.DeployAsync(database, 1, CancellationToken.None));

        ex.Message.ShouldContain("version 2");
        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(["1:BaselineStorage", "2:Node"]);
    }
}
