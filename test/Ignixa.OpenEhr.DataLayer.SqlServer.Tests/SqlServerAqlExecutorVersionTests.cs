// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// VERSION and VERSIONED_OBJECT containment, their stored metadata, the version selectors, EHR metadata and the
/// composition <c>uid</c> class predicate, run against stored versions of several objects, trunks, EHRs and tenants.
/// </summary>
/// <remarks>
/// Tenant 1 holds EHR C (queryable, created first) with composition W; EHR A (queryable) with composition X at trunks 1
/// to 3, composition Y created then deleted, and composition V; and EHR B (not queryable) with composition Z. Tenant 2
/// holds an EHR with A's id and a composition with X's uid, so a query that leaks across tenants sees an extra version.
/// </remarks>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorVersionTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private static readonly TenantId Tenant1 = new(1);
    private static readonly TenantId Tenant2 = new(2);

    [SqlServerFact]
    public async Task GivenVersionsOfSeveralTrunks_WhenSelectingLatestOrDefault_ThenOnlyLatestLiveCompositionsAreReturned()
    {
        Seeded seed = await SeedAsync();

        string[] statements =
        [
            "SELECT c/name/value FROM EHR e CONTAINS VERSION v CONTAINS COMPOSITION c ORDER BY c/name/value",
            "SELECT c/name/value FROM EHR e CONTAINS VERSION v[LATEST_VERSION] CONTAINS COMPOSITION c ORDER BY c/name/value",
            "SELECT c/name/value FROM EHR e CONTAINS VERSION[LATEST_VERSION] CONTAINS COMPOSITION c ORDER BY c/name/value",
            "SELECT c/name/value FROM VERSION v CONTAINS COMPOSITION c ORDER BY c/name/value",
            "SELECT c/name/value FROM EHR e CONTAINS VERSIONED_OBJECT o CONTAINS VERSION v CONTAINS COMPOSITION c ORDER BY c/name/value",
        ];
        foreach (string statement in statements)
        {
            RowsOf(await QueryAsync(seed.Database, statement)).ShouldBe([["v1"], ["w1"], ["x3"]], statement);
        }
    }

    [SqlServerFact]
    public async Task GivenAllVersions_WhenSelectingCompositions_ThenEveryDataBearingVersionIsPairedWithItsOwnTrunk()
    {
        Seeded seed = await SeedAsync();

        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT v/uid/value, c/name/value, c/uid/value FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c ORDER BY c/name/value"))
            .ShouldBe(
            [
                [seed.Uid(seed.V, 1), "v1", seed.Uid(seed.V, 1)],
                [seed.Uid(seed.W, 1), "w1", seed.Uid(seed.W, 1)],
                [seed.Uid(seed.X, 1), "x1", seed.Uid(seed.X, 1)],
                [seed.Uid(seed.X, 2), "x2", seed.Uid(seed.X, 2)],
                [seed.Uid(seed.X, 3), "x3", seed.Uid(seed.X, 3)],
                [seed.Uid(seed.Y, 1), "y1", seed.Uid(seed.Y, 1)],
            ]);
        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT o/uid/value, v/uid/value, c/name/value FROM EHR e CONTAINS VERSIONED_OBJECT o CONTAINS VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c ORDER BY c/name/value"))
            .ShouldBe(
            [
                [Lower(seed.V), seed.Uid(seed.V, 1), "v1"],
                [Lower(seed.W), seed.Uid(seed.W, 1), "w1"],
                [Lower(seed.X), seed.Uid(seed.X, 1), "x1"],
                [Lower(seed.X), seed.Uid(seed.X, 2), "x2"],
                [Lower(seed.X), seed.Uid(seed.X, 3), "x3"],
                [Lower(seed.Y), seed.Uid(seed.Y, 1), "y1"],
            ]);
        RowsOf(await QueryAsync(seed.Database, "SELECT c/name/value FROM EHR e CONTAINS VERSION[ALL_VERSIONS] CONTAINS COMPOSITION c ORDER BY c/name/value"))
            .ShouldBe([["v1"], ["w1"], ["x1"], ["x2"], ["x3"], ["y1"]]);
    }

    [SqlServerFact]
    public async Task GivenVersionsWithoutContainment_WhenSelectingMetadata_ThenStatusVersionsAndTombstonesAreIncluded()
    {
        Seeded seed = await SeedAsync();
        var parameters = new Dictionary<string, object?> { ["a"] = seed.A };
        const string Select = "SELECT v/uid/value, v/preceding_version_uid/value, v/lifecycle_state/defining_code/code_string FROM EHR e[ehr_id/value=$a] CONTAINS VERSION v";
        const string Order = " ORDER BY v/commit_audit/time_committed/value";

        RowsOf(await QueryAsync(seed.Database, Select + "[ALL_VERSIONS]" + Order, parameters)).ShouldBe(
        [
            [seed.Uid(seed.StatusA, 1), null, OpenEhrTerms.Complete],
            [seed.Uid(seed.X, 1), null, OpenEhrTerms.Complete],
            [seed.Uid(seed.X, 2), seed.Uid(seed.X, 1), OpenEhrTerms.Complete],
            [seed.Uid(seed.X, 3), seed.Uid(seed.X, 2), OpenEhrTerms.Complete],
            [seed.Uid(seed.Y, 1), null, OpenEhrTerms.Complete],
            [seed.Uid(seed.Y, 2), seed.Uid(seed.Y, 1), OpenEhrTerms.LifecycleDeleted],
            [seed.Uid(seed.V, 1), null, OpenEhrTerms.Complete],
        ]);
        RowsOf(await QueryAsync(seed.Database, Select + Order, parameters)).ShouldBe(
        [
            [seed.Uid(seed.StatusA, 1), null, OpenEhrTerms.Complete],
            [seed.Uid(seed.X, 3), seed.Uid(seed.X, 2), OpenEhrTerms.Complete],
            [seed.Uid(seed.Y, 2), seed.Uid(seed.Y, 1), OpenEhrTerms.LifecycleDeleted],
            [seed.Uid(seed.V, 1), null, OpenEhrTerms.Complete],
        ]);
        RowsOf(await QueryAsync(seed.Database, "SELECT COUNT(*) FROM EHR e CONTAINS VERSION v[ALL_VERSIONS]")).ShouldBe([[9L]]);
        RowsOf(await QueryAsync(seed.Database, "SELECT COUNT(*) FROM VERSION v[ALL_VERSIONS]")).ShouldBe([[9L]]);
        RowsOf(await QueryAsync(seed.Database, "SELECT COUNT(*) FROM VERSIONED_OBJECT o")).ShouldBe([[6L]]);
        RowsOf(await QueryAsync(seed.Database, "SELECT COUNT(*) FROM EHR e CONTAINS VERSIONED_OBJECT o CONTAINS VERSION v[ALL_VERSIONS]")).ShouldBe([[9L]]);
    }

    [SqlServerFact]
    public async Task GivenAVersionOwnMetadataPredicate_WhenQuerying_ThenHistoricalVersionsOfThisTenantMatch()
    {
        Seeded seed = await SeedAsync();

        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT c/name/value FROM EHR e CONTAINS VERSION v[uid/value=$uid] CONTAINS COMPOSITION c",
                new() { ["uid"] = seed.Uid(seed.X, 1) }))
            .ShouldBe([["x1"]]);
        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT c/name/value FROM VERSION v[commit_audit/time_committed/value <= $t] CONTAINS COMPOSITION c ORDER BY c/name/value",
                new() { ["t"] = TestRm.At(2) }))
            .ShouldBe([["x1"], ["x2"]]);
        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT c/name/value FROM EHR e CONTAINS VERSION v[preceding_version_uid/value=$p and lifecycle_state/defining_code/code_string='532'] CONTAINS COMPOSITION c",
                new() { ["p"] = seed.Uid(seed.X, 1) }))
            .ShouldBe([["x2"]]);
        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT v/uid/value FROM EHR e CONTAINS VERSION v[commit_audit/change_type/defining_code/code_string='523']"))
            .ShouldBe([[seed.Uid(seed.Y, 2)]]);
        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT v/contribution/id/value, v/commit_audit/committer/name FROM EHR e CONTAINS VERSION v[commit_audit/committer/name=$who]",
                new() { ["who"] = "alice" }))
            .ShouldBe([[Lower(seed.ContributionX1), "alice"]]);
        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT v/uid/value FROM EHR e CONTAINS VERSION v[contribution/id/value=$c]",
                new() { ["c"] = seed.ContributionX1 }))
            .ShouldBe([[seed.Uid(seed.X, 1)]]);
    }

    [SqlServerFact]
    public async Task GivenVersionedObjectMetadata_WhenQuerying_ThenStoredUidOwnerAndCreationTimeAreReturnedForThisTenant()
    {
        Seeded seed = await SeedAsync();

        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT o/uid/value, o/owner_id/id/value, o/time_created/value, v/uid/value FROM EHR e CONTAINS VERSIONED_OBJECT o[uid/value=$x] CONTAINS VERSION v[ALL_VERSIONS] ORDER BY v/uid/value",
                new() { ["x"] = seed.X }))
            .ShouldBe(
            [
                [Lower(seed.X), Lower(seed.A), Utc(TestRm.At(1)), seed.Uid(seed.X, 1)],
                [Lower(seed.X), Lower(seed.A), Utc(TestRm.At(1)), seed.Uid(seed.X, 2)],
                [Lower(seed.X), Lower(seed.A), Utc(TestRm.At(1)), seed.Uid(seed.X, 3)],
            ]);
        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT o/uid/value FROM VERSIONED_OBJECT o[time_created/value >= $t] ORDER BY o/time_created/value",
                new() { ["t"] = TestRm.At(5) }))
            .ShouldBe([[Lower(seed.V)], [Lower(seed.W)]]);
    }

    [SqlServerFact]
    public async Task GivenEhrMetadata_WhenSelectingFilteringAndOrdering_ThenStoredValuesOfQueryableEhrsAreUsed()
    {
        Seeded seed = await SeedAsync();

        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT TOP 5 e/ehr_id/value, e/time_created/value, e/system_id/value FROM EHR e CONTAINS COMPOSITION c["
                + TestRm.CompositionArchetypeId + "] ORDER BY e/time_created ASC"))
            .ShouldBe(
            [
                [Lower(seed.C), Utc(TestRm.At(-10)), TestRm.SystemId],
                [Lower(seed.A), Utc(TestRm.At(0)), TestRm.SystemId],
                [Lower(seed.A), Utc(TestRm.At(0)), TestRm.SystemId],
            ]);
        RowsOf(await QueryAsync(seed.Database, "SELECT e/ehr_id/value FROM EHR e ORDER BY e/time_created/value DESC"))
            .ShouldBe([[Lower(seed.A)], [Lower(seed.C)]]);
        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT e/ehr_id/value FROM EHR e WHERE e/time_created/value >= $t AND e/system_id/value = $s",
                new() { ["t"] = TestRm.At(0), ["s"] = TestRm.SystemId }))
            .ShouldBe([[Lower(seed.A)]]);
        RowsOf(await QueryAsync(seed.Database, "SELECT MIN(e/time_created/value) FROM EHR e")).ShouldBe([[Utc(TestRm.At(-10))]]);
    }

    [SqlServerFact]
    public async Task GivenACompositionUidClassPredicate_WhenQuerying_ThenItMatchesTheSelectedVersionOnly()
    {
        Seeded seed = await SeedAsync();

        async Task<IReadOnlyList<IReadOnlyList<object?>>> NamesAsync(string statement, string uid) =>
            RowsOf(await QueryAsync(seed.Database, statement, new() { ["uid"] = uid }));

        (await NamesAsync("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c[uid/value=$uid]", seed.Uid(seed.X, 3))).ShouldBe([["x3"]]);
        (await NamesAsync("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c[uid/value=$uid]", seed.Uid(seed.X, 2))).ShouldBeEmpty();
        (await NamesAsync("SELECT c/name/value FROM COMPOSITION c[uid/value!=$uid] ORDER BY c/name/value", seed.Uid(seed.X, 3))).ShouldBe([["v1"], ["w1"]]);
        (await NamesAsync("SELECT c/name/value FROM EHR e CONTAINS VERSION[ALL_VERSIONS] CONTAINS COMPOSITION c[uid/value=$uid]", seed.Uid(seed.X, 2))).ShouldBe([["x2"]]);
        (await NamesAsync("SELECT c/name/value FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c[uid/value=$uid]", seed.Uid(seed.X, 1))).ShouldBe([["x1"]]);
        (await NamesAsync("SELECT c/name/value FROM EHR e CONTAINS COMPOSITION c[uid/value=$uid]", seed.Uid(seed.Z, 1))).ShouldBeEmpty();
        (await NamesAsync("SELECT e/ehr_id/value FROM EHR e CONTAINS COMPOSITION[uid/value=$uid]", seed.Uid(seed.W, 1))).ShouldBe([[Lower(seed.C)]]);
    }

    [SqlServerFact]
    public async Task GivenAnonymousAndOrVersionConstraints_WhenQuerying_ThenEachEhrIsTestedForAWitness()
    {
        Seeded seed = await SeedAsync();
        const string Deleted = "VERSION[commit_audit/change_type/defining_code/code_string='523']";

        RowsOf(await QueryAsync(seed.Database, "SELECT e/ehr_id/value FROM EHR e CONTAINS " + Deleted)).ShouldBe([[Lower(seed.A)]]);
        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT e/ehr_id/value FROM EHR e CONTAINS (VERSION v[commit_audit/change_type/defining_code/code_string='523'] OR COMPOSITION c[uid/value=$w]) ORDER BY e/time_created",
                new() { ["w"] = seed.Uid(seed.W, 1) }))
            .ShouldBe([[Lower(seed.C)], [Lower(seed.A)]]);
        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT e/ehr_id/value FROM EHR e CONTAINS (" + Deleted + " AND VERSION[ALL_VERSIONS] CONTAINS COMPOSITION[uid/value=$x1])",
                new() { ["x1"] = seed.Uid(seed.X, 1) }))
            .ShouldBe([[Lower(seed.A)]]);
        RowsOf(await QueryAsync(
                seed.Database,
                "SELECT e/ehr_id/value FROM EHR e CONTAINS VERSION[LATEST_VERSION] CONTAINS COMPOSITION[uid/value=$x1]",
                new() { ["x1"] = seed.Uid(seed.X, 1) }))
            .ShouldBeEmpty();
    }

    /// <summary>
    /// Paging is stable by row identity: a version is identified by its object and trunk, so pages concatenate to the
    /// full result whether or not a contained node also identifies the row.
    /// </summary>
    [SqlServerTheory]
    [InlineData("SELECT v/uid/value, c/name/value FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c", 6)]
    [InlineData("SELECT v/uid/value FROM EHR e CONTAINS VERSION v[ALL_VERSIONS]", 9)]
    public async Task GivenAllVersionRows_WhenPaging_ThenPagesConcatenateToTheFullStableResult(string statement, int expected)
    {
        Seeded seed = await SeedAsync();

        IReadOnlyList<IReadOnlyList<object?>> all = RowsOf(await QueryAsync(seed.Database, statement));
        var paged = new List<IReadOnlyList<object?>>();
        for (int offset = 0; offset <= expected; offset += 2)
        {
            paged.AddRange(RowsOf(await QueryAsync(seed.Database, statement + " LIMIT 2 OFFSET " + offset.ToString(CultureInfo.InvariantCulture))));
        }

        all.Count.ShouldBe(expected);
        paged.ShouldBe(all);
    }

    private static string Lower(Guid value) => value.ToString("D", CultureInfo.InvariantCulture);

    private static string Utc(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'+00:00'", CultureInfo.InvariantCulture);

    private async Task<Seeded> SeedAsync()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        var seed = new Seeded(database);

        await NewEhrAsync(store, Tenant1, seed.C, seed.StatusC, TestRm.At(-10), isQueryable: true);
        await CommitAsync(store, Tenant1, seed.C, seed.W, 1, "w1", TestRm.At(30));

        await NewEhrAsync(store, Tenant1, seed.A, seed.StatusA, TestRm.At(0), isQueryable: true);
        await CommitAsync(store, Tenant1, seed.A, seed.X, 1, "x1", TestRm.At(1), committer: "alice", contribution: seed.ContributionX1);
        await CommitAsync(store, Tenant1, seed.A, seed.X, 2, "x2", TestRm.At(2));
        await CommitAsync(store, Tenant1, seed.A, seed.X, 3, "x3", TestRm.At(3));
        await CommitAsync(store, Tenant1, seed.A, seed.Y, 1, "y1", TestRm.At(4));
        await store.CommitAsync(
            Tenant1,
            TestWrites.Contribution(seed.A, TestRm.At(5), [TestWrites.DeleteCompositionVersion(seed.Y, 2, TestRm.At(5))]),
            null,
            CancellationToken.None);
        await CommitAsync(store, Tenant1, seed.A, seed.V, 1, "v1", TestRm.At(6));

        await NewEhrAsync(store, Tenant1, seed.B, Guid.NewGuid(), TestRm.At(20), isQueryable: false);
        await CommitAsync(store, Tenant1, seed.B, seed.Z, 1, "z1", TestRm.At(21));

        await NewEhrAsync(store, Tenant2, seed.A, Guid.NewGuid(), TestRm.At(40), isQueryable: true);
        await CommitAsync(store, Tenant2, seed.A, seed.X, 1, "t2-x1", TestRm.At(41), committer: "alice");
        return seed;
    }

    private static Task NewEhrAsync(SqlServerOpenEhrStore store, TenantId tenant, Guid ehrId, Guid statusUid, DateTimeOffset time, bool isQueryable)
    {
        ObjectVersionId uid = TestRm.VersionId(statusUid, 1);
        EhrStatus status = TestRm.EhrStatus();
        status.IsQueryable = isQueryable;
        status.Uid = uid;
        var version = new VersionWrite(
            VersionedObjectKind.EhrStatus, statusUid, VersionOperation.Create, uid, null, TestRm.Audit(time), OpenEhrTerms.Complete, time, status);
        return store.CommitAsync(
            tenant, TestWrites.Contribution(ehrId, time, [version], new NewEhrWrite(ehrId, TestRm.SystemId, time)), null, CancellationToken.None);
    }

    private static Task CommitAsync(
        SqlServerOpenEhrStore store,
        TenantId tenant,
        Guid ehrId,
        Guid compositionUid,
        int trunk,
        string name,
        DateTimeOffset time,
        string committer = "Test committer",
        Guid? contribution = null)
    {
        ObjectVersionId uid = TestRm.VersionId(compositionUid, trunk);
        Composition composition = Composition(name);
        composition.Uid = uid;
        AuditDetails audit = trunk == 1
            ? TestRm.Audit(time, OpenEhrTerms.Creation, OpenEhrTerms.CreationRubric, committer)
            : TestRm.Audit(time, OpenEhrTerms.Modification, OpenEhrTerms.ModificationRubric, committer);
        var version = new VersionWrite(
            VersionedObjectKind.Composition,
            compositionUid,
            trunk == 1 ? VersionOperation.Create : VersionOperation.Update,
            uid,
            trunk == 1 ? null : TestRm.VersionId(compositionUid, trunk - 1),
            audit,
            OpenEhrTerms.Complete,
            time,
            composition);
        return store.CommitAsync(tenant, TestWrites.Contribution(ehrId, time, [version], uid: contribution), null, CancellationToken.None);
    }

    private sealed record Seeded(string Database)
    {
        public Guid A { get; } = Guid.NewGuid();

        public Guid B { get; } = Guid.NewGuid();

        public Guid C { get; } = Guid.NewGuid();

        public Guid StatusA { get; } = Guid.NewGuid();

        public Guid StatusC { get; } = Guid.NewGuid();

        public Guid X { get; } = Guid.NewGuid();

        public Guid Y { get; } = Guid.NewGuid();

        public Guid V { get; } = Guid.NewGuid();

        public Guid W { get; } = Guid.NewGuid();

        public Guid Z { get; } = Guid.NewGuid();

        public Guid ContributionX1 { get; } = Guid.NewGuid();

        public string Uid(Guid objectUid, int trunk) => TestRm.VersionId(objectUid, trunk).Value!;
    }
}
