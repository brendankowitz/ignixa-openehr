// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Templates;
using Microsoft.Data.SqlClient;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.PurgeTestDatabase;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>A purge is one transaction under the tenant's write lock: whatever stops it, nothing changed.</summary>
[Trait("Category", "Integration")]
public sealed class SqlServerPurgeTransactionTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string WaitingInTriggerSql =
        "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND wait_type = N'WAITFOR';";

    private const string BlockedSql =
        "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id = @blocker;";

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(25);
    private static readonly TemplateRecord Template = new("test", "<test/>", null, null, DateTimeOffset.UnixEpoch);

    [Fact]
    public void GivenTheStoreHasNoWriteGuardsYet_WhenAskedForPhysicalDelete_ThenItDoesNotOfferIt() =>
        typeof(SqlServerOpenEhrStore).IsAssignableTo(typeof(IPhysicalDelete)).ShouldBeFalse();

    [Fact]
    public async Task GivenAnInvalidArgument_WhenAPurgeMemberIsCalled_ThenItThrowsWithoutResolvingAConnection()
    {
        var store = new SqlServerOpenEhrStore(_ => throw new UnreachableException("A connection was resolved."));
        PurgeTarget target = PurgeTarget.Ehr(Guid.NewGuid());
        CancellationToken none = CancellationToken.None;

        await Should.ThrowAsync<ArgumentException>(() => store.PurgeAsync(default, target, Audit, 1, none));
        await Should.ThrowAsync<ArgumentException>(() => store.GetTombstoneAsync(default, target, none));
        await Should.ThrowAsync<ArgumentException>(
            () => store.IsSourceTombstonedAsync(default, TestWrites.SourceVersion().Resource, none));
        await Should.ThrowAsync<ArgumentException>(() => store.IsSourceVersionTombstonedAsync(default, TestWrites.SourceVersion(), none));
        await Should.ThrowAsync<ArgumentNullException>(() => store.PurgeAsync(Tenant, null!, Audit, 1, none));
        await Should.ThrowAsync<ArgumentNullException>(() => store.PurgeAsync(Tenant, target, null!, 1, none));
        await Should.ThrowAsync<ArgumentNullException>(() => store.GetTombstoneAsync(Tenant, null!, none));
        await Should.ThrowAsync<ArgumentNullException>(() => store.IsSourceTombstonedAsync(Tenant, null!, none));
        await Should.ThrowAsync<ArgumentNullException>(() => store.IsSourceVersionTombstonedAsync(Tenant, null!, none));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => store.PurgeAsync(Tenant, target, Audit, 0, none));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => store.PurgeAsync(Tenant, target, Audit, -1, none));
    }

    [SqlServerFact]
    public async Task GivenAFaultInAnyTableThePurgeWrites_WhenPurged_ThenEveryRowTheReservationsAndTheDigestsRollBack()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        PurgeTarget target = PurgeTarget.Ehr(ids.EhrId);
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();
        (string Table, string Event)[] writes =
        [
            ("PurgeTombstone", "INSERT"),
            ("PurgedObject", "INSERT"),
            ("PurgeDigest", "INSERT"),
            ("ItemTag", "DELETE"),
            ("IngestionReceipt", "DELETE"),
            ("IngestionAssociation", "DELETE"),
            ("ContributionSource", "DELETE"),
            ("NumericFact", "DELETE"),
            ("Node", "DELETE"),
            ("CompositionTemplateReference", "DELETE"),
            ("ObjectVersion", "DELETE"),
            ("Contribution", "DELETE"),
            ("VersionedObject", "DELETE"),
            ("SubjectLink", "DELETE"),
            ("Ehr", "DELETE"),
        ];

        foreach ((string table, string action) in writes)
        {
            await using (await TriggerAsync(database, table, action, "THROW 50001, N'Injected fault.', 1;"))
            {
                SqlException fault = await Should.ThrowAsync<SqlException>(() => database.PurgeAsync(target), table);
                fault.Number.ShouldBe(50001, table);
            }

            await database.ShouldHoldAsync(before, $"after a fault in {table}");
        }

        (await database.PurgeAsync(target)).ShouldBeOfType<PurgeResult.Purged>();
    }

    [SqlServerFact]
    public async Task GivenAStatementThatChangesMoreThanItsPlannedRows_WhenPurged_ThenThePurgeFailsAndEveryRowRollsBack()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        PurgeTarget target = PurgeTarget.Ehr(ids.EhrId);
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();
        (string Table, string Event)[] planned =
        [
            ("PurgedObject", "INSERT"),
            ("PurgeDigest", "INSERT"),
            ("ItemTag", "DELETE"),
            ("IngestionReceipt", "DELETE"),
            ("IngestionAssociation", "DELETE"),
            ("ObjectVersion", "DELETE"),
            ("Contribution", "DELETE"),
            ("VersionedObject", "DELETE"),
            ("SubjectLink", "DELETE"),
            ("Ehr", "DELETE"),
        ];

        foreach ((string table, string action) in planned)
        {
            // One more row changed, which the statement's count includes.
            await using (await TriggerAsync(
                database, table, action, "UPDATE dbo.TemplateAuthorityLease SET Generation = Generation + 1;"))
            {
                InvalidOperationException mismatch = await Should.ThrowAsync<InvalidOperationException>(
                    () => database.PurgeAsync(target), table);
                mismatch.Message.ShouldStartWith("The purge did not change exactly the rows it planned", Case.Sensitive, table);
            }

            await database.ShouldHoldAsync(before, $"after a mismatch in {table}");
        }
    }

    [SqlServerFact]
    public async Task GivenAnotherTenantsPurgeHasDeletedItsRowsUncommitted_WhenPurged_ThenItDoesNotWaitAndCancellingTheOtherRestoresIt()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        await database.SeedEhrAsync(OtherTenant, ids);
        PurgeTarget target = PurgeTarget.Ehr(ids.EhrId);
        PurgeTarget large = PurgeTarget.Ehr(await SeedLargeEhrAsync(database));
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();

        // The EHR row goes last, so by then the other purge holds its locks on every table it changes.
        await using IAsyncDisposable trigger = await TriggerAsync(
            database, "Ehr", "DELETE", "IF EXISTS (SELECT 1 FROM deleted WHERE TenantId = 2) WAITFOR DELAY '00:01:00';");
        using var cancelOther = new CancellationTokenSource();
        Task<PurgeResult> other = database.Store.PurgeAsync(OtherTenant, target, Audit, int.MaxValue, cancelOther.Token);
        await WaitUntilAsync(database, WaitingInTriggerSql);

        (await database.PurgeAsync(target).WaitAsync(Deadline)).ShouldBeOfType<PurgeResult.Purged>();
        (await database.PurgeAsync(large).WaitAsync(Deadline)).ShouldBeOfType<PurgeResult.Purged>();

        other.IsCompleted.ShouldBeFalse("the other purge must still have been holding its locks");
        await cancelOther.CancelAsync();
        await ShouldEndCancelledAsync(other);
        SortedDictionary<string, IReadOnlyList<string>> after = await database.SnapshotAsync();
        foreach ((string table, IReadOnlyList<string> rows) in before)
        {
            after[table].Where(IsOtherTenants).ShouldBe(rows.Where(IsOtherTenants), table);
        }

        (await database.Store.GetTombstoneAsync(OtherTenant, target, CancellationToken.None)).ShouldBeNull();
    }

    [SqlServerFact]
    public async Task GivenTheTenantLockIsHeldAndAnotherSessionHasTheTemplateAuthority_WhenPurged_ThenItWaitsForTheLockAlone()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeTarget target = PurgeTarget.Ehr((await database.SeedEhrAsync(Tenant)).EhrId);
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();
        await using var blocker = new SqlConnection(database.Database);
        await blocker.OpenAsync();
        var transaction = (SqlTransaction)await blocker.BeginTransactionAsync();
        await SqlTenantWriteLock.AcquireAsync(transaction, Tenant, CancellationToken.None);
        using var cancellation = new CancellationTokenSource();

        Task<PurgeResult> cancelled = database.Store.PurgeAsync(Tenant, target, Audit, int.MaxValue, cancellation.Token);
        await WaitUntilAsync(database, BlockedSql, ("@blocker", blocker.ServerProcessId));
        await cancellation.CancelAsync();

        await ShouldEndCancelledAsync(cancelled);
        await database.ShouldHoldAsync(before);

        using var authority = new SqlTemplateAuthority(
            database.Database, "fhir-connect:pending:", "fhir-connect", CancellationToken.None);
        (await authority.TryAcquireAsync(CancellationToken.None)).ShouldBeTrue();
        Task<PurgeResult> purge = database.PurgeAsync(target);
        await WaitUntilAsync(database, BlockedSql, ("@blocker", blocker.ServerProcessId));
        purge.IsCompleted.ShouldBeFalse();
        await transaction.RollbackAsync();

        (await purge.WaitAsync(Deadline)).ShouldBeOfType<PurgeResult.Purged>();
        authority.IsHeld.ShouldBeTrue();
    }

    [SqlServerFact]
    public async Task GivenAPurgeHoldsTheTenantLock_WhenALifecycleWriteArrives_ThenItIsRefusedAtOnceAndBothSucceedInTurn()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeTarget target = PurgeTarget.Ehr((await database.SeedEhrAsync(Tenant)).EhrId);
        using var authority = new SqlTemplateAuthority(
            database.Database, "fhir-connect:pending:", "fhir-connect", CancellationToken.None);
        var lifecycle = new SqlServerOpenEhrStore(authority, static () => { });
        (await authority.TryAcquireAsync(CancellationToken.None)).ShouldBeTrue();
        await lifecycle.ReconcileTemplateProtectionAsync(new Dictionary<TenantId, bool> { [Tenant] = true }, CancellationToken.None);
        using var keys = new HeldKeyProvider();
        SqlServerOpenEhrStore store = database.CreateStore(keys);

        // The purge asks for its key under the lock, and holds it there until released.
        Task<PurgeResult> purge = Task.Run(() => store.PurgeAsync(Tenant, target, Audit, int.MaxValue, CancellationToken.None));
        await keys.Asked.WaitAsync(Deadline);
        try
        {
            await Should.ThrowAsync<TemplateLifecycleContentionException>(
                () => lifecycle.ProvisionAsync(Tenant, "owner", [Template], CancellationToken.None));
        }
        finally
        {
            keys.Release();
        }

        (await purge.WaitAsync(Deadline)).ShouldBeOfType<PurgeResult.Purged>();
        (await lifecycle.ProvisionAsync(Tenant, "owner", [Template], CancellationToken.None))
            .Outcomes.ShouldBe([TemplateProvisionOutcome.Added]);
    }

    // Enough objects and contributions that, left to itself, SQL Server checks the foreign keys of the deletes by scanning.
    private static async Task<Guid> SeedLargeEhrAsync(PurgeTestDatabase database)
    {
        Guid ehrId = await database.NewEhrAsync(Tenant);
        await database.CommitAsync(
            Tenant,
            TestWrites.Contribution(
                ehrId,
                OpenEhrTestRm.At(1),
                [.. Enumerable.Range(0, 400).Select(_ => TestWrites.CreateCompositionVersion(Guid.NewGuid(), OpenEhrTestRm.At(1)))]));
        await TestSql.ExecuteAsync(
            database.Database,
            """
            INSERT INTO dbo.Contribution (TenantId, EhrId, ContributionUid, AuditJson, TimeCommitted)
            SELECT c.TenantId, c.EhrId, NEWID(), c.AuditJson, c.TimeCommitted
            FROM dbo.Contribution AS c
            CROSS JOIN GENERATE_SERIES(1, 200)
            WHERE c.TenantId = 1 AND c.EhrId = @ehrId;
            """,
            ("@ehrId", ehrId));
        return ehrId;
    }

    private static bool IsOtherTenants(string row) => row.Contains("\"TenantId\":2,", StringComparison.Ordinal);

    // The table, event and body are the literals above.
    private static async Task<IAsyncDisposable> TriggerAsync(PurgeTestDatabase database, string table, string action, string body)
    {
        await TestSql.ExecuteAsync(database.Database, $"CREATE TRIGGER dbo.PurgeProbe ON dbo.[{table}] AFTER {action} AS {body}");
        return new DroppedTrigger(database.Database);
    }

    // A cancelled command ends as SqlClient reports it, in every write of this store.
    private static async Task ShouldEndCancelledAsync(Task<PurgeResult> purge)
    {
        Exception end = await Should.ThrowAsync<Exception>(() => purge.WaitAsync(Deadline));
        if (end is not OperationCanceledException)
        {
            end.ShouldBeOfType<SqlException>().Message.ShouldContain("Operation cancelled by user.", Case.Sensitive);
        }
    }

    private static async Task WaitUntilAsync(PurgeTestDatabase database, string countSql, params (string Name, object? Value)[] parameters)
    {
        using var deadline = new CancellationTokenSource(Deadline);
        while (await TestSql.ScalarAsync<int>(database.Database, countSql, parameters) == 0)
        {
            await Task.Delay(20, deadline.Token);
        }
    }

    private sealed class DroppedTrigger(string database) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await TestSql.ExecuteAsync(database, "DROP TRIGGER dbo.PurgeProbe;");
    }

    /// <summary>Signals that the current key was asked for, and blocks the asker until released.</summary>
    private sealed class HeldKeyProvider : IPurgeKeyProvider, IDisposable
    {
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _released = new();

        public Task Asked => _asked.Task;

        public void Release() => _released.Set();

        public PurgeKey? GetCurrentKey(TenantId tenantId)
        {
            _asked.TrySetResult();
            _released.Wait(Deadline);
            return TestPurgeKeyProvider.FirstKey;
        }

        public PurgeKey? FindKey(TenantId tenantId, string keyId) => TestPurgeKeyProvider.FirstKey;

        public void Dispose() => _released.Dispose();
    }
}
