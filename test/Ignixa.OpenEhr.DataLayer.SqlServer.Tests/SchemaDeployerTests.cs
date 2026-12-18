// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Trait("Category", "Integration")]
public sealed class SchemaDeployerTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string LedgerSql = "SELECT CONCAT(Version, N':', Name) FROM dbo.SchemaVersion ORDER BY Version;";

    private const string StorageTablesSql =
        "SELECT t.name FROM sys.tables AS t WHERE SCHEMA_NAME(t.schema_id) = N'dbo' ORDER BY t.name;";

    private const string NodeParentIndexSql =
        """
        SELECT CONCAT(i.name COLLATE DATABASE_DEFAULT, N'|', i.type_desc COLLATE DATABASE_DEFAULT, N'|', i.is_unique, N'|',
            STRING_AGG(c.name COLLATE DATABASE_DEFAULT, N',') WITHIN GROUP (ORDER BY ic.key_ordinal))
        FROM sys.indexes AS i
        JOIN sys.index_columns AS ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0
        JOIN sys.columns AS c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
        WHERE i.object_id = OBJECT_ID(N'dbo.Node') AND i.name = N'IX_Node_Parent'
        GROUP BY i.name, i.type_desc, i.is_unique;
        """;

    private static readonly string[] LatestLedger = ["1:BaselineStorage", "2:Node", "3:NodeQueryIndexes", "4:IngestionReceiptQuery", "5:DomainPorts"];

    [SqlServerFact]
    public async Task GivenEmptyDatabase_WhenDeploying_ThenLedgerRecordsEachMigrationOnceInOrder()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger);
    }

    [SqlServerFact]
    public async Task GivenEmptyDatabase_WhenDeploying_ThenNodeHasANonUniqueParentIndexLedByTheChainKey()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, NodeParentIndexSql)).ShouldBe(
            ["IX_Node_Parent|NONCLUSTERED|0|TenantId,EhrId,ObjectUid,TrunkVersion,ParentOrdinal"]);
    }

    [SqlServerFact]
    public async Task GivenVersionTwoDatabaseWithNodeRows_WhenDeployingVersionThree_ThenOnlyTheIndexAndLedgerRowAreAdded()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 2, CancellationToken.None);
        var ehrId = Guid.NewGuid();
        var objectUid = Guid.NewGuid();
        await StorageRows.InsertFirstVersionAsync(database, 7, ehrId, objectUid);
        await StorageRows.InsertNodeAsync(database, 7, ehrId, objectUid, 0, null, "/0/");
        await StorageRows.InsertNodeAsync(database, 7, ehrId, objectUid, 1, 0, "/0/1/");
        const string NodesSql = "SELECT (SELECT * FROM dbo.Node ORDER BY TenantId, EhrId, ObjectUid, TrunkVersion, Ordinal FOR JSON PATH);";
        const string LedgerWithTimesSql =
            "SELECT CONCAT(Version, N':', Name, N'@', CONVERT(nvarchar(33), AppliedAtUtc, 126)) FROM dbo.SchemaVersion ORDER BY Version;";
        string nodesBefore = string.Concat(await TestSql.StringsAsync(database, NodesSql));
        IReadOnlyList<string> ledgerBefore = await TestSql.StringsAsync(database, LedgerWithTimesSql);
        (await TestSql.StringsAsync(database, NodeParentIndexSql)).ShouldBeEmpty();

        await SchemaDeployer.DeployAsync(database, 3, CancellationToken.None);

        string.Concat(await TestSql.StringsAsync(database, NodesSql)).ShouldBe(nodesBefore);
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.Node;")).ShouldBe(2);
        IReadOnlyList<string> ledgerAfter = await TestSql.StringsAsync(database, LedgerWithTimesSql);
        ledgerAfter.Take(2).ShouldBe(ledgerBefore);
        ledgerAfter.Select(row => row[..row.IndexOf('@', StringComparison.Ordinal)]).ShouldBe(LatestLedger[..3]);
        (await TestSql.StringsAsync(database, NodeParentIndexSql)).ShouldHaveSingleItem();
    }

    [SqlServerFact]
    public async Task GivenVersionThreeWithReceipts_WhenDeployingVersionFourTwice_ThenTheIndexAndExistingReceiptsAreAvailable()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 3, CancellationToken.None);
        var store = new SqlServerOpenEhrStore(_ => database);
        var tenant = new TenantId(1);
        var key = new SourceVersionKey(new SourceResourceKey("endpoint", "Observation", "id "), "1");
        SourceReceipt existing = await store.RecordFailureAsync(tenant, key, "kept", 1, CancellationToken.None);
        const string IndexSql =
            """
            SELECT c.name
            FROM sys.indexes AS i
            JOIN sys.index_columns AS ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns AS c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID(N'dbo.IngestionReceipt') AND i.name = N'IX_IngestionReceipt_StateEndpoint'
                AND ic.key_ordinal > 0
            ORDER BY ic.key_ordinal;
            """;
        (await TestSql.StringsAsync(database, IndexSql)).ShouldBeEmpty();

        await SchemaDeployer.DeployAsync(database, 4, CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 4, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger[..4]);
        (await TestSql.StringsAsync(database, IndexSql)).ShouldBe(["TenantId", "State", "SourceEndpointHash"]);
        var query = ((IIngestionStore)store as IIngestionReceiptQuery).ShouldNotBeNull();
        (await query.ListReceiptsAsync(tenant, ReceiptState.Failed, "endpoint", 1, null, CancellationToken.None))
            .ShouldBe([existing]);
    }

    [SqlServerFact]
    public async Task GivenVersionThreeWithAnExistingOrdinalFunction_WhenDeployingVersionFour_ThenItReplacesTheStaleDefinition()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 3, CancellationToken.None);
        await TestSql.ExecuteAsync(database,
            "CREATE FUNCTION dbo.ReceiptOrdinalKey(@text nvarchar(max)) RETURNS varbinary(max) AS BEGIN RETURN 0x00; END;");

        await SchemaDeployer.DeployAsync(database, 4, CancellationToken.None);

        (await TestSql.ScalarAsync<string>(database,
            "SELECT CONVERT(varchar(6), dbo.ReceiptOrdinalKey(N'a'), 2);")).ShouldBe("010061");
        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger[..4]);
    }

    [SqlServerFact]
    public async Task GivenVersionFourDatabaseWithTemplates_WhenDeployingLatest_ThenStoredQueriesAreAddedAndTemplatesAreKept()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 4, CancellationToken.None);
        var store = new SqlServerOpenEhrStore(_ => database);
        var template = new TemplateRecord(
            "kept", "<template/>", null, null, new DateTimeOffset(2026, 12, 11, 1, 2, 3, TimeSpan.Zero));
        // A pre-upgrade writer had no Revision column; seed its exact row rather than using the current writer.
        await TestSql.ExecuteAsync(
            database,
            "INSERT dbo.Template (TenantId, TemplateId, OptXml, CreatedTimestamp) VALUES (1, @id, @xml, @created);",
            ("@id", template.TemplateId),
            ("@xml", template.OptXml),
            ("@created", template.CreatedTimestamp.UtcDateTime));
        (await TestSql.StringsAsync(database, StorageTablesSql)).ShouldNotContain("StoredQuery");
        (await TestSql.StringsAsync(database, StorageTablesSql)).ShouldNotContain("ItemTag");

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger);
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.StoredQuery;")).ShouldBe(0);
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.ItemTag;")).ShouldBe(0);
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.CompositionTemplateReference;")).ShouldBe(0);
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.TemplateProtection;")).ShouldBe(0);
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.TemplateAuthorityLease WHERE LeaseId = 1 AND Generation = 0 AND OwnerId IS NULL;")).ShouldBe(1);
        (await store.GetAsync(new TenantId(1), "kept", CancellationToken.None)).ShouldBe(template);
    }

    [SqlServerFact]
    public async Task GivenEmptyDatabase_WhenDeploying_ThenEveryStorageTableAndTheLedgerExist()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, StorageTablesSql)).ShouldBe(
        [
            "CompositionTemplateReference",
            "Contribution",
            "Ehr",
            "IngestionAssociation",
            "IngestionCheckpoint",
            "IngestionReceipt",
            "ItemTag",
            "Node",
            "ObjectVersion",
            "SchemaVersion",
            "StoredQuery",
            "SubjectLink",
            "Template",
            "TemplateAuthorityLease",
            "TemplateProtection",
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
    public async Task GivenVersionOneDatabaseWithData_WhenDeployingLatest_ThenNodeAndItsIndexAreAddedAndDataIsKept()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 1, CancellationToken.None);
        var ehrId = Guid.NewGuid();
        var objectUid = Guid.NewGuid();
        await StorageRows.InsertFirstVersionAsync(database, 7, ehrId, objectUid);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger);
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

        before.Count.ShouldBe(LatestLedger.Length);
        (await TestSql.StringsAsync(database, LedgerWithTimesSql)).ShouldBe(before);
    }

    [SqlServerFact]
    public async Task GivenEmptyDatabase_WhenDeploymentsRunConcurrently_ThenAllSucceedAndEachMigrationIsAppliedOnce()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => SchemaDeployer.DeployAsync(database, CancellationToken.None))));

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger);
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

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger);
    }

    [SqlServerFact]
    public async Task GivenDatabaseBelowCompatibilityLevel160_WhenDeploying_ThenItThrowsNamingTheLevelAndAppliesNothing()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SetCompatibilityLevelAsync(database, 150);

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(
            () => SchemaDeployer.DeployAsync(database, CancellationToken.None));

        ex.Message.ShouldBe("The database is below the required compatibility level 160; schema deployment requires compatibility level 160 or higher. No schema was applied.");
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
    public async Task GivenDatabaseAtCompatibilityLevel160_WhenDeploying_ThenItDeploysEveryMigration()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SetCompatibilityLevelAsync(database, 160);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger);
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

        ex.Message.ShouldContain("version 5");
        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger);
    }
}
