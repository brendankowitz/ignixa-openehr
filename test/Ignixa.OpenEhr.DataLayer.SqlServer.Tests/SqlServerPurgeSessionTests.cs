// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Microsoft.Data.SqlClient;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.PurgeSessionProbe;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.PurgeTestDatabase;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A purge stages its plan in temporary tables of its SQL session. Connections are pooled, so a table the purge leaves
/// would outlive it, in a session another operation of the host reuses, until that reuse resets the session. Each test
/// looks into the session the purge used as the store closes its connection, before anything can reset it.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerPurgeSessionTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    [SqlServerFact]
    public async Task GivenAPurgeThatEndsInAnyResult_WhenItsSessionIsInspectedBeforeItIsPooled_ThenItHoldsNoTableOfThePlan()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        using var probe = PurgeSessionProbe.Start(database.Database);
        SqlServerOpenEhrStore store = database.CreateStore(database.Keys, probe.ConnectionStringOf);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        Guid pendingEhr = await database.NewEhrAsync(Tenant);
        Guid pendingComposition = await database.IngestCompositionAsync(
            Tenant, pendingEhr, TestWrites.SourceVersion("obs-5", "1"), associate: true);
        await database.Store.RecordFailureAsync(Tenant, TestWrites.SourceVersion("obs-5", "2"), "not yet", 2, CancellationToken.None);
        (string Case, PurgeTarget Target, int MaxRows, Type Expected)[] cases =
        [
            ("an EHR that does not exist", PurgeTarget.Ehr(Guid.NewGuid()), int.MaxValue, typeof(PurgeResult.EhrNotFound)),
            ("a composition that does not exist", PurgeTarget.Composition(ids.EhrId, Guid.NewGuid()), int.MaxValue, typeof(PurgeResult.CompositionNotFound)),
            ("more rows than allowed", PurgeTarget.Ehr(ids.EhrId), 1, typeof(PurgeResult.LimitExceeded)),
            ("a pending receipt", PurgeTarget.Composition(pendingEhr, pendingComposition), int.MaxValue, typeof(PurgeResult.PendingReceipt)),
            ("a composition", PurgeTarget.Composition(ids.EhrId, ids.CompositionUid), int.MaxValue, typeof(PurgeResult.Purged)),
            ("an EHR", PurgeTarget.Ehr(ids.EhrId), int.MaxValue, typeof(PurgeResult.Purged)),
            ("an EHR again", PurgeTarget.Ehr(ids.EhrId), int.MaxValue, typeof(PurgeResult.AlreadyPurged)),
        ];

        foreach ((string label, PurgeTarget target, int maxRows, Type expected) in cases)
        {
            PurgeResult? result = null;
            SessionAtClose session = await probe.ObserveAsync(
                async () => result = await store.PurgeAsync(Tenant, target, Audit, maxRows, CancellationToken.None));

            result.ShouldBeOfType(expected, label);
            session.SessionId.ShouldBe(session.ServerProcessId, label);
            session.PlanTables.ShouldBeEmpty(label);
        }
    }

    [SqlServerFact]
    public async Task GivenAPurgeThatFails_WhenItsSessionIsInspectedBeforeItIsPooled_ThenItHoldsNoTableOfThePlanAndTheFailureIsTheOriginal()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        using var probe = PurgeSessionProbe.Start(database.Database);
        SqlServerOpenEhrStore store = database.CreateStore(database.Keys, probe.ConnectionStringOf);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        PurgeTarget target = PurgeTarget.Ehr(ids.EhrId);
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();

        await using (await database.TriggerAsync("Ehr", "DELETE", "THROW 50001, N'Injected fault.', 1;"))
        {
            (Exception failure, SessionAtClose session) = await FailAsync(probe, store, target, CancellationToken.None);
            failure.ShouldBeOfType<SqlException>().Number.ShouldBe(50001);
            session.PlanTables.ShouldBeEmpty("a fault in a table the purge writes");
        }

        await using (await database.TriggerAsync(
            "ObjectVersion", "DELETE", "UPDATE dbo.TemplateAuthorityLease SET Generation = Generation + 1;"))
        {
            (Exception failure, SessionAtClose session) = await FailAsync(probe, store, target, CancellationToken.None);
            failure.ShouldBeOfType<InvalidOperationException>().Message
                .ShouldStartWith("The purge did not change exactly the rows it planned", Case.Sensitive);
            session.PlanTables.ShouldBeEmpty("a statement that changes more rows than planned");
        }

        await database.ShouldHoldAsync(before);
    }

    [SqlServerFact]
    public async Task GivenAPurgeCancelledAfterItsPlanIsStaged_WhenItsSessionIsInspectedBeforeItIsPooled_ThenItHoldsNoTableOfThePlan()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        using var probe = PurgeSessionProbe.Start(database.Database);
        using var cancellation = new CancellationTokenSource();
        SqlServerOpenEhrStore store = database.CreateStore(new CancelOnDigestKeys(cancellation), probe.ConnectionStringOf);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();

        (Exception end, SessionAtClose session) = await FailAsync(probe, store, PurgeTarget.Ehr(ids.EhrId), cancellation.Token);
        if (end is not OperationCanceledException)
        {
            end.ShouldBeOfType<SqlException>().Message.ShouldContain("Operation cancelled by user.", Case.Sensitive);
        }

        session.PlanTables.ShouldBeEmpty();
        await database.ShouldHoldAsync(before);
    }

    [SqlServerFact]
    public async Task GivenAStoredStatusThatCannotBeRead_WhenItsEhrIsPurgedAndTheSessionInspected_ThenItHoldsNoTableOfThePlan()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        using var probe = PurgeSessionProbe.Start(database.Database);
        SqlServerOpenEhrStore store = database.CreateStore(database.Keys, probe.ConnectionStringOf);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        await TestSql.ExecuteAsync(
            database.Database,
            "UPDATE dbo.ObjectVersion SET DataJson = N'{\"broken\":' WHERE ObjectUid = @uid AND TrunkVersion = 1;",
            ("@uid", ids.StatusUid));

        (Exception failure, SessionAtClose session) = await FailAsync(probe, store, PurgeTarget.Ehr(ids.EhrId), CancellationToken.None);
        failure.ShouldBeOfType<InvalidOperationException>().Message.ShouldStartWith("A stored EHR_STATUS cannot be read");
        session.PlanTables.ShouldBeEmpty();
    }

    // The failure the purge ends with, and the session it ran in when its connection closed.
    private static async Task<(Exception Failure, SessionAtClose Session)> FailAsync(
        PurgeSessionProbe probe, SqlServerOpenEhrStore store, PurgeTarget target, CancellationToken cancellationToken)
    {
        Exception? failure = null;
        SessionAtClose session = await probe.ObserveAsync(async () =>
            failure = await Should.ThrowAsync<Exception>(
                () => store.PurgeAsync(Tenant, target, Audit, int.MaxValue, cancellationToken)));
        return (failure!, session);
    }

    // Cancels the purge when it first digests a source, which it does only after staging its plan.
    private sealed class CancelOnDigestKeys(CancellationTokenSource cancellation) : IPurgeKeyProvider
    {
        public PurgeKey? GetCurrentKey(TenantId tenantId) => TestPurgeKeyProvider.FirstKey;

        public PurgeKey? FindKey(TenantId tenantId, string keyId)
        {
            cancellation.Cancel();
            return TestPurgeKeyProvider.FirstKey;
        }
    }
}
