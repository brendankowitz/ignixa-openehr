// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Queries;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Tags;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Serialization;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of the optional <see cref="IPhysicalDelete"/> capability: the physical-delete closure of an EHR or a
/// composition, the tombstone, idempotence, reserved ids, the refusals (not found, a pending receipt, the bound), the
/// purge keys, tenant isolation, and races with the writes that could resurrect or leak purged data; and (the ingestion
/// part of this class) the store's refusal to ingest an erased FHIR source again. A DataLayer subscribes
/// (subclasses this suite) once its unit of work implements the capability, and every test then fails if it does not;
/// the store must also implement the item tag and directory capabilities, whose rows the closure removes. The store is
/// built over the suite's <see cref="TestPurgeKeyProvider"/> (<see cref="AllocateStoresAsync(IPurgeKeyProvider)"/>), which a
/// test may rotate or empty. The race cases start two operations together, released by one barrier with a swept start
/// offset, and assert the terminal state is one a serial order of the two would leave.
/// </summary>
public abstract partial class PhysicalDeleteContractTests : OpenEhrStoreContractTestBase
{
    // Each race test runs this many independent races (fresh data each).
    private const int RaceIterations = 50;

    // The growth, in SpinWait iterations, of the start offset between the two sides of successive races (see RaceAsync).
    private const int RaceOffsetStep = 400;

    private const int NoBound = int.MaxValue;
    private const string SensitiveName = "Sensitive clinical narrative";
    private const string PatientId = "patient-42";

    private static readonly PurgeAudit Audit = new("admin-7", PurgeReason.GdprErasure);
    private static readonly SubjectKey Patient = new(TestWrites.SourceEndpoint, PatientId);
    private static readonly SourceResourceKey PatientSource = new(TestWrites.SourceEndpoint, "Patient", PatientId);
    private static readonly SubjectKey OtherPatient = new(TestWrites.SourceEndpoint, "patient-43");
    private static readonly SourceResourceKey OtherPatientSource = new(TestWrites.SourceEndpoint, "Patient", "patient-43");

    private readonly TestPurgeKeyProvider _keys = new(TestPurgeKeyProvider.FirstKey);

    /// <summary>
    /// The store factory hook: as <see cref="OpenEhrStoreContractTestBase.AllocateStoresAsync()"/>, with the store's
    /// <see cref="ISourceKeyDigester"/> an <see cref="HmacSourceKeyDigester"/> over <paramref name="purgeKeys"/>.
    /// </summary>
    protected abstract Task<OpenEhrStoreSet> AllocateStoresAsync(IPurgeKeyProvider purgeKeys);

    /// <inheritdoc />
    protected sealed override Task<OpenEhrStoreSet> AllocateStoresAsync() => AllocateStoresAsync(_keys);

