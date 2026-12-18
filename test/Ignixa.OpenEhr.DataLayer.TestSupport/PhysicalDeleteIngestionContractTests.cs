// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// The ingestion part of the physical-delete contract (<see cref="IPhysicalDelete"/>, "Ingestion enforcement"): a commit
/// that ingests an erased FHIR source again answers <see cref="CommitResult.SourcePurged"/> and applies nothing, a failure
/// is never recorded for an erased source version, the checks follow the purge keys, a tenant without tombstones needs no
/// key, a write planned against purged data meets the ordinary typed refusals, and a purge raced with an ingestion of the
/// same source leaves what one serial order of the two would.
/// </summary>
public abstract partial class PhysicalDeleteContractTests
{
    private static readonly DateTimeOffset Checkpoint = TestRm.At(9);

    [Fact]
    public async Task GivenAPurgedSource_WhenAnyVersionOfItIsIngestedAgain_ThenSourcePurgedAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var purged = Guid.NewGuid();
        SourceVersionKey version1 = TestWrites.SourceVersion("obs-1", "1");
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, purged, TestRm.At(1)), TestWrites.Ingestion(version1, ehr.EhrId, purged));
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, purged))).ShouldBeOfType<PurgeResult.Purged>();

        // The erased version itself, and a version never ingested (the resource digest refuses every version).
        foreach (SourceVersionKey again in (SourceVersionKey[])[version1, TestWrites.SourceVersion("obs-1", "7")])
        {
            var composition = Guid.NewGuid();
            ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(2));

            CommitResult result = await stores.UnitOfWork.CommitAsync(
                Tenant1, write, TestWrites.Ingestion(again, ehr.EhrId, composition, Checkpoint), CancellationToken.None);

            result.ShouldBe(new CommitResult.SourcePurged(version1.Resource));
            await AssertNothingIngestedAsync(stores, ehr.EhrId, write, composition, again);
        }

        // Another source is not affected.
        var other = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, other, TestRm.At(3)), TestWrites.Ingestion(TestWrites.SourceVersion("obs-2", "1"), ehr.EhrId, other));
    }

    [Fact]
    public async Task GivenAnErasedVersionWhoseSourceSurvives_WhenItsVersionsAreIngested_ThenOnlyTheErasedVersionIsRefused()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        SourceVersionKey version1 = TestWrites.SourceVersion("obs-1", "1");
        SourceVersionKey version2 = TestWrites.SourceVersion("obs-1", "2");
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, first, TestRm.At(1)), TestWrites.Ingestion(version1, ehr.EhrId, first));
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, second, TestRm.At(2)), TestWrites.Ingestion(version2, ehr.EhrId, second));
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, second))).ShouldBeOfType<PurgeResult.Purged>();
        var again = Guid.NewGuid();
        ContributionWrite erased = TestWrites.CreateComposition(ehr.EhrId, again, TestRm.At(3));

        (await stores.UnitOfWork.CommitAsync(Tenant1, erased, TestWrites.Ingestion(version2, ehr.EhrId, again), CancellationToken.None))
            .ShouldBe(new CommitResult.SourcePurged(version2.Resource));
        await AssertNothingIngestedAsync(stores, ehr.EhrId, erased, again, version2);

        // The surviving version replays; a new version is new data.
        (await stores.UnitOfWork.CommitAsync(
            Tenant1, TestWrites.UpdateComposition(ehr.EhrId, first, 2, TestRm.At(4)), TestWrites.Ingestion(version1, ehr.EhrId, first), CancellationToken.None))
            .ShouldBe(new CommitResult.ReceiptAlreadyCommitted(version1));
        await CommitAsync(
            stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, first, 2, TestRm.At(5)), TestWrites.Ingestion(TestWrites.SourceVersion("obs-1", "3"), ehr.EhrId, first));
    }

    [Fact]
    public async Task GivenAPurgedSource_WhenItIsIngestedWithoutAVersionId_ThenTheIngestedSourceIsRefusedByItsResourceDigestOnly()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        Guid whole = Guid.NewGuid(), kept = Guid.NewGuid(), erasedVersion = Guid.NewGuid();
        SourceVersionKey purgedSource = TestWrites.SourceVersion("obs-1", "1");
        SourceVersionKey survivingSource = TestWrites.SourceVersion("obs-2", "1");
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, whole, TestRm.At(1)), TestWrites.Ingestion(purgedSource, ehr.EhrId, whole));
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, kept, TestRm.At(2)), TestWrites.Ingestion(survivingSource, ehr.EhrId, kept));
        await CommitAsync(
            stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, erasedVersion, TestRm.At(3)), TestWrites.Ingestion(TestWrites.SourceVersion("obs-2", "2")));
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, whole))).ShouldBeOfType<PurgeResult.Purged>();
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, erasedVersion))).ShouldBeOfType<PurgeResult.Purged>();
        var composition = Guid.NewGuid();
        ContributionWrite refused = TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(4)) with { IngestedSource = purgedSource.Resource };

        (await stores.UnitOfWork.CommitAsync(Tenant1, refused, null, CancellationToken.None)).ShouldBe(new CommitResult.SourcePurged(purgedSource.Resource));

        (await stores.Contributions.ExistsAsync(Tenant1, refused.Uid, CancellationToken.None)).ShouldBeFalse();
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, composition, CancellationToken.None)).ShouldBeEmpty();

        // A source that only has a version digest (its version 1 survives) is not refused without a version id.
        await CommitAsync(
            stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(5)) with { IngestedSource = survivingSource.Resource });
        await CommitAsync(
            stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(6)) with { IngestedSource = TestWrites.SourceVersion("obs-3").Resource });
    }

    [Fact]
    public async Task GivenACompositionIngestedWithoutAVersionId_WhenItIsPurged_ThenItsSourceIsTombstonedAndBothRetryFormsAreRefused()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var composition = Guid.NewGuid();
        SourceResourceKey source = TestWrites.SourceVersion("obs-v").Resource;
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(1)) with { IngestedSource = source });

        PurgeTombstone tombstone = (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, composition)))
            .ShouldBeOfType<PurgeResult.Purged>().Tombstone;

        tombstone.SourceKeys.Count.ShouldBe(1);
        tombstone.SourceVersionKeys.ShouldBeEmpty();
        (await Purge(stores).IsSourceTombstonedAsync(Tenant1, source, CancellationToken.None)).ShouldBeTrue();

        // Retried without a version id, and with one: both refused, nothing applied, no receipt naming the source.
        var versionless = Guid.NewGuid();
        ContributionWrite again = TestWrites.CreateComposition(ehr.EhrId, versionless, TestRm.At(2)) with { IngestedSource = source };
        (await stores.UnitOfWork.CommitAsync(Tenant1, again, null, CancellationToken.None)).ShouldBe(new CommitResult.SourcePurged(source));
        (await stores.Contributions.ExistsAsync(Tenant1, again.Uid, CancellationToken.None)).ShouldBeFalse();
        var versioned = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion("obs-v", "1");
        ContributionWrite withReceipt = TestWrites.CreateComposition(ehr.EhrId, versioned, TestRm.At(3));
        (await stores.UnitOfWork.CommitAsync(Tenant1, withReceipt, TestWrites.Ingestion(receipt, ehr.EhrId, versioned), CancellationToken.None))
            .ShouldBe(new CommitResult.SourcePurged(source));
        await AssertNothingIngestedAsync(stores, ehr.EhrId, withReceipt, versioned, receipt);
    }

    [Fact]
    public async Task GivenPendingAndFailedReceiptsOfAVersionlessSourceWithoutAnAssociation_WhenItIsTombstoned_ThenTheyGoWithThePurgeAndCountTowardsItsBound()
    {
        // The sync job recorded failures for two versions of the source; the versionless commit has no association, so
        // neither receipt blocks the purge, but the purge tombstones the source and must not leave its raw ids behind.
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var composition = Guid.NewGuid();
        SourceResourceKey source = TestWrites.SourceVersion("obs-v").Resource;
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(1)) with { IngestedSource = source });
        SourceVersionKey pending = TestWrites.SourceVersion("obs-v", "5");
        SourceVersionKey failed = TestWrites.SourceVersion("obs-v", "6");
        SourceVersionKey unrelated = TestWrites.SourceVersion("obs-other", "1");
        (await stores.Ingestion.RecordFailureAsync(Tenant1, pending, "refused", 3, CancellationToken.None)).State.ShouldBe(ReceiptState.Pending);
        (await stores.Ingestion.RecordFailureAsync(Tenant1, failed, "refused", 1, CancellationToken.None)).State.ShouldBe(ReceiptState.Failed);
        (await stores.Ingestion.RecordFailureAsync(Tenant1, unrelated, "refused", 3, CancellationToken.None)).State.ShouldBe(ReceiptState.Pending);
        PurgeTarget target = PurgeTarget.Composition(ehr.EhrId, composition);
        var expected = new PurgeCounts(
            Versions: 1, VersionedObjects: 1, ContributionsRemoved: 1, ContributionsTrimmed: 0, ItemTags: 0, Receipts: 2, Associations: 0, Ehrs: 0, DirectoryLinks: 0, SubjectLinks: 0);

        (await Purge(stores).PurgeAsync(Tenant1, target, Audit, (int)expected.Rows - 1, CancellationToken.None)).ShouldBe(new PurgeResult.LimitExceeded(expected));
        (await stores.Ingestion.GetReceiptAsync(Tenant1, pending, CancellationToken.None)).ShouldNotBeNull();
        PurgeResult.Purged purged = (await Purge(stores).PurgeAsync(Tenant1, target, Audit, (int)expected.Rows, CancellationToken.None)).ShouldBeOfType<PurgeResult.Purged>();

        purged.Counts.ShouldBe(expected);
        purged.Tombstone.SourceKeys.Count.ShouldBe(1);
        (await stores.Ingestion.GetReceiptAsync(Tenant1, pending, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, failed, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, unrelated, CancellationToken.None)).ShouldNotBeNull().State.ShouldBe(ReceiptState.Pending);
    }

    [Fact]
    public async Task GivenPendingReceiptsOfAVersionlessSourceThatKeepsAnOwner_WhenOneOfItsCompositionsIsPurged_ThenTheyStay()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        SourceResourceKey source = TestWrites.SourceVersion("obs-v").Resource;
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, first, TestRm.At(1)) with { IngestedSource = source });
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, second, TestRm.At(2)) with { IngestedSource = source });
        SourceVersionKey pending = TestWrites.SourceVersion("obs-v", "5");
        await stores.Ingestion.RecordFailureAsync(Tenant1, pending, "refused", 3, CancellationToken.None);

        PurgeResult.Purged purged = (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, first))).ShouldBeOfType<PurgeResult.Purged>();

        purged.Counts.Receipts.ShouldBe(0);
        purged.Tombstone.SourceKeys.ShouldBeEmpty();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, pending, CancellationToken.None)).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenASourceIngestedWithoutAVersionIdIntoTwoCompositions_WhenOneIsPurged_ThenTheOtherOwnsItUntilItIsPurgedToo()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        SourceResourceKey source = TestWrites.SourceVersion("obs-v").Resource;
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, first, TestRm.At(1)) with { IngestedSource = source });
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, second, TestRm.At(2)) with { IngestedSource = source });

        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, first))).ShouldBeOfType<PurgeResult.Purged>().Tombstone.SourceKeys.ShouldBeEmpty();
        (await Purge(stores).IsSourceTombstonedAsync(Tenant1, source, CancellationToken.None)).ShouldBeFalse();
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(3)) with { IngestedSource = source });

        // The versionless record owns the source against a versioned purge too, and goes with an EHR purge.
        var versioned = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, versioned, TestRm.At(4)), TestWrites.Ingestion(TestWrites.SourceVersion("obs-v", "1"), ehr.EhrId, versioned));
        PurgeTombstone versionPurge = (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, versioned))).ShouldBeOfType<PurgeResult.Purged>().Tombstone;
        versionPurge.SourceKeys.ShouldBeEmpty();
        versionPurge.SourceVersionKeys.Count.ShouldBe(1);
        (await Purge(stores).IsSourceTombstonedAsync(Tenant1, source, CancellationToken.None)).ShouldBeFalse();

        (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId))).ShouldBeOfType<PurgeResult.Purged>().Tombstone.SourceKeys.Count.ShouldBe(1);
        (await Purge(stores).IsSourceTombstonedAsync(Tenant1, source, CancellationToken.None)).ShouldBeTrue();
    }

    [Fact]
    public async Task GivenAVersionlessIngestionThatCreatedItsEhr_WhenItsCompositionIsPurged_ThenTheSourceGoesWithTheTrimmedContribution()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        Guid ehrId = Guid.NewGuid(), statusUid = Guid.NewGuid(), composition = Guid.NewGuid();
        SourceResourceKey source = TestWrites.SourceVersion("obs-v").Resource;
        ContributionWrite created = TestWrites.Contribution(
            ehrId,
            TestRm.At(0),
            [TestWrites.CreateEhrStatusVersion(statusUid, SubjectA, TestRm.At(0)), TestWrites.CreateCompositionVersion(composition, TestRm.At(0))],
            new NewEhrWrite(ehrId, TestRm.SystemId, TestRm.At(0))) with { IngestedSource = source };
        await CommitAsync(stores, Tenant1, created);

        PurgeResult.Purged purged = (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehrId, composition))).ShouldBeOfType<PurgeResult.Purged>();

        purged.Counts.ContributionsTrimmed.ShouldBe(1);
        purged.Tombstone.SourceKeys.Count.ShouldBe(1);
        (await Purge(stores).IsSourceTombstonedAsync(Tenant1, source, CancellationToken.None)).ShouldBeTrue();
        (await stores.Contributions.ExistsAsync(Tenant1, created.Uid, CancellationToken.None)).ShouldBeTrue();

        // The trimmed contribution no longer records the source: purging the surviving EHR completes, removes the
        // contribution, and finds no provenance to digest again (its subject is not a FHIR Patient link).
        PurgeResult.Purged ehrPurged = (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehrId))).ShouldBeOfType<PurgeResult.Purged>();

        ehrPurged.Tombstone.SourceKeys.ShouldBeEmpty();
        ehrPurged.Counts.ContributionsRemoved.ShouldBe(1);
        (await stores.Ehrs.GetAsync(Tenant1, ehrId, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.ExistsAsync(Tenant1, created.Uid, CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenAPurgedPatientEhr_WhenAFhirWriterCreatesANewEhrForThatPatient_ThenSourcePurgedAndARestWriteIsNotChecked()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        (EhrIds erased, _) = await CreatePatientEhrAsync(stores, Tenant1);
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(erased.EhrId))).ShouldBeOfType<PurgeResult.Purged>();
        var link = new SubjectLinkIdentity(Patient, SubjectLinkIdentity.FhirPatientScheme, SubjectLinkIdentity.FhirPatientPartyType);
        SourceVersionKey source = TestWrites.SourceVersion("obs-new", "1");

        // A FHIR writer's new EHR: one carrying an ingestion write, an ingested source, or a stated whole subject link.
        ContributionWrite[] writes =
        [
            PatientEhr(Guid.NewGuid(), Guid.NewGuid()),
            PatientEhr(Guid.NewGuid(), Guid.NewGuid()) with { IngestedSource = source.Resource },
            PatientEhr(Guid.NewGuid(), Guid.NewGuid()) with { ExpectedSubject = Patient, ExpectedSubjectLink = link },
        ];
        IngestionWrite?[] ingestions = [TestWrites.Ingestion(source, checkpoint: Checkpoint), null, null];
        for (int i = 0; i < writes.Length; i++)
        {
            (await stores.UnitOfWork.CommitAsync(Tenant1, writes[i], ingestions[i], CancellationToken.None))
                .ShouldBe(new CommitResult.SourcePurged(PatientSource), $"write {i}");
            (await stores.Ehrs.GetAsync(Tenant1, writes[i].EhrId, CancellationToken.None)).ShouldBeNull($"write {i}");
            (await stores.Contributions.ExistsAsync(Tenant1, writes[i].Uid, CancellationToken.None)).ShouldBeFalse($"write {i}");
        }

        (await stores.Subjects.FindEhrIdAsync(Tenant1, Patient, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, source, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBeNull();

        // Another Patient's new EHR is ingested; a REST write (no marker) for the erased Patient is not checked.
        await CommitAsync(stores, Tenant1, PatientEhr(Guid.NewGuid(), Guid.NewGuid(), OtherPatient), TestWrites.Ingestion(TestWrites.SourceVersion("obs-other", "1")));
        ContributionWrite rest = PatientEhr(Guid.NewGuid(), Guid.NewGuid());
        await CommitAsync(stores, Tenant1, rest);
        (await stores.Subjects.FindEhrIdAsync(Tenant1, Patient, CancellationToken.None)).ShouldBe(rest.EhrId);
    }

    [Fact]
    public async Task GivenUnsettledReceiptsTheEhrPurgeCouldNotAttribute_WhenTheirVersionsAreRetriedForTheErasedPatient_ThenEachRefusalRemovesItsOwnReceiptOnly()
    {
        // The sync job failed two versions of sources never committed (no association, no receipt committed), so the purge
        // of the Patient's EHR cannot attribute them and keeps them. A retry is refused for the erased Patient, and the
        // refusal removes the retried version's own receipt, nothing else.
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        (EhrIds erased, _) = await CreatePatientEhrAsync(stores, Tenant1);
        SourceVersionKey pending = TestWrites.SourceVersion("obs-p", "1");
        SourceVersionKey failed = TestWrites.SourceVersion("obs-f", "1");
        SourceVersionKey untouched = TestWrites.SourceVersion("obs-u", "1");
        (await stores.Ingestion.RecordFailureAsync(Tenant1, pending, "refused", 3, CancellationToken.None)).State.ShouldBe(ReceiptState.Pending);
        (await stores.Ingestion.RecordFailureAsync(Tenant1, failed, "refused", 1, CancellationToken.None)).State.ShouldBe(ReceiptState.Failed);
        (await stores.Ingestion.RecordFailureAsync(Tenant1, untouched, "refused", 3, CancellationToken.None)).State.ShouldBe(ReceiptState.Pending);
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(erased.EhrId))).ShouldBeOfType<PurgeResult.Purged>().Counts.Receipts.ShouldBe(0);
        (await stores.Ingestion.GetReceiptAsync(Tenant1, pending, CancellationToken.None)).ShouldNotBeNull();

        foreach (SourceVersionKey retried in (SourceVersionKey[])[pending, failed])
        {
            ContributionWrite write = PatientEhr(Guid.NewGuid(), Guid.NewGuid());

            (await stores.UnitOfWork.CommitAsync(Tenant1, write, TestWrites.Ingestion(retried, checkpoint: Checkpoint), CancellationToken.None))
                .ShouldBe(new CommitResult.SourcePurged(PatientSource));

            (await stores.Ingestion.GetReceiptAsync(Tenant1, retried, CancellationToken.None)).ShouldBeNull();
            (await stores.Ehrs.GetAsync(Tenant1, write.EhrId, CancellationToken.None)).ShouldBeNull();
            (await stores.Contributions.ExistsAsync(Tenant1, write.Uid, CancellationToken.None)).ShouldBeFalse();
        }

        (await stores.Ingestion.GetReceiptAsync(Tenant1, untouched, CancellationToken.None)).ShouldNotBeNull().State.ShouldBe(ReceiptState.Pending);
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBeNull();

        // A version committed elsewhere keeps its committed receipt when a retry of it is refused for the erased Patient.
        EhrIds other = await CreateEhrAsync(stores, Tenant1, SubjectB);
        var composition = Guid.NewGuid();
        SourceVersionKey committed = TestWrites.SourceVersion("obs-c", "1");
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(other.EhrId, composition, TestRm.At(1)), TestWrites.Ingestion(committed, other.EhrId, composition));
        (await stores.UnitOfWork.CommitAsync(Tenant1, PatientEhr(Guid.NewGuid(), Guid.NewGuid()), TestWrites.Ingestion(committed), CancellationToken.None))
            .ShouldBe(new CommitResult.SourcePurged(PatientSource));
        (await stores.Ingestion.GetReceiptAsync(Tenant1, committed, CancellationToken.None)).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenAnErasedSourceAndAnErasedPatient_WhenANewEhrIngestsTheSource_ThenTheReceiptsSourceIsTheOneNamed()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        (EhrIds erased, _) = await CreatePatientEhrAsync(stores, Tenant1);
        var composition = Guid.NewGuid();
        SourceVersionKey source = TestWrites.SourceVersion("obs-1", "1");
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(erased.EhrId, composition, TestRm.At(1)), TestWrites.Ingestion(source, erased.EhrId, composition));
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(erased.EhrId))).ShouldBeOfType<PurgeResult.Purged>();

        // The receipt is checked before the ingested source and the Patient.
        (await stores.UnitOfWork.CommitAsync(
            Tenant1,
            PatientEhr(Guid.NewGuid(), Guid.NewGuid()) with { IngestedSource = TestWrites.SourceVersion("obs-other").Resource },
            TestWrites.Ingestion(source),
            CancellationToken.None)).ShouldBe(new CommitResult.SourcePurged(source.Resource));
    }

    [Fact]
    public async Task GivenAPurgedSourceWhoseEhrIsGone_WhenItIsIngestedIntoThatEhrAgain_ThenSourcePurgedBeforeEveryOtherPreconditionButAfterTheProgrammerErrors()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        EhrIds other = await CreateEhrAsync(stores, Tenant1, SubjectB);
        var composition = Guid.NewGuid();
        SourceVersionKey source = TestWrites.SourceVersion("obs-1", "1");
        ContributionWrite created = TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(1));
        await CommitAsync(stores, Tenant1, created, TestWrites.Ingestion(source, ehr.EhrId, composition));
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(ehr.EhrId))).ShouldBeOfType<PurgeResult.Purged>();

        // Without the purge this would be EhrNotFound; a reused contribution uid would be ContributionAlreadyExists.
        (await stores.UnitOfWork.CommitAsync(
            Tenant1, TestWrites.UpdateComposition(ehr.EhrId, composition, 2, TestRm.At(2)), TestWrites.Ingestion(source, ehr.EhrId, composition), CancellationToken.None))
            .ShouldBe(new CommitResult.SourcePurged(source.Resource));
        ContributionWrite reused = TestWrites.CreateComposition(other.EhrId, Guid.NewGuid(), TestRm.At(3));
        await CommitAsync(stores, Tenant1, reused);
        (await stores.UnitOfWork.CommitAsync(
            Tenant1, TestWrites.Contribution(other.EhrId, TestRm.At(4), [TestWrites.CreateCompositionVersion(Guid.NewGuid(), TestRm.At(4))], uid: reused.Uid), TestWrites.Ingestion(source), CancellationToken.None))
            .ShouldBe(new CommitResult.SourcePurged(source.Resource));

        // A programmer error still throws first.
        var target = Guid.NewGuid();
        await Should.ThrowAsync<ArgumentException>(() => stores.UnitOfWork.CommitAsync(
            Tenant1, TestWrites.CreateComposition(other.EhrId, target, TestRm.At(5)), TestWrites.Ingestion(source, ehr.EhrId, target), CancellationToken.None));
    }

    [Fact]
    public async Task GivenAnIngestionPlannedAgainstDataPurgedSinceItsReads_WhenCommitted_ThenTheOrdinaryTypedRefusalAndNothingIsApplied()
    {
        // The source survives in the first EHR (its version 1), so only its erased version 2 is digested: a version 3
        // planned against the purged data meets the typed not-found refusals, never an exception.
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds first = await CreateEhrAsync(stores, Tenant1);
        EhrIds second = await CreateEhrAsync(stores, Tenant1, SubjectB);
        Guid kept = Guid.NewGuid(), purgedComposition = Guid.NewGuid(), purgedEhrComposition = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(first.EhrId, kept, TestRm.At(1)), TestWrites.Ingestion(TestWrites.SourceVersion("obs-1", "1"), first.EhrId, kept));
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(first.EhrId, purgedComposition, TestRm.At(2)),
            TestWrites.Ingestion(TestWrites.SourceVersion("obs-1", "2"), first.EhrId, purgedComposition));
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(second.EhrId, purgedEhrComposition, TestRm.At(3)),
            TestWrites.Ingestion(TestWrites.SourceVersion("obs-2", "1"), second.EhrId, purgedEhrComposition));
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(first.EhrId, Guid.NewGuid(), TestRm.At(4)), TestWrites.Ingestion(TestWrites.SourceVersion("obs-2", "2")));
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(first.EhrId, purgedComposition))).ShouldBeOfType<PurgeResult.Purged>();
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(second.EhrId))).ShouldBeOfType<PurgeResult.Purged>();
        SourceVersionKey update = TestWrites.SourceVersion("obs-1", "3");
        SourceVersionKey moved = TestWrites.SourceVersion("obs-2", "3");
        ContributionWrite toPurgedComposition = TestWrites.UpdateComposition(first.EhrId, purgedComposition, 2, TestRm.At(5));
        ContributionWrite toPurgedEhr = TestWrites.UpdateComposition(second.EhrId, purgedEhrComposition, 2, TestRm.At(5));

        (await stores.UnitOfWork.CommitAsync(Tenant1, toPurgedComposition, TestWrites.Ingestion(update, first.EhrId, purgedComposition), CancellationToken.None))
            .ShouldBe(new CommitResult.VersionedObjectNotFound(purgedComposition));
        (await stores.UnitOfWork.CommitAsync(Tenant1, toPurgedEhr, TestWrites.Ingestion(moved, second.EhrId, purgedEhrComposition), CancellationToken.None))
            .ShouldBe(new CommitResult.EhrNotFound(second.EhrId));

        await AssertNothingIngestedAsync(stores, first.EhrId, toPurgedComposition, purgedComposition, update);
        await AssertNothingIngestedAsync(stores, second.EhrId, toPurgedEhr, purgedEhrComposition, moved);
        (await stores.Ingestion.GetAssociationAsync(Tenant1, update.Resource, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetAssociationAsync(Tenant1, moved.Resource, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnErasedSourceVersion_WhenAFailureIsRecordedForIt_ThenItThrowsAndRecordsNothingWhileOtherVersionsAreRecorded()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        Guid kept = Guid.NewGuid(), erasedVersion = Guid.NewGuid(), whole = Guid.NewGuid();
        SourceVersionKey version1 = TestWrites.SourceVersion("obs-1", "1");
        SourceVersionKey version2 = TestWrites.SourceVersion("obs-1", "2");
        SourceVersionKey purgedSource = TestWrites.SourceVersion("obs-2", "1");
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, kept, TestRm.At(1)), TestWrites.Ingestion(version1, ehr.EhrId, kept));
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, erasedVersion, TestRm.At(2)), TestWrites.Ingestion(version2));
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, whole, TestRm.At(3)), TestWrites.Ingestion(purgedSource, ehr.EhrId, whole));
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, erasedVersion))).ShouldBeOfType<PurgeResult.Purged>();
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, whole))).ShouldBeOfType<PurgeResult.Purged>();

        foreach (SourceVersionKey erased in (SourceVersionKey[])[version2, purgedSource, TestWrites.SourceVersion("obs-2", "5")])
        {
            SourcePurgedException refused = await Should.ThrowAsync<SourcePurgedException>(
                () => stores.Ingestion.RecordFailureAsync(Tenant1, erased, "refused", 3, CancellationToken.None));

            refused.Message.ShouldNotContain(erased.Resource.LogicalId);
            (await stores.Ingestion.GetReceiptAsync(Tenant1, erased, CancellationToken.None)).ShouldBeNull();
        }

        (await stores.Ingestion.RecordFailureAsync(Tenant1, TestWrites.SourceVersion("obs-1", "3"), "refused", 3, CancellationToken.None))
            .State.ShouldBe(ReceiptState.Pending);
        (await stores.Ingestion.RecordFailureAsync(Tenant1, version1, "refused", 3, CancellationToken.None)).State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenARotatedKey_WhenAPurgedSourceIsIngestedOrItsFailureRecorded_ThenItIsStillRefusedAndAForgottenKeyFailsClosed()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        (EhrIds patientEhr, _) = await CreatePatientEhrAsync(stores, Tenant1);
        var composition = Guid.NewGuid();
        SourceVersionKey source = TestWrites.SourceVersion("obs-1", "1");
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(patientEhr.EhrId, composition, TestRm.At(1)), TestWrites.Ingestion(source, patientEhr.EhrId, composition));
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Ehr(patientEhr.EhrId))).ShouldBeOfType<PurgeResult.Purged>();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectB);
        _keys.Rotate(TestPurgeKeyProvider.SecondKey);
        var again = Guid.NewGuid();
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, again, TestRm.At(2));

        (await stores.UnitOfWork.CommitAsync(Tenant1, write, TestWrites.Ingestion(source, ehr.EhrId, again), CancellationToken.None))
            .ShouldBe(new CommitResult.SourcePurged(source.Resource));
        (await stores.UnitOfWork.CommitAsync(Tenant1, PatientEhr(Guid.NewGuid(), Guid.NewGuid()), TestWrites.Ingestion(TestWrites.SourceVersion("obs-2")), CancellationToken.None))
            .ShouldBe(new CommitResult.SourcePurged(PatientSource));
        await Should.ThrowAsync<SourcePurgedException>(() => stores.Ingestion.RecordFailureAsync(Tenant1, source, "refused", 3, CancellationToken.None));

        // The key the digests were made with is gone: every check fails closed and nothing is applied, even for a source
        // never purged, since the store cannot tell it apart.
        _keys.Forget(TestPurgeKeyProvider.FirstKey.KeyId);
        SourceVersionKey fresh = TestWrites.SourceVersion("obs-3", "1");
        await Should.ThrowAsync<PurgeKeyUnavailableException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, write, TestWrites.Ingestion(fresh, ehr.EhrId, again), CancellationToken.None));
        await Should.ThrowAsync<PurgeKeyUnavailableException>(() => stores.Ingestion.RecordFailureAsync(Tenant1, fresh, "refused", 3, CancellationToken.None));
        await AssertNothingIngestedAsync(stores, ehr.EhrId, write, again, fresh);

        // A contribution without an ingestion marker needs no key.
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(3)));
    }

    [Fact]
    public async Task GivenASourceErasedUnderOneKeyAndAnotherRetainedKeyMissing_WhenItIsCheckedOrIngested_ThenEveryCheckFailsClosedEvenThoughItMatches()
    {
        // The source's digest is under the first key, which is still retained; the second key, under which another purge
        // made its digests, is gone. A match under the first must not hide the missing second.
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        SourceVersionKey erased = TestWrites.SourceVersion("obs-1", "1");
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, first, TestRm.At(1)), TestWrites.Ingestion(erased, ehr.EhrId, first));
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, second, TestRm.At(2)), TestWrites.Ingestion(TestWrites.SourceVersion("obs-2", "1"), ehr.EhrId, second));
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, first))).ShouldBeOfType<PurgeResult.Purged>();
        _keys.Rotate(TestPurgeKeyProvider.SecondKey);
        (await PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, second))).ShouldBeOfType<PurgeResult.Purged>();
        _keys.Forget(TestPurgeKeyProvider.SecondKey.KeyId);
        IPhysicalDelete purge = Purge(stores);
        var again = Guid.NewGuid();
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, again, TestRm.At(3));

        await Should.ThrowAsync<PurgeKeyUnavailableException>(() => purge.IsSourceTombstonedAsync(Tenant1, erased.Resource, CancellationToken.None));
        await Should.ThrowAsync<PurgeKeyUnavailableException>(() => purge.IsSourceVersionTombstonedAsync(Tenant1, erased, CancellationToken.None));
        await Should.ThrowAsync<PurgeKeyUnavailableException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, write, TestWrites.Ingestion(erased, ehr.EhrId, again), CancellationToken.None));
        await Should.ThrowAsync<PurgeKeyUnavailableException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, write with { IngestedSource = erased.Resource }, null, CancellationToken.None));
        await Should.ThrowAsync<PurgeKeyUnavailableException>(() => stores.Ingestion.RecordFailureAsync(Tenant1, erased, "refused", 3, CancellationToken.None));
        await AssertNothingIngestedAsync(stores, ehr.EhrId, write, again, erased);
    }

    [Fact]
    public async Task GivenNoPurgeKeyAndNoTombstone_WhenSourcesAreIngested_ThenEveryIngestionWorksWithoutNeedingAKey()
    {
        _keys.Forget(TestPurgeKeyProvider.FirstKey.KeyId);
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var composition = Guid.NewGuid();
        var link = new SubjectLinkIdentity(Patient, SubjectLinkIdentity.FhirPatientScheme, SubjectLinkIdentity.FhirPatientPartyType);

        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(1)), TestWrites.Ingestion(TestWrites.SourceVersion(), ehr.EhrId, composition));
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(2)) with { IngestedSource = TestWrites.SourceVersion("obs-2").Resource });
        await CommitAsync(
            stores,
            Tenant1,
            PatientEhr(Guid.NewGuid(), Guid.NewGuid()) with { ExpectedSubject = Patient, ExpectedSubjectLink = link },
            TestWrites.Ingestion(TestWrites.SourceVersion("obs-3")));
        (await stores.Ingestion.RecordFailureAsync(Tenant1, TestWrites.SourceVersion("obs-4"), "refused", 3, CancellationToken.None)).State.ShouldBe(ReceiptState.Pending);
    }

    [Fact]
    public async Task GivenAPurgeAndAnIngestionOfTheSameSourceStartedTogether_WhenBothComplete_ThenTheIngestionWasPurgedOrRefusedAndNothingSurvives()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
            var composition = Guid.NewGuid();
            SourceVersionKey version1 = TestWrites.SourceVersion($"race-{iteration}", "1");
            SourceVersionKey version2 = TestWrites.SourceVersion($"race-{iteration}", "2");
            await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(1)), TestWrites.Ingestion(version1, ehr.EhrId, composition));
            ContributionWrite update = TestWrites.UpdateComposition(ehr.EhrId, composition, 2, TestRm.At(2));

            (PurgeResult purged, CommitResult committed) = await RaceAsync(
                iteration,
                () => PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, composition)),
                () => stores.UnitOfWork.CommitAsync(Tenant1, update, TestWrites.Ingestion(version2, ehr.EhrId, composition), CancellationToken.None));

            PurgeCounts counts = purged.ShouldBeOfType<PurgeResult.Purged>($"iteration {iteration}").Counts;
            if (committed is CommitResult.Committed)
            {
                counts.Receipts.ShouldBe(2, $"iteration {iteration}");
            }
            else
            {
                committed.ShouldBe(new CommitResult.SourcePurged(version1.Resource), $"iteration {iteration}");
                counts.Receipts.ShouldBe(1, $"iteration {iteration}");
            }

            (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, composition, CancellationToken.None)).ShouldBeEmpty($"iteration {iteration}");
            (await stores.Ingestion.GetReceiptAsync(Tenant1, version2, CancellationToken.None)).ShouldBeNull($"iteration {iteration}");
            (await stores.Ingestion.GetAssociationAsync(Tenant1, version2.Resource, CancellationToken.None)).ShouldBeNull($"iteration {iteration}");
            (await Purge(stores).IsSourceVersionTombstonedAsync(Tenant1, version2, CancellationToken.None)).ShouldBeTrue($"iteration {iteration}");
        }
    }

    [Fact]
    public async Task GivenAPurgeAndAFailureRecordOfTheSameSourceStartedTogether_WhenBothComplete_ThenNoReceiptOfTheSourceRemains()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
            var composition = Guid.NewGuid();
            SourceVersionKey version1 = TestWrites.SourceVersion($"race-{iteration}", "1");
            SourceVersionKey version2 = TestWrites.SourceVersion($"race-{iteration}", "2");
            await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(1)), TestWrites.Ingestion(version1, ehr.EhrId, composition));

            // One attempt makes the receipt Failed (a Pending one would block the purge): the purge removes it with the
            // source's association, or the failure is refused once the source is erased.
            (PurgeResult purged, bool recorded) = await RaceAsync(
                iteration,
                () => PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, composition)),
                async () =>
                {
                    try
                    {
                        (await stores.Ingestion.RecordFailureAsync(Tenant1, version2, "refused", 1, CancellationToken.None)).State.ShouldBe(ReceiptState.Failed);
                        return true;
                    }
                    catch (SourcePurgedException)
                    {
                        return false;
                    }
                });

            purged.ShouldBeOfType<PurgeResult.Purged>($"iteration {iteration}").Counts.Receipts.ShouldBe(recorded ? 2 : 1, $"iteration {iteration}");
            (await stores.Ingestion.GetReceiptAsync(Tenant1, version2, CancellationToken.None)).ShouldBeNull($"iteration {iteration}");
        }
    }

    [Fact]
    public async Task GivenAPurgeAndAReplayOfACommittedReceiptStartedTogether_WhenBothComplete_ThenTheReplayIsAnsweredOrRefusedAndNeverCommits()
    {
        OpenEhrStoreSet stores = await CreatePurgeStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
            var composition = Guid.NewGuid();
            SourceVersionKey version1 = TestWrites.SourceVersion($"race-{iteration}", "1");
            await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, composition, TestRm.At(1)), TestWrites.Ingestion(version1, ehr.EhrId, composition));
            ContributionWrite replay = TestWrites.UpdateComposition(ehr.EhrId, composition, 2, TestRm.At(2));

            (PurgeResult purged, CommitResult replayed) = await RaceAsync(
                iteration,
                () => PurgeAsync(stores, Tenant1, PurgeTarget.Composition(ehr.EhrId, composition)),
                () => stores.UnitOfWork.CommitAsync(Tenant1, replay, TestWrites.Ingestion(version1, ehr.EhrId, composition), CancellationToken.None));

            purged.ShouldBeOfType<PurgeResult.Purged>($"iteration {iteration}").Counts.Versions.ShouldBe(1, $"iteration {iteration}");
            replayed.ShouldBeOneOf(
                [new CommitResult.ReceiptAlreadyCommitted(version1), new CommitResult.SourcePurged(version1.Resource)], $"iteration {iteration}");
            (await stores.Contributions.ExistsAsync(Tenant1, replay.Uid, CancellationToken.None)).ShouldBeFalse($"iteration {iteration}");
            (await stores.Ingestion.GetReceiptAsync(Tenant1, version1, CancellationToken.None)).ShouldBeNull($"iteration {iteration}");
        }
    }

    // Nothing of the refused write was applied: no contribution, no version of the object it wrote, no receipt or
    // association of its source, and no checkpoint of the source endpoint (no test of this part advances one).
    // Every caller's object is new or purged, so it has no version.
    private async Task AssertNothingIngestedAsync(
        OpenEhrStoreSet stores, Guid ehrId, ContributionWrite write, Guid versionedObjectUid, SourceVersionKey source)
    {
        (await stores.Contributions.ExistsAsync(Tenant1, write.Uid, CancellationToken.None)).ShouldBeFalse();
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehrId, versionedObjectUid, CancellationToken.None)).ShouldBeEmpty();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, source, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBeNull();
    }
}
