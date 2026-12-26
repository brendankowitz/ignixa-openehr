// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Rm;
using Microsoft.Data.SqlClient;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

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

    private const string NodeRowsSql =
        "SELECT (SELECT * FROM dbo.Node ORDER BY TenantId, EhrId, ObjectUid, TrunkVersion, Ordinal FOR JSON PATH);";

    // Facts by path text, not PathId, which a backfill assigns in its own order.
    private const string NumericFactRowsSql =
        """
        SELECT CONCAT(f.TenantId, N'|', f.EhrId, N'|', f.ObjectUid, N'|', f.TrunkVersion, N'|', f.AnchorOrdinal, N'|',
            f.LeafOrdinal, N'|', p.Path, N'|', ISNULL(CONVERT(nvarchar(48), f.ExactValue), N'NULL'))
        FROM dbo.NumericFact AS f
        JOIN dbo.NumericPath AS p ON p.TenantId = f.TenantId AND p.PathId = f.PathId
        ORDER BY f.TenantId, f.EhrId, f.ObjectUid, f.TrunkVersion, f.AnchorOrdinal, f.LeafOrdinal, p.Path;
        """;

    // Every dictionary row; a duplicate path would show twice.
    private const string NumericPathsSql = "SELECT CONCAT(TenantId, N'|', Path) FROM dbo.NumericPath ORDER BY TenantId, Path;";

    private const string MarkersSql =
        """
        SELECT CONCAT(TenantId, N'|', EhrId, N'|', ObjectUid, N'|', TrunkVersion, N'|', NumericFactsComplete)
        FROM dbo.ObjectVersion ORDER BY TenantId, EhrId, ObjectUid, TrunkVersion;
        """;

    private const string VersionFiveArtifactsSql =
        """
        SELECT name FROM sys.tables WHERE name IN (N'NumericFact', N'NumericPath')
        UNION ALL
        SELECT name FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.ObjectVersion') AND name = N'NumericFactsComplete'
        UNION ALL
        SELECT name FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.ObjectVersion') AND name IN (N'IX_ObjectVersion_LatestLive', N'IX_ObjectVersion_NumericFactsIncomplete');
        """;

    private const string LedgerTimesSql =
        "SELECT CONCAT(Version, N':', Name, N'@', CONVERT(nvarchar(33), AppliedAtUtc, 126)) FROM dbo.SchemaVersion ORDER BY Version;";

    private const string VersionSixRowsSql =
        """
        SELECT CONCAT(N'Ehr', (SELECT * FROM dbo.Ehr ORDER BY TenantId, EhrId FOR JSON PATH))
        UNION ALL SELECT CONCAT(N'VersionedObject', (SELECT * FROM dbo.VersionedObject ORDER BY TenantId, ObjectUid FOR JSON PATH))
        UNION ALL SELECT CONCAT(N'Contribution', (SELECT * FROM dbo.Contribution ORDER BY TenantId, ContributionUid FOR JSON PATH))
        UNION ALL SELECT CONCAT(N'ObjectVersion', (SELECT * FROM dbo.ObjectVersion ORDER BY TenantId, ObjectUid, TrunkVersion FOR JSON PATH))
        UNION ALL SELECT CONCAT(N'Node', (SELECT * FROM dbo.Node ORDER BY TenantId, ObjectUid, TrunkVersion, Ordinal FOR JSON PATH));
        """;

    // What migration 7 changes: the kind check (with its trust) and the unique directory index.
    private const string DirectorySchemaSql =
        """
        SELECT CONCAT(cc.name, N'|', cc.definition, N'|', CONVERT(int, cc.is_not_trusted), N'|', CONVERT(int, cc.is_disabled))
        FROM sys.check_constraints AS cc
        WHERE cc.parent_object_id = OBJECT_ID(N'dbo.VersionedObject') AND cc.name = N'CK_VersionedObject_Kind'
        UNION ALL
        SELECT CONCAT(i.name, N'|', CONVERT(int, i.is_unique), N'|',
            (SELECT STRING_AGG(COL_NAME(ic.object_id, ic.column_id), N',') WITHIN GROUP (ORDER BY ic.key_ordinal)
             FROM sys.index_columns AS ic
             WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal > 0),
            N'|', i.filter_definition)
        FROM sys.indexes AS i
        WHERE i.object_id = OBJECT_ID(N'dbo.VersionedObject') AND i.name = N'UX_VersionedObject_Directory';
        """;

    // Every row of the tables a version 7 database holds that migration 8 touches or references.
    private const string VersionSevenRowsSql =
        """
        SELECT CONCAT(N'Ehr', (SELECT * FROM dbo.Ehr ORDER BY TenantId, EhrId FOR JSON PATH))
        UNION ALL SELECT CONCAT(N'VersionedObject', (SELECT * FROM dbo.VersionedObject ORDER BY TenantId, ObjectUid FOR JSON PATH))
        UNION ALL SELECT CONCAT(N'Contribution', (SELECT * FROM dbo.Contribution ORDER BY TenantId, ContributionUid FOR JSON PATH))
        UNION ALL SELECT CONCAT(N'ObjectVersion', (SELECT * FROM dbo.ObjectVersion ORDER BY TenantId, ObjectUid, TrunkVersion FOR JSON PATH))
        UNION ALL SELECT CONCAT(N'IngestionReceipt', (SELECT * FROM dbo.IngestionReceipt ORDER BY TenantId, ReceiptKey FOR JSON PATH))
        UNION ALL SELECT CONCAT(N'IngestionAssociation', (SELECT * FROM dbo.IngestionAssociation ORDER BY TenantId, AssociationKey FOR JSON PATH));
        """;

    // What migration 8 adds.
    private const string PhysicalDeleteSchemaSql =
        """
        SELECT t.name FROM sys.tables AS t
        WHERE t.name IN (N'ContributionSource', N'PurgeDigest', N'PurgedObject', N'PurgeTombstone')
        UNION ALL
        SELECT i.name FROM sys.indexes AS i
        WHERE i.object_id IN (OBJECT_ID(N'dbo.IngestionReceipt'), OBJECT_ID(N'dbo.IngestionAssociation'))
            AND i.name IN (N'IX_IngestionReceipt_Contribution', N'IX_IngestionAssociation_VersionedObject')
        ORDER BY 1;
        """;

    private static readonly string[] LatestPhysicalDeleteSchema =
    [
        "ContributionSource",
        "IX_IngestionAssociation_VersionedObject",
        "IX_IngestionReceipt_Contribution",
        "PurgeDigest",
        "PurgedObject",
        "PurgeTombstone",
    ];

    private static readonly string[] VersionSixDirectorySchema = ["CK_VersionedObject_Kind|([Kind]=(2) OR [Kind]=(1))|0|0"];

    private static readonly string[] LatestDirectorySchema =
    [
        "CK_VersionedObject_Kind|([Kind]=(3) OR [Kind]=(2) OR [Kind]=(1))|0|0",
        "UX_VersionedObject_Directory|1|TenantId,EhrId|([Kind]=(3))",
    ];

    private static readonly string[] LatestLedger = ["1:BaselineStorage", "2:Node", "3:NodeQueryIndexes", "4:IngestionReceiptQuery", "5:NumericPathFacts", "6:DomainPorts", "7:Directory", "8:PhysicalDelete"];

    // EHR ids in SQL Server's uniqueidentifier order, which compares the last group first.
    private static readonly Guid FirstEhr = new("00000000-0000-0000-0000-000000000001");
    private static readonly Guid SecondEhr = new("00000000-0000-0000-0000-000000000002");
    private static readonly Guid ThirdEhr = new("00000000-0000-0000-0000-000000000003");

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
    public async Task GivenVersionFiveDatabaseWithTemplates_WhenDeployingLatest_ThenStoredQueriesAreAddedAndTemplatesAreKept()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 5, CancellationToken.None);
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
            "ContributionSource",
            "Ehr",
            "IngestionAssociation",
            "IngestionCheckpoint",
            "IngestionReceipt",
            "ItemTag",
            "Node",
            "NumericFact",
            "NumericPath",
            "ObjectVersion",
            "PurgeDigest",
            "PurgedObject",
            "PurgeTombstone",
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
        await TestSql.ExecuteAsync(
            database, "UPDATE dbo.ObjectVersion SET DataJson = @data;", ("@data", StoreTestRm.Json(StoreTestRm.Composition("Legacy"))));

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger);
        (await TestSql.StringsAsync(
            database,
            "SELECT CONCAT(TrunkVersion, N':', Ordinal, N':', RmType) FROM dbo.Node WHERE TenantId = 7 AND ObjectUid = @uid AND ParentOrdinal IS NULL;",
            ("@uid", objectUid))).ShouldBe(["1:0:COMPOSITION"]);
        (await TestSql.ScalarAsync<int>(
            database, "SELECT COUNT(*) FROM dbo.ObjectVersion WHERE TenantId = 7 AND NumericFactsComplete = 1;")).ShouldBe(1);
    }

    [SqlServerFact]
    public async Task GivenVersionFourDatabaseWithStoreWrittenVersionsAndOneMissingNodeTree_WhenDeployingLatest_ThenNodesFactsAndMarkersMatchTheStoreAndRedeployKeepsThem()
    {
        (string database, SqlServerOpenEhrStore store) = await AqlTestData.CreateStoreAsync(databases);
        var tenant = new TenantId(1);
        var ehrId = Guid.NewGuid();
        var amended = Guid.NewGuid();
        await AqlTestData.NewEhrAsync(store, tenant, ehrId);
        await AqlTestData.CommitAsync(store, tenant, ehrId, Guid.NewGuid(), Vitals(1e21));
        await AqlTestData.CommitAsync(store, tenant, ehrId, amended, Vitals(72.5));
        await AqlTestData.CommitAsync(store, tenant, ehrId, amended, Vitals(80), trunk: 2);
        await store.CommitAsync(tenant, TestWrites.DeleteComposition(ehrId, amended, 3, TestRm.At(3)), null, CancellationToken.None);
        await AqlTestData.NewEhrWithAsync(store, new TenantId(2), Vitals(5));
        string nodes = string.Concat(await TestSql.StringsAsync(database, NodeRowsSql));
        IReadOnlyList<string> facts = await TestSql.StringsAsync(database, NumericFactRowsSql);
        IReadOnlyList<string> paths = await TestSql.StringsAsync(database, NumericPathsSql);
        IReadOnlyList<string> markers = await TestSql.StringsAsync(database, MarkersSql);
        facts.ShouldContain(fact => fact.EndsWith("|NULL", StringComparison.Ordinal));
        markers.Count(marker => marker.EndsWith("|1", StringComparison.Ordinal)).ShouldBe(4);
        await RevertToVersionFourAsync(database);
        await TestSql.ExecuteAsync(database, "DELETE FROM dbo.Node WHERE ObjectUid = @uid AND TrunkVersion = 1;", ("@uid", amended));

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger);
        string.Concat(await TestSql.StringsAsync(database, NodeRowsSql)).ShouldBe(nodes);
        (await TestSql.StringsAsync(database, NumericFactRowsSql)).ShouldBe(facts);
        (await TestSql.StringsAsync(database, NumericPathsSql)).ShouldBe(paths);
        (await TestSql.StringsAsync(database, MarkersSql)).ShouldBe(markers);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, NumericFactRowsSql)).ShouldBe(facts);
        (await TestSql.StringsAsync(database, NumericPathsSql)).ShouldBe(paths);
    }

    // Each persisted tree differs from the one its canonical data derives: a missing leaf, a trailing space (which BIN2
    // equality alone ignores), and a changed fragment.
    [SqlServerTheory]
    [InlineData("DELETE FROM dbo.Node WHERE ObjectUid = @uid AND Ordinal = (SELECT MAX(Ordinal) FROM dbo.Node WHERE ObjectUid = @uid);")]
    [InlineData("UPDATE dbo.Node SET ArchetypePath = ArchetypePath + N' ' WHERE ObjectUid = @uid AND Ordinal = 1;")]
    [InlineData("UPDATE dbo.Node SET JsonFragment = REPLACE(JsonFragment, N'72.5', N'72.50') WHERE ObjectUid = @uid AND Ordinal = 0;")]
    public async Task GivenVersionFourDatabaseWithAnInconsistentNodeTree_WhenDeployingLatest_ThenItRefusesWithoutVersionFiveAndKeepsTheTree(string corruptSql)
    {
        (string database, SqlServerOpenEhrStore store) = await AqlTestData.CreateStoreAsync(databases);
        var tenant = new TenantId(1);
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await AqlTestData.NewEhrAsync(store, tenant, ehrId);
        await AqlTestData.CommitAsync(store, tenant, ehrId, compositionUid, Vitals(72.5));
        await RevertToVersionFourAsync(database);
        await TestSql.ExecuteAsync(database, corruptSql, ("@uid", compositionUid));
        string nodes = string.Concat(await TestSql.StringsAsync(database, NodeRowsSql));

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(
            () => SchemaDeployer.DeployAsync(database, CancellationToken.None));

        ex.Message.ShouldBe(BackfillRefusal(read: 1, rebuilt: 0, invalid: 0, inconsistent: 1, incomplete: 1, compositionUid));
        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger[..4]);
        (await TestSql.StringsAsync(database, VersionFiveArtifactsSql)).ShouldBeEmpty();
        string.Concat(await TestSql.StringsAsync(database, NodeRowsSql)).ShouldBe(nodes);
    }

    [SqlServerTheory]
    [InlineData("not JSON")]
    [InlineData("untyped object")]
    [InlineData("repeated property")]
    [InlineData("EHR_STATUS root")]
    public async Task GivenVersionFourDatabaseWithInvalidCanonicalData_WhenDeployingLatest_ThenItRefusesWithoutVersionFiveOrNodes(string invalidCase)
    {
        string dataJson = invalidCase switch
        {
            "not JSON" => "not JSON",
            "untyped object" => "{}",
            "repeated property" => "{\"_type\":\"COMPOSITION\",\"_type\":\"COMPOSITION\"}",
            "EHR_STATUS root" => StoreTestRm.Json(StoreTestRm.EhrStatus("Status")),
            _ => throw new ArgumentOutOfRangeException(nameof(invalidCase)),
        };
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 4, CancellationToken.None);
        var ehrId = Guid.NewGuid();
        var invalid = Guid.NewGuid();
        await StorageRows.InsertEhrAsync(database, 7, ehrId);
        await InsertLegacyObjectAsync(database, 7, ehrId, invalid, [dataJson]);
        await InsertLegacyObjectAsync(database, 7, ehrId, Guid.NewGuid(), [VitalsJson(5)]);

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(
            () => SchemaDeployer.DeployAsync(database, CancellationToken.None));

        ex.Message.ShouldBe(BackfillRefusal(read: 2, rebuilt: 1, invalid: 1, inconsistent: 0, incomplete: 1, invalid));
        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger[..4]);
        (await TestSql.StringsAsync(database, VersionFiveArtifactsSql)).ShouldBeEmpty();
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.Node;")).ShouldBe(0);
    }

    // Tenant 3 holds two full pages and one more version; tenant 7 two versions each past the byte bound, then a small
    // one, so each large version is a page of its own. Every tenant ends with an empty read.
    [SqlServerFact]
    public async Task GivenVersionFourDatabaseWithManyAndLargeVersions_WhenDeployingLatest_ThenPagesAreBoundedByRowsAndBytesAndRunWithoutATimeout()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 4, CancellationToken.None);
        int many = (2 * SqlNumericPathIndex.BackfillPageRows) + 1;
        var manyEhr = Guid.NewGuid();
        await StorageRows.InsertEhrAsync(database, 3, manyEhr);
        await InsertLegacyObjectAsync(database, 3, manyEhr, Guid.NewGuid(), [.. Enumerable.Range(1, many).Select(n => VitalsJson(n))]);
        string largeName = new('x', (SqlNumericPathIndex.BackfillPageBytes / sizeof(char)) + 1);
        var largeEhr = Guid.NewGuid();
        await StorageRows.InsertEhrAsync(database, 7, largeEhr);
        await InsertLegacyObjectAsync(database, 7, largeEhr, Guid.NewGuid(), [VitalsJson(1, largeName), VitalsJson(2, largeName), VitalsJson(3)]);
        string withTimeout = new SqlConnectionStringBuilder(database) { CommandTimeout = 7 }.ConnectionString;
        IReadOnlyList<(string Text, int Timeout)> commands;
        int readsAfterMany;
        int readsAfterLarge;
        using (SqlCommandRecorder recorder = SqlCommandRecorder.Start(database))
        {
            await SchemaDeployer.DeployAsync(withTimeout, CancellationToken.None);
            commands = recorder.Commands;
            readsAfterMany = recorder.CommandsBinding(manyEhr);
            readsAfterLarge = recorder.CommandsBinding(largeEhr);
        }

        // Each page read after a tenant's first resumes after the previous page's last key, binding its EHR.
        readsAfterMany.ShouldBe(3);
        readsAfterLarge.ShouldBe(3);
        commands.Where(c => c.Timeout != 0).Select(c => c.Text).ShouldBeEmpty();
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.ObjectVersion WHERE NumericFactsComplete = 0;")).ShouldBe(0);
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.NumericFact;")).ShouldBe(many + 3);
        (await TestSql.ScalarAsync<int>(
            database,
            """
            SELECT COUNT(*) FROM dbo.ObjectVersion AS v
            WHERE EXISTS (
                SELECT 1 FROM dbo.NumericFact AS f
                WHERE f.TenantId = v.TenantId AND f.EhrId = v.EhrId AND f.ObjectUid = v.ObjectUid
                    AND f.TrunkVersion = v.TrunkVersion AND f.ExactValue = v.TrunkVersion);
            """)).ShouldBe(many + 3);
    }

    // A page holds versions while their stored data totals at most the byte bound (only a first version may exceed
    // it), so a version that fits alone but not after a small one starts the next page: that read resumes after the
    // small version, binding its EHR.
    [SqlServerFact]
    public async Task GivenVersionFourDatabaseWithASmallVersionThenOneThatOnlyFitsAPageAlone_WhenDeployingLatest_ThenTheyAreReadInSeparatePages()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 4, CancellationToken.None);
        string small = VitalsJson(1);
        string large = VitalsJson(2, new string('x', (SqlNumericPathIndex.BackfillPageBytes / sizeof(char)) - VitalsJson(2, "x").Length));
        (large.Length * sizeof(char)).ShouldBeLessThanOrEqualTo(SqlNumericPathIndex.BackfillPageBytes);
        ((small.Length + large.Length) * sizeof(char)).ShouldBeGreaterThan(SqlNumericPathIndex.BackfillPageBytes);
        await StorageRows.InsertEhrAsync(database, 7, FirstEhr);
        await StorageRows.InsertEhrAsync(database, 7, SecondEhr);
        await InsertLegacyObjectAsync(database, 7, FirstEhr, Guid.NewGuid(), [small]);
        await InsertLegacyObjectAsync(database, 7, SecondEhr, Guid.NewGuid(), [large]);
        int readsAfterSmall;
        int readsAfterLarge;
        using (SqlCommandRecorder recorder = SqlCommandRecorder.Start(database))
        {
            await SchemaDeployer.DeployAsync(database, CancellationToken.None);
            readsAfterSmall = recorder.CommandsBinding(FirstEhr);
            readsAfterLarge = recorder.CommandsBinding(SecondEhr);
        }

        readsAfterSmall.ShouldBe(1);
        readsAfterLarge.ShouldBe(1);
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.ObjectVersion WHERE NumericFactsComplete = 0;")).ShouldBe(0);
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.NumericFact;")).ShouldBe(2);
    }

    // Data longer than the node index accepts can never be indexed, so it is refused as invalid by its length alone:
    // it is not read, and adds nothing to its page's bytes, so the versions around it share one page and the only
    // read that resumes is the one after the last.
    [SqlServerFact]
    public async Task GivenVersionFourDatabaseWithAVersionLongerThanTheNodeIndexAccepts_WhenDeployingLatest_ThenItIsRefusedAsInvalidWithoutFillingThePage()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 4, CancellationToken.None);
        var oversized = Guid.NewGuid();
        await StorageRows.InsertEhrAsync(database, 7, FirstEhr);
        await StorageRows.InsertEhrAsync(database, 7, SecondEhr);
        await StorageRows.InsertEhrAsync(database, 7, ThirdEhr);
        await InsertLegacyObjectAsync(database, 7, FirstEhr, Guid.NewGuid(), [VitalsJson(1)]);
        await InsertLegacyObjectAsync(database, 7, SecondEhr, oversized, [VitalsJson(2)]);
        await InsertLegacyObjectAsync(database, 7, ThirdEhr, Guid.NewGuid(), [VitalsJson(3)]);
        await TestSql.ExecuteAsync(
            database,
            "UPDATE dbo.ObjectVersion SET DataJson = REPLICATE(CONVERT(nvarchar(max), N'x'), @chars) WHERE ObjectUid = @objectUid;",
            ("@chars", SqlCompositionNodeIndex.MaxPayloadBytes + 1),
            ("@objectUid", oversized));
        InvalidOperationException ex;
        int readsAfterFirst;
        int readsAfterOversized;
        int readsAfterThird;
        using (SqlCommandRecorder recorder = SqlCommandRecorder.Start(database))
        {
            ex = await Should.ThrowAsync<InvalidOperationException>(() => SchemaDeployer.DeployAsync(database, CancellationToken.None));
            readsAfterFirst = recorder.CommandsBinding(FirstEhr);
            readsAfterOversized = recorder.CommandsBinding(SecondEhr);
            readsAfterThird = recorder.CommandsBinding(ThirdEhr);
        }

        ex.Message.ShouldBe(BackfillRefusal(read: 3, rebuilt: 2, invalid: 1, inconsistent: 0, incomplete: 1, oversized));
        readsAfterFirst.ShouldBe(0);
        readsAfterOversized.ShouldBe(0);
        readsAfterThird.ShouldBe(1);
        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger[..4]);
        (await TestSql.StringsAsync(database, VersionFiveArtifactsSql)).ShouldBeEmpty();
    }

    // SQL Server stores any UTF-16 code units, so legacy data can hold a lone surrogate, which is not text JSON can
    // parse. The test first pins that SqlClient returns the code unit as stored, rather than replacing it.
    [SqlServerFact]
    public async Task GivenVersionFourDatabaseWithALoneSurrogateInStoredData_WhenDeployingLatest_ThenItIsRefusedAsInvalid()
    {
        const string Marker = "LONE-SURROGATE";
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 4, CancellationToken.None);
        var ehrId = Guid.NewGuid();
        var invalid = Guid.NewGuid();
        await StorageRows.InsertEhrAsync(database, 7, ehrId);
        await InsertLegacyObjectAsync(database, 7, ehrId, invalid, [VitalsJson(4, Marker)]);
        await InsertLegacyObjectAsync(database, 7, ehrId, Guid.NewGuid(), [VitalsJson(5)]);
        await TestSql.ExecuteAsync(
            database,
            "UPDATE dbo.ObjectVersion SET DataJson = REPLACE(DataJson, @marker, CONVERT(nvarchar(1), 0x3DD8)) WHERE ObjectUid = @objectUid;",
            ("@marker", Marker),
            ("@objectUid", invalid));
        string stored = (await TestSql.StringsAsync(database, "SELECT DataJson FROM dbo.ObjectVersion WHERE ObjectUid = @objectUid;", ("@objectUid", invalid))).Single();
        int surrogate = stored.IndexOf('\uD83D', StringComparison.Ordinal);
        surrogate.ShouldBeGreaterThan(0);
        char.IsLowSurrogate(stored[surrogate + 1]).ShouldBeFalse();

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(
            () => SchemaDeployer.DeployAsync(database, CancellationToken.None));

        ex.Message.ShouldBe(BackfillRefusal(read: 2, rebuilt: 1, invalid: 1, inconsistent: 0, incomplete: 1, invalid));
        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger[..4]);
        (await TestSql.StringsAsync(database, VersionFiveArtifactsSql)).ShouldBeEmpty();
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.Node;")).ShouldBe(0);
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

        ex.Message.ShouldContain("version 8");
        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger);
    }

    [SqlServerFact]
    public async Task GivenVersionSixDatabaseWithData_WhenDeployingLatestTwice_ThenOnlyDirectorySupportIsAddedAndTheReplayChangesNothing()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 6, CancellationToken.None);
        var store = new SqlServerOpenEhrStore(_ => database);
        var tenant = new TenantId(1);
        var ehrId = Guid.NewGuid();
        await AqlTestData.NewEhrAsync(store, tenant, ehrId);
        await AqlTestData.CommitAsync(store, tenant, ehrId, Guid.NewGuid(), Vitals(72.5));
        await AqlTestData.NewEhrWithAsync(store, new TenantId(2), Vitals(5));
        IReadOnlyList<string> rows = await TestSql.StringsAsync(database, VersionSixRowsSql);
        IReadOnlyList<string> ledgerBefore = await TestSql.StringsAsync(database, LedgerTimesSql);
        ledgerBefore.Count.ShouldBe(6);
        (await TestSql.StringsAsync(database, DirectorySchemaSql)).ShouldBe(VersionSixDirectorySchema);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger);
        IReadOnlyList<string> ledgerAfter = await TestSql.StringsAsync(database, LedgerTimesSql);
        ledgerAfter.Take(6).ShouldBe(ledgerBefore);
        (await TestSql.StringsAsync(database, VersionSixRowsSql)).ShouldBe(rows);
        (await TestSql.StringsAsync(database, DirectorySchemaSql)).ShouldBe(LatestDirectorySchema);
        var folderUid = Guid.NewGuid();
        (await store.CommitAsync(tenant, TestWrites.CreateFolder(ehrId, folderUid, TestRm.At(5)), null, CancellationToken.None))
            .ShouldBeOfType<CommitResult.Committed>();
        rows = await TestSql.StringsAsync(database, VersionSixRowsSql);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerTimesSql)).ShouldBe(ledgerAfter);
        (await TestSql.StringsAsync(database, VersionSixRowsSql)).ShouldBe(rows);
        (await TestSql.StringsAsync(database, DirectorySchemaSql)).ShouldBe(LatestDirectorySchema);
    }

    // The migration's last statement fails on an index name that is taken, after it has replaced the kind check.
    [SqlServerFact]
    public async Task GivenVersionSixDatabaseWithADirectoryIndexNameTaken_WhenDeployingLatest_ThenItStaysAtVersionSixUntilTheNameIsFree()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 6, CancellationToken.None);
        var ehrId = Guid.NewGuid();
        await StorageRows.InsertFirstVersionAsync(database, 1, ehrId, Guid.NewGuid());
        await TestSql.ExecuteAsync(database, "CREATE INDEX UX_VersionedObject_Directory ON dbo.VersionedObject (TenantId, TimeCreated);");
        IReadOnlyList<string> ledger = await TestSql.StringsAsync(database, LedgerTimesSql);
        IReadOnlyList<string> rows = await TestSql.StringsAsync(database, VersionSixRowsSql);
        IReadOnlyList<string> schema = await TestSql.StringsAsync(database, DirectorySchemaSql);

        SqlException failure = await Should.ThrowAsync<SqlException>(() => SchemaDeployer.DeployAsync(database, CancellationToken.None));

        failure.Number.ShouldBe(1913);
        (await TestSql.StringsAsync(database, LedgerTimesSql)).ShouldBe(ledger);
        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger[..6]);
        (await TestSql.StringsAsync(database, VersionSixRowsSql)).ShouldBe(rows);
        (await TestSql.StringsAsync(database, DirectorySchemaSql)).ShouldBe(schema);
        SqlException refused = await Should.ThrowAsync<SqlException>(
            () => StoreSeedRows.InsertVersionedObjectAsync(database, 1, ehrId, Guid.NewGuid(), 3, TestRm.At(1)));
        refused.Number.ShouldBe(547);

        await TestSql.ExecuteAsync(database, "DROP INDEX UX_VersionedObject_Directory ON dbo.VersionedObject;");
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger);
        (await TestSql.StringsAsync(database, DirectorySchemaSql)).ShouldBe(LatestDirectorySchema);
    }

    [SqlServerFact]
    public async Task GivenVersionSevenDatabaseWithData_WhenDeployingLatestTwice_ThenOnlyPhysicalDeleteStorageIsAddedAndTheReplayChangesNothing()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 7, CancellationToken.None);
        await SeedIngestedCompositionAsync(database);
        IReadOnlyList<string> rows = await TestSql.StringsAsync(database, VersionSevenRowsSql);
        IReadOnlyList<string> ledgerBefore = await TestSql.StringsAsync(database, LedgerTimesSql);
        ledgerBefore.Count.ShouldBe(7);
        (await TestSql.StringsAsync(database, PhysicalDeleteSchemaSql)).ShouldBeEmpty();

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger);
        IReadOnlyList<string> ledgerAfter = await TestSql.StringsAsync(database, LedgerTimesSql);
        ledgerAfter.Take(7).ShouldBe(ledgerBefore);
        (await TestSql.StringsAsync(database, VersionSevenRowsSql)).ShouldBe(rows);
        (await TestSql.StringsAsync(database, PhysicalDeleteSchemaSql)).ShouldBe(LatestPhysicalDeleteSchema);

        // No backfill: versionless provenance of contributions stored before version 8 is not recoverable.
        (await TestSql.ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.ContributionSource;")).ShouldBe(0);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerTimesSql)).ShouldBe(ledgerAfter);
        (await TestSql.StringsAsync(database, VersionSevenRowsSql)).ShouldBe(rows);
        (await TestSql.StringsAsync(database, PhysicalDeleteSchemaSql)).ShouldBe(LatestPhysicalDeleteSchema);
    }

    // The migration's last statement fails on an index name that is taken, after it has created every new table.
    [SqlServerFact]
    public async Task GivenVersionSevenDatabaseWithAnAssociationIndexNameTaken_WhenDeployingLatest_ThenItStaysAtVersionSevenUntilTheNameIsFree()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, 7, CancellationToken.None);
        await SeedIngestedCompositionAsync(database);
        await TestSql.ExecuteAsync(
            database, "CREATE INDEX IX_IngestionAssociation_VersionedObject ON dbo.IngestionAssociation (TenantId, VersionedObjectUid);");
        IReadOnlyList<string> ledger = await TestSql.StringsAsync(database, LedgerTimesSql);
        IReadOnlyList<string> rows = await TestSql.StringsAsync(database, VersionSevenRowsSql);

        SqlException failure = await Should.ThrowAsync<SqlException>(() => SchemaDeployer.DeployAsync(database, CancellationToken.None));

        failure.Number.ShouldBe(1913);
        failure.Message.ShouldContain("IX_IngestionAssociation_VersionedObject");
        (await TestSql.StringsAsync(database, LedgerTimesSql)).ShouldBe(ledger);
        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger[..7]);
        (await TestSql.StringsAsync(database, VersionSevenRowsSql)).ShouldBe(rows);
        (await TestSql.StringsAsync(database, PhysicalDeleteSchemaSql)).ShouldBe(["IX_IngestionAssociation_VersionedObject"]);

        await TestSql.ExecuteAsync(database, "DROP INDEX IX_IngestionAssociation_VersionedObject ON dbo.IngestionAssociation;");
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await TestSql.StringsAsync(database, LedgerSql)).ShouldBe(LatestLedger);
        (await TestSql.StringsAsync(database, PhysicalDeleteSchemaSql)).ShouldBe(LatestPhysicalDeleteSchema);
        (await TestSql.StringsAsync(database, VersionSevenRowsSql)).ShouldBe(rows);
    }

    // An EHR with one composition committed with an ingestion receipt and its association.
    private static async Task SeedIngestedCompositionAsync(string database)
    {
        var store = new SqlServerOpenEhrStore(_ => database);
        var tenant = new TenantId(1);
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await AqlTestData.NewEhrAsync(store, tenant, ehrId);
        (await store.CommitAsync(
            tenant,
            TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1)),
            TestWrites.Ingestion(TestWrites.SourceVersion("obs-1"), ehrId, compositionUid),
            CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();
    }

    private static Composition Vitals(double systolic, string name = "Vitals") =>
        AqlTestData.Composition(name, AqlTestData.BloodPressureObservation(("2026-01-01T00:00:00Z", systolic, null)));

    private static string VitalsJson(double systolic, string name = "Vitals") => StoreTestRm.Json(Vitals(systolic, name));

    private static string BackfillRefusal(int read, int rebuilt, int invalid, int inconsistent, int incomplete, params Guid[] refused) =>
        $"Schema migration 5 could not backfill numeric facts, so it was not applied: {read} composition versions read, "
        + $"{rebuilt} missing node trees rebuilt, {invalid} refused for invalid canonical data, {inconsistent} refused for a partial "
        + $"or inconsistent node tree, {incomplete} left incomplete. First refused object UIDs: {string.Join(", ", refused)}. "
        + "See 'Upgrading to schema version 5' in the SQL Server data layer README.";

    // Undoes migrations 8, 7, 6 and 5 in place, so the store-written rows become a version 4 database.
    private static async Task RevertToVersionFourAsync(string database)
    {
        await TestSql.ExecuteAsync(
            database,
            """
            DROP TABLE dbo.PurgeDigest;
            DROP TABLE dbo.PurgedObject;
            DROP TABLE dbo.PurgeTombstone;
            DROP TABLE dbo.ContributionSource;
            DROP INDEX IX_IngestionReceipt_Contribution ON dbo.IngestionReceipt;
            DROP INDEX IX_IngestionAssociation_VersionedObject ON dbo.IngestionAssociation;
            DROP INDEX UX_VersionedObject_Directory ON dbo.VersionedObject;
            ALTER TABLE dbo.VersionedObject DROP CONSTRAINT CK_VersionedObject_Kind;
            ALTER TABLE dbo.VersionedObject ADD CONSTRAINT CK_VersionedObject_Kind CHECK (Kind IN (1, 2));
            DROP TABLE dbo.TemplateAuthorityLease;
            DROP TABLE dbo.TemplateProtection;
            DROP TABLE dbo.CompositionTemplateReference;
            ALTER TABLE dbo.Template DROP COLUMN Revision;
            DROP TABLE dbo.ItemTag;
            DROP TABLE dbo.StoredQuery;
            DROP TABLE dbo.NumericFact;
            DROP TABLE dbo.NumericPath;
            DROP INDEX IX_ObjectVersion_NumericFactsIncomplete ON dbo.ObjectVersion;
            DROP INDEX IX_ObjectVersion_LatestLive ON dbo.ObjectVersion;
            ALTER TABLE dbo.ObjectVersion DROP CONSTRAINT DF_ObjectVersion_NumericFactsComplete;
            ALTER TABLE dbo.ObjectVersion DROP COLUMN NumericFactsComplete;
            DELETE FROM dbo.SchemaVersion WHERE Version IN (5, 6, 7, 8);
            """);
        (await TestSql.ScalarAsync<int>(database, "SELECT MAX(Version) FROM dbo.SchemaVersion;")).ShouldBe(4);
    }

    // A COMPOSITION object whose version n holds dataJson[n - 1], all from one contribution; the last is the latest.
    private static async Task InsertLegacyObjectAsync(string database, int tenantId, Guid ehrId, Guid objectUid, IReadOnlyList<string> dataJson)
    {
        var contributionUid = Guid.NewGuid();
        await StorageRows.InsertVersionedObjectAsync(database, tenantId, ehrId, objectUid);
        await StorageRows.InsertContributionAsync(database, tenantId, ehrId, contributionUid);
        await TestSql.ExecuteAsync(
            database,
            """
            INSERT INTO dbo.ObjectVersion
                (TenantId, EhrId, ObjectUid, TrunkVersion, VersionUid, PrecedingVersionUid, ContributionUid,
                 ContributionOrdinal, AuditJson, LifecycleState, TimeCommitted, DataJson, IsLatest)
            SELECT @tenantId, @ehrId, @objectUid, d.Ordinal + 1,
                   CONCAT(LOWER(CONVERT(nvarchar(36), @objectUid)), N'::test.system::', d.Ordinal + 1), NULL, @contributionUid,
                   d.Ordinal, N'{}', N'532', SYSUTCDATETIME(), d.DataJson, CASE WHEN d.Ordinal = @last THEN 1 ELSE 0 END
            FROM (SELECT CONVERT(int, [key]) AS Ordinal, [value] AS DataJson FROM OPENJSON(@dataJson)) AS d;
            """,
            ("@tenantId", tenantId),
            ("@ehrId", ehrId),
            ("@objectUid", objectUid),
            ("@contributionUid", contributionUid),
            ("@last", dataJson.Count - 1),
            ("@dataJson", JsonSerializer.Serialize(dataJson)));
    }
}