    [Fact]
    public async Task GivenACompositionWithHistoryTagsAndIngestion_WhenItIsPurged_ThenExactlyItsRowsAreRemovedAndTheRestStays()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        Guid target = Guid.NewGuid(), before = Guid.NewGuid(), after = Guid.NewGuid();
        ContributionWrite shared = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(1),
            [
                TestWrites.CreateCompositionVersion(before, TestRm.At(1)),
                TestWrites.CreateCompositionVersion(target, TestRm.At(1), SensitiveName),
                TestWrites.CreateCompositionVersion(after, TestRm.At(1)),
            ]);
        await CommitAsync(stores, Tenant1, shared);
        SourceVersionKey targetSource = TestWrites.SourceVersion("obs-1", "1");
        SourceVersionKey keptSource = TestWrites.SourceVersion("obs-2", "1");
        ContributionWrite update = TestWrites.UpdateComposition(ehr.EhrId, target, 2, TestRm.At(2));
        await CommitAsync(stores, Tenant1, update, TestWrites.Ingestion(targetSource, ehr.EhrId, target));
        ContributionWrite delete = TestWrites.DeleteComposition(ehr.EhrId, target, 3, TestRm.At(3));
        await CommitAsync(stores, Tenant1, delete);
        ContributionWrite keptUpdate = TestWrites.UpdateComposition(ehr.EhrId, before, 2, TestRm.At(4));
        await CommitAsync(stores, Tenant1, keptUpdate, TestWrites.Ingestion(keptSource, ehr.EhrId, before));
        SourceVersionKey failed = TestWrites.SourceVersion("obs-1", "2");
        (await stores.Ingestion.RecordFailureAsync(Tenant1, failed, "refused", 1, CancellationToken.None)).State.ShouldBe(ReceiptState.Failed);
        IItemTagStore tags = stores.ItemTags.ShouldNotBeNull();
        await ReplaceTagsAsync(tags, Tenant1, ehr.EhrId, new ItemTagTarget(VersionedObjectKind.Composition, target), "a");
        await ReplaceTagsAsync(tags, Tenant1, ehr.EhrId, new ItemTagTarget(VersionedObjectKind.Composition, target, VersionText(target, 1)), "b", "c");
        await ReplaceTagsAsync(tags, Tenant1, ehr.EhrId, new ItemTagTarget(VersionedObjectKind.Composition, before), "kept");
        ContributionRecord sharedBefore = (await stores.Contributions.GetAsync(Tenant1, ehr.EhrId, shared.Uid, CancellationToken.None)).ShouldNotBeNull();

        PurgeResult result = await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, target));

        PurgeResult.Purged purged = result.ShouldBeOfType<PurgeResult.Purged>();
        purged.Counts.ShouldBe(new PurgeCounts(
            Versions: 3, VersionedObjects: 1, ContributionsRemoved: 2, ContributionsTrimmed: 1, ItemTags: 3, Receipts: 2, Associations: 1, Ehrs: 0, DirectoryLinks: 0, SubjectLinks: 0));
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, target, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, target, CancellationToken.None)).ShouldBeEmpty();
        (await stores.VersionedObjects.GetVersionAsync(Tenant1, ehr.EhrId, TestRm.VersionId(target, 1), CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, before, CancellationToken.None)).Count.ShouldBe(2);
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, after, CancellationToken.None)).Count.ShouldBe(1);

        // The shared contribution keeps its uid, audit, time and the order of its other references.
        ContributionRecord trimmed = (await stores.Contributions.GetAsync(Tenant1, ehr.EhrId, shared.Uid, CancellationToken.None)).ShouldNotBeNull();
        trimmed.Versions.Select(version => version.Uid.Value).ShouldBe([VersionText(before, 1), VersionText(after, 1)]);
        trimmed.TimeCommitted.ShouldBe(sharedBefore.TimeCommitted);
        OpenEhrJson.Serialize(trimmed.Audit).ShouldBe(OpenEhrJson.Serialize(sharedBefore.Audit));
        (await stores.Contributions.ExistsAsync(Tenant1, update.Uid, CancellationToken.None)).ShouldBeFalse();
        (await stores.Contributions.ExistsAsync(Tenant1, delete.Uid, CancellationToken.None)).ShouldBeFalse();
        (await stores.Contributions.ExistsAsync(Tenant1, keptUpdate.Uid, CancellationToken.None)).ShouldBeTrue();

        (await tags.ListAsync(Tenant1, ehr.EhrId, new ItemTagTarget(VersionedObjectKind.Composition, target), CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.TargetNotFound>();
        ItemTagResult.TagList remaining = (await tags.ListByEhrAsync(Tenant1, ehr.EhrId, new ItemTagFilter(null, null, null), CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.TagList>();
        remaining.Records.Select(record => record.Tag.Key).ShouldBe(["kept"]);

        (await stores.Ingestion.GetReceiptAsync(Tenant1, targetSource, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, failed, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetAssociationAsync(Tenant1, targetSource.Resource, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, keptSource, CancellationToken.None)).ShouldNotBeNull();
        (await stores.Ingestion.GetAssociationAsync(Tenant1, keptSource.Resource, CancellationToken.None)).ShouldNotBeNull();
        (await stores.Ehrs.GetAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldNotBeNull();

        IPhysicalDelete purge = Purge(stores);
        (await purge.IsSourceTombstonedAsync(Tenant1, targetSource.Resource, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceTombstonedAsync(Tenant1, keptSource.Resource, CancellationToken.None)).ShouldBeFalse();
        purged.Tombstone.Target.ShouldBe(PurgeTarget.Composition(ehr.EhrId, target));
        purged.Tombstone.SourceKeys.Count.ShouldBe(1);
        (await purge.GetTombstoneAsync(Tenant1, PurgeTarget.Composition(ehr.EhrId, target), CancellationToken.None)).ShouldBe(purged.Tombstone);
    }

    [Fact]
    public async Task GivenCommittedReceiptsWithoutAnAssociation_WhenTheCompositionIsPurged_ThenEveryOneWhoseContributionHeldAPurgedVersionGoes()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        Guid target = Guid.NewGuid(), other = Guid.NewGuid();
        SourceVersionKey whole = TestWrites.SourceVersion("obs-1", "1");
        SourceVersionKey shared = TestWrites.SourceVersion("obs-2", "1");
        SourceVersionKey untouched = TestWrites.SourceVersion("obs-3", "1");
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, target, TestRm.At(1)), TestWrites.Ingestion(whole));
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.Contribution(
                ehr.EhrId,
                TestRm.At(2),
                [TestWrites.UpdateCompositionVersion(target, 2, TestRm.At(2)), TestWrites.CreateCompositionVersion(other, TestRm.At(2))]),
            TestWrites.Ingestion(shared));
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, other, 2, TestRm.At(3)), TestWrites.Ingestion(untouched));
        SourceReceipt kept = (await stores.Ingestion.GetReceiptAsync(Tenant1, untouched, CancellationToken.None)).ShouldNotBeNull();

        PurgeResult.Purged purged = (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, target)))
            .ShouldBeOfType<PurgeResult.Purged>();

        // A committed receipt is attributed by the contribution it committed: removed whole or trimmed of a purged version.
        purged.Counts.ShouldBe(new PurgeCounts(
            Versions: 2, VersionedObjects: 1, ContributionsRemoved: 1, ContributionsTrimmed: 1, ItemTags: 0, Receipts: 2, Associations: 0, Ehrs: 0, DirectoryLinks: 0, SubjectLinks: 0));
        (await stores.Ingestion.GetReceiptAsync(Tenant1, whole, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, shared, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, untouched, CancellationToken.None)).ShouldBe(kept);

        // The erased sources are tombstoned although no association named them; the untouched one is not. The shared
        // source is tombstoned although the other composition its contribution created survives: its only receipt went
        // with the trimmed contribution, so nothing owns it at purge time.
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, other, CancellationToken.None)).Count.ShouldBe(2);
        purged.Tombstone.SourceKeys.Count.ShouldBe(2);
        IPhysicalDelete purge = Purge(stores);
        (await purge.IsSourceTombstonedAsync(Tenant1, whole.Resource, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceTombstonedAsync(Tenant1, shared.Resource, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceTombstonedAsync(Tenant1, untouched.Resource, CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenASourceWhoseLaterVersionMovedItsAssociation_WhenThatVersionsCompositionIsPurged_ThenOnlyThatVersionIsTombstonedAndTheEarlierReplays()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        SourceVersionKey version1 = TestWrites.SourceVersion("obs-1", "1");
        SourceVersionKey version2 = TestWrites.SourceVersion("obs-1", "2");
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, first, TestRm.At(1)), TestWrites.Ingestion(version1, ehr.EhrId, first));
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, second, TestRm.At(2)), TestWrites.Ingestion(version2, ehr.EhrId, second));
        IPhysicalDelete purge = Purge(stores);

        PurgeTombstone tombstone = (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, second)))
            .ShouldBeOfType<PurgeResult.Purged>().Tombstone;

        // Version 1 still owns the source, so no resource digest; the erased version 2 is digested whatever survives.
        tombstone.SourceKeys.ShouldBeEmpty();
        tombstone.SourceVersionKeys.Count.ShouldBe(1);
        (await purge.IsSourceVersionTombstonedAsync(Tenant1, version2, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceVersionTombstonedAsync(Tenant1, version1, CancellationToken.None)).ShouldBeFalse();
        (await purge.IsSourceVersionTombstonedAsync(Tenant1, TestWrites.SourceVersion("obs-1", "3"), CancellationToken.None)).ShouldBeFalse();
        (await purge.IsSourceTombstonedAsync(Tenant1, version2.Resource, CancellationToken.None)).ShouldBeFalse();
        (await stores.UnitOfWork.CommitAsync(
            Tenant1,
            TestWrites.UpdateComposition(ehr.EhrId, first, 2, TestRm.At(3)),
            TestWrites.Ingestion(version1, ehr.EhrId, first),
            CancellationToken.None)).ShouldBe(new CommitResult.ReceiptAlreadyCommitted(version1));

        // Once the last owner is purged, the resource digest matches every version too.
        PurgeTombstone last = (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, first)))
            .ShouldBeOfType<PurgeResult.Purged>().Tombstone;

        last.SourceKeys.Count.ShouldBe(1);
        last.SourceVersionKeys.Count.ShouldBe(1);
        (await purge.IsSourceTombstonedAsync(Tenant1, version1.Resource, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceVersionTombstonedAsync(Tenant1, version1, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceVersionTombstonedAsync(Tenant1, TestWrites.SourceVersion("obs-1", "3"), CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceVersionTombstonedAsync(Tenant1, TestWrites.SourceVersion("obs-2", "1"), CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenASourceWhoseIdsHoldUnpairedSurrogates_WhenItsCompositionIsPurged_ThenBothDigestsAreWrittenAndMatch()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var composition = Guid.NewGuid();
        SourceVersionKey source = TestWrites.SourceVersion("obs-\ud800", "v\udc00");
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(1)), TestWrites.Ingestion(source, ehr.EhrId, composition));
        IPhysicalDelete purge = Purge(stores);

        PurgeTombstone tombstone = (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, composition)))
            .ShouldBeOfType<PurgeResult.Purged>().Tombstone;

        tombstone.SourceKeys.Count.ShouldBe(1);
        tombstone.SourceVersionKeys.Count.ShouldBe(1);
        (await purge.IsSourceTombstonedAsync(Tenant1, source.Resource, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceVersionTombstonedAsync(Tenant1, source, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceTombstonedAsync(Tenant1, TestWrites.SourceVersion("obs-\udbff").Resource, CancellationToken.None)).ShouldBeFalse();
        (await purge.IsSourceTombstonedAsync(Tenant1, TestWrites.SourceVersion("obs-\ufffd").Resource, CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenASourceWhoseCommittedReceiptSurvivesInAnotherEhr_WhenItsLaterDataIsPurged_ThenTheSourceIsNotTombstoned()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds first = await CreateEhrAsync(stores, Tenant1);
        EhrIds second = await CreateEhrAsync(stores, Tenant1, SubjectB);
        Guid firstComposition = Guid.NewGuid(), secondComposition = Guid.NewGuid();
        SourceVersionKey version1 = TestWrites.SourceVersion("obs-1", "1");
        SourceVersionKey version2 = TestWrites.SourceVersion("obs-1", "2");
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(first.EhrId, firstComposition, TestRm.At(1)), TestWrites.Ingestion(version1, first.EhrId, firstComposition));
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(second.EhrId, secondComposition, TestRm.At(2)), TestWrites.Ingestion(version2, second.EhrId, secondComposition));

        PurgeResult.Purged purged = (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(second.EhrId))).ShouldBeOfType<PurgeResult.Purged>();

        purged.Tombstone.SourceKeys.ShouldBeEmpty();
        (await Purge(stores).IsSourceTombstonedAsync(Tenant1, version1.Resource, CancellationToken.None)).ShouldBeFalse();

        // Once the first EHR, its last owner, is purged too, the source is tombstoned.
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(first.EhrId))).ShouldBeOfType<PurgeResult.Purged>().Tombstone.SourceKeys.Count.ShouldBe(1);
        (await Purge(stores).IsSourceTombstonedAsync(Tenant1, version1.Resource, CancellationToken.None)).ShouldBeTrue();
    }

    [Fact]
    public async Task GivenASourceWhoseAssociationPointsAtASurvivingComposition_WhenItsReceiptsContributionIsTrimmed_ThenTheSourceIsNotTombstoned()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        Guid target = Guid.NewGuid(), surviving = Guid.NewGuid();
        SourceVersionKey source = TestWrites.SourceVersion("obs-1", "1");
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.Contribution(
                ehr.EhrId,
                TestRm.At(1),
                [TestWrites.CreateCompositionVersion(target, TestRm.At(1)), TestWrites.CreateCompositionVersion(surviving, TestRm.At(1))]),
            TestWrites.Ingestion(source, ehr.EhrId, surviving));

        PurgeResult.Purged purged = (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, target))).ShouldBeOfType<PurgeResult.Purged>();

        purged.Counts.Receipts.ShouldBe(1);
        purged.Tombstone.SourceKeys.ShouldBeEmpty();
        (await stores.Ingestion.GetAssociationAsync(Tenant1, source.Resource, CancellationToken.None)).ShouldNotBeNull();
        (await Purge(stores).IsSourceTombstonedAsync(Tenant1, source.Resource, CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenASourceWhoseAssociationMovedToAnotherEhr_WhenThatEhrIsPurged_ThenTheFirstEhrsCommittedReceiptAndItsReplayStay()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds first = await CreateEhrAsync(stores, Tenant1);
        EhrIds second = await CreateEhrAsync(stores, Tenant1, SubjectB);
        Guid firstComposition = Guid.NewGuid(), secondComposition = Guid.NewGuid();
        SourceVersionKey version1 = TestWrites.SourceVersion("obs-1", "1");
        SourceVersionKey version2 = TestWrites.SourceVersion("obs-1", "2");
        ContributionWrite committedToFirst = TestWrites.CreateComposition(first.EhrId, firstComposition, TestRm.At(1));
        await CommitAsync(stores, Tenant1, committedToFirst, TestWrites.Ingestion(version1, first.EhrId, firstComposition));
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(second.EhrId, secondComposition, TestRm.At(2)),
            TestWrites.Ingestion(version2, second.EhrId, secondComposition));
        SourceReceipt before = (await stores.Ingestion.GetReceiptAsync(Tenant1, version1, CancellationToken.None)).ShouldNotBeNull();

        PurgeResult.Purged purged = (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(second.EhrId))).ShouldBeOfType<PurgeResult.Purged>();

        purged.Counts.Receipts.ShouldBe(1);
        purged.Counts.Associations.ShouldBe(1);
        (await stores.Ingestion.GetReceiptAsync(Tenant1, version1, CancellationToken.None)).ShouldBe(before);
        (await stores.Ingestion.GetReceiptAsync(Tenant1, version2, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.GetAsync(Tenant1, first.EhrId, committedToFirst.Uid, CancellationToken.None)).ShouldNotBeNull();

        // The first EHR's replay of version 1 still finds its committed receipt.
        (await stores.UnitOfWork.CommitAsync(
            Tenant1,
            TestWrites.UpdateComposition(first.EhrId, firstComposition, 2, TestRm.At(3)),
            TestWrites.Ingestion(version1, first.EhrId, firstComposition),
            CancellationToken.None)).ShouldBe(new CommitResult.ReceiptAlreadyCommitted(version1));
    }
    [Fact]
    public async Task GivenCompositionsNamingATemplate_WhenEachIsPurged_ThenTheTemplateStaysReferencedUntilTheLastIsGone()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        ITemplateLifecycle lifecycle = stores.TemplateLifecycle.ShouldNotBeNull();
        (await stores.Templates.AddAsync(
            Tenant1, new TemplateRecord(TestRm.TemplateId, TestRm.TemplateOptXml(), "Test", null, TestRm.At(0)), CancellationToken.None)).ShouldBeTrue();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, first);
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, first, 2, TestRm.At(2)));
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, second);
        var replacement = new TemplateRecord(TestRm.TemplateId, "<replacement/>", "Test", null, TestRm.At(9));

        (await lifecycle.ReplaceAsync(Tenant1, replacement, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Referenced>();
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, first))).ShouldBeOfType<PurgeResult.Purged>();
        (await lifecycle.ReplaceAsync(Tenant1, replacement, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Referenced>();
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, second))).ShouldBeOfType<PurgeResult.Purged>();

        (await lifecycle.ReplaceAsync(Tenant1, replacement, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();
    }

    [Fact]
    public async Task GivenAnEhrWithEverything_WhenItIsPurged_ThenEveryRowOfItIsRemovedAndTheTenantsOtherDataStays()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        IStoredQueryStore queries = stores.StoredQueries.ShouldNotBeNull();
        IItemTagStore tags = stores.ItemTags.ShouldNotBeNull();
        IFolderStore folders = stores.Folders.ShouldNotBeNull();
        var template = new TemplateRecord(TestRm.TemplateId, TestRm.TemplateOptXml(), "Test", null, TestRm.At(0));
        (await stores.Templates.AddAsync(Tenant1, template, CancellationToken.None)).ShouldBeTrue();
        var query = new StoredQueryRecord(QualifiedQueryName.Parse("org::kept"), default, "AQL", "SELECT 1", TestRm.At(0));
        (await queries.AddAsync(Tenant1, query, CancellationToken.None)).ShouldBeTrue();

        (EhrIds ehr, ContributionWrite created) = await CreatePatientEhrAsync(stores, Tenant1);
        Guid composition = Guid.NewGuid(), other = Guid.NewGuid(), folder = Guid.NewGuid();
        CommitResult.Committed first = await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, composition);
        SourceVersionKey source = TestWrites.SourceVersion("obs-1", "1");
        ContributionWrite update = TestWrites.UpdateComposition(ehr.EhrId, composition, 2, TestRm.At(2));
        await CommitAsync(stores, Tenant1, update, TestWrites.Ingestion(source, ehr.EhrId, composition, TestRm.At(5)));
        CommitResult.Committed second = await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, other, minutes: 3);
        ContributionWrite directory = TestWrites.CreateFolder(ehr.EhrId, folder, TestRm.At(4));
        await CommitAsync(stores, Tenant1, directory);
        SourceVersionKey failed = TestWrites.SourceVersion("obs-1", "2");
        await stores.Ingestion.RecordFailureAsync(Tenant1, failed, "refused", 1, CancellationToken.None);
        await ReplaceTagsAsync(tags, Tenant1, ehr.EhrId, new ItemTagTarget(VersionedObjectKind.EhrStatus, ehr.StatusUid), "status");
        await ReplaceTagsAsync(tags, Tenant1, ehr.EhrId, new ItemTagTarget(VersionedObjectKind.Composition, other, VersionText(other, 1)), "version");

        EhrIds neighbour = await CreateEhrAsync(stores, Tenant1, SubjectB);
        var neighbourComposition = Guid.NewGuid();
        SourceVersionKey neighbourSource = TestWrites.SourceVersion("obs-2", "1");
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(neighbour.EhrId, neighbourComposition, TestRm.At(1)),
            TestWrites.Ingestion(neighbourSource, neighbour.EhrId, neighbourComposition));
        await ReplaceTagsAsync(tags, Tenant1, neighbour.EhrId, new ItemTagTarget(VersionedObjectKind.Composition, neighbourComposition), "neighbour");

        PurgeResult result = await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId));

        PurgeResult.Purged purged = result.ShouldBeOfType<PurgeResult.Purged>();
        purged.Counts.ShouldBe(new PurgeCounts(
            Versions: 5, VersionedObjects: 4, ContributionsRemoved: 5, ContributionsTrimmed: 0, ItemTags: 2, Receipts: 2, Associations: 1, Ehrs: 1, DirectoryLinks: 1, SubjectLinks: 1));
        (await stores.Ehrs.GetAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, Patient, CancellationToken.None)).ShouldBeNull();
        foreach (Guid uid in (Guid[])[ehr.StatusUid, composition, other, folder])
        {
            (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, uid, CancellationToken.None)).ShouldBeNull();
            (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, uid, CancellationToken.None)).ShouldBeEmpty();
        }

        foreach (Guid contribution in (Guid[])[created.Uid, first.Contribution.Uid, update.Uid, second.Contribution.Uid, directory.Uid])
        {
            (await stores.Contributions.ExistsAsync(Tenant1, contribution, CancellationToken.None)).ShouldBeFalse();
        }

        (await folders.GetDirectoryUidAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBeNull();
        (await tags.ListByEhrAsync(Tenant1, ehr.EhrId, new ItemTagFilter(null, null, null), CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.EhrNotFound>();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, source, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, failed, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetAssociationAsync(Tenant1, source.Resource, CancellationToken.None)).ShouldBeNull();

        // Kept: the checkpoint, the template, the stored query and the other EHR with its data.
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBe(TestRm.At(5));
        (await stores.Templates.GetAsync(Tenant1, TestRm.TemplateId, CancellationToken.None)).ShouldNotBeNull();
        (await queries.GetAsync(Tenant1, query.Name, QueryVersionPattern.Any, CancellationToken.None)).ShouldNotBeNull();
        (await stores.Ehrs.GetAsync(Tenant1, neighbour.EhrId, CancellationToken.None)).ShouldNotBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectB, CancellationToken.None)).ShouldBe(neighbour.EhrId);
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, neighbour.EhrId, neighbourComposition, CancellationToken.None)).Count.ShouldBe(1);
        (await stores.Ingestion.GetReceiptAsync(Tenant1, neighbourSource, CancellationToken.None)).ShouldNotBeNull();
        (await stores.Ingestion.GetAssociationAsync(Tenant1, neighbourSource.Resource, CancellationToken.None)).ShouldNotBeNull();
        (await tags.ListAsync(Tenant1, neighbour.EhrId, new ItemTagTarget(VersionedObjectKind.Composition, neighbourComposition), CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.TagList>().Records.Count.ShouldBe(1);

        IPhysicalDelete purge = Purge(stores);
        (await purge.IsSourceTombstonedAsync(Tenant1, source.Resource, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceTombstonedAsync(Tenant1, PatientSource, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceTombstonedAsync(Tenant1, neighbourSource.Resource, CancellationToken.None)).ShouldBeFalse();
        purged.Tombstone.SourceKeys.Count.ShouldBe(2);

        // The subject link is gone both ways, so the Patient can be linked to a new EHR.
        await CommitAsync(stores, Tenant1, PatientEhr(Guid.NewGuid(), Guid.NewGuid()));
    }

    [Fact]
    public async Task GivenAnEhrWhoseDirectoryMixedContributionsCreatedChangedAndDeleted_WhenItIsPurged_ThenTheyAreAllGoneAndTheUidsStayTaken()
    {
        // The directory is written as a contribution route writes it: created together with a composition, updated together
        // with it, then logically deleted. FOLDER versions are never ingested, so the purge has no source to tombstone.
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        IFolderStore folders = stores.Folders.ShouldNotBeNull();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        Guid folder = Guid.NewGuid(), composition = Guid.NewGuid();
        ContributionWrite created = TestWrites.Contribution(
            ehr.EhrId, TestRm.At(1), [TestWrites.CreateFolderVersion(folder, TestRm.At(1)), TestWrites.CreateCompositionVersion(composition, TestRm.At(1))]);
        ContributionWrite changed = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(2),
            [TestWrites.UpdateFolderVersion(folder, 2, TestRm.At(2), "changed"), TestWrites.UpdateCompositionVersion(composition, 2, TestRm.At(2))]);
        ContributionWrite deleted = TestWrites.Contribution(ehr.EhrId, TestRm.At(3), [TestWrites.DeleteFolderVersion(folder, 3, TestRm.At(3))]);
        foreach (ContributionWrite contribution in (ContributionWrite[])[created, changed, deleted])
        {
            await CommitAsync(stores, Tenant1, contribution);
        }

        (await folders.GetDirectoryUidAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBe(folder);
        EhrIds other = await CreateEhrAsync(stores, Tenant1);

        PurgeResult result = await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId));

        PurgeResult.Purged purged = result.ShouldBeOfType<PurgeResult.Purged>();
        purged.Counts.ShouldBe(new PurgeCounts(
            Versions: 6, VersionedObjects: 3, ContributionsRemoved: 4, ContributionsTrimmed: 0, ItemTags: 0, Receipts: 0, Associations: 0, Ehrs: 1, DirectoryLinks: 1, SubjectLinks: 0));
        purged.Tombstone.SourceKeys.ShouldBeEmpty();
        (await folders.GetDirectoryUidAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBeNull();
        foreach (Guid uid in (Guid[])[folder, composition])
        {
            (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, uid, CancellationToken.None)).ShouldBeNull();
            (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, uid, CancellationToken.None)).ShouldBeEmpty();
        }

        foreach (ContributionWrite contribution in (ContributionWrite[])[created, changed, deleted])
        {
            (await stores.Contributions.ExistsAsync(Tenant1, contribution.Uid, CancellationToken.None)).ShouldBeFalse();
        }

        // The purged directory's uid stays taken: another EHR cannot create its directory, nor a composition, with it.
        (await stores.UnitOfWork.CommitAsync(
            Tenant1, TestWrites.CreateFolder(other.EhrId, folder, TestRm.At(10)), null, CancellationToken.None))
            .ShouldBe(new CommitResult.VersionedObjectAlreadyExists(folder));
        (await stores.UnitOfWork.CommitAsync(
            Tenant1, TestWrites.CreateComposition(other.EhrId, folder, TestRm.At(10)), null, CancellationToken.None))
            .ShouldBe(new CommitResult.VersionedObjectAlreadyExists(folder));
        (await folders.GetDirectoryUidAsync(Tenant1, other.EhrId, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnEhrRelinkedFromOnePatientToAnotherWhoseFirstPatientAnotherEhrNowLinks_WhenItIsPurged_ThenOnlyItsCurrentPatientIsTombstoned()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        (EhrIds relinked, _) = await CreatePatientEhrAsync(stores, Tenant1);
        await CommitAsync(stores, Tenant1, RelinkToPatient(relinked, OtherPatient));
        await CommitAsync(stores, Tenant1, PatientEhr(Guid.NewGuid(), Guid.NewGuid()));

        PurgeResult.Purged purged = (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(relinked.EhrId))).ShouldBeOfType<PurgeResult.Purged>();

        purged.Tombstone.SourceKeys.Count.ShouldBe(1);
        IPhysicalDelete purge = Purge(stores);
        (await purge.IsSourceTombstonedAsync(Tenant1, OtherPatientSource, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceTombstonedAsync(Tenant1, PatientSource, CancellationToken.None)).ShouldBeFalse();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, Patient, CancellationToken.None)).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenACompositionIngestedFromAPatientTheEhrIsLinkedTo_WhenItIsPurged_ThenThePatientStaysUntilTheEhrIsPurged()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        (EhrIds ehr, _) = await CreatePatientEhrAsync(stores, Tenant1);
        var composition = Guid.NewGuid();
        var patientVersion = new SourceVersionKey(PatientSource, "1");
        await CommitAsync(
            stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(1)), TestWrites.Ingestion(patientVersion, ehr.EhrId, composition));
        IPhysicalDelete purge = Purge(stores);

        PurgeTombstone tombstone = (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, composition)))
            .ShouldBeOfType<PurgeResult.Purged>().Tombstone;

        // The EHR's live subject link still owns the Patient: only the erased version is tombstoned.
        tombstone.SourceKeys.ShouldBeEmpty();
        (await purge.IsSourceTombstonedAsync(Tenant1, PatientSource, CancellationToken.None)).ShouldBeFalse();
        (await purge.IsSourceVersionTombstonedAsync(Tenant1, patientVersion, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceVersionTombstonedAsync(Tenant1, new SourceVersionKey(PatientSource, "2"), CancellationToken.None)).ShouldBeFalse();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, Patient, CancellationToken.None)).ShouldBe(ehr.EhrId);

        (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId))).ShouldBeOfType<PurgeResult.Purged>().Tombstone.SourceKeys.Count.ShouldBe(1);

        (await purge.IsSourceTombstonedAsync(Tenant1, PatientSource, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceVersionTombstonedAsync(Tenant1, new SourceVersionKey(PatientSource, "2"), CancellationToken.None)).ShouldBeTrue();
    }

    [Fact]
    public async Task GivenACompositionIngestedFromAPatientAnotherEhrIsLinkedTo_WhenItsEhrIsPurged_ThenThePatientIsNotTombstoned()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        (EhrIds linked, _) = await CreatePatientEhrAsync(stores, Tenant1);
        EhrIds other = await CreateEhrAsync(stores, Tenant1, SubjectB);
        var composition = Guid.NewGuid();
        var patientVersion = new SourceVersionKey(PatientSource, "1");
        await CommitAsync(
            stores, Tenant1, TestWrites.CreateComposition(other.EhrId, composition, TestRm.At(1)), TestWrites.Ingestion(patientVersion, other.EhrId, composition));

        (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(other.EhrId))).ShouldBeOfType<PurgeResult.Purged>().Tombstone.SourceKeys.ShouldBeEmpty();

        (await Purge(stores).IsSourceTombstonedAsync(Tenant1, PatientSource, CancellationToken.None)).ShouldBeFalse();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, Patient, CancellationToken.None)).ShouldBe(linked.EhrId);
    }

    [Fact]
    public async Task GivenAnEhrRelinkedFromAPatientNoOtherEhrLinks_WhenItIsPurged_ThenItsCurrentAndEarlierPatientsAreTombstoned()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        (EhrIds relinked, _) = await CreatePatientEhrAsync(stores, Tenant1);
        await CommitAsync(stores, Tenant1, RelinkToPatient(relinked, OtherPatient));

        PurgeResult.Purged purged = (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(relinked.EhrId))).ShouldBeOfType<PurgeResult.Purged>();

        purged.Tombstone.SourceKeys.Count.ShouldBe(2);
        IPhysicalDelete purge = Purge(stores);
        (await purge.IsSourceTombstonedAsync(Tenant1, OtherPatientSource, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceTombstonedAsync(Tenant1, PatientSource, CancellationToken.None)).ShouldBeTrue();
    }
    [Fact]
    public async Task GivenAPurgedEhr_WhenItsTombstoneIsRead_ThenItHoldsTheAuditAndDigestsButNoClinicalTextNorRawSourceIds()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        (EhrIds ehr, _) = await CreatePatientEhrAsync(stores, Tenant1);
        var composition = Guid.NewGuid();
        SourceVersionKey source = TestWrites.SourceVersion("obs-secret-9", "1");
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(1), SensitiveName),
            TestWrites.Ingestion(source, ehr.EhrId, composition));
        var audit = new PurgeAudit("operator@example.org", PurgeReason.AdministrativeCorrection);
        DateTimeOffset notBefore = PurgeTombstone.DeletionTimeOf(DateTimeOffset.UtcNow);

        PurgeResult result = await Purge(stores).PurgeAsync(Tenant1, PurgeTarget.Ehr(ehr.EhrId), audit, NoBound, CancellationToken.None);

        DateTimeOffset notAfter = DateTimeOffset.UtcNow;
        PurgeTombstone tombstone = result.ShouldBeOfType<PurgeResult.Purged>().Tombstone;
        tombstone.TenantId.ShouldBe(Tenant1);
        tombstone.Target.ShouldBe(PurgeTarget.Ehr(ehr.EhrId));
        tombstone.Audit.ShouldBe(audit);
        tombstone.DeletedAt.Offset.ShouldBe(TimeSpan.Zero);
        tombstone.DeletedAt.ShouldBeInRange(notBefore, notAfter);
        tombstone.SourceKeys.Count.ShouldBe(2);
        tombstone.SourceKeys.ShouldAllBe(key => key.KeyId == TestPurgeKeyProvider.FirstKey.KeyId);
        string json = JsonSerializer.Serialize(tombstone);
        foreach (string secret in (string[])[SensitiveName, PatientId, "obs-secret-9", TestWrites.SourceEndpoint, "fhir.example", TestRm.TemplateId])
        {
            json.ShouldNotContain(secret, Case.Insensitive);
        }

        (await Purge(stores).GetTombstoneAsync(Tenant1, PurgeTarget.Ehr(ehr.EhrId), CancellationToken.None)).ShouldBe(tombstone);
    }

    [Fact]
    public async Task GivenAPurgedEhr_WhenItIsPurgedAgain_ThenAlreadyPurgedWithTheSameTombstoneAndNoSecondTombstone()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        PurgeTombstone tombstone = (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId))).ShouldBeOfType<PurgeResult.Purged>().Tombstone;

        PurgeResult again = await Purge(stores).PurgeAsync(
            Tenant1, PurgeTarget.Ehr(ehr.EhrId), new PurgeAudit("someone-else", PurgeReason.AdministrativeCorrection), NoBound, CancellationToken.None);

        again.ShouldBe(new PurgeResult.AlreadyPurged(tombstone));
        (await Purge(stores).GetTombstoneAsync(Tenant1, PurgeTarget.Ehr(ehr.EhrId), CancellationToken.None)).ShouldBe(tombstone);
    }

    [Fact]
    public async Task GivenAPurgedComposition_WhenItIsPurgedAgainOrItsEhrIsPurged_ThenItKeepsItsOwnTombstoneAndTheEhrGetsAnother()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var composition = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, composition);
        PurgeTarget target = PurgeTarget.Composition(ehr.EhrId, composition);
        PurgeTombstone own = (await PurgeAsync(stores, Tenant1, target)).ShouldBeOfType<PurgeResult.Purged>().Tombstone;

        (await PurgeAsync(stores, Tenant1, target)).ShouldBe(new PurgeResult.AlreadyPurged(own));
        PurgeResult.Purged ehrPurged = (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId))).ShouldBeOfType<PurgeResult.Purged>();

        ehrPurged.Counts.VersionedObjects.ShouldBe(1);
        ehrPurged.Tombstone.ShouldNotBe(own);
        (await PurgeAsync(stores, Tenant1, target)).ShouldBe(new PurgeResult.AlreadyPurged(own));
        (await Purge(stores).GetTombstoneAsync(Tenant1, target, CancellationToken.None)).ShouldBe(own);
    }

    [Fact]
    public async Task GivenACompositionRemovedByItsEhrsPurge_WhenItIsPurged_ThenAlreadyPurgedWithTheEhrsTombstone()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var composition = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, composition);
        PurgeTombstone ehrTombstone = (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId))).ShouldBeOfType<PurgeResult.Purged>().Tombstone;
        PurgeTarget target = PurgeTarget.Composition(ehr.EhrId, composition);

        (await PurgeAsync(stores, Tenant1, target)).ShouldBe(new PurgeResult.AlreadyPurged(ehrTombstone));
        (await Purge(stores).GetTombstoneAsync(Tenant1, target, CancellationToken.None)).ShouldBe(ehrTombstone);

        // Only a composition the EHR's purge removed is covered: its EHR_STATUS uid, or any other uid, names no composition.
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, ehr.StatusUid))).ShouldBeOfType<PurgeResult.EhrNotFound>();
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, Guid.NewGuid()))).ShouldBeOfType<PurgeResult.EhrNotFound>();
        (await Purge(stores).GetTombstoneAsync(Tenant1, PurgeTarget.Composition(ehr.EhrId, ehr.StatusUid), CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAPurgedEhr_WhenItsIdOrTheUidOfAnObjectItRemovedIsCreatedAgain_ThenTheCreateIsRefusedAsTaken()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var composition = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, composition);
        EhrIds other = await CreateEhrAsync(stores, Tenant1);
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId))).ShouldBeOfType<PurgeResult.Purged>();

        ContributionWrite again = TestWrites.NewEhr(ehr.EhrId, Guid.NewGuid(), null, TestRm.At(10));
        (await stores.UnitOfWork.CommitAsync(Tenant1, again, null, CancellationToken.None)).ShouldBe(new CommitResult.EhrAlreadyExists(ehr.EhrId));
        (await stores.UnitOfWork.CommitAsync(
            Tenant1, TestWrites.CreateComposition(other.EhrId, composition, TestRm.At(10)), null, CancellationToken.None))
            .ShouldBe(new CommitResult.VersionedObjectAlreadyExists(composition));
        (await stores.UnitOfWork.CommitAsync(
            Tenant1, TestWrites.CreateComposition(other.EhrId, ehr.StatusUid, TestRm.At(10)), null, CancellationToken.None))
            .ShouldBe(new CommitResult.VersionedObjectAlreadyExists(ehr.StatusUid));
        (await stores.Ehrs.GetAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.ExistsAsync(Tenant1, again.Uid, CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenAPurgedComposition_WhenItsUidIsCreatedOrUpdatedAgain_ThenTheWriteIsRefusedAndNothingIsResurrected()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var composition = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, composition);
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, composition))).ShouldBeOfType<PurgeResult.Purged>();

        (await stores.UnitOfWork.CommitAsync(
            Tenant1, TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(10)), null, CancellationToken.None))
            .ShouldBe(new CommitResult.VersionedObjectAlreadyExists(composition));
        (await stores.UnitOfWork.CommitAsync(
            Tenant1, TestWrites.UpdateComposition(ehr.EhrId, composition, 2, TestRm.At(10)), null, CancellationToken.None))
            .ShouldBe(new CommitResult.VersionedObjectNotFound(composition));
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, composition, CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNoSuchTarget_WhenPurged_ThenNotFoundAndNothingIsWritten()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        EhrIds other = await CreateEhrAsync(stores, Tenant1);
        Guid composition = Guid.NewGuid(), folder = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, other.EhrId, composition);
        await CommitAsync(stores, Tenant1, TestWrites.CreateFolder(ehr.EhrId, folder, TestRm.At(1)));
        var unknown = Guid.NewGuid();
        (PurgeTarget Target, Type Expected)[] cases =
        [
            (PurgeTarget.Ehr(unknown), typeof(PurgeResult.EhrNotFound)),
            (PurgeTarget.Composition(unknown, composition), typeof(PurgeResult.EhrNotFound)),
            (PurgeTarget.Composition(ehr.EhrId, Guid.NewGuid()), typeof(PurgeResult.CompositionNotFound)),
            (PurgeTarget.Composition(ehr.EhrId, composition), typeof(PurgeResult.CompositionNotFound)),
            (PurgeTarget.Composition(ehr.EhrId, ehr.StatusUid), typeof(PurgeResult.CompositionNotFound)),
            (PurgeTarget.Composition(ehr.EhrId, folder), typeof(PurgeResult.CompositionNotFound)),
        ];

        foreach ((PurgeTarget target, Type expected) in cases)
        {
            (await PurgeAsync(stores, Tenant1, target)).GetType().ShouldBe(expected, target.ToString());
            (await Purge(stores).GetTombstoneAsync(Tenant1, target, CancellationToken.None)).ShouldBeNull(target.ToString());
        }

        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, other.EhrId, composition, CancellationToken.None)).Count.ShouldBe(1);
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, folder, CancellationToken.None)).Count.ShouldBe(1);
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, ehr.StatusUid, CancellationToken.None)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenAPendingReceiptOfASourceAssociatedIntoTheTarget_WhenPurged_ThenPendingReceiptUntilItSettles()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        Guid target = Guid.NewGuid(), sibling = Guid.NewGuid();
        SourceVersionKey committed = TestWrites.SourceVersion("obs-1", "1");
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, target, TestRm.At(1)), TestWrites.Ingestion(committed, ehr.EhrId, target));
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, sibling, minutes: 2);
        SourceVersionKey pending = TestWrites.SourceVersion("obs-1", "2");
        (await stores.Ingestion.RecordFailureAsync(Tenant1, pending, "transient", 3, CancellationToken.None)).State.ShouldBe(ReceiptState.Pending);

        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, target))).ShouldBeOfType<PurgeResult.PendingReceipt>();
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId))).ShouldBeOfType<PurgeResult.PendingReceipt>();
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, target, CancellationToken.None)).Count.ShouldBe(1);
        (await stores.Ingestion.GetReceiptAsync(Tenant1, pending, CancellationToken.None)).ShouldNotBeNull().State.ShouldBe(ReceiptState.Pending);
        (await Purge(stores).GetTombstoneAsync(Tenant1, PurgeTarget.Ehr(ehr.EhrId), CancellationToken.None)).ShouldBeNull();

        // A composition the pending source is not associated with is purged; once the receipt settles (Failed), so is the target.
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, sibling))).ShouldBeOfType<PurgeResult.Purged>();
        (await stores.Ingestion.RecordFailureAsync(Tenant1, pending, "gave up", 1, CancellationToken.None)).State.ShouldBe(ReceiptState.Failed);
        PurgeResult.Purged purged = (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, target))).ShouldBeOfType<PurgeResult.Purged>();
        purged.Counts.Receipts.ShouldBe(2);
        (await stores.Ingestion.GetReceiptAsync(Tenant1, pending, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAPendingReceiptNotAttributableToTheTarget_WhenTheEhrIsPurged_ThenItDoesNotBlockAndIsKept()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        EhrIds other = await CreateEhrAsync(stores, Tenant1);
        var elsewhere = Guid.NewGuid();
        SourceVersionKey associatedElsewhere = TestWrites.SourceVersion("obs-2", "1");
        await CommitAsync(
            stores, Tenant1, TestWrites.CreateComposition(other.EhrId, elsewhere, TestRm.At(1)), TestWrites.Ingestion(associatedElsewhere, other.EhrId, elsewhere));
        SourceVersionKey unassociated = TestWrites.SourceVersion("obs-9", "1");
        SourceVersionKey pendingElsewhere = TestWrites.SourceVersion("obs-2", "2");
        await stores.Ingestion.RecordFailureAsync(Tenant1, unassociated, "transient", 3, CancellationToken.None);
        await stores.Ingestion.RecordFailureAsync(Tenant1, pendingElsewhere, "transient", 3, CancellationToken.None);

        (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId))).ShouldBeOfType<PurgeResult.Purged>();

        (await stores.Ingestion.GetReceiptAsync(Tenant1, unassociated, CancellationToken.None)).ShouldNotBeNull().State.ShouldBe(ReceiptState.Pending);
        (await stores.Ingestion.GetReceiptAsync(Tenant1, pendingElsewhere, CancellationToken.None)).ShouldNotBeNull().State.ShouldBe(ReceiptState.Pending);
    }

    [Fact]
    public async Task GivenAnEhrWithASubjectAndADirectoryOverItsBound_WhenPurged_ThenLimitExceededWithTheFullClosureCountedAndAtTheBoundItIsPurged()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        Guid composition = Guid.NewGuid(), folder = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, composition);
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, composition, 2, TestRm.At(2)));
        await CommitAsync(stores, Tenant1, TestWrites.CreateFolder(ehr.EhrId, folder, TestRm.At(3)));

        // The EHR record, its directory link and its subject link are rows of the closure too: one each.
        var counts = new PurgeCounts(
            Versions: 4, VersionedObjects: 3, ContributionsRemoved: 4, ContributionsTrimmed: 0, ItemTags: 0, Receipts: 0, Associations: 0,
            Ehrs: 1, DirectoryLinks: 1, SubjectLinks: 1);
        counts.Rows.ShouldBe(14);
        IPhysicalDelete purge = Purge(stores);

        (await purge.PurgeAsync(Tenant1, PurgeTarget.Ehr(ehr.EhrId), Audit, 13, CancellationToken.None)).ShouldBe(new PurgeResult.LimitExceeded(counts));

        (await stores.Ehrs.GetAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldNotBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehr.EhrId);
        (await stores.Folders.ShouldNotBeNull().GetDirectoryUidAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBe(folder);
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, composition, CancellationToken.None)).Count.ShouldBe(2);
        (await purge.GetTombstoneAsync(Tenant1, PurgeTarget.Ehr(ehr.EhrId), CancellationToken.None)).ShouldBeNull();
        (await purge.PurgeAsync(Tenant1, PurgeTarget.Ehr(ehr.EhrId), Audit, 14, CancellationToken.None))
            .ShouldBeOfType<PurgeResult.Purged>().Counts.ShouldBe(counts);
    }

    [Fact]
    public async Task GivenACompositionOverItsBound_WhenPurged_ThenLimitExceededCountsNoEhrRowsAndAtTheBoundItIsPurged()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        var composition = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, composition);
        var counts = new PurgeCounts(1, 1, 1, 0, 0, 0, 0, Ehrs: 0, DirectoryLinks: 0, SubjectLinks: 0);
        IPhysicalDelete purge = Purge(stores);

        (await purge.PurgeAsync(Tenant1, PurgeTarget.Composition(ehr.EhrId, composition), Audit, 2, CancellationToken.None))
            .ShouldBe(new PurgeResult.LimitExceeded(counts));
        (await purge.PurgeAsync(Tenant1, PurgeTarget.Composition(ehr.EhrId, composition), Audit, 3, CancellationToken.None))
            .ShouldBeOfType<PurgeResult.Purged>().Counts.ShouldBe(counts);
    }

    [Fact]
    public async Task GivenInvalidArguments_WhenThePortIsCalled_ThenItThrowsBeforeAnythingChanges()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        IPhysicalDelete purge = Purge(stores);
        PurgeTarget target = PurgeTarget.Ehr(ehr.EhrId);

        await Should.ThrowAsync<ArgumentNullException>(() => purge.PurgeAsync(Tenant1, null!, Audit, NoBound, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => purge.PurgeAsync(Tenant1, target, null!, NoBound, CancellationToken.None));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => purge.PurgeAsync(Tenant1, target, Audit, 0, CancellationToken.None));
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => purge.PurgeAsync(Tenant1, target, Audit, -1, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => purge.GetTombstoneAsync(Tenant1, null!, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => purge.IsSourceTombstonedAsync(Tenant1, null!, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => purge.IsSourceVersionTombstonedAsync(Tenant1, null!, CancellationToken.None));

        (await stores.Ehrs.GetAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenTheSameIdsAndSourceInTwoTenants_WhenTheEhrIsPurgedInOne_ThenTheOtherTenantIsUntouched()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        Guid ehrId = Guid.NewGuid(), composition = Guid.NewGuid();
        SourceVersionKey source = TestWrites.SourceVersion("obs-1", "1");
        foreach (TenantId tenant in (TenantId[])[Tenant1, Tenant2])
        {
            await CreateEhrAsync(stores, tenant, ehrId: ehrId);
            await CommitAsync(stores, tenant, TestWrites.CreateComposition(ehrId, composition, TestRm.At(1)), TestWrites.Ingestion(source, ehrId, composition));
        }

        (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehrId))).ShouldBeOfType<PurgeResult.Purged>();

        IPhysicalDelete purge = Purge(stores);
        (await stores.Ehrs.GetAsync(Tenant2, ehrId, CancellationToken.None)).ShouldNotBeNull();
        (await stores.VersionedObjects.GetVersionsAsync(Tenant2, ehrId, composition, CancellationToken.None)).Count.ShouldBe(1);
        (await stores.Ingestion.GetAssociationAsync(Tenant2, source.Resource, CancellationToken.None)).ShouldNotBeNull();
        (await purge.GetTombstoneAsync(Tenant2, PurgeTarget.Ehr(ehrId), CancellationToken.None)).ShouldBeNull();
        (await purge.IsSourceTombstonedAsync(Tenant2, source.Resource, CancellationToken.None)).ShouldBeFalse();
        (await purge.IsSourceTombstonedAsync(Tenant1, source.Resource, CancellationToken.None)).ShouldBeTrue();
        (await PurgeAsync(stores, Tenant2, PurgeTarget.Composition(ehrId, composition))).ShouldBeOfType<PurgeResult.Purged>();
    }

    [Fact]
    public async Task GivenNoPurgeKeyAndNoTombstone_WhenASourceIsChecked_ThenItIsNotTombstonedWithoutNeedingAKey()
    {
        _keys.Forget(TestPurgeKeyProvider.FirstKey.KeyId);
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        await CreateEhrAsync(stores, Tenant1);

        (await Purge(stores).IsSourceTombstonedAsync(Tenant1, TestWrites.SourceVersion().Resource, CancellationToken.None)).ShouldBeFalse();
        (await Purge(stores).IsSourceVersionTombstonedAsync(Tenant1, TestWrites.SourceVersion(), CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenNoCurrentPurgeKey_WhenAnyPurgeRuns_ThenItThrowsBeforeTheTargetIsLookedAtAndNothingChanges()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds bare = await CreateEhrAsync(stores, Tenant1);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectB);
        var composition = Guid.NewGuid();
        SourceVersionKey source = TestWrites.SourceVersion("obs-1", "1");
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(1)), TestWrites.Ingestion(source, ehr.EhrId, composition));
        _keys.Forget(TestPurgeKeyProvider.FirstKey.KeyId);

        // Every purge needs the key, also one with nothing to digest and one whose target does not exist.
        await Should.ThrowAsync<PurgeKeyUnavailableException>(() => PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId)));
        await Should.ThrowAsync<PurgeKeyUnavailableException>(() => PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(bare.EhrId)));
        await Should.ThrowAsync<PurgeKeyUnavailableException>(() => PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(Guid.NewGuid())));

        (await stores.Ehrs.GetAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldNotBeNull();
        (await stores.Ehrs.GetAsync(Tenant1, bare.EhrId, CancellationToken.None)).ShouldNotBeNull();
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, composition, CancellationToken.None)).Count.ShouldBe(1);
        (await stores.Ingestion.GetAssociationAsync(Tenant1, source.Resource, CancellationToken.None)).ShouldNotBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, source, CancellationToken.None)).ShouldNotBeNull();
        (await Purge(stores).GetTombstoneAsync(Tenant1, PurgeTarget.Ehr(ehr.EhrId), CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAKeyThatRotatesWhileAPurgeDigests_WhenThePurgeRuns_ThenEveryDigestOfItIsUnderOneKey()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        for (int i = 1; i <= 3; i++)
        {
            var composition = Guid.NewGuid();
            await CommitAsync(
                stores,
                Tenant1,
                TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(i)),
                TestWrites.Ingestion(TestWrites.SourceVersion($"obs-{i}", "1"), ehr.EhrId, composition));
        }

        _keys.AlternateWith(TestPurgeKeyProvider.SecondKey);

        PurgeTombstone tombstone = (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId))).ShouldBeOfType<PurgeResult.Purged>().Tombstone;

        tombstone.SourceKeys.Count.ShouldBe(3);
        tombstone.SourceVersionKeys.Count.ShouldBe(3);
        tombstone.SourceKeys.Concat(tombstone.SourceVersionKeys).Select(key => key.KeyId).Distinct().ShouldHaveSingleItem();
    }
    [Fact]
    public async Task GivenARotatedKey_WhenAPurgedSourceIsChecked_ThenItStaysTombstonedAndAForgottenKeyFailsClosed()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        SourceVersionKey first = TestWrites.SourceVersion("obs-1", "1");
        SourceVersionKey second = TestWrites.SourceVersion("obs-2", "1");
        Guid firstComposition = Guid.NewGuid(), secondComposition = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, firstComposition, TestRm.At(1)), TestWrites.Ingestion(first, ehr.EhrId, firstComposition));
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, secondComposition, TestRm.At(2)), TestWrites.Ingestion(second, ehr.EhrId, secondComposition));
        IPhysicalDelete purge = Purge(stores);
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, firstComposition))).ShouldBeOfType<PurgeResult.Purged>();

        _keys.Rotate(TestPurgeKeyProvider.SecondKey);
        PurgeTombstone rotated = (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, secondComposition)))
            .ShouldBeOfType<PurgeResult.Purged>().Tombstone;

        rotated.SourceKeys.ShouldHaveSingleItem().KeyId.ShouldBe(TestPurgeKeyProvider.SecondKey.KeyId);
        (await purge.IsSourceTombstonedAsync(Tenant1, first.Resource, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceTombstonedAsync(Tenant1, second.Resource, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceVersionTombstonedAsync(Tenant1, first, CancellationToken.None)).ShouldBeTrue();
        (await purge.IsSourceTombstonedAsync(Tenant1, TestWrites.SourceVersion("obs-3").Resource, CancellationToken.None)).ShouldBeFalse();
        _keys.Forget(TestPurgeKeyProvider.FirstKey.KeyId);
        await Should.ThrowAsync<PurgeKeyUnavailableException>(
            () => purge.IsSourceTombstonedAsync(Tenant1, TestWrites.SourceVersion("obs-3").Resource, CancellationToken.None));
        await Should.ThrowAsync<PurgeKeyUnavailableException>(
            () => purge.IsSourceVersionTombstonedAsync(Tenant1, TestWrites.SourceVersion("obs-3"), CancellationToken.None));
    }

    [Fact]
    public async Task GivenACompositionUpdatePlannedBeforeItsPurge_WhenBothRunTogether_ThenTheUpdateIsPurgedOrRefusedAndNeverResurrects()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
            var composition = Guid.NewGuid();
            await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, composition);
            ContributionWrite update = TestWrites.UpdateComposition(ehr.EhrId, composition, 2, TestRm.At(2));

            (PurgeResult purged, CommitResult committed) = await RaceAsync(
                iteration,
                () => PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, composition)),
                () => stores.UnitOfWork.CommitAsync(Tenant1, update, null, CancellationToken.None));

            PurgeCounts counts = purged.ShouldBeOfType<PurgeResult.Purged>($"iteration {iteration}").Counts;
            if (committed is CommitResult.Committed)
            {
                counts.Versions.ShouldBe(2, $"iteration {iteration}");
            }
            else
            {
                committed.ShouldBe(new CommitResult.VersionedObjectNotFound(composition), $"iteration {iteration}");
                counts.Versions.ShouldBe(1, $"iteration {iteration}");
            }

            (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, composition, CancellationToken.None)).ShouldBeEmpty($"iteration {iteration}");
            (await stores.Contributions.ExistsAsync(Tenant1, update.Uid, CancellationToken.None)).ShouldBeFalse($"iteration {iteration}");
        }
    }

    [Fact]
    public async Task GivenTwoPurgesOfOneEhrStartedTogether_WhenBothComplete_ThenOneIsPurgedAndTheOtherAlreadyPurgedWithOneTombstone()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
            await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, Guid.NewGuid());
            PurgeTarget target = PurgeTarget.Ehr(ehr.EhrId);

            (PurgeResult left, PurgeResult right) = await RaceAsync(
                iteration, () => PurgeAsync(stores, Tenant1, target), () => PurgeAsync(stores, Tenant1, target));

            bool leftWon = left is PurgeResult.Purged;
            PurgeTombstone tombstone = (leftWon ? left : right).ShouldBeOfType<PurgeResult.Purged>($"iteration {iteration}").Tombstone;
            (leftWon ? right : left).ShouldBe(new PurgeResult.AlreadyPurged(tombstone), $"iteration {iteration}");
            (await Purge(stores).GetTombstoneAsync(Tenant1, target, CancellationToken.None)).ShouldBe(tombstone, $"iteration {iteration}");
            (await stores.Ehrs.GetAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBeNull($"iteration {iteration}");
        }
    }

    [Fact]
    public async Task GivenAnEhrPurgeAndACreateOfAnEhrWithTheSameIdStartedTogether_WhenBothComplete_ThenTheCreateIsRefusedEitherWay()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
            ContributionWrite again = TestWrites.NewEhr(ehr.EhrId, Guid.NewGuid(), null, TestRm.At(5));

            (PurgeResult purged, CommitResult created) = await RaceAsync(
                iteration,
                () => PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId)),
                () => stores.UnitOfWork.CommitAsync(Tenant1, again, null, CancellationToken.None));

            purged.ShouldBeOfType<PurgeResult.Purged>($"iteration {iteration}");
            created.ShouldBe(new CommitResult.EhrAlreadyExists(ehr.EhrId), $"iteration {iteration}");
            (await stores.Ehrs.GetAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBeNull($"iteration {iteration}");
            (await stores.Contributions.ExistsAsync(Tenant1, again.Uid, CancellationToken.None)).ShouldBeFalse($"iteration {iteration}");
        }
    }

    [Fact]
    public async Task GivenACompositionPurgeAndATagWriteStartedTogether_WhenBothComplete_ThenNoTagOutlivesTheComposition()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        IItemTagStore tags = stores.ItemTags.ShouldNotBeNull();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
            var composition = Guid.NewGuid();
            await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, composition);
            var target = new ItemTagTarget(VersionedObjectKind.Composition, composition);

            (PurgeResult purged, ItemTagResult tagged) = await RaceAsync(
                iteration,
                () => PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, composition)),
                () => tags.ReplaceAsync(Tenant1, ehr.EhrId, target, [new ItemTag("k", "v", null)], CancellationToken.None));

            PurgeCounts counts = purged.ShouldBeOfType<PurgeResult.Purged>($"iteration {iteration}").Counts;
            if (tagged is ItemTagResult.TagList)
            {
                counts.ItemTags.ShouldBe(1, $"iteration {iteration}");
            }
            else
            {
                tagged.ShouldBeOfType<ItemTagResult.TargetNotFound>($"iteration {iteration}");
                counts.ItemTags.ShouldBe(0, $"iteration {iteration}");
            }

            (await tags.ListAsync(Tenant1, ehr.EhrId, target, CancellationToken.None)).ShouldBeOfType<ItemTagResult.TargetNotFound>($"iteration {iteration}");
            (await tags.ListByEhrAsync(Tenant1, ehr.EhrId, new ItemTagFilter(null, null, null), CancellationToken.None))
                .ShouldBeOfType<ItemTagResult.TagList>($"iteration {iteration}").Records.ShouldBeEmpty($"iteration {iteration}");
        }
    }

    [Fact]
    public async Task GivenAnEhrPurgeAndADirectoryCreateStartedTogether_WhenBothComplete_ThenTheDirectoryIsPurgedOrRefusedAndNoLinkRemains()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        IFolderStore folders = stores.Folders.ShouldNotBeNull();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
            var folder = Guid.NewGuid();
            ContributionWrite directory = TestWrites.CreateFolder(ehr.EhrId, folder, TestRm.At(1));

            (PurgeResult purged, CommitResult created) = await RaceAsync(
                iteration,
                () => PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId)),
                () => stores.UnitOfWork.CommitAsync(Tenant1, directory, null, CancellationToken.None));

            PurgeCounts counts = purged.ShouldBeOfType<PurgeResult.Purged>($"iteration {iteration}").Counts;
            if (created is CommitResult.Committed)
            {
                counts.VersionedObjects.ShouldBe(2, $"iteration {iteration}");
            }
            else
            {
                created.ShouldBe(new CommitResult.EhrNotFound(ehr.EhrId), $"iteration {iteration}");
                counts.VersionedObjects.ShouldBe(1, $"iteration {iteration}");
            }

            (await folders.GetDirectoryUidAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBeNull($"iteration {iteration}");
            (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, folder, CancellationToken.None)).ShouldBeEmpty($"iteration {iteration}");
            (await stores.Contributions.ExistsAsync(Tenant1, directory.Uid, CancellationToken.None)).ShouldBeFalse($"iteration {iteration}");
        }
    }

    // The suite needs the capability on the unit of work, and the tag and directory capabilities whose rows it removes.
    private async Task<OpenEhrStoreSet> CreatePurgeStoresAsync()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        stores.PhysicalDelete.ShouldNotBeNull();
        stores.ItemTags.ShouldNotBeNull();
        stores.Folders.ShouldNotBeNull();
        return stores;
    }

    private static IPhysicalDelete Purge(OpenEhrStoreSet stores) => stores.PhysicalDelete.ShouldNotBeNull();

    private static Task<PurgeResult> PurgeAsync(OpenEhrStoreSet stores, TenantId tenantId, PurgeTarget target) =>
        Purge(stores).PurgeAsync(tenantId, target, Audit, NoBound, CancellationToken.None);

    private static async Task ReplaceTagsAsync(IItemTagStore tags, TenantId tenantId, Guid ehrId, ItemTagTarget target, params string[] keys) =>
        (await tags.ReplaceAsync(tenantId, ehrId, target, [.. keys.Select(key => new ItemTag(key, "value", null))], CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.TagList>();

    // An EHR whose subject link is the FHIR Patient link ingestion writes (scheme fhir, party type PERSON, the source's
    // base URL as the namespace).
    private static ContributionWrite PatientEhr(Guid ehrId, Guid statusUid, SubjectKey? patient = null) =>
        TestWrites.Contribution(
            ehrId,
            TestRm.At(0),
            [
                TestWrites.CreateEhrStatusVersion(
                    statusUid, patient ?? Patient, TestRm.At(0), scheme: SubjectLinkIdentity.FhirPatientScheme, partyType: SubjectLinkIdentity.FhirPatientPartyType),
            ],
            new NewEhrWrite(ehrId, TestRm.SystemId, TestRm.At(0)));

    // Version 2 of the EHR_STATUS, linking the EHR to another FHIR Patient.
    private static ContributionWrite RelinkToPatient(EhrIds ehr, SubjectKey patient) =>
        TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(1),
            [
                TestWrites.UpdateEhrStatusVersion(
                    ehr.StatusUid, 2, patient, TestRm.At(1), scheme: SubjectLinkIdentity.FhirPatientScheme, partyType: SubjectLinkIdentity.FhirPatientPartyType),
            ]);
    private static async Task<(EhrIds Ehr, ContributionWrite Created)> CreatePatientEhrAsync(OpenEhrStoreSet stores, TenantId tenantId)
    {
        var ids = new EhrIds(Guid.NewGuid(), Guid.NewGuid());
        ContributionWrite created = PatientEhr(ids.EhrId, ids.StatusUid);
        await CommitAsync(stores, tenantId, created);
        return (ids, created);
    }

    // Starts the two operations on two thread-pool threads released together by one barrier (each blocks in
    // SignalAndWait until both have arrived), so neither is already done when the other begins. After the barrier one side
    // spins for an offset that grows with the iteration, the side alternating, so the races sweep the start of each
    // operation across the other's: a store's check-to-write window is hit wherever it lies.
    private static async Task<(TLeft Left, TRight Right)> RaceAsync<TLeft, TRight>(
        int iteration, Func<Task<TLeft>> left, Func<Task<TRight>> right)
    {
        int offset = (iteration / 2) * RaceOffsetStep;
        bool rightWaits = iteration % 2 == 0;
        using var barrier = new Barrier(participantCount: 2);
        Task<T> Gated<T>(Func<Task<T>> operation, int spins)
        {
            // Bounded, so a store that blocks one side forever fails the test instead of hanging it.
            barrier.SignalAndWait(TimeSpan.FromSeconds(10)).ShouldBeTrue("the other side of the race never started");
            Thread.SpinWait(spins);
            return operation();
        }

        Task<TLeft> leftTask = Task.Run(() => Gated(left, rightWaits ? 0 : offset));
        Task<TRight> rightTask = Task.Run(() => Gated(right, rightWaits ? offset : 0));
        await Task.WhenAll(leftTask, rightTask);
        return (await leftTask, await rightTask);
    }
}
