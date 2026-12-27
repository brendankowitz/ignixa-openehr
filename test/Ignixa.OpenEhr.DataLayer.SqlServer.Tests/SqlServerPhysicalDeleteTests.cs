// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.PurgeTestDatabase;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>What a purge removes and keeps, its outcomes and its bound, checked against every row of the database.</summary>
[Trait("Category", "Integration")]
public sealed class SqlServerPhysicalDeleteTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private static readonly string[] AuditTables = ["PurgeDigest", "PurgeTombstone", "PurgedObject"];

    private static readonly PurgeCounts CompositionCounts = new(
        Versions: 3, VersionedObjects: 1, ContributionsRemoved: 2, ContributionsTrimmed: 1, ItemTags: 3, Receipts: 2, Associations: 1,
        Ehrs: 0, DirectoryLinks: 0, SubjectLinks: 0);

    private static readonly PurgeCounts EhrCounts = new(
        Versions: 8, VersionedObjects: 5, ContributionsRemoved: 6, ContributionsTrimmed: 0, ItemTags: 4, Receipts: 2, Associations: 1,
        Ehrs: 1, DirectoryLinks: 1, SubjectLinks: 1);

    [SqlServerFact]
    public async Task GivenACompositionWithEveryKindOfRow_WhenPurged_ThenExactlyItsRowsGoAndEveryOtherRowStaysAsItWas()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        await database.SeedSurvivorsAsync(ids);
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();
        PurgeTarget target = PurgeTarget.Composition(ids.EhrId, ids.CompositionUid);

        PurgeResult.Purged purged = (await database.PurgeAsync(target)).ShouldBeOfType<PurgeResult.Purged>();

        purged.Counts.ShouldBe(CompositionCounts);
        await ShouldHaveLostAsync(
            database,
            before,
            [
                "CompositionTemplateReference", "Contribution", "ContributionSource", "IngestionAssociation", "IngestionReceipt",
                "ItemTag", "Node", "NumericFact", "ObjectVersion", "VersionedObject",
            ],
            (table, row) => Names(row, ids.CompositionUid)
                || Names(row, ids.UpdateContributionUid)
                || Names(row, ids.DeleteContributionUid)
                || (table == "ContributionSource" && Names(row, ids.SharedContributionUid)));
        (await ReservedAsync(database)).ShouldBe([$"{ids.CompositionUid} 1 {ids.EhrId}"]);

        // The trimmed contribution keeps its other versions in their order.
        (await database.Store.GetAsync(Tenant, ids.EhrId, ids.SharedContributionUid, CancellationToken.None))
            .ShouldNotBeNull().Versions.Select(version => version.Uid.Value)
            .ShouldBe([TestRm.VersionId(ids.BeforeUid, 1).Value, TestRm.VersionId(ids.AfterUid, 1).Value]);

        await ShouldHaveErasedAsync(database, purged.Tombstone, ["obs-1", "obs-7"], []);
    }

    [SqlServerFact]
    public async Task GivenAnEhrWithEveryKindOfRow_WhenPurged_ThenExactlyItsRowsGoAndEveryOtherRowStaysAsItWas()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        await database.SeedSurvivorsAsync(ids);
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();

        PurgeResult.Purged purged = (await database.PurgeAsync(PurgeTarget.Ehr(ids.EhrId))).ShouldBeOfType<PurgeResult.Purged>();

        purged.Counts.ShouldBe(EhrCounts);
        await ShouldHaveLostAsync(
            database,
            before,
            [
                "CompositionTemplateReference", "Contribution", "ContributionSource", "Ehr", "IngestionAssociation", "IngestionReceipt",
                "ItemTag", "Node", "NumericFact", "ObjectVersion", "SubjectLink", "VersionedObject",
            ],
            (_, row) => Names(row, ids.EhrId) || Names(row, ids.UpdateContributionUid));
        (await ReservedAsync(database)).ShouldBe(
            [
                $"{ids.StatusUid} 2 {ids.EhrId}",
                $"{ids.DirectoryUid} 3 {ids.EhrId}",
                $"{ids.BeforeUid} 1 {ids.EhrId}",
                $"{ids.CompositionUid} 1 {ids.EhrId}",
                $"{ids.AfterUid} 1 {ids.EhrId}",
            ],
            ignoreOrder: true);

        // The current and the former Patient, though only the current one is linked.
        await ShouldHaveErasedAsync(database, purged.Tombstone, ["obs-1", "obs-7"], [PatientId, LaterPatientId]);
    }

    [SqlServerFact]
    public async Task GivenAPurgeOverItsBound_WhenRun_ThenTheFullClosureIsCountedAndNothingChangesUntilTheBoundAdmitsIt()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();
        PurgeTarget composition = PurgeTarget.Composition(ids.EhrId, ids.CompositionUid);
        PurgeTarget ehr = PurgeTarget.Ehr(ids.EhrId);
        CompositionCounts.Rows.ShouldBe(13);
        EhrCounts.Rows.ShouldBe(29);

        (await database.PurgeAsync(composition, maxRows: 12)).ShouldBe(new PurgeResult.LimitExceeded(CompositionCounts));
        (await database.PurgeAsync(ehr, maxRows: 28)).ShouldBe(new PurgeResult.LimitExceeded(EhrCounts));

        await database.ShouldHoldAsync(before);
        (await database.PurgeAsync(composition, maxRows: 13)).ShouldBeOfType<PurgeResult.Purged>().Counts.ShouldBe(CompositionCounts);
    }

    [SqlServerFact]
    public async Task GivenATargetThatIsMissingOrOfAnotherKind_WhenPurged_ThenItIsNotFoundAndNothingChanges()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        Guid otherEhr = await database.NewEhrAsync(Tenant);
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();

        (await database.PurgeAsync(PurgeTarget.Ehr(Guid.NewGuid()))).ShouldBeOfType<PurgeResult.EhrNotFound>();
        (await database.PurgeAsync(PurgeTarget.Composition(Guid.NewGuid(), ids.CompositionUid))).ShouldBeOfType<PurgeResult.EhrNotFound>();
        (await database.PurgeAsync(PurgeTarget.Ehr(ids.EhrId), OtherTenant)).ShouldBeOfType<PurgeResult.EhrNotFound>();
        PurgeTarget[] notCompositions =
        [
            PurgeTarget.Composition(ids.EhrId, Guid.NewGuid()),
            PurgeTarget.Composition(ids.EhrId, ids.StatusUid),
            PurgeTarget.Composition(ids.EhrId, ids.DirectoryUid),
            PurgeTarget.Composition(otherEhr, ids.CompositionUid),
        ];
        foreach (PurgeTarget target in notCompositions)
        {
            (await database.PurgeAsync(target)).ShouldBeOfType<PurgeResult.CompositionNotFound>(target.ToString());
        }

        await database.ShouldHoldAsync(before);
    }

    [SqlServerFact]
    public async Task GivenPurgedTargets_WhenPurgedAgain_ThenEachKeepsTheTombstoneThatCoversIt()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        PurgeTarget composition = PurgeTarget.Composition(ids.EhrId, ids.CompositionUid);
        PurgeTarget sibling = PurgeTarget.Composition(ids.EhrId, ids.AfterUid);
        PurgeTarget ehr = PurgeTarget.Ehr(ids.EhrId);
        (await database.Store.GetTombstoneAsync(Tenant, composition, CancellationToken.None)).ShouldBeNull();

        PurgeTombstone own = (await database.PurgeAsync(composition)).ShouldBeOfType<PurgeResult.Purged>().Tombstone;

        own.TenantId.ShouldBe(Tenant);
        own.Target.ShouldBe(composition);
        own.Audit.ShouldBe(Audit);
        own.DeletedAt.ShouldBe(DeletedAt);
        (await database.PurgeAsync(composition)).ShouldBe(new PurgeResult.AlreadyPurged(own));
        (await database.Store.GetTombstoneAsync(Tenant, ehr, CancellationToken.None)).ShouldBeNull();

        // The EHR gets its own tombstone, which covers the compositions its purge removes and no object of another kind.
        PurgeTombstone all = (await database.PurgeAsync(ehr)).ShouldBeOfType<PurgeResult.Purged>().Tombstone;

        SortedDictionary<string, IReadOnlyList<string>> after = await database.SnapshotAsync();
        all.Target.ShouldBe(ehr);
        (await database.PurgeAsync(ehr)).ShouldBe(new PurgeResult.AlreadyPurged(all));
        (await database.PurgeAsync(sibling)).ShouldBe(new PurgeResult.AlreadyPurged(all));
        (await database.PurgeAsync(composition)).ShouldBe(new PurgeResult.AlreadyPurged(own));
        (await database.Store.GetTombstoneAsync(Tenant, composition, CancellationToken.None)).ShouldBe(own);
        (await database.Store.GetTombstoneAsync(Tenant, sibling, CancellationToken.None)).ShouldBe(all);
        (await database.Store.GetTombstoneAsync(OtherTenant, ehr, CancellationToken.None)).ShouldBeNull();
        foreach (Guid uid in (Guid[])[ids.StatusUid, ids.DirectoryUid, Guid.NewGuid()])
        {
            PurgeTarget other = PurgeTarget.Composition(ids.EhrId, uid);
            (await database.PurgeAsync(other)).ShouldBeOfType<PurgeResult.EhrNotFound>();
            (await database.Store.GetTombstoneAsync(Tenant, other, CancellationToken.None)).ShouldBeNull();
        }

        await database.ShouldHoldAsync(after);
    }

    // Every row the predicate names, and only those, is gone; the tables it names rows of are listed, so that none is
    // vacuous. The audit tables are checked by the caller.
    private static async Task ShouldHaveLostAsync(
        PurgeTestDatabase database,
        SortedDictionary<string, IReadOnlyList<string>> before,
        string[] tables,
        Func<string, string, bool> isTarget)
    {
        SortedDictionary<string, IReadOnlyList<string>> after = await database.SnapshotAsync();
        List<string> changed = [];
        foreach ((string table, IReadOnlyList<string> rows) in before.Where(entry => !AuditTables.Contains(entry.Key)))
        {
            List<string> kept =
            [
                .. rows.Where(row => !row.Contains("\"TenantId\":1,", StringComparison.Ordinal)
                    || !(isTarget(table, row) || row.Contains("\"LogicalId\":\"obs-1\"", StringComparison.Ordinal))),
            ];
            after[table].ShouldBe(kept, table);
            if (kept.Count < rows.Count)
            {
                changed.Add(table);
                kept.ShouldNotBeEmpty($"{table} has no survivor to keep");
            }
        }

        changed.ShouldBe(tables);
        string audit = string.Concat(AuditTables.SelectMany(table => after[table]));
        foreach (string raw in (string[])["obs-", "patient-", "fhir.example"])
        {
            audit.ShouldNotContain(raw, Case.Insensitive);
        }
    }

    // The sources named, and only obs-1's committed version, are digested, and the stored tombstone is the one returned.
    private static async Task ShouldHaveErasedAsync(
        PurgeTestDatabase database, PurgeTombstone tombstone, string[] observations, string[] patients)
    {
        SqlServerOpenEhrStore store = database.Store;
        tombstone.SourceKeys.Count.ShouldBe(observations.Length + patients.Length);
        tombstone.SourceVersionKeys.Count.ShouldBe(1);
        (await store.GetTombstoneAsync(Tenant, tombstone.Target, CancellationToken.None)).ShouldBe(tombstone);
        foreach (string id in (string[])["obs-1", "obs-2", "obs-7", "obs-8"])
        {
            (await store.IsSourceTombstonedAsync(Tenant, TestWrites.SourceVersion(id).Resource, CancellationToken.None))
                .ShouldBe(observations.Contains(id), id);
            (await store.IsSourceTombstonedAsync(OtherTenant, TestWrites.SourceVersion(id).Resource, CancellationToken.None))
                .ShouldBeFalse(id);
        }

        foreach (string id in (string[])["patient-7", PatientId, LaterPatientId])
        {
            (await store.IsSourceTombstonedAsync(Tenant, PatientSource(id), CancellationToken.None)).ShouldBe(patients.Contains(id), id);
        }
    }

    private static Task<IReadOnlyList<string>> ReservedAsync(PurgeTestDatabase database) =>
        TestSql.QueryAsync(
            database.Database,
            "SELECT ObjectUid, Kind, EhrId FROM dbo.PurgedObject WHERE TenantId = 1;",
            reader => $"{reader.GetGuid(0)} {reader.GetByte(1)} {reader.GetGuid(2)}");

    private static bool Names(string row, Guid id) => row.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase);
}
