// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using Microsoft.Data.SqlClient;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.PurgeTestDatabase;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// What an erased source or id is refused with once its rows are gone, checked against every row of the database, and
/// that a write and a purge of the same source are decided by which one gets the tenant's write lock first.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerPurgeGuardTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string WaitingForAnApplicationLockSql =
        "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND wait_resource LIKE N'APPLICATION:%';";

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(25);
    private static readonly SourceVersionKey Source = TestWrites.SourceVersion();

    [SqlServerFact]
    public async Task GivenAStaleReceiptOfAnErasedVersion_WhenItIsIngestedAgain_ThenTheRefusalRemovesThatReceiptAloneAndCommitsIt()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        await PurgeIngestedEhrAsync(database);
        await InsertReceiptAsync(database, Tenant, "2", ReceiptState.Pending);
        await InsertReceiptAsync(database, OtherTenant, "1", ReceiptState.Pending);
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();
        await InsertReceiptAsync(database, Tenant, "1", ReceiptState.Pending);
        Guid missingEhr = Guid.NewGuid();

        CommitResult result = await database.Store.CommitAsync(
            Tenant,
            TestWrites.CreateComposition(missingEhr, Guid.NewGuid(), TestRm.At(2)),
            TestWrites.Ingestion(Source, checkpoint: TestRm.At(2)),
            CancellationToken.None);

        result.ShouldBe(new CommitResult.SourcePurged(Source.Resource));
        await database.ShouldHoldAsync(before);
    }

    [SqlServerFact]
    public async Task GivenAStaleReceiptOfAnErasedVersion_WhenItsFailureIsRecorded_ThenItThrowsAfterTheReceiptsRemovalCommitted()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        await PurgeIngestedEhrAsync(database);
        await InsertReceiptAsync(database, Tenant, "2", ReceiptState.Failed);
        await InsertReceiptAsync(database, OtherTenant, "1", ReceiptState.Failed);
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();
        await InsertReceiptAsync(database, Tenant, "1", ReceiptState.Failed);

        await Should.ThrowAsync<SourcePurgedException>(
            () => database.Store.RecordFailureAsync(Tenant, Source, "again", 3, CancellationToken.None));

        await database.ShouldHoldAsync(before);
    }

    [SqlServerFact]
    public async Task GivenAKeyWithdrawnAfterAPurge_WhenASourceIsWritten_ThenItFailsClosedWithNothingChangedAndWritesWithoutASourceGoOn()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        await PurgeIngestedEhrAsync(database);
        Guid ehrId = await database.NewEhrAsync(Tenant);
        await InsertReceiptAsync(database, Tenant, "1", ReceiptState.Pending);
        database.Keys.Forget(TestPurgeKeyProvider.FirstKey.KeyId);
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();
        ContributionWrite composition = TestWrites.CreateComposition(ehrId, Guid.NewGuid(), TestRm.At(1));

        await Should.ThrowAsync<PurgeKeyUnavailableException>(
            () => database.Store.CommitAsync(Tenant, composition, TestWrites.Ingestion(Source), CancellationToken.None));
        await Should.ThrowAsync<PurgeKeyUnavailableException>(
            () => database.Store.CommitAsync(
                Tenant, composition with { IngestedSource = PatientSource("unrelated") }, null, CancellationToken.None));
        await Should.ThrowAsync<PurgeKeyUnavailableException>(
            () => database.Store.RecordFailureAsync(Tenant, Source, "again", 3, CancellationToken.None));
        await database.ShouldHoldAsync(before);

        await database.CommitAsync(Tenant, composition);
    }

    [SqlServerTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAnIngestionAndAPurgeQueuedForTheTenantLock_WhenItIsReleased_ThenTheFirstInLineDecidesAndNothingSurvives(
        bool commitFirst)
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        Guid ehrId = await IngestEhrAsync(database);
        SourceVersionKey later = TestWrites.SourceVersion(versionId: "2");
        ContributionWrite composition = TestWrites.CreateComposition(ehrId, Guid.NewGuid(), TestRm.At(2));

        (CommitResult commit, PurgeResult purge) = await RunQueuedAsync(
            database,
            () => database.Store.CommitAsync(Tenant, composition, TestWrites.Ingestion(later), CancellationToken.None),
            () => database.PurgeAsync(PurgeTarget.Ehr(ehrId)),
            commitFirst);

        if (commitFirst)
        {
            commit.ShouldBeOfType<CommitResult.Committed>();
        }
        else
        {
            commit.ShouldBe(new CommitResult.SourcePurged(Source.Resource));
        }

        purge.ShouldBeOfType<PurgeResult.Purged>().Counts.Receipts.ShouldBe(commitFirst ? 2 : 1);
        await ShouldHoldOnlyTheAuditAsync(database);
    }

    [SqlServerTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAFailureAndAPurgeQueuedForTheTenantLock_WhenItIsReleased_ThenTheFirstInLineDecidesAndNoReceiptSurvives(
        bool failureFirst)
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        Guid ehrId = await IngestEhrAsync(database);
        SourceVersionKey later = TestWrites.SourceVersion(versionId: "2");

        (Exception? failure, PurgeResult purge) = await RunQueuedAsync(
            database,
            () => Record.ExceptionAsync(() => database.Store.RecordFailureAsync(Tenant, later, "gave up", 1, CancellationToken.None)),
            () => database.PurgeAsync(PurgeTarget.Ehr(ehrId)),
            failureFirst);

        if (failureFirst)
        {
            failure.ShouldBeNull();
        }
        else
        {
            failure.ShouldBeOfType<SourcePurgedException>();
        }

        purge.ShouldBeOfType<PurgeResult.Purged>().Counts.Receipts.ShouldBe(failureFirst ? 2 : 1);
        await ShouldHoldOnlyTheAuditAsync(database);
    }

    [SqlServerFact]
    public async Task GivenAnIngestionChecksItsSource_WhenAPurgeArrives_ThenThePurgeWaitsUntilTheIngestionCommitted()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        await PurgeIngestedEhrAsync(database);
        Guid ehrId = await database.NewEhrAsync(Tenant);
        using var keys = new HeldKeyProvider();
        SqlServerOpenEhrStore checking = database.CreateStore(keys);
        SourceVersionKey other = TestWrites.SourceVersion("obs-2");

        // An erased source exists, so the check needs the key, and is held there.
        Task<CommitResult> commit = Task.Run(() => checking.CommitAsync(
            Tenant,
            TestWrites.CreateComposition(ehrId, Guid.NewGuid(), TestRm.At(1)),
            TestWrites.Ingestion(other),
            CancellationToken.None));
        await keys.Asked.WaitAsync(Deadline);
        Task<PurgeResult> purge = database.PurgeAsync(PurgeTarget.Ehr(ehrId));
        await WaitForQueuedAsync(database, 1);
        keys.Release();

        (await commit.WaitAsync(Deadline)).ShouldBeOfType<CommitResult.Committed>();
        (await purge.WaitAsync(Deadline)).ShouldBeOfType<PurgeResult.Purged>().Counts.Receipts.ShouldBe(1);
        (await database.Store.IsSourceVersionTombstonedAsync(Tenant, other, CancellationToken.None)).ShouldBeTrue();
        await ShouldHoldOnlyTheAuditAsync(database);
    }

    [SqlServerFact]
    public async Task GivenASourceWhoseAssociationMoved_WhenItsFirstCompositionIsPurged_ThenOnlyTheVersionItCameFromIsRefused()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        Guid ehrId = await database.NewEhrAsync(Tenant);
        Guid first = await database.IngestCompositionAsync(Tenant, ehrId, Source, associate: true);
        Guid second = await database.IngestCompositionAsync(Tenant, ehrId, TestWrites.SourceVersion(versionId: "2"), associate: true);

        (await database.PurgeAsync(PurgeTarget.Composition(ehrId, first))).ShouldBeOfType<PurgeResult.Purged>()
            .Counts.Associations.ShouldBe(0);

        (await database.Store.GetAssociationAsync(Tenant, Source.Resource, CancellationToken.None))
            .ShouldBe(new SourceAssociation(Source.Resource, ehrId, second));
        (await database.Store.CommitAsync(
            Tenant, TestWrites.CreateComposition(ehrId, Guid.NewGuid(), TestRm.At(2)), TestWrites.Ingestion(Source), CancellationToken.None))
            .ShouldBe(new CommitResult.SourcePurged(Source.Resource));
        await database.IngestCompositionAsync(Tenant, ehrId, TestWrites.SourceVersion(versionId: "3"), associate: false);
    }

    // The two predicates read the two stores of a composition: numeric facts (only under row versioning), and the
    // canonical JSON.
    [SqlServerFact]
    public async Task GivenACompositionFoundByAnIndexedAndByAJsonPath_WhenItIsPurged_ThenNeitherQueryReturnsItAndTheOtherStays()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        await TestSql.ExecuteAsync(
            database.Database, "ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;");
        Guid ehrId = await database.NewEhrAsync(Tenant);
        var purged = Guid.NewGuid();
        await AqlTestData.CommitAsync(database.Store, Tenant, ehrId, purged, Reading("erased", 151));
        await AqlTestData.CommitAsync(database.Store, Tenant, ehrId, Guid.NewGuid(), Reading("kept", 142));
        const string Observations = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + AqlTestData.BloodPressure + "] WHERE o/";
        string indexed = "SELECT COUNT(*)" + Observations + AqlTestData.ItemPath("at0004") + "/value/magnitude >= 140";
        string json = "SELECT c/name/value AS name" + Observations + AqlTestData.ItemPath("at0004") + "/name/value = 'Systolic' ORDER BY c/name/value";
        AqlTestData.RowsOf(await AqlTestData.QueryAsync(database.Database, indexed)).ShouldBe([[2L]]);
        AqlTestData.RowsOf(await AqlTestData.QueryAsync(database.Database, json)).ShouldBe([["erased"], ["kept"]]);

        (await database.PurgeAsync(PurgeTarget.Composition(ehrId, purged))).ShouldBeOfType<PurgeResult.Purged>();

        using var recorder = SqlCommandRecorder.Start(database.Database);
        AqlTestData.RowsOf(await AqlTestData.QueryAsync(database.Database, indexed)).ShouldBe([[1L]]);
        recorder.Commands.Count(command => command.Text.Contains("dbo.NumericFact", StringComparison.Ordinal)).ShouldBe(1);
        AqlTestData.RowsOf(await AqlTestData.QueryAsync(database.Database, json)).ShouldBe([["kept"]]);
        recorder.Commands.Count(command => command.Text.Contains("dbo.NumericFact", StringComparison.Ordinal)).ShouldBe(1);
    }

    // Version 7 never stored which source such a contribution came from, so nothing can protect it; from version 8 on it is.
    [SqlServerFact]
    public async Task GivenACompositionIngestedWithoutAVersionIdBeforeVersionEight_WhenPurged_ThenItsSourceCanComeBackOnceAndIsProtectedFromThenOn()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        Guid ehrId = await database.NewEhrAsync(Tenant);
        var legacy = Guid.NewGuid();
        await database.CommitAsync(Tenant, Versionless(ehrId, legacy));
        await SchemaReverts.ToVersionSevenAsync(database.Database);
        await SchemaDeployer.DeployAsync(database.Database, CancellationToken.None);
        (await TestSql.ScalarAsync<int>(database.Database, "SELECT COUNT(*) FROM dbo.ContributionSource;")).ShouldBe(0);

        (await database.PurgeAsync(PurgeTarget.Composition(ehrId, legacy))).ShouldBeOfType<PurgeResult.Purged>()
            .Tombstone.SourceKeys.ShouldBeEmpty();
        var again = Guid.NewGuid();
        await database.CommitAsync(Tenant, Versionless(ehrId, again));

        (await database.PurgeAsync(PurgeTarget.Composition(ehrId, again))).ShouldBeOfType<PurgeResult.Purged>()
            .Tombstone.SourceKeys.Count.ShouldBe(1);
        (await database.Store.CommitAsync(Tenant, Versionless(ehrId, Guid.NewGuid()), null, CancellationToken.None))
            .ShouldBe(new CommitResult.SourcePurged(Source.Resource));
    }

    [SqlServerFact]
    public async Task GivenAStoreOfTheHost_WhenItIsGivenPurgeKeys_ThenItPurgesUnderThem()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        Guid ehrId = await IngestEhrAsync(database);
        using var authority = new SqlTemplateAuthority(
            database.Database, "fhir-connect:pending:", "fhir-connect", CancellationToken.None);
        PurgeTarget target = PurgeTarget.Ehr(ehrId);

        await Should.ThrowAsync<PurgeKeyUnavailableException>(
            () => new SqlServerOpenEhrStore(authority, () => { }).PurgeAsync(Tenant, target, Audit, 100, CancellationToken.None));
        var store = new SqlServerOpenEhrStore(authority, () => { }, new HmacSourceKeyDigester(database.Keys), TimeProvider.System);

        (await store.PurgeAsync(Tenant, target, Audit, 100, CancellationToken.None)).ShouldBeOfType<PurgeResult.Purged>()
            .Tombstone.SourceVersionKeys.ShouldHaveSingleItem().KeyId.ShouldBe(TestPurgeKeyProvider.FirstKey.KeyId);
    }

    // Stored kinds are the enum's numbers: renumbering a member would relabel stored rows.
    [SqlServerFact]
    public async Task GivenTheVersionedObjectKinds_WhenStored_ThenEachHasItsNumberAndTheSchemaAdmitsExactlyThose()
    {
        string database = (await CreateAsync(databases)).Database;
        ((byte)VersionedObjectKind.Composition).ShouldBe((byte)1);
        ((byte)VersionedObjectKind.EhrStatus).ShouldBe((byte)2);
        ((byte)VersionedObjectKind.Folder).ShouldBe((byte)3);

        IReadOnlyList<string> admitted = await TestSql.StringsAsync(
            database,
            """
            SELECT definition FROM sys.check_constraints
            WHERE name IN (N'CK_VersionedObject_Kind', N'CK_PurgedObject_Kind');
            """);

        string expected = string.Join(
            " OR ",
            Enum.GetValues<VersionedObjectKind>().Order().Reverse().Select(
                kind => string.Create(CultureInfo.InvariantCulture, $"[Kind]=({(byte)kind})")));
        admitted.ShouldBe([$"({expected})", $"({expected})"]);
    }

    private static ContributionWrite Versionless(Guid ehrId, Guid uid) =>
        TestWrites.CreateComposition(ehrId, uid, TestRm.At(1)) with { IngestedSource = Source.Resource };

    private static Ignixa.OpenEhr.Rm.Composition Reading(string name, double systolic) =>
        AqlTestData.Composition(name, AqlTestData.BloodPressureObservation(("2025-01-01T00:00:00Z", systolic, 80)));

    private static async Task<Guid> IngestEhrAsync(PurgeTestDatabase database)
    {
        Guid ehrId = await database.NewEhrAsync(Tenant);
        await database.IngestCompositionAsync(Tenant, ehrId, Source, associate: true);
        return ehrId;
    }

    private static async Task PurgeIngestedEhrAsync(PurgeTestDatabase database) =>
        (await database.PurgeAsync(PurgeTarget.Ehr(await IngestEhrAsync(database)))).ShouldBeOfType<PurgeResult.Purged>();

    // As an older binary, which knows no tombstone, would leave it.
    private static Task InsertReceiptAsync(PurgeTestDatabase database, TenantId tenantId, string versionId, ReceiptState state)
    {
        SourceResourceKey source = Source.Resource;
        return StoreSeedRows.InsertReceiptAsync(
            database.Database,
            tenantId.Value,
            (source.SourceEndpoint, source.ResourceType, source.LogicalId, versionId),
            (byte)state,
            1,
            "stale",
            null);
    }

    // Queues the write and the purge behind a held tenant lock, which SQL Server grants in the order they asked.
    private static async Task<(T Write, PurgeResult Purge)> RunQueuedAsync<T>(
        PurgeTestDatabase database, Func<Task<T>> write, Func<Task<PurgeResult>> purge, bool writeFirst)
    {
        await using var holder = new SqlConnection(database.Database);
        await holder.OpenAsync();
        await using var transaction = (SqlTransaction)await holder.BeginTransactionAsync();
        await SqlTenantWriteLock.AcquireAsync(transaction, Tenant, CancellationToken.None);
        Task<T>? writing = null;
        if (writeFirst)
        {
            writing = write();
            await WaitForQueuedAsync(database, 1);
        }

        Task<PurgeResult> purging = purge();
        await WaitForQueuedAsync(database, writeFirst ? 2 : 1);
        if (writing is null)
        {
            writing = write();
            await WaitForQueuedAsync(database, 2);
        }

        await transaction.RollbackAsync();
        return (await writing.WaitAsync(Deadline), await purging.WaitAsync(Deadline));
    }

    private static async Task WaitForQueuedAsync(PurgeTestDatabase database, int count)
    {
        using var deadline = new CancellationTokenSource(Deadline);
        while (await TestSql.ScalarAsync<int>(database.Database, WaitingForAnApplicationLockSql) < count)
        {
            await Task.Delay(20, deadline.Token);
        }
    }

    private static async Task ShouldHoldOnlyTheAuditAsync(PurgeTestDatabase database)
    {
        foreach ((string table, IReadOnlyList<string> rows) in await database.SnapshotAsync())
        {
            // The authority's lease row belongs to the database, not to a tenant.
            if (table is not ("PurgeTombstone" or "PurgedObject" or "PurgeDigest" or "TemplateAuthorityLease"))
            {
                rows.ShouldBeEmpty(table);
            }
        }
    }
}
