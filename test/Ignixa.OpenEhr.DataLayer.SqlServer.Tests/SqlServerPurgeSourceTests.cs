// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.PurgeTestDatabase;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>Which sources a purge erases, which receipts go with them, and the keys that make and find their digests.</summary>
[Trait("Category", "Integration")]
public sealed class SqlServerPurgeSourceTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private static readonly string[] LosslessIds = ["obs-\uD800", "obs-\uDBFF", "obs-\uFFFD"];

    [SqlServerFact]
    public async Task GivenASourceWithAnotherOwnerOfAnyKind_WhenPurged_ThenOnlyItsVersionIsErasedUntilTheLastOwnerGoes()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        (string Owner, SourceResourceKey Source)[] cases =
        [
            ("association", TestWrites.SourceVersion("obs-1").Resource),
            ("receipt", TestWrites.SourceVersion("obs-1").Resource),
            ("provenance", TestWrites.SourceVersion("obs-1").Resource),
            ("subject link", PatientSource(PatientId)),
        ];

        for (int i = 0; i < cases.Length; i++)
        {
            (string owner, SourceResourceKey source) = cases[i];
            var tenant = new TenantId(i + 1);
            var version1 = new SourceVersionKey(source, "1");
            var version2 = new SourceVersionKey(source, "2");
            PurgeTarget target = PurgeTarget.Ehr(await database.NewEhrAsync(tenant));
            await database.IngestCompositionAsync(tenant, target.EhrId, version1, associate: false);
            PurgeTarget survivor = await CreateOwnerAsync(database, tenant, owner, version2);

            PurgeTombstone first = (await database.PurgeAsync(target, tenant)).ShouldBeOfType<PurgeResult.Purged>(owner).Tombstone;

            first.SourceKeys.ShouldBeEmpty(owner);
            first.SourceVersionKeys.Count.ShouldBe(1, owner);
            (await database.Store.IsSourceTombstonedAsync(tenant, source, CancellationToken.None)).ShouldBeFalse(owner);
            (await database.Store.IsSourceVersionTombstonedAsync(tenant, version1, CancellationToken.None)).ShouldBeTrue(owner);
            (await database.Store.IsSourceVersionTombstonedAsync(tenant, version2, CancellationToken.None)).ShouldBeFalse(owner);

            PurgeTombstone last = (await database.PurgeAsync(survivor, tenant)).ShouldBeOfType<PurgeResult.Purged>(owner).Tombstone;

            // An erased source answers for each of its versions, seen or not.
            last.SourceKeys.Count.ShouldBe(1, owner);
            (await database.Store.IsSourceTombstonedAsync(tenant, source, CancellationToken.None)).ShouldBeTrue(owner);
            (await database.Store.IsSourceVersionTombstonedAsync(tenant, new(source, "99"), CancellationToken.None)).ShouldBeTrue(owner);
        }
    }

    [SqlServerFact]
    public async Task GivenACompositionFromItsEhrsOwnPatient_WhenPurged_ThenTheLinkStillOwnsThePatientUntilTheEhrGoes()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        SourceResourceKey patient = PatientSource(LaterPatientId);
        Guid composition = await database.IngestCompositionAsync(Tenant, ids.EhrId, new(patient, "1"), associate: true);

        (await database.PurgeAsync(PurgeTarget.Composition(ids.EhrId, composition)))
            .ShouldBeOfType<PurgeResult.Purged>().Tombstone.SourceKeys.ShouldBeEmpty();

        (await database.Store.IsSourceTombstonedAsync(Tenant, patient, CancellationToken.None)).ShouldBeFalse();
        (await database.PurgeAsync(PurgeTarget.Ehr(ids.EhrId))).ShouldBeOfType<PurgeResult.Purged>();
        (await database.Store.IsSourceTombstonedAsync(Tenant, patient, CancellationToken.None)).ShouldBeTrue();
    }

    [SqlServerFact]
    public async Task GivenSourceKeysThatDifferOnlyInCaseTrailingSpacesOrSurrogates_WhenPurged_ThenEachIsItsOwnSource()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        Guid target = await database.NewEhrAsync(Tenant);
        Guid survivor = await database.NewEhrAsync(Tenant);
        string[] erased = ["obs", "obs ", "obs\uD800"];
        string[] kept = ["OBS", "obs  ", "obs\uD83D\uDE00"];
        foreach (string id in erased)
        {
            await database.IngestCompositionAsync(Tenant, target, TestWrites.SourceVersion(id), associate: true);
        }

        foreach (string id in kept)
        {
            await database.IngestCompositionAsync(Tenant, survivor, TestWrites.SourceVersion(id), associate: true);
        }

        PurgeResult.Purged purged = (await database.PurgeAsync(PurgeTarget.Ehr(target))).ShouldBeOfType<PurgeResult.Purged>();

        purged.Counts.Receipts.ShouldBe(3);
        purged.Counts.Associations.ShouldBe(3);
        purged.Tombstone.SourceKeys.Count.ShouldBe(3);
        purged.Tombstone.SourceVersionKeys.Count.ShouldBe(3);
        foreach (string id in (string[])[.. erased, .. kept])
        {
            SourceVersionKey source = TestWrites.SourceVersion(id);
            bool isErased = erased.Contains(id);
            (await database.Store.IsSourceTombstonedAsync(Tenant, source.Resource, CancellationToken.None)).ShouldBe(isErased);
            (await database.Store.GetReceiptAsync(Tenant, source, CancellationToken.None) is null).ShouldBe(isErased);
        }
    }

    [SqlServerFact]
    public async Task GivenASourceVersionWithUnpairedSurrogates_WhenPurged_ThenItIsFoundByTheKeyItWasIngestedUnder()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        Guid ehrId = await database.NewEhrAsync(Tenant);
        SourceVersionKey erased = TestWrites.SourceVersion("obs\uD800", "1\uDC00");
        SourceVersionKey kept = TestWrites.SourceVersion("obs\uD800", "2\uDC00");
        Guid composition = await database.IngestCompositionAsync(Tenant, ehrId, erased, associate: false);
        await database.IngestCompositionAsync(Tenant, ehrId, kept, associate: false);

        (await database.PurgeAsync(PurgeTarget.Composition(ehrId, composition))).ShouldBeOfType<PurgeResult.Purged>();

        (await database.Store.IsSourceVersionTombstonedAsync(Tenant, erased, CancellationToken.None)).ShouldBeTrue();
        (await database.Store.IsSourceVersionTombstonedAsync(Tenant, kept, CancellationToken.None)).ShouldBeFalse();
        (await database.Store.IsSourceTombstonedAsync(Tenant, erased.Resource, CancellationToken.None)).ShouldBeFalse();
    }

    [SqlServerTheory]
    [InlineData("receipt and association")]
    [InlineData("provenance")]
    public async Task GivenSourcesThatDifferOnlyInAnUnpairedSurrogate_WhenEachIsPurged_ThenOnlyItsOwnKeyIsErased(string owner)
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        var digester = new HmacSourceKeyDigester(database.Keys);
        SourceVersionKey[] sources = [.. LosslessIds.Select(id => TestWrites.SourceVersion(id, "v\uDC00"))];
        List<PurgeTarget> targets = [];
        foreach (SourceVersionKey source in sources)
        {
            if (owner == "provenance")
            {
                targets.Add(await CreateOwnerAsync(database, Tenant, owner, source));
            }
            else
            {
                Guid ehrId = await database.NewEhrAsync(Tenant);
                targets.Add(PurgeTarget.Composition(ehrId, await database.IngestCompositionAsync(Tenant, ehrId, source, associate: true)));
            }
        }

        for (int i = 0; i < sources.Length; i++)
        {
            PurgeTombstone tombstone = (await database.PurgeAsync(targets[i])).ShouldBeOfType<PurgeResult.Purged>().Tombstone;

            tombstone.SourceKeys.ShouldBe([digester.Digest(Tenant, sources[i].Resource)]);
            for (int j = 0; j < sources.Length; j++)
            {
                string because = $"source {j} after purge {i}";
                (await database.Store.IsSourceTombstonedAsync(Tenant, sources[j].Resource, CancellationToken.None)).ShouldBe(j <= i, because);
                (await database.Store.IsSourceVersionTombstonedAsync(Tenant, sources[j], CancellationToken.None)).ShouldBe(j <= i, because);
                if (owner != "provenance")
                {
                    (await database.Store.GetReceiptAsync(Tenant, sources[j], CancellationToken.None) is null).ShouldBe(j <= i, because);
                    (await database.Store.GetAssociationAsync(Tenant, sources[j].Resource, CancellationToken.None) is null).ShouldBe(j <= i, because);
                }
            }
        }
    }

    [SqlServerFact]
    public async Task GivenOneTargetWithSourcesThatDifferOnlyInUnpairedSurrogates_WhenPurged_ThenEachHasTheDigestOfItsExactKey()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        var digester = new HmacSourceKeyDigester(database.Keys);
        Guid ehrId = await database.NewEhrAsync(Tenant);
        SourceVersionKey[] sources = [.. LosslessIds.SelectMany(id => LosslessIds.Select(version => TestWrites.SourceVersion(id, version)))];
        foreach (SourceVersionKey source in sources)
        {
            await database.IngestCompositionAsync(Tenant, ehrId, source, associate: true);
        }

        PurgeResult.Purged purged = (await database.PurgeAsync(PurgeTarget.Ehr(ehrId))).ShouldBeOfType<PurgeResult.Purged>();

        string keyId = TestPurgeKeyProvider.FirstKey.KeyId;
        purged.Counts.Receipts.ShouldBe(sources.Length);
        purged.Counts.Associations.ShouldBe(LosslessIds.Length);
        purged.Tombstone.SourceKeys.ShouldBe(
            sources.Select(source => digester.Digest(Tenant, source.Resource, keyId)).Distinct(), ignoreOrder: true);
        purged.Tombstone.SourceVersionKeys.ShouldBe(sources.Select(source => digester.Digest(Tenant, source, keyId)), ignoreOrder: true);
    }

    // A text parameter stored the surrogate as U+FFFD. What the row holds is all the evidence of its key that is left.
    [SqlServerFact]
    public async Task GivenASourceStoredBeforeKeysKeptUnpairedSurrogates_WhenPurged_ThenOnlyTheKeyItsRowsHoldIsErased()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        Guid ehrId = await database.NewEhrAsync(Tenant);
        var uid = Guid.NewGuid();
        await database.CommitAsync(Tenant, TestWrites.CreateComposition(ehrId, uid, TestRm.At(1)));
        SourceResourceKey source = TestWrites.SourceVersion("obs-\uD800").Resource;
        await StoreSeedRows.InsertAssociationAsync(
            database.Database, Tenant.Value, (source.SourceEndpoint, source.ResourceType, source.LogicalId), ehrId, uid);

        (await database.PurgeAsync(PurgeTarget.Composition(ehrId, uid)))
            .ShouldBeOfType<PurgeResult.Purged>().Tombstone.SourceKeys.Count.ShouldBe(1);

        (await database.Store.IsSourceTombstonedAsync(Tenant, TestWrites.SourceVersion("obs-\uFFFD").Resource, CancellationToken.None))
            .ShouldBeTrue();
        (await database.Store.IsSourceTombstonedAsync(Tenant, source, CancellationToken.None)).ShouldBeFalse();
    }

    [SqlServerFact]
    public async Task GivenAPendingReceipt_WhenItsSourceIsAssociatedIntoTheTarget_ThenOnlyThatTargetWaitsForItToSettle()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        Guid ehrId = await database.NewEhrAsync(Tenant);
        SourceVersionKey pending = TestWrites.SourceVersion("obs-1", "2");
        Guid associated = await database.IngestCompositionAsync(Tenant, ehrId, TestWrites.SourceVersion("obs-1", "1"), associate: true);
        Guid sibling = await database.IngestCompositionAsync(Tenant, ehrId, TestWrites.SourceVersion("obs-2", "1"), associate: true);
        await database.Store.RecordFailureAsync(Tenant, pending, "not yet", 2, CancellationToken.None);
        PurgeTarget composition = PurgeTarget.Composition(ehrId, associated);
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();

        (await database.PurgeAsync(composition, maxRows: 1)).ShouldBeOfType<PurgeResult.PendingReceipt>();
        (await database.PurgeAsync(PurgeTarget.Ehr(ehrId))).ShouldBeOfType<PurgeResult.PendingReceipt>();

        await database.ShouldHoldAsync(before);
        (await database.PurgeAsync(PurgeTarget.Composition(ehrId, sibling))).ShouldBeOfType<PurgeResult.Purged>().Counts.Receipts.ShouldBe(1);
        (await database.Store.RecordFailureAsync(Tenant, pending, "gave up", 2, CancellationToken.None)).State.ShouldBe(ReceiptState.Failed);
        (await database.PurgeAsync(composition)).ShouldBeOfType<PurgeResult.Purged>().Counts.Receipts.ShouldBe(2);
        (await database.Store.GetReceiptAsync(Tenant, pending, CancellationToken.None)).ShouldBeNull();
    }

    [SqlServerFact]
    public async Task GivenUnsettledReceiptsOfUnassociatedSources_WhenPurged_ThenOnlyThoseOfAnErasedSourceGoAndNoneBlocks()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        Guid ehrId = await database.NewEhrAsync(Tenant);
        Guid composition = await database.IngestCompositionAsync(Tenant, ehrId, TestWrites.SourceVersion("obs-1", "1"), associate: false);
        SourceVersionKey[] erased = [TestWrites.SourceVersion("obs-1", "2"), TestWrites.SourceVersion("obs-1", "3")];
        SourceVersionKey unrelated = TestWrites.SourceVersion("obs-9", "1");
        await database.Store.RecordFailureAsync(Tenant, erased[0], "not yet", 9, CancellationToken.None);
        await database.Store.RecordFailureAsync(Tenant, erased[1], "gave up", 1, CancellationToken.None);
        await database.Store.RecordFailureAsync(Tenant, unrelated, "not yet", 9, CancellationToken.None);

        PurgeResult.Purged purged = (await database.PurgeAsync(PurgeTarget.Composition(ehrId, composition)))
            .ShouldBeOfType<PurgeResult.Purged>();

        // An unsettled version was never committed, so it has no digest of its own; the source's digest covers it.
        purged.Counts.Receipts.ShouldBe(3);
        purged.Tombstone.SourceKeys.Count.ShouldBe(1);
        purged.Tombstone.SourceVersionKeys.Count.ShouldBe(1);
        (await database.Store.GetReceiptAsync(Tenant, erased[0], CancellationToken.None)).ShouldBeNull();
        (await database.Store.GetReceiptAsync(Tenant, erased[1], CancellationToken.None)).ShouldBeNull();
        (await database.Store.GetReceiptAsync(Tenant, unrelated, CancellationToken.None)).ShouldNotBeNull();
    }

    [SqlServerFact]
    public async Task GivenAStoredStatusThatCannotBeRead_WhenItsEhrIsPurged_ThenThePurgeFailsWithoutQuotingIt()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        await TestSql.ExecuteAsync(
            database.Database,
            "UPDATE dbo.ObjectVersion SET DataJson = N'{\"secret-value\":' WHERE ObjectUid = @uid AND TrunkVersion = 1;",
            ("@uid", ids.StatusUid));
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();

        InvalidOperationException failure = await Should.ThrowAsync<InvalidOperationException>(
            () => database.PurgeAsync(PurgeTarget.Ehr(ids.EhrId)));

        failure.ToString().ShouldNotContain("secret-value");
        failure.Message.ShouldStartWith("A stored EHR_STATUS cannot be read");
        await database.ShouldHoldAsync(before);

        // A composition's purge does not depend on the subject history.
        (await database.PurgeAsync(PurgeTarget.Composition(ids.EhrId, ids.CompositionUid))).ShouldBeOfType<PurgeResult.Purged>();
    }

    [SqlServerFact]
    public async Task GivenAStoredStatusWithoutItsDocument_WhenItsEhrIsPurged_ThenThePurgeFailsAndNothingIsDeleted()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        await TestSql.ExecuteAsync(
            database.Database,
            "UPDATE dbo.ObjectVersion SET DataJson = NULL WHERE ObjectUid = @uid AND TrunkVersion = 1;",
            ("@uid", ids.StatusUid));
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();

        InvalidOperationException failure = await Should.ThrowAsync<InvalidOperationException>(
            () => database.PurgeAsync(PurgeTarget.Ehr(ids.EhrId)));

        failure.Message.ShouldStartWith("A stored EHR_STATUS cannot be read");
        await database.ShouldHoldAsync(before);

        // A composition's purge does not depend on the subject history.
        (await database.PurgeAsync(PurgeTarget.Composition(ids.EhrId, ids.CompositionUid))).ShouldBeOfType<PurgeResult.Purged>();
    }

    [SqlServerFact]
    public async Task GivenNoCurrentKey_WhenPurged_ThenItFailsBeforeTheTargetIsLookedUpAndNothingChanges()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        SortedDictionary<string, IReadOnlyList<string>> before = await database.SnapshotAsync();
        database.Keys.Forget(TestPurgeKeyProvider.FirstKey.KeyId);

        await Should.ThrowAsync<PurgeKeyUnavailableException>(() => database.PurgeAsync(PurgeTarget.Ehr(ids.EhrId)));
        await Should.ThrowAsync<PurgeKeyUnavailableException>(() => database.PurgeAsync(PurgeTarget.Ehr(Guid.NewGuid())));

        await database.ShouldHoldAsync(before);

        // With no digest stored, a lookup needs no key.
        SourceVersionKey source = TestWrites.SourceVersion("obs-1");
        (await database.Store.IsSourceTombstonedAsync(Tenant, source.Resource, CancellationToken.None)).ShouldBeFalse();
        (await database.Store.IsSourceVersionTombstonedAsync(Tenant, source, CancellationToken.None)).ShouldBeFalse();
    }

    [SqlServerFact]
    public async Task GivenAKeyRotatedBetweenAndDuringPurges_WhenSourcesAreLookedUp_ThenEveryRetainedKeyIsTriedAndAMissingOneFails()
    {
        PurgeTestDatabase database = await CreateAsync(databases);
        PurgeSeed ids = await database.SeedEhrAsync(Tenant);
        Guid other = await database.NewEhrAsync(Tenant);
        SourceVersionKey later = TestWrites.SourceVersion("obs-5");
        await database.IngestCompositionAsync(Tenant, other, later, associate: true);
        database.Keys.AlternateWith(TestPurgeKeyProvider.SecondKey);

        PurgeTombstone first = (await database.PurgeAsync(PurgeTarget.Ehr(ids.EhrId))).ShouldBeOfType<PurgeResult.Purged>().Tombstone;
        PurgeTombstone second = (await database.PurgeAsync(PurgeTarget.Ehr(other))).ShouldBeOfType<PurgeResult.Purged>().Tombstone;

        // One purge asks for the current key once, however often it digests.
        first.SourceKeys.Concat(first.SourceVersionKeys).Select(digest => digest.KeyId).Distinct()
            .ShouldBe([TestPurgeKeyProvider.FirstKey.KeyId]);
        second.SourceKeys.Concat(second.SourceVersionKeys).Select(digest => digest.KeyId).Distinct()
            .ShouldBe([TestPurgeKeyProvider.SecondKey.KeyId]);
        SqlServerOpenEhrStore store = database.Store;
        (await store.IsSourceTombstonedAsync(Tenant, TestWrites.SourceVersion("obs-1").Resource, CancellationToken.None)).ShouldBeTrue();
        (await store.IsSourceTombstonedAsync(Tenant, later.Resource, CancellationToken.None)).ShouldBeTrue();

        // The second key alone would find this source, but the answer for any source needs every key.
        database.Keys.Forget(TestPurgeKeyProvider.FirstKey.KeyId);
        await Should.ThrowAsync<PurgeKeyUnavailableException>(
            () => store.IsSourceTombstonedAsync(Tenant, later.Resource, CancellationToken.None));
        await Should.ThrowAsync<PurgeKeyUnavailableException>(
            () => store.IsSourceVersionTombstonedAsync(Tenant, later, CancellationToken.None));
        (await store.IsSourceTombstonedAsync(OtherTenant, later.Resource, CancellationToken.None)).ShouldBeFalse();
        (await store.GetTombstoneAsync(Tenant, first.Target, CancellationToken.None)).ShouldBe(first);
    }

    // Gives the source an owner of the named kind only, in an EHR of its own, and returns the target that takes it.
    private static async Task<PurgeTarget> CreateOwnerAsync(
        PurgeTestDatabase database, TenantId tenantId, string owner, SourceVersionKey version)
    {
        SourceResourceKey source = version.Resource;
        if (owner == "subject link")
        {
            var linked = Guid.NewGuid();
            VersionWrite status = TestWrites.CreateEhrStatusVersion(
                Guid.NewGuid(),
                new SubjectKey(source.SourceEndpoint, source.LogicalId),
                TestRm.At(0),
                scheme: SubjectLinkIdentity.FhirPatientScheme,
                partyType: SubjectLinkIdentity.FhirPatientPartyType);
            await database.CommitAsync(
                tenantId,
                TestWrites.Contribution(linked, TestRm.At(0), [status], new NewEhrWrite(linked, TestRm.SystemId, TestRm.At(0))));
            return PurgeTarget.Ehr(linked);
        }

        Guid ehrId = await database.NewEhrAsync(tenantId);
        var uid = Guid.NewGuid();
        ContributionWrite contribution = TestWrites.CreateComposition(ehrId, uid, TestRm.At(1)) with
        {
            IngestedSource = owner == "provenance" ? source : null,
        };
        await database.CommitAsync(tenantId, contribution, owner == "receipt" ? TestWrites.Ingestion(version) : null);
        if (owner == "association")
        {
            await StoreSeedRows.InsertAssociationAsync(
                database.Database, tenantId.Value, (source.SourceEndpoint, source.ResourceType, source.LogicalId), ehrId, uid);
        }

        return PurgeTarget.Composition(ehrId, uid);
    }
}
