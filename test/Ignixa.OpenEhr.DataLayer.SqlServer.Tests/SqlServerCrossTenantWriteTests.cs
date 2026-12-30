// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Microsoft.Data.SqlClient;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A write reads the rows of its own tenant only, also on a new database, where SQL Server prefers to scan a table that is
/// almost empty. A scan waits for the uncommitted rows of other tenants, and two tenants that wait for each other deadlock.
/// </summary>
[Trait("Category", "Integration")]
public sealed partial class SqlServerCrossTenantWriteTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private static readonly XNamespace Plan = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);
    private static readonly TenantId Tenant = PurgeTestDatabase.Tenant;
    private static readonly TenantId OtherTenant = PurgeTestDatabase.OtherTenant;

    public enum Rows
    {
        Versions,
        Associations,
        Receipts,
    }

    [SqlServerTheory]
    [InlineData(Rows.Versions, false)]
    [InlineData(Rows.Versions, true)]
    [InlineData(Rows.Associations, false)]
    [InlineData(Rows.Associations, true)]
    [InlineData(Rows.Receipts, false)]
    [InlineData(Rows.Receipts, true)]
    public async Task GivenANewDatabaseWhereAnotherTenantHasUncommittedRows_WhenCommitting_ThenItDoesNotWait(Rows held, bool rowVersioning)
    {
        PurgeTestDatabase database = await PurgeTestDatabase.CreateAsync(databases);
        await SetRowVersioningAsync(database, rowVersioning);

        // The key of the tenant that holds its rows comes first, so a scan in key order for the other cannot stop before them.
        await database.NewEhrAsync(Tenant);
        Guid ehrId = await database.NewEhrAsync(OtherTenant);
        SourceVersionKey source = TestWrites.SourceVersion();

        // The first tenant has a row in the table, and no statement under test has a plan yet.
        await TestSql.ExecuteAsync(database.Database, held switch
        {
            Rows.Versions => "SELECT 1;",
            Rows.Associations =>
                """
                INSERT INTO dbo.IngestionAssociation (TenantId, SourceEndpoint, ResourceType, LogicalId, EhrId, VersionedObjectUid)
                SELECT 1, N'https://fhir.example', N'Observation', N'other', EhrId, ObjectUid FROM dbo.VersionedObject WHERE TenantId = 1;
                """,
            _ =>
                """
                INSERT INTO dbo.IngestionReceipt (TenantId, SourceEndpoint, ResourceType, LogicalId, VersionId, State, Attempts)
                VALUES (1, N'https://fhir.example', N'Observation', N'other', N'1', 3, 1);
                """,
        });
        await using var connection = new SqlConnection(database.Database);
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await using (SqlCommand hold = connection.CreateCommand())
        {
            hold.Transaction = transaction;
            hold.CommandText =
                """
                IF @held = 0 UPDATE dbo.ObjectVersion SET LifecycleState = LifecycleState + N'x' WHERE TenantId = 1;
                IF @held = 1 UPDATE dbo.IngestionAssociation SET VersionedObjectUid = VersionedObjectUid WHERE TenantId = 1;
                IF @held = 2 UPDATE dbo.IngestionReceipt SET Attempts = Attempts + 1 WHERE TenantId = 1;
                """;
            hold.Parameters.AddWithValue("@held", (int)held);
            (await hold.ExecuteNonQueryAsync()).ShouldBe(1);
        }

        var composition = Guid.NewGuid();
        Task commit = held switch
        {
            Rows.Versions => database.CommitAsync(OtherTenant, TestWrites.CreateComposition(ehrId, composition, TestRm.At(1))),
            Rows.Associations => database.CommitAsync(
                OtherTenant, TestWrites.CreateComposition(ehrId, composition, TestRm.At(1)), TestWrites.Ingestion(source, ehrId, composition)),
            _ => IngestErasedSourceAsync(database, OtherTenant, ehrId, source),
        };
        await commit.WaitAsync(Deadline);

        (await TestSql.ScalarAsync<int>(
            database.Database,
            "SELECT COUNT(*) FROM sys.dm_tran_session_transactions WHERE session_id = @session;",
            ("@session", connection.ServerProcessId))).ShouldBe(1, "the first tenant must still have been holding its rows");
    }

    /// <summary>
    /// Runs each kind of write through the store and reads the plans of its statements, conditions and triggers included:
    /// none may read a table without seeking the tenant. Foreign key checks are part of a plan. A plan depends on the rows
    /// and statistics there are when it is compiled, so this covers a new database and an emptied one, not every state.
    /// </summary>
    [SqlServerTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task GivenADatabaseWithoutRows_WhenEveryKindOfWriteRuns_ThenEachStatementSeeksTheTenantInEveryTableItReads(
        bool emptied, bool rowVersioning)
    {
        PurgeTestDatabase database = await PurgeTestDatabase.CreateAsync(databases);
        await SetRowVersioningAsync(database, rowVersioning);
        if (emptied)
        {
            await FillAndEmptyAsync(database);
        }

        await KeepPlansAsync(database);

        // Which statements SQL Server would scan for depends on how few rows there are, so some run before there are any.
        SourceVersionKey erased = TestWrites.SourceVersion("obs-9");
        (await database.Store.GetAssociationAsync(Tenant, erased.Resource, CancellationToken.None)).ShouldBeNull();
        await IngestErasedSourceAsync(database, Tenant, await database.NewEhrAsync(Tenant), erased);
        await ChangeTemplatesAsync(database);

        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        await database.SeedSurvivorsAsync(ids);
        await database.CommitAsync(Tenant, TestWrites.UpdateFolder(ids.EhrId, ids.DirectoryUid, 2, TestRm.At(6)));
        await database.CommitAsync(Tenant, TestWrites.DeleteFolder(ids.EhrId, ids.DirectoryUid, 3, TestRm.At(7)));
        SourceVersionKey failing = TestWrites.SourceVersion("obs-10");
        await database.Store.RecordFailureAsync(Tenant, failing, "transient", 5, CancellationToken.None);
        await database.Store.RecordFailureAsync(Tenant, failing, "transient", 5, CancellationToken.None);
        await database.IngestCompositionAsync(Tenant, ids.EhrId, failing, associate: true);
        (await database.PurgeAsync(PurgeTarget.Composition(ids.EhrId, ids.CompositionUid))).ShouldBeOfType<PurgeResult.Purged>();
        (await database.PurgeAsync(PurgeTarget.Ehr(ids.EhrId))).ShouldBeOfType<PurgeResult.Purged>();

        List<(string Name, string Text, string[] Unscoped)> statements = await StatementsAsync(database.Database);

        // Were a plan missing, the check below would pass without having looked at it. "x2" is two statements of one name.
        statements.GroupBy(statement => statement.Name)
            .Select(same => (same.Key, Count: same.Select(statement => statement.Text).Distinct().Count()))
            .Select(same => same.Count == 1 ? same.Key : $"{same.Key} x{same.Count}").Order(StringComparer.Ordinal).ShouldBe(
        [
            "DELETE CompositionTemplateReference", "DELETE Contribution", "DELETE ContributionSource", "DELETE Ehr",
            "DELETE IngestionAssociation", "DELETE IngestionReceipt x2", "DELETE ItemTag x2", "DELETE Node", "DELETE NumericFact",
            "DELETE ObjectVersion", "DELETE SubjectLink x2", "DELETE Template", "DELETE TemplateProtection x2", "DELETE VersionedObject",
            "IF Ehr, ObjectVersion", "IF StoredQuery",
            "INSERT #PurgeAssociation", "INSERT #PurgeContribution x2", "INSERT #PurgeObject", "INSERT #PurgeReceipt x3",
            "INSERT #PurgeSource x2", "INSERT @keyIds", "INSERT @paths",
            "INSERT CompositionTemplateReference", "INSERT Contribution", "INSERT ContributionSource", "INSERT Ehr",
            "INSERT IngestionAssociation", "INSERT IngestionCheckpoint", "INSERT IngestionReceipt x3", "INSERT ItemTag", "INSERT Node",
            "INSERT NumericFact", "INSERT NumericPath", "INSERT ObjectVersion", "INSERT PurgeDigest", "INSERT PurgeTombstone",
            "INSERT PurgedObject", "INSERT StoredQuery", "INSERT SubjectLink", "INSERT Template", "INSERT TemplateProtection",
            "INSERT VersionedObject",
            "SELECT CompositionTemplateReference, TemplateProtection", "SELECT Contribution", "SELECT Ehr", "SELECT Ehr, ObjectVersion",
            "SELECT Ehr, ObjectVersion, VersionedObject", "SELECT IngestionAssociation", "SELECT IngestionReceipt x3",
            "SELECT ItemTag, ObjectVersion, SubjectLink", "SELECT ObjectVersion", "SELECT ObjectVersion, VersionedObject",
            "SELECT PurgeDigest x3", "SELECT PurgeTombstone x3", "SELECT PurgedObject", "SELECT PurgedObject, VersionedObject",
            "SELECT SubjectLink", "SELECT Template x2", "SELECT TemplateProtection", "SELECT VersionedObject",
            "UPDATE #PurgeSource", "UPDATE @paths x2", "UPDATE Ehr", "UPDATE IngestionAssociation", "UPDATE IngestionCheckpoint", "UPDATE IngestionReceipt x2",
            "UPDATE ObjectVersion x2", "UPDATE Template", "UPDATE TemplateAuthorityLease",
        ]);
        Unscoped(statements).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("<Prefix ScanType='EQ'>{0}</Prefix>", null, true)]
    [InlineData("<Prefix ScanType='EQ'>{0}</Prefix>", "<Prefix ScanType='EQ'>{0}</Prefix>", true)]
    [InlineData("<StartRange ScanType='GT'>{0}</StartRange>", null, false)]
    [InlineData("<StartRange ScanType='GE'>{0}</StartRange><EndRange ScanType='LE'>{0}</EndRange>", null, false)]
    [InlineData("<Prefix ScanType='EQ'>{0}</Prefix>", "<Prefix ScanType='EQ'>{1}</Prefix>", false)]
    public void GivenASeek_WhenAnAlternativeDoesNotFixTheTenant_ThenItCountsAsUnscoped(string keys, string? alternative, bool scoped)
    {
        const string Tenants = "<RangeColumns><ColumnReference Column='TenantId'/></RangeColumns>";
        const string Others = "<RangeColumns><ColumnReference Column='EhrId'/></RangeColumns>";
        string Seek(string? of) => of is null
            ? string.Empty
            : $"<SeekPredicateNew><SeekKeys>{of.Replace("{0}", Tenants, StringComparison.Ordinal).Replace("{1}", Others, StringComparison.Ordinal)}</SeekKeys></SeekPredicateNew>";
        XElement statement = XElement.Parse(
            $"<StmtSimple xmlns='{Plan}'><IndexScan><SeekPredicates>{Seek(keys)}{Seek(alternative)}</SeekPredicates><Object Schema='[dbo]' Table='[Node]'/></IndexScan></StmtSimple>");

        UnscopedReads(statement).ShouldBe(scoped ? [] : ["Node"]);
    }

    // The statements of an ingest name these indexes, so SQL Server refuses them when one is missing, disabled or keyed otherwise.
    [SqlServerTheory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(8)]
    public async Task GivenAnyUpgradePath_WhenIngestingOnTheLatestVersion_ThenTheNamedIndexesAreAsTheStatementsNeedThem(int from)
    {
        PurgeTestDatabase database = await PurgeTestDatabase.CreateAsync(databases);
        if (from != 0)
        {
            await (from == 8 ? SchemaReverts.ToVersionEightAsync(database.Database) : SchemaReverts.ToVersionFourAsync(database.Database));
            await SchemaDeployer.DeployAsync(database.Database, CancellationToken.None);
        }

        (await TestSql.StringsAsync(
            database.Database,
            """
            SELECT CONCAT(i.name COLLATE DATABASE_DEFAULT, N'|', CONVERT(int, i.is_disabled), CONVERT(int, i.is_hypothetical), N'|',
                (SELECT STRING_AGG(COL_NAME(ic.object_id, ic.column_id) COLLATE DATABASE_DEFAULT, N',') WITHIN GROUP (ORDER BY ic.key_ordinal)
                 FROM sys.index_columns AS ic WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal > 0),
                N'|', i.filter_definition COLLATE DATABASE_DEFAULT)
            FROM sys.indexes AS i
            WHERE i.name IN (N'IX_IngestionAssociation_Key', N'IX_IngestionReceipt_Key')
            ORDER BY 1;
            """)).ShouldBe(
        [
            "IX_IngestionAssociation_Key|00|TenantId,SourceEndpointHash,ResourceTypeHash,LogicalIdHash|",
            "IX_IngestionReceipt_Key|00|TenantId,SourceEndpointHash,ResourceTypeHash,LogicalIdHash,VersionIdHash|",
        ]);

        Guid ehrId = await database.NewEhrAsync(Tenant);
        SourceVersionKey source = TestWrites.SourceVersion();
        Guid composition = await database.IngestCompositionAsync(Tenant, ehrId, source, associate: true);
        (await database.Store.GetAssociationAsync(Tenant, source.Resource, CancellationToken.None))
            .ShouldBe(new SourceAssociation(source.Resource, ehrId, composition));
    }

    private static Task SetRowVersioningAsync(PurgeTestDatabase database, bool on) =>
        TestSql.ExecuteAsync(
            database.Database,
            $"ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT {(on ? "ON" : "OFF")} WITH ROLLBACK IMMEDIATE;");

    // SQL Server keeps the statistics of a table that is empty again, and chooses other plans from them than on a new
    // database. Clearing the cache makes it compile the plans anew, as does changing READ_COMMITTED_SNAPSHOT.
    private static async Task FillAndEmptyAsync(PurgeTestDatabase database)
    {
        for (int tenant = 10; tenant < 15; tenant++)
        {
            var other = new TenantId(tenant);
            PurgeSeed ids = await database.SeedEhrAsync(other);
            (await database.PurgeAsync(PurgeTarget.Composition(ids.EhrId, ids.CompositionUid), other)).ShouldBeOfType<PurgeResult.Purged>();
            (await database.PurgeAsync(PurgeTarget.Ehr(ids.EhrId), other)).ShouldBeOfType<PurgeResult.Purged>();
        }

        (await TestSql.ScalarAsync<int>(database.Database, "SELECT COUNT(*) FROM dbo.Node;")).ShouldBe(0);
        await TestSql.ExecuteAsync(database.Database, "ALTER DATABASE SCOPED CONFIGURATION CLEAR PROCEDURE_CACHE;");
    }

    // The query store misses the statements that run just after it is turned on or cleared, so this waits until it has kept
    // the plan of the very statement that asks. It is on by default, so it may hold plans from before.
    private static async Task KeepPlansAsync(PurgeTestDatabase database)
    {
        await TestSql.ExecuteAsync(
            database.Database, "ALTER DATABASE CURRENT SET QUERY_STORE = ON (OPERATION_MODE = READ_WRITE, QUERY_CAPTURE_MODE = ALL);");
        await TestSql.ExecuteAsync(database.Database, "ALTER DATABASE CURRENT SET QUERY_STORE CLEAR;");
        string marker = Guid.NewGuid().ToString("N");
        string probe =
            $"""
            SELECT COUNT(*) AS [{marker}]
            FROM sys.query_store_plan AS p
            JOIN sys.query_store_query AS q ON q.query_id = p.query_id
            JOIN sys.query_store_query_text AS t ON t.query_text_id = q.query_text_id
            WHERE CHARINDEX(@marker, t.query_sql_text) > 0;
            """;
        using var deadline = new CancellationTokenSource(Deadline);
        while (await TestSql.ScalarAsync<int>(database.Database, probe, ("@marker", marker)) == 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), deadline.Token);
        }
    }

    // Every change of a template and its protection, by a plain store and by one that a host's authority serializes.
    private static async Task ChangeTemplatesAsync(PurgeTestDatabase database)
    {
        const string Owner = "fhir-connect";
        const string PendingOwner = "fhir-connect:pending:";
        var first = new TemplateRecord("plans", "<first/>", null, null, TestRm.At(0));
        var second = new TemplateRecord("plans", "<second/>", null, null, TestRm.At(0));
        var revisions = new Dictionary<string, TemplateRevision> { [first.TemplateId] = TemplateRevision.Of(second.OptXml) };
        SqlServerOpenEhrStore store = database.Store;

        (await store.AddAsync(Tenant, first, CancellationToken.None)).ShouldBeTrue();
        (await store.ReplaceAsync(Tenant, second, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();
        (await store.ProvisionAsync(Tenant, "provisioner", [second], CancellationToken.None)).Outcomes
            .ShouldBe([TemplateProvisionOutcome.Existing]);
        (await store.ProtectAsync(Tenant, Owner, revisions, CancellationToken.None)).ShouldBe(TemplateProtectionResult.Protected);

        using (var authority = new SqlTemplateAuthority(database.Database, PendingOwner, Owner, CancellationToken.None))
        {
            var hosted = new SqlServerOpenEhrStore(
                authority, static () => throw new InvalidOperationException("The release should succeed."));
            (await authority.TryAcquireAsync(CancellationToken.None)).ShouldBeTrue();
            await hosted.ReconcileTemplateProtectionAsync(new Dictionary<TenantId, bool> { [Tenant] = false }, CancellationToken.None);
        }

        (await store.ProtectAsync(Tenant, "provisioner", new Dictionary<string, TemplateRevision>(), CancellationToken.None))
            .ShouldBe(TemplateProtectionResult.Protected);
        (await store.DeleteAsync(Tenant, first.TemplateId, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Deleted>();
    }

    // Erases a source, then ingests it again after a failure: the refusal deletes the failure's receipt.
    private static async Task IngestErasedSourceAsync(
        PurgeTestDatabase database, TenantId tenantId, Guid ehrId, SourceVersionKey source)
    {
        Guid erased = await database.IngestCompositionAsync(tenantId, ehrId, source, associate: false);
        (await database.PurgeAsync(PurgeTarget.Composition(ehrId, erased), tenantId)).ShouldBeOfType<PurgeResult.Purged>();
        await TestSql.ExecuteAsync(
            database.Database,
            """
            INSERT INTO dbo.IngestionReceipt (TenantId, SourceEndpoint, ResourceType, LogicalId, VersionId, State, Attempts)
            VALUES (@tenant, @endpoint, @type, @id, @version, 3, 1);
            """,
            ("@tenant", tenantId.Value), ("@endpoint", source.Resource.SourceEndpoint), ("@type", source.Resource.ResourceType),
            ("@id", source.Resource.LogicalId), ("@version", source.VersionId));

        (await database.Store.CommitAsync(
            tenantId, TestWrites.CreateComposition(ehrId, Guid.NewGuid(), TestRm.At(2)), TestWrites.Ingestion(source), CancellationToken.None))
            .ShouldBeOfType<CommitResult.SourcePurged>();
        (await database.Store.GetReceiptAsync(tenantId, source, CancellationToken.None)).ShouldBeNull();
    }

    private static IEnumerable<string> Unscoped(List<(string Name, string Text, string[] Unscoped)> statements) =>
        statements.Where(statement => statement.Unscoped.Length > 0)
            .Select(statement => $"{statement.Name}: {string.Join(", ", statement.Unscoped)}").Distinct();

    // Every plan of the statements that ran, those of conditions and triggers included, with the tables it reads without
    // seeking the tenant. Unlike the plan cache, the query store is the database's own and keeps all.
    private static async Task<List<(string Name, string Text, string[] Unscoped)>> StatementsAsync(string database)
    {
        // It records plans in the background; the flush returns when it holds those of all statements that have run.
        await TestSql.ExecuteAsync(database, "EXEC sys.sp_query_store_flush_db;");
        IReadOnlyList<string> plans = await TestSql.StringsAsync(
            database,
            """
            SELECT p.query_plan
            FROM sys.query_store_plan AS p
            JOIN sys.query_store_query AS q ON q.query_id = p.query_id
            WHERE q.is_internal_query = 0;
            """);
        return
        [
            .. from plan in plans
               from statement in XDocument.Parse(plan).Descendants()
               where statement.Name == Plan + "StmtSimple" || statement.Name == Plan + "StmtCond"
               let name = NameOf(statement)
               where name is not null
               select (name, (string)statement.Attribute("StatementText")!, UnscopedReads(statement)),
        ];
    }

    // A change by its table, anything else by all the tables it reads. Null for a statement that uses no table of the store.
    private static string? NameOf(XElement statement)
    {
        string type = statement.Name == Plan + "StmtCond" ? "IF" : (string)statement.Attribute("StatementType")!;
        IEnumerable<XElement> tables = type is "INSERT" or "UPDATE" or "DELETE"
            ? statement.Descendants()
                .Where(e => e.Name == Plan + "Update" || e.Name == Plan + "SimpleUpdate" || e.Name == Plan + "ScalarInsert")
                .Elements(Plan + "Object").Take(1)
            : statement.Descendants(Plan + "Object").Where(IsStoreTable);
        string names = string.Join(", ", tables.Select(TableOf).Distinct().Order(StringComparer.Ordinal));
        return names.Length == 0 ? null : $"{type} {names}";
    }

    private static string[] UnscopedReads(XElement statement) =>
    [
        .. statement.Descendants()
            .Where(e => e.Name == Plan + "IndexScan" || e.Name == Plan + "TableScan")
            .Where(e => e.Element(Plan + "Object") is { } table && IsStoreTable(table) && !SeeksTenant(e))
            .Select(e => TableOf(e.Element(Plan + "Object")!))
            .Distinct(),
    ];

    // A seek can have several alternatives, and a range of tenants is a scan of theirs: each alternative must fix the tenant.
    private static bool SeeksTenant(XElement access) =>
        access.Elements(Plan + "SeekPredicates").Descendants(Plan + "SeekKeys").ToList() is { Count: > 0 } alternatives
            && alternatives.TrueForAll(keys => keys.Elements(Plan + "Prefix")
                .Where(prefix => (string?)prefix.Attribute("ScanType") == "EQ")
                .Elements(Plan + "RangeColumns").Elements(Plan + "ColumnReference")
                .Any(column => (string?)column.Attribute("Column") == "TenantId"));

    // The lease has no tenant: only the one server that holds the template authority uses it.
    private static bool IsStoreTable(XElement table) =>
        (string?)table.Attribute("Schema") == "[dbo]" && TableOf(table) is var name
            && !name.StartsWith("#", StringComparison.Ordinal) && name != "TemplateAuthorityLease";

    private static string TableOf(XElement table) => Brackets().Replace((string)table.Attribute("Table")!, string.Empty);

    [GeneratedRegex(@"[\[\]]")]
    private static partial Regex Brackets();
}
