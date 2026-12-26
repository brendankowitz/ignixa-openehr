// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Xml.Linq;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Microsoft.Data.SqlClient;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A source key is its exact UTF-16 code units: receipts and associations are stored, found and read back under them, rows
/// written before keys were bound that way are still found, and every lookup by a key seeks its index.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerSourceKeyIdentityTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const int OldStyleTenant = 2;
    private const string PlanColumn = "Microsoft SQL Server 2005 XML Showplan";

    private static readonly TenantId Tenant = new(1);
    private static readonly SourceVersionKey Key = TestWrites.SourceVersion("obs-1", "v1");

    // Trailing spaces, which '=' ignores, then a surrogate pair, unpaired surrogates and U+FFFD, which a text parameter
    // turns each unpaired one into.
    private static readonly string[] Suffixes = ["", " ", "  ", "-\uD83D\uDE00", "-\uD800", "-\uDBFF", "-\uDC00", "-\uDC00\uD800", "-\uFFFD"];

    [SqlServerTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task GivenKeysDifferingInOneComponent_WhenFailuresAreRecorded_ThenEachReceiptIsFoundAndListedUnderItsExactKey(int component)
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        var store = new SqlServerOpenEhrStore(_ => database);
        SourceVersionKey[] keys = [Vary(component, text => text.ToUpperInvariant()), .. Suffixes.Select(suffix => Vary(component, text => text + suffix))];
        for (int i = 0; i < keys.Length; i++)
        {
            await store.RecordFailureAsync(Tenant, keys[i], "seed", 99, CancellationToken.None);
            for (int extra = 0; extra < i; extra++)
            {
                await store.RecordFailureAsync(Tenant, keys[i], "again", 99, CancellationToken.None);
            }
        }

        List<SourceVersionKey> listed = [];
        for (SourceVersionKey? cursor = null; ;)
        {
            IReadOnlyList<SourceReceipt> page = await store.ListReceiptsAsync(
                Tenant, ReceiptState.Pending, null, 1, cursor, CancellationToken.None);
            if (page.Count == 0 || listed.Count > keys.Length)
            {
                break;
            }

            cursor = page[0].Key;
            listed.Add(cursor);
        }

        Escaped(listed).ShouldBe(Escaped(keys.Order(ByCodeUnits)));
        for (int i = 0; i < keys.Length; i++)
        {
            (await store.GetReceiptAsync(Tenant, keys[i], CancellationToken.None)).ShouldNotBeNull(Escaped(keys[i])).Attempts.ShouldBe(i + 1);
            IReadOnlyList<SourceReceipt> ofEndpoint = await store.ListReceiptsAsync(
                Tenant, ReceiptState.Pending, keys[i].Resource.SourceEndpoint, 100, null, CancellationToken.None);
            Escaped(ofEndpoint.Select(receipt => receipt.Key))
                .ShouldBe(Escaped(keys.Where(key => key.Resource.SourceEndpoint == keys[i].Resource.SourceEndpoint).Order(ByCodeUnits)));
        }

        (await StoredKeysAsync(database, "IngestionReceipt", Tenant.Value)).ShouldBe(keys.Select(StoredForm), ignoreOrder: true);
    }

    [SqlServerTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task GivenKeysDifferingInOneComponent_WhenCompositionsAreIngested_ThenEachHasItsOwnReceiptAndAssociation(int component)
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        var store = new SqlServerOpenEhrStore(_ => database);
        var ehrId = Guid.NewGuid();
        await CommitAsync(store, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)));
        SourceVersionKey[] keys = [Vary(component, text => text.ToUpperInvariant()), .. Suffixes.Select(suffix => Vary(component, text => text + suffix))];
        Dictionary<SourceResourceKey, Guid> associated = [];
        foreach (SourceVersionKey key in keys)
        {
            // Of keys that differ only in the version, each commit moves the one association they share.
            var uid = Guid.NewGuid();
            await CommitAsync(store, TestWrites.CreateComposition(ehrId, uid, TestRm.At(1)), TestWrites.Ingestion(key, ehrId, uid));
            associated[key.Resource] = uid;
        }

        SourceVersionKey moved = new(Vary(component, text => text + "-\uD800").Resource, "later");
        var movedTo = Guid.NewGuid();
        await CommitAsync(store, TestWrites.CreateComposition(ehrId, movedTo, TestRm.At(1)), TestWrites.Ingestion(moved, ehrId, movedTo));
        associated[moved.Resource] = movedTo;

        foreach (SourceVersionKey key in keys)
        {
            (await store.GetReceiptAsync(Tenant, key, CancellationToken.None)).ShouldNotBeNull(Escaped(key)).State.ShouldBe(ReceiptState.Committed);
            (await store.GetAssociationAsync(Tenant, key.Resource, CancellationToken.None))
                .ShouldBe(new SourceAssociation(key.Resource, ehrId, associated[key.Resource]), Escaped(key));
            var again = Guid.NewGuid();
            (await store.CommitAsync(
                Tenant, TestWrites.CreateComposition(ehrId, again, TestRm.At(2)), TestWrites.Ingestion(key, ehrId, again), CancellationToken.None))
                .ShouldBeOfType<CommitResult.ReceiptAlreadyCommitted>(Escaped(key));
        }

        (await StoredKeysAsync(database, "IngestionReceipt", Tenant.Value)).ShouldBe([.. keys.Select(StoredForm), StoredForm(moved)], ignoreOrder: true);
        (await StoredKeysAsync(database, "IngestionAssociation", Tenant.Value)).ShouldBe(associated.Keys.Select(StoredForm), ignoreOrder: true);
    }

    [SqlServerFact]
    public async Task GivenWellFormedKeys_WhenStored_ThenTheirBytesAndHashesAreThoseATextParameterStores()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        var store = new SqlServerOpenEhrStore(_ => database);
        var ehrId = Guid.NewGuid();
        var oldEhrId = Guid.NewGuid();
        var oldObjectUid = Guid.NewGuid();
        await CommitAsync(store, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)));
        await StorageRows.InsertFirstVersionAsync(database, OldStyleTenant, oldEhrId, oldObjectUid);
        string longId = new('x', 5000);
        foreach (string id in (string[])["obs-1", "OBS-1", "obs-1 ", "obs-\u00E9", "obs-e\u0301", "obs-\uFFFD", "obs-\U0001F600", longId])
        {
            SourceVersionKey failed = TestWrites.SourceVersion(id, "1");
            SourceVersionKey committed = TestWrites.SourceVersion(id, "2");
            var uid = Guid.NewGuid();
            await store.RecordFailureAsync(Tenant, failed, "failed", 1, CancellationToken.None);
            await CommitAsync(store, TestWrites.CreateComposition(ehrId, uid, TestRm.At(1)), TestWrites.Ingestion(committed, ehrId, uid));
            foreach (SourceVersionKey key in (SourceVersionKey[])[failed, committed])
            {
                await InsertOldStyleReceiptAsync(database, OldStyleTenant, key, ReceiptState.Failed);
            }

            await InsertOldStyleAssociationAsync(database, OldStyleTenant, failed.Resource, oldEhrId, oldObjectUid);
        }

        foreach (string table in (string[])["IngestionReceipt", "IngestionAssociation"])
        {
            IReadOnlyList<string> stored = await StoredKeysAsync(database, table, Tenant.Value, withHashes: true);
            stored.Count.ShouldBe(table == "IngestionReceipt" ? 16 : 8);
            stored.ShouldBe(await StoredKeysAsync(database, table, OldStyleTenant, withHashes: true));
        }
    }

    [SqlServerFact]
    public async Task GivenKeysAnOlderVersionStored_WhenUpgraded_ThenTheyAreFoundByWhatTheyHoldAndNotByWhatTheyLost()
    {
        string database = await databases.CreateEmptyDatabaseAsync(CancellationToken.None);
        await SchemaDeployer.DeployAsync(database, CancellationToken.None);
        var ehrId = Guid.NewGuid();
        var objectUid = Guid.NewGuid();
        var store = new SqlServerOpenEhrStore(_ => database);
        await CommitAsync(store, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)));
        await CommitAsync(store, TestWrites.CreateComposition(ehrId, objectUid, TestRm.At(1)));
        await SchemaReverts.ToVersionSevenAsync(database);
        SourceVersionKey[] kept =
        [
            Key, TestWrites.SourceVersion("OBS-1", "v1"), TestWrites.SourceVersion("obs-1 ", "v1"),
            TestWrites.SourceVersion("obs-\u00E9-\U0001F600", "v1"),
        ];
        SourceVersionKey lost = TestWrites.SourceVersion("obs-\uD800", "v1");
        SourceVersionKey replaced = TestWrites.SourceVersion("obs-\uFFFD", "v1");
        foreach (SourceVersionKey key in (SourceVersionKey[])[.. kept, lost])
        {
            await InsertOldStyleReceiptAsync(database, Tenant.Value, key, ReceiptState.Pending);
            await InsertOldStyleAssociationAsync(database, Tenant.Value, key.Resource, ehrId, objectUid);
        }

        IReadOnlyList<string> receipts = await StoredKeysAsync(database, "IngestionReceipt", Tenant.Value, withHashes: true);
        IReadOnlyList<string> associations = await StoredKeysAsync(database, "IngestionAssociation", Tenant.Value, withHashes: true);

        await SchemaDeployer.DeployAsync(database, CancellationToken.None);

        (await store.GetReceiptAsync(Tenant, lost, CancellationToken.None)).ShouldBeNull();
        (await store.GetAssociationAsync(Tenant, lost.Resource, CancellationToken.None)).ShouldBeNull();
        foreach (SourceVersionKey key in (SourceVersionKey[])[.. kept, replaced])
        {
            (await store.GetReceiptAsync(Tenant, key, CancellationToken.None))
                .ShouldBe(new SourceReceipt(key, ReceiptState.Pending, 1, "old", null), Escaped(key));
            (await store.RecordFailureAsync(Tenant, key, "new", 99, CancellationToken.None)).Attempts.ShouldBe(2, Escaped(key));
            (await store.GetAssociationAsync(Tenant, key.Resource, CancellationToken.None))
                .ShouldBe(new SourceAssociation(key.Resource, ehrId, objectUid), Escaped(key));
            var uid = Guid.NewGuid();
            await CommitAsync(store, TestWrites.CreateComposition(ehrId, uid, TestRm.At(1)), TestWrites.Ingestion(key, ehrId, uid));
            (await store.GetAssociationAsync(Tenant, key.Resource, CancellationToken.None)).ShouldNotBeNull().VersionedObjectUid.ShouldBe(uid);
        }

        // Every write above settled a row that was there, and none rewrote its key.
        (await StoredKeysAsync(database, "IngestionReceipt", Tenant.Value, withHashes: true)).ShouldBe(receipts);
        (await StoredKeysAsync(database, "IngestionAssociation", Tenant.Value, withHashes: true)).ShouldBe(associations);
    }

    [SqlServerFact]
    public async Task GivenManyRows_WhenKeysAreLookedUp_ThenEveryActualPlanSeeksTheKeyIndexOnAllItsHashes()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        var store = new SqlServerOpenEhrStore(_ => database);
        var ehrId = Guid.NewGuid();
        var uid = Guid.NewGuid();
        await CommitAsync(store, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)));
        await CommitAsync(store, TestWrites.CreateComposition(ehrId, uid, TestRm.At(1)), TestWrites.Ingestion(Key, ehrId, uid));
        await SeedManyKeysAsync(database, ehrId, uid);
        IReadOnlyList<(string Text, SqlParameter[] Parameters)> executions;
        using (SqlCommandRecorder recorder = SqlCommandRecorder.Start(database))
        {
            (await store.GetReceiptAsync(Tenant, Key, CancellationToken.None)).ShouldNotBeNull();
            (await store.GetAssociationAsync(Tenant, Key.Resource, CancellationToken.None)).ShouldNotBeNull();
            await CommitAsync(
                store,
                TestWrites.CreateComposition(ehrId, Guid.NewGuid(), TestRm.At(2)),
                TestWrites.Ingestion(new(Key.Resource, "v2"), ehrId, uid));
            (await store.ListReceiptsAsync(Tenant, ReceiptState.Failed, "https://many.test/3", 5, null, CancellationToken.None)).Count.ShouldBe(5);
            (await store.ListReceiptsAsync(
                Tenant, ReceiptState.Failed, "https://many.test/3", 5, new(new("https://many.test/3", "Observation", "many-1"), "1"), CancellationToken.None))
                .Count.ShouldBe(5);
            executions = recorder.Executions;
        }

        string[] resourceHashes = ["TenantId", "SourceEndpointHash", "ResourceTypeHash", "LogicalIdHash"];
        (string Statement, int Executions, string Index, string[] Columns)[] lookups =
        [
            ("SELECT ReceiptKey,", 2, "IX_IngestionReceipt_Key", [.. resourceHashes, "VersionIdHash"]),
            ("SELECT EhrId, VersionedObjectUid", 1, "IX_IngestionAssociation_Key", resourceHashes),
            ("UPDATE dbo.IngestionAssociation", 1, "IX_IngestionAssociation_Key", resourceHashes),
            ("SELECT TOP (@limit)", 2, "IX_IngestionReceipt_StateEndpoint", ["TenantId", "State", "SourceEndpointHash"]),
        ];
        foreach ((string statement, int expected, string index, string[] columns) in lookups)
        {
            (string Text, SqlParameter[] Parameters)[] runs =
                [.. executions.Where(execution => execution.Text.StartsWith(statement, StringComparison.Ordinal))];
            runs.Length.ShouldBe(expected, statement);
            foreach ((string text, SqlParameter[] parameters) in runs)
            {
                (await ActualSeeksAsync(database, text, parameters)).ShouldContain($"{index}: {string.Join(", ", columns)}", statement);
            }
        }
    }

    // The index and the columns of each index seek in the actual plans of a command, whose changes are rolled back.
    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Runs a command the store built again.")]
    private static async Task<List<string>> ActualSeeksAsync(string database, string sql, SqlParameter[] parameters)
    {
        await using var connection = new SqlConnection(database);
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await using var command = new SqlCommand("SET STATISTICS XML ON; " + sql, connection, transaction);
        command.Parameters.AddRange(parameters);
        List<XElement> plans = [];
        await using (SqlDataReader reader = await command.ExecuteReaderAsync())
        {
            do
            {
                while (await reader.ReadAsync())
                {
                    if (reader.GetName(0) == PlanColumn)
                    {
                        plans.Add(XDocument.Parse(reader.GetString(0)).Root!);
                    }
                }
            }
            while (await reader.NextResultAsync());
        }

        await transaction.RollbackAsync();
        plans.ShouldNotBeEmpty();
        XNamespace ns = plans[0].Name.Namespace;
        return
        [
            .. plans.SelectMany(plan => plan.Descendants(ns + "RelOp"))
                .Where(op => (string?)op.Attribute("PhysicalOp") == "Index Seek")
                .Select(op => op.Element(ns + "IndexScan")!)
                .Select(seek => ((string)seek.Element(ns + "Object")!.Attribute("Index")!).Trim('[', ']') + ": " + string.Join(
                    ", ",
                    seek.Descendants(ns + "RangeColumns").SelectMany(range => range.Elements(ns + "ColumnReference"))
                        .Select(column => (string)column.Attribute("Column")!))),
        ];
    }

    private static Task SeedManyKeysAsync(string database, Guid ehrId, Guid objectUid) =>
        TestSql.ExecuteAsync(
            database,
            """
            SELECT TOP (4000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS N INTO #Many FROM sys.all_columns;
            INSERT INTO dbo.IngestionReceipt (TenantId, SourceEndpoint, ResourceType, LogicalId, VersionId, State, Attempts)
            SELECT 1, CONCAT(N'https://many.test/', N % 400), N'Observation', CONCAT(N'many-', N), N'1', 3, 1 FROM #Many;
            INSERT INTO dbo.IngestionAssociation (TenantId, SourceEndpoint, ResourceType, LogicalId, EhrId, VersionedObjectUid)
            SELECT 1, CONCAT(N'https://many.test/', N % 400), N'Observation', CONCAT(N'many-', N), @ehrId, @objectUid FROM #Many;
            UPDATE STATISTICS dbo.IngestionReceipt WITH FULLSCAN;
            UPDATE STATISTICS dbo.IngestionAssociation WITH FULLSCAN;
            """,
            ("@ehrId", ehrId),
            ("@objectUid", objectUid));

    private static async Task CommitAsync(SqlServerOpenEhrStore store, ContributionWrite contribution, IngestionWrite? ingestion = null) =>
        (await store.CommitAsync(Tenant, contribution, ingestion, CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();

    // Bound as text, as every row was before keys were bound as code units.
    private static Task InsertOldStyleReceiptAsync(string database, int tenantId, SourceVersionKey key, ReceiptState state) =>
        StoreSeedRows.InsertReceiptAsync(
            database,
            tenantId,
            (key.Resource.SourceEndpoint, key.Resource.ResourceType, key.Resource.LogicalId, key.VersionId),
            (byte)state,
            1,
            "old",
            null);

    private static Task InsertOldStyleAssociationAsync(string database, int tenantId, SourceResourceKey key, Guid ehrId, Guid objectUid) =>
        StoreSeedRows.InsertAssociationAsync(
            database, tenantId, (key.SourceEndpoint, key.ResourceType, key.LogicalId), ehrId, objectUid);

    // The bytes of each key column in hexadecimal and, if asked, its persisted hash, in ordinal order.
    private static async Task<IReadOnlyList<string>> StoredKeysAsync(string database, string table, int tenantId, bool withHashes = false)
    {
        string[] columns = table == "IngestionReceipt"
            ? ["SourceEndpoint", "ResourceType", "LogicalId", "VersionId"]
            : ["SourceEndpoint", "ResourceType", "LogicalId"];
        IEnumerable<string> values = columns
            .Select(column => $"CONVERT(varchar(max), CAST({column} AS varbinary(max)), 2)")
            .Concat(withHashes ? columns.Select(column => $"CONVERT(varchar(max), {column}Hash, 2)") : []);
        IReadOnlyList<string> rows = await TestSql.StringsAsync(
            database, $"SELECT CONCAT_WS('|', {string.Join(", ", values)}) FROM dbo.{table} WHERE TenantId = @tenantId;", ("@tenantId", tenantId));
        return [.. rows.Order(StringComparer.Ordinal)];
    }

    private static string StoredForm(SourceVersionKey key) => $"{StoredForm(key.Resource)}|{Hex(key.VersionId)}";

    private static string StoredForm(SourceResourceKey key) =>
        $"{Hex(key.SourceEndpoint)}|{Hex(key.ResourceType)}|{Hex(key.LogicalId)}";

    private static string Hex(string text) => Convert.ToHexString(TestSql.CodeUnits(text));

    private static IEnumerable<string> Escaped(IEnumerable<SourceVersionKey> keys) => keys.Select(Escaped);

    // A failed assertion must name the code units that differ, not print each as U+FFFD.
    private static string Escaped(SourceVersionKey key) => string.Concat(
        string.Join('|', key.Resource.SourceEndpoint, key.Resource.ResourceType, key.Resource.LogicalId, key.VersionId)
            .Select(unit => unit is >= ' ' and < '\u007F' ? unit.ToString() : $"\\u{(int)unit:X4}"));

    private static readonly Comparer<SourceVersionKey> ByCodeUnits = Comparer<SourceVersionKey>.Create((left, right) =>
    {
        int order = string.CompareOrdinal(left.Resource.SourceEndpoint, right.Resource.SourceEndpoint);
        order = order != 0 ? order : string.CompareOrdinal(left.Resource.ResourceType, right.Resource.ResourceType);
        order = order != 0 ? order : string.CompareOrdinal(left.Resource.LogicalId, right.Resource.LogicalId);
        return order != 0 ? order : string.CompareOrdinal(left.VersionId, right.VersionId);
    });

    private static SourceVersionKey Vary(int component, Func<string, string> change)
    {
        SourceResourceKey resource = Key.Resource;
        return component switch
        {
            0 => new(new(change(resource.SourceEndpoint), resource.ResourceType, resource.LogicalId), Key.VersionId),
            1 => new(new(resource.SourceEndpoint, change(resource.ResourceType), resource.LogicalId), Key.VersionId),
            2 => new(new(resource.SourceEndpoint, resource.ResourceType, change(resource.LogicalId)), Key.VersionId),
            3 => new(resource, change(Key.VersionId)),
            _ => throw new ArgumentOutOfRangeException(nameof(component)),
        };
    }
}
