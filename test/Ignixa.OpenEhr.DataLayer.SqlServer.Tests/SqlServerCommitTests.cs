// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// What a SQL Server commit persists beyond the portable contract: the <c>dbo.Node</c> rows of every live composition
/// version, in the commit's own tenant, and the exact matching of version uids.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerCommitTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private static readonly TenantId Tenant = new(1);
    private static readonly TenantId OtherTenant = new(2);

    [SqlServerFact]
    public async Task GivenCompositionCreatedUpdatedAndDeleted_WhenCommitted_ThenEachLiveVersionHasNodeRowsFromItsStoredJsonAndNothingElseHasAny()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var statusUid = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();

        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, statusUid, null, TestRm.At(0)));
        await CommitAsync(store, Tenant, TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1), "first"));
        await CommitAsync(store, Tenant, TestWrites.UpdateComposition(ehrId, compositionUid, 2, TestRm.At(2), "second"));
        await CommitAsync(store, Tenant, TestWrites.DeleteComposition(ehrId, compositionUid, 3, TestRm.At(3)));

        IReadOnlyList<(Guid ObjectUid, int TrunkVersion, int Nodes, bool RootIsStoredData)> nodes = await TestSql.QueryAsync(
            database,
            """
            SELECT n.ObjectUid, n.TrunkVersion, COUNT(*),
                   MAX(CASE WHEN n.Ordinal = 0 AND n.JsonFragment = v.DataJson
                            AND DATALENGTH(n.JsonFragment) = DATALENGTH(v.DataJson) THEN 1 ELSE 0 END)
            FROM dbo.Node AS n
            JOIN dbo.ObjectVersion AS v
                ON v.TenantId = n.TenantId AND v.EhrId = n.EhrId AND v.ObjectUid = n.ObjectUid AND v.TrunkVersion = n.TrunkVersion
            WHERE n.TenantId = 1
            GROUP BY n.ObjectUid, n.TrunkVersion
            ORDER BY n.TrunkVersion;
            """,
            reader => (reader.GetGuid(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3) == 1));

        nodes.ShouldBe([(compositionUid, 1, 1, true), (compositionUid, 2, 1, true)]);
    }

    [SqlServerFact]
    public async Task GivenCoincidingEhrObjectAndContributionIdsInTwoTenants_WhenCommitted_ThenEachTenantHasOnlyItsOwnNodeRowsAndVersions()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var statusUid = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        var contributionUid = Guid.NewGuid();
        foreach ((TenantId tenant, string name) in new[] { (Tenant, "tenant one"), (OtherTenant, "tenant two") })
        {
            await CommitAsync(store, tenant, TestWrites.NewEhr(ehrId, statusUid, null, TestRm.At(0)));
            await CommitAsync(
                store,
                tenant,
                TestWrites.Contribution(
                    ehrId, TestRm.At(1), [TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(1), name)], uid: contributionUid));
        }

        await CommitAsync(store, Tenant, TestWrites.DeleteComposition(ehrId, compositionUid, 2, TestRm.At(2)));

        IReadOnlyList<(int TenantId, int TrunkVersion, string Name)> roots = await TestSql.QueryAsync(
            database,
            """
            SELECT TenantId, TrunkVersion, JSON_VALUE(JsonFragment, '$.name.value')
            FROM dbo.Node
            WHERE EhrId = @ehrId AND ObjectUid = @objectUid AND Ordinal = 0
            ORDER BY TenantId, TrunkVersion;
            """,
            reader => (reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2)),
            ("@ehrId", ehrId),
            ("@objectUid", compositionUid));
        roots.ShouldBe([(1, 1, "tenant one"), (2, 1, "tenant two")]);
        (await store.GetLatestVersionAsync(Tenant, ehrId, compositionUid, CancellationToken.None))!.Data.ShouldBeNull();
        (await store.GetLatestVersionAsync(OtherTenant, ehrId, compositionUid, CancellationToken.None))!
            .Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("tenant two");
    }

    [SqlServerFact]
    public async Task GivenExpectedPrecedingUidDifferingFromTheLatestOnlyInCase_WhenCommitted_ThenVersionConflictAndNothingIsApplied()
    {
        (_, SqlServerOpenEhrStore store) = await CreateStoreAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await CommitAsync(store, Tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)));
        await CommitAsync(store, Tenant, TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1)));
        ObjectVersionId upperCased = ObjectVersionId.Create(compositionUid.ToString("D").ToUpperInvariant(), TestRm.SystemId, 1);
        ContributionWrite update = TestWrites.Contribution(
            ehrId, TestRm.At(2), [TestWrites.UpdateCompositionVersion(compositionUid, 2, TestRm.At(2), "never", upperCased)]);

        CommitResult result = await store.CommitAsync(Tenant, update, null, CancellationToken.None);

        CommitResult.VersionConflict conflict = result.ShouldBeOfType<CommitResult.VersionConflict>();
        conflict.VersionedObjectUid.ShouldBe(compositionUid);
        conflict.LatestVersionUid.Value.ShouldBe(TestRm.VersionId(compositionUid, 1).Value);
        (await store.GetLatestVersionAsync(Tenant, ehrId, compositionUid, CancellationToken.None))!.Version.ShouldBe(1);
        (await store.ExistsAsync(Tenant, update.Uid, CancellationToken.None)).ShouldBeFalse();
    }

    private static async Task CommitAsync(SqlServerOpenEhrStore store, TenantId tenant, ContributionWrite write) =>
        (await store.CommitAsync(tenant, write, null, CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();

    private async Task<(string Database, SqlServerOpenEhrStore Store)> CreateStoreAsync()
    {
        string database = await StoreSeedRows.DeployAsync(databases);
        return (database, new SqlServerOpenEhrStore(_ => database));
    }
}
