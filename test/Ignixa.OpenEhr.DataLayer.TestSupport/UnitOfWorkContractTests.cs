// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>Contract of <see cref="IOpenEhrUnitOfWork"/>: EHR creation, version chains, preconditions, subject links, atomicity.</summary>
public abstract class UnitOfWorkContractTests : OpenEhrStoreContractTestBase
{
    [Fact]
    public async Task GivenNewEhrContribution_WhenCommitted_ThenEhrStatusVersionOneAndContributionAreStored()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        var statusUid = Guid.NewGuid();
        var contributionUid = Guid.NewGuid();
        DateTimeOffset time = TestRm.At(5);
        ContributionWrite write = TestWrites.Contribution(
            ehrId,
            time,
            [TestWrites.CreateEhrStatusVersion(statusUid, SubjectA, time)],
            new NewEhrWrite(ehrId, TestRm.SystemId, time),
            contributionUid);

        CommitResult.Committed committed = await CommitAsync(stores, Tenant1, write);

        committed.Contribution.Uid.ShouldBe(contributionUid);
        committed.Contribution.EhrId.ShouldBe(ehrId);
        committed.Contribution.TimeCommitted.ShouldBe(time);
        committed.Contribution.Versions.Select(v => (v.Uid.Value, v.Kind)).ShouldBe([(VersionText(statusUid, 1), VersionedObjectKind.EhrStatus)]);
        (await stores.Ehrs.GetAsync(Tenant1, ehrId, CancellationToken.None))
            .ShouldBe(new EhrRecord(ehrId, TestRm.SystemId, time, statusUid));
        VersionRecord status = (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehrId, statusUid, CancellationToken.None))
            .ShouldNotBeNull();
        status.Version.ShouldBe(1);
        status.Kind.ShouldBe(VersionedObjectKind.EhrStatus);
        status.Uid.Value.ShouldBe(VersionText(statusUid, 1));
        status.PrecedingVersionUid.ShouldBeNull();
        status.ContributionUid.ShouldBe(contributionUid);
        status.LifecycleState.ShouldBe(OpenEhrTerms.Complete);
        status.TimeCommitted.ShouldBe(time);
        status.Data.ShouldBeOfType<EhrStatus>();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehrId);
    }

    [Fact]
    public async Task GivenExistingEhrId_WhenNewEhrIsCommitted_ThenEhrAlreadyExistsAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds existing = await CreateEhrAsync(stores, Tenant1);
        var otherStatusUid = Guid.NewGuid();
        var contributionUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.Contribution(
            existing.EhrId,
            TestRm.At(2),
            [TestWrites.CreateEhrStatusVersion(otherStatusUid, null, TestRm.At(2))],
            new NewEhrWrite(existing.EhrId, TestRm.SystemId, TestRm.At(2)),
            contributionUid);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.EhrAlreadyExists(existing.EhrId));
        (await stores.Ehrs.GetAsync(Tenant1, existing.EhrId, CancellationToken.None))!.EhrStatusUid.ShouldBe(existing.StatusUid);
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, existing.EhrId, otherStatusUid, CancellationToken.None))
            .ShouldBeNull();
        (await stores.Contributions.GetAsync(Tenant1, existing.EhrId, contributionUid, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenSubjectLinkedToAnotherEhr_WhenNewEhrWithTheSameSubjectIsCommitted_ThenSubjectAlreadyLinkedAndNoEhrIsCreated()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds first = await CreateEhrAsync(stores, Tenant1, SubjectA);
        var secondEhrId = Guid.NewGuid();
        var secondStatusUid = Guid.NewGuid();

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            TestWrites.NewEhr(secondEhrId, secondStatusUid, SubjectA, TestRm.At(2)),
            null,
            CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectAlreadyLinked(SubjectA, first.EhrId));
        (await stores.Ehrs.GetAsync(Tenant1, secondEhrId, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, secondEhrId, secondStatusUid, CancellationToken.None))
            .ShouldBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(first.EhrId);
    }

    [Fact]
    public async Task GivenEhrStatusUpdates_WhenSubjectChangesAndIsCleared_ThenTheLinkFollows()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);

        await CommitAsync(stores, Tenant1, TestWrites.UpdateEhrStatus(ehr.EhrId, ehr.StatusUid, 2, SubjectB, TestRm.At(2)));

        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectB, CancellationToken.None)).ShouldBe(ehr.EhrId);

        await CommitAsync(stores, Tenant1, TestWrites.UpdateEhrStatus(ehr.EhrId, ehr.StatusUid, 3, null, TestRm.At(3)));

        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectB, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenEhrStatusUpdate_WhenSubjectIsUnchanged_ThenItCommits()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);

        await CommitAsync(stores, Tenant1, TestWrites.UpdateEhrStatus(ehr.EhrId, ehr.StatusUid, 2, SubjectA, TestRm.At(2)));

        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehr.EhrId);
    }

    [Fact]
    public async Task GivenSubjectLinkedToAnotherEhr_WhenEhrStatusIsUpdatedToThatSubject_ThenSubjectAlreadyLinkedAndNothingChanges()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds first = await CreateEhrAsync(stores, Tenant1, SubjectA);
        EhrIds second = await CreateEhrAsync(stores, Tenant1, SubjectB);

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            TestWrites.UpdateEhrStatus(second.EhrId, second.StatusUid, 2, SubjectA, TestRm.At(3)),
            null,
            CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectAlreadyLinked(SubjectA, first.EhrId));
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, second.EhrId, second.StatusUid, CancellationToken.None))!
            .Version.ShouldBe(1);
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(first.EhrId);
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectB, CancellationToken.None)).ShouldBe(second.EhrId);
    }

    [Fact]
    public async Task GivenEhrStatusNamingASubject_WhenTheNewEhrIsCommitted_ThenItIsLinkedToTheSubjectTheStatusNamesAndNoOther()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();

        await CommitAsync(stores, Tenant1, NewEhrWithStatus(ehrId, TestRm.EhrStatus(SubjectA)));

        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehrId);
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectB, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenSubjectLinkedToAnotherEhr_WhenANewEhrIsCommittedWithAStatusNamingIt_ThenSubjectAlreadyLinkedAndNoEhrIsCreated()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var firstEhrId = Guid.NewGuid();
        var secondEhrId = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, NewEhrWithStatus(firstEhrId, TestRm.EhrStatus(SubjectA)));

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1, NewEhrWithStatus(secondEhrId, TestRm.EhrStatus(SubjectA)), null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectAlreadyLinked(SubjectA, firstEhrId));
        (await stores.Ehrs.GetAsync(Tenant1, secondEhrId, CancellationToken.None)).ShouldBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(firstEhrId);
    }

    [Fact]
    public async Task GivenEhrStatusChangedToAnotherSubjectAfterTheWriteWasBuilt_WhenCommitted_ThenTheLinkIsTheSubjectTheStoredStatusNames()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        EhrStatus status = TestRm.EhrStatus(SubjectA);
        ContributionWrite write = NewEhrWithStatus(ehrId, status);

        status.Subject!.ExternalRef!.Id!.Value = SubjectB.Id;
        await CommitAsync(stores, Tenant1, write);

        await AssertLinkFollowsTheStoredStatusAsync(
            stores, Tenant1, ehrId, write.Versions[0].VersionedObjectUid, SubjectA, SubjectB);
    }

    [Fact]
    public async Task GivenEhrStatusSubjectMadeHalfSpecifiedAfterTheWriteWasBuilt_WhenCommitted_ThenThrowsArgumentExceptionAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        EhrStatus status = TestRm.EhrStatus(SubjectA);
        ContributionWrite write = NewEhrWithStatus(ehrId, status);

        status.Subject!.ExternalRef!.Namespace = null;

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None));
        (await stores.Ehrs.GetAsync(Tenant1, ehrId, CancellationToken.None)).ShouldBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBeNull();
    }

    // The stored content's uid is the version uid (ADR 2612): a store refuses content whose root uid disagrees with it,
    // whatever changed it after the write was built, rather than storing it or stamping it silently.
    [Theory]
    [InlineData(ContentUidChange.AnotherObjectsVersion)]
    [InlineData(ContentUidChange.Removed)]
    [InlineData(ContentUidChange.HierObjectIdWithTheVersionUidText)]
    public async Task GivenCompositionWhoseUidIsChangedAfterTheWriteWasBuilt_WhenCommitted_ThenThrowsArgumentExceptionAndNothingIsApplied(
        ContentUidChange change)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        EhrRecord before = (await stores.Ehrs.GetAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldNotBeNull();
        var compositionUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1));

        ChangeContentUid(write.Versions[0], change);

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None));
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.ExistsAsync(Tenant1, write.Uid, CancellationToken.None)).ShouldBeFalse();
        (await stores.Ehrs.GetAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBe(before);
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, ehr.StatusUid, CancellationToken.None))
            .ShouldNotBeNull().Version.ShouldBe(1);
    }

    [Theory]
    [InlineData(ContentUidChange.AnotherObjectsVersion)]
    [InlineData(ContentUidChange.PrecedingVersion)]
    [InlineData(ContentUidChange.Removed)]
    public async Task GivenEhrStatusWhoseUidIsChangedAfterTheWriteWasBuilt_WhenCommitted_ThenThrowsArgumentExceptionAndNothingIsApplied(
        ContentUidChange change)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        ContributionWrite write = TestWrites.UpdateEhrStatus(ehr.EhrId, ehr.StatusUid, 2, SubjectB, TestRm.At(1));

        ChangeContentUid(write.Versions[0], change);

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None));
        VersionRecord status = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehr.EhrId, ehr.StatusUid, CancellationToken.None)).ShouldNotBeNull();
        status.Version.ShouldBe(1);
        (await stores.Contributions.ExistsAsync(Tenant1, write.Uid, CancellationToken.None)).ShouldBeFalse();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehr.EhrId);
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectB, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenNewEhrWhoseStatusUidIsRemovedAfterTheWriteWasBuilt_WhenCommitted_ThenThrowsArgumentExceptionAndNoEhrIsCreated()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        ContributionWrite write = NewEhrWithStatus(ehrId, TestRm.EhrStatus(SubjectA));

        ChangeContentUid(write.Versions[0], ContentUidChange.Removed);

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None));
        (await stores.Ehrs.GetAsync(Tenant1, ehrId, CancellationToken.None)).ShouldBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.ExistsAsync(Tenant1, write.Uid, CancellationToken.None)).ShouldBeFalse();
    }

    // SQL Server's '=' ignores trailing spaces (even under a BIN2 collation), so a SQL store must compare these keys
    // another way (a length check, or a varbinary or hash column).
    [Theory]
    [InlineData("test-ns", "subject-a ")]
    [InlineData("test-ns ", "subject-a")]
    public async Task GivenSubjectKeysDifferingOnlyByATrailingSpace_WhenEachIsLinkedToAnEhr_ThenEachIsFoundAsItsOwnSubject(
        string @namespace, string id)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var spaced = new SubjectKey(@namespace, id);
        EhrIds plain = await CreateEhrAsync(stores, Tenant1, SubjectA);
        (await stores.Subjects.FindEhrIdAsync(Tenant1, spaced, CancellationToken.None)).ShouldBeNull();

        EhrIds other = await CreateEhrAsync(stores, Tenant1, spaced, minutes: 1);

        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(plain.EhrId);
        (await stores.Subjects.FindEhrIdAsync(Tenant1, spaced, CancellationToken.None)).ShouldBe(other.EhrId);
    }

    [Fact]
    public async Task GivenCompositionVersions_WhenUpdatedTwice_ThenTheChainRunsOneToThree()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid, minutes: 1);

        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2), "second"));
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 3, TestRm.At(3), "third"));

        VersionRecord latest = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
        latest.Version.ShouldBe(3);
        latest.Uid.Value.ShouldBe(VersionText(compositionUid, 3));
        latest.PrecedingVersionUid!.Value.ShouldBe(VersionText(compositionUid, 2));
        latest.Kind.ShouldBe(VersionedObjectKind.Composition);
        latest.Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("third");
    }

    [Fact]
    public async Task GivenStaleExpectedPreceding_WhenUpdateIsCommitted_ThenVersionConflictWithLatestAndNothingChanges()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2), "second"));
        ContributionWrite stale = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(3),
            [TestWrites.UpdateCompositionVersion(compositionUid, 3, TestRm.At(3), "stale", TestRm.VersionId(compositionUid, 1))]);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, stale, null, CancellationToken.None);

        CommitResult.VersionConflict conflict = result.ShouldBeOfType<CommitResult.VersionConflict>();
        conflict.VersionedObjectUid.ShouldBe(compositionUid);
        conflict.LatestVersionUid.Value.ShouldBe(VersionText(compositionUid, 2));
        VersionRecord latest = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
        latest.Version.ShouldBe(2);
        (await stores.Contributions.GetAsync(Tenant1, ehr.EhrId, stale.Uid, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenExpectedPrecedingDifferingFromTheLatestOnlyInSystemIdCase_WhenUpdateIsCommitted_ThenVersionConflict()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        ObjectVersionId otherCase = TestRm.VersionId(compositionUid, 1, TestRm.SystemId.ToUpperInvariant());
        ContributionWrite update = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(2),
            [TestWrites.UpdateCompositionVersion(compositionUid, 2, TestRm.At(2), expectedPreceding: otherCase)]);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, update, null, CancellationToken.None);

        CommitResult.VersionConflict conflict = result.ShouldBeOfType<CommitResult.VersionConflict>();
        conflict.LatestVersionUid.Value.ShouldBe(VersionText(compositionUid, 1));
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))!
            .Version.ShouldBe(1);
    }

    [Fact]
    public async Task GivenUnknownVersionedObject_WhenUpdateIsCommitted_ThenVersionedObjectNotFound()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var unknownUid = Guid.NewGuid();

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            TestWrites.UpdateComposition(ehr.EhrId, unknownUid, 2, TestRm.At(2)),
            null,
            CancellationToken.None);

        result.ShouldBe(new CommitResult.VersionedObjectNotFound(unknownUid));
    }

    [Fact]
    public async Task GivenNonLatestExpectedPreceding_WhenDeleteIsCommitted_ThenNotLatestWithLatestVersion()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2)));
        ContributionWrite delete = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(3),
            [TestWrites.DeleteCompositionVersion(compositionUid, 3, TestRm.At(3), TestRm.VersionId(compositionUid, 1))]);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, delete, null, CancellationToken.None);

        CommitResult.NotLatest notLatest = result.ShouldBeOfType<CommitResult.NotLatest>();
        notLatest.VersionedObjectUid.ShouldBe(compositionUid);
        notLatest.LatestVersionUid.Value.ShouldBe(VersionText(compositionUid, 2));
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))!
            .IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenDeletedComposition_WhenDeletedAgainWithItsLatestUid_ThenAlreadyDeletedAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        await CommitAsync(stores, Tenant1, TestWrites.DeleteComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2)));
        ContributionWrite again = TestWrites.DeleteComposition(ehr.EhrId, compositionUid, 3, TestRm.At(3));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, again, null, CancellationToken.None);

        AlreadyDeletedLatestUid(result, compositionUid).ShouldBe(VersionText(compositionUid, 2));
        IReadOnlyList<VersionRecord> versions = await stores.VersionedObjects.GetVersionsAsync(
            Tenant1, ehr.EhrId, compositionUid, CancellationToken.None);
        versions.Select(v => v.Uid.Value).ShouldBe([VersionText(compositionUid, 1), VersionText(compositionUid, 2)]);
        (await stores.Contributions.GetAsync(Tenant1, ehr.EhrId, again.Uid, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenDeletedComposition_WhenDeletedAgainWithAStaleUid_ThenNotLatestRatherThanAlreadyDeleted()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        await CommitAsync(stores, Tenant1, TestWrites.DeleteComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2)));
        ContributionWrite stale = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(3),
            [TestWrites.DeleteCompositionVersion(compositionUid, 2, TestRm.At(3), TestRm.VersionId(compositionUid, 1))]);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, stale, null, CancellationToken.None);

        CommitResult.NotLatest notLatest = result.ShouldBeOfType<CommitResult.NotLatest>();
        notLatest.LatestVersionUid.Value.ShouldBe(VersionText(compositionUid, 2));
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).Count.ShouldBe(2);
    }

    // Chronology is a programmer error, so once the selector matches the latest version it outranks AlreadyDeleted.
    [Fact]
    public async Task GivenDeletedComposition_WhenDeletedAgainWithItsLatestUidEarlierThanTheDeletion_ThenThrowsArgumentExceptionAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        await CommitAsync(stores, Tenant1, TestWrites.DeleteComposition(ehr.EhrId, compositionUid, 2, TestRm.At(5)));
        ContributionWrite backdated = TestWrites.DeleteComposition(ehr.EhrId, compositionUid, 3, TestRm.At(4));

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, backdated, null, CancellationToken.None));

        await AssertNotAppliedAsync(stores, ehr.EhrId, backdated.Uid, compositionUid, latestVersion: 2);
    }

    // The stale check still comes first: chronology is only checked against a predecessor known to be the latest.
    [Fact]
    public async Task GivenDeletedComposition_WhenDeletedAgainWithAStaleUidEarlierThanTheDeletion_ThenNotLatest()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        await CommitAsync(stores, Tenant1, TestWrites.DeleteComposition(ehr.EhrId, compositionUid, 2, TestRm.At(5)));
        ContributionWrite stale = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(4),
            [TestWrites.DeleteCompositionVersion(compositionUid, 2, TestRm.At(4), TestRm.VersionId(compositionUid, 1))]);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, stale, null, CancellationToken.None);

        result.ShouldBeOfType<CommitResult.NotLatest>().LatestVersionUid.Value.ShouldBe(VersionText(compositionUid, 2));
        await AssertNotAppliedAsync(stores, ehr.EhrId, stale.Uid, compositionUid, latestVersion: 2);
    }

    [Fact]
    public async Task GivenComposition_WhenDeleted_ThenADeletedVersionWithoutDataIsAdded()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);

        await CommitAsync(stores, Tenant1, TestWrites.DeleteComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2)));

        VersionRecord latest = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
        latest.Version.ShouldBe(2);
        latest.Data.ShouldBeNull();
        latest.LifecycleState.ShouldBe("523");
        latest.IsDeleted.ShouldBeTrue();
        latest.PrecedingVersionUid!.Value.ShouldBe(VersionText(compositionUid, 1));
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))
            .Count.ShouldBe(2);
    }

    [Fact]
    public async Task GivenDeletedComposition_WhenUpdated_ThenItIsUndeletedAsANewVersion()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        await CommitAsync(stores, Tenant1, TestWrites.DeleteComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2)));

        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 3, TestRm.At(3), "revived"));

        VersionRecord latest = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
        latest.Version.ShouldBe(3);
        latest.IsDeleted.ShouldBeFalse();
        latest.Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("revived");
    }

    [Fact]
    public async Task GivenExistingVersionedObjectUid_WhenCreateIsCommitted_ThenVersionedObjectAlreadyExistsAndContentIsKept()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1), "original"));

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(2), "duplicate"),
            null,
            CancellationToken.None);

        result.ShouldBe(new CommitResult.VersionedObjectAlreadyExists(compositionUid));
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))!
            .Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("original");
    }

    [Fact]
    public async Task GivenVersionedObjectUidOfAnotherEhr_WhenCreateIsCommitted_ThenVersionedObjectAlreadyExists()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds first = await CreateEhrAsync(stores, Tenant1);
        EhrIds second = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, first.EhrId, compositionUid);

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            TestWrites.CreateComposition(second.EhrId, compositionUid, TestRm.At(2)),
            null,
            CancellationToken.None);

        result.ShouldBe(new CommitResult.VersionedObjectAlreadyExists(compositionUid));
    }

    [Fact]
    public async Task GivenUnknownEhr_WhenContributionIsCommitted_ThenEhrNotFound()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            TestWrites.CreateComposition(ehrId, Guid.NewGuid(), TestRm.At(1)),
            null,
            CancellationToken.None);

        result.ShouldBe(new CommitResult.EhrNotFound(ehrId));
    }

    [Fact]
    public async Task GivenCompositionUid_WhenAnEhrStatusUpdateTargetsIt_ThenKindMismatch()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            TestWrites.UpdateEhrStatus(ehr.EhrId, compositionUid, 2, null, TestRm.At(2)),
            null,
            CancellationToken.None);

        result.ShouldBe(new CommitResult.KindMismatch(compositionUid));
    }

    [Fact]
    public async Task GivenVersionNumberThatSkipsAhead_WhenCommitted_ThenThrowsAndNothingChanges()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        ContributionWrite skipping = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(2),
            [TestWrites.UpdateCompositionVersion(compositionUid, 3, TestRm.At(2), "skips", TestRm.VersionId(compositionUid, 1))]);

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, skipping, null, CancellationToken.None));

        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))!
            .Version.ShouldBe(1);
    }

    [Fact]
    public async Task GivenContributionWithTwoVersions_WhenCommitted_ThenBothAreStoredAndListedInOrder()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var firstUid = Guid.NewGuid();
        var secondUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(2),
            [TestWrites.CreateCompositionVersion(firstUid, TestRm.At(2)), TestWrites.CreateCompositionVersion(secondUid, TestRm.At(2))]);

        CommitResult.Committed committed = await CommitAsync(stores, Tenant1, write);

        committed.Contribution.Versions.Select(v => (v.Uid.Value, v.Kind))
            .ShouldBe([(VersionText(firstUid, 1), VersionedObjectKind.Composition), (VersionText(secondUid, 1), VersionedObjectKind.Composition)]);
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, firstUid, CancellationToken.None))!
            .ContributionUid.ShouldBe(write.Uid);
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, secondUid, CancellationToken.None))!
            .ContributionUid.ShouldBe(write.Uid);
    }

    // Each version keeps its own commit instant, distinct from its sibling's and from the contribution's: a store that
    // recorded the contribution's time on every version would answer the reads at each version's instant wrongly. The
    // update follows a version committed earlier, so the read just before its instant selects that earlier version.
    [Fact]
    public async Task GivenContributionWhoseVersionsHaveDistinctCommitInstants_WhenCommitted_ThenEachVersionKeepsItsOwnInstant()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var updatedUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, updatedUid, minutes: 1);
        var createdUid = Guid.NewGuid();
        DateTimeOffset createdAt = TestRm.At(2);
        DateTimeOffset updatedAt = TestRm.At(3);
        DateTimeOffset contributionAt = TestRm.At(4);
        ContributionWrite write = TestWrites.Contribution(
            ehr.EhrId,
            contributionAt,
            [TestWrites.CreateCompositionVersion(createdUid, createdAt), TestWrites.UpdateCompositionVersion(updatedUid, 2, updatedAt)]);

        await CommitAsync(stores, Tenant1, write);

        VersionRecord created = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehr.EhrId, createdUid, CancellationToken.None)).ShouldNotBeNull();
        created.TimeCommitted.ShouldBe(createdAt);
        AuditTimeCommitted.Matches(created.CommitAudit, createdAt).ShouldBeTrue();
        VersionRecord updated = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehr.EhrId, updatedUid, CancellationToken.None)).ShouldNotBeNull();
        updated.Version.ShouldBe(2);
        updated.TimeCommitted.ShouldBe(updatedAt);
        AuditTimeCommitted.Matches(updated.CommitAudit, updatedAt).ShouldBeTrue();
        (await stores.Contributions.GetAsync(Tenant1, ehr.EhrId, write.Uid, CancellationToken.None))
            .ShouldNotBeNull().TimeCommitted.ShouldBe(contributionAt);

        TimeSpan justBefore = TimeSpan.FromMilliseconds(1);
        (await VersionAtAsync(stores, ehr.EhrId, createdUid, createdAt)).ShouldNotBeNull().Uid.Value.ShouldBe(VersionText(createdUid, 1));
        (await VersionAtAsync(stores, ehr.EhrId, createdUid, createdAt - justBefore)).ShouldBeNull();
        (await VersionAtAsync(stores, ehr.EhrId, updatedUid, updatedAt)).ShouldNotBeNull().Uid.Value.ShouldBe(VersionText(updatedUid, 2));
        (await VersionAtAsync(stores, ehr.EhrId, updatedUid, updatedAt - justBefore)).ShouldNotBeNull().Uid.Value.ShouldBe(VersionText(updatedUid, 1));
    }

    [Fact]
    public async Task GivenCommittedContribution_WhenRead_ThenItCarriesTheAuditAndVersionUids()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(7));
        await CommitAsync(stores, Tenant1, write);

        ContributionRecord contribution = (await stores.Contributions.GetAsync(
            Tenant1, ehr.EhrId, write.Uid, CancellationToken.None)).ShouldNotBeNull();

        contribution.Uid.ShouldBe(write.Uid);
        contribution.EhrId.ShouldBe(ehr.EhrId);
        contribution.TimeCommitted.ShouldBe(TestRm.At(7));
        contribution.Audit.SystemId.ShouldBe(TestRm.SystemId);
        contribution.Audit.Committer.ShouldBeOfType<PartyIdentified>().Name.ShouldBe("Test committer");
        contribution.Audit.ChangeType!.DefiningCode!.CodeString.ShouldBe("249");
        contribution.Versions.Select(v => (v.Uid.Value, v.Kind)).ShouldBe([(VersionText(compositionUid, 1), VersionedObjectKind.Composition)]);
    }

    [Fact]
    public async Task GivenContributionWhoseLastVersionFails_WhenCommitted_ThenNothingFromItIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var existingUid = Guid.NewGuid();
        var newUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, existingUid);
        SourceVersionKey receipt = TestWrites.SourceVersion();
        ContributionWrite write = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(2),
            [
                TestWrites.CreateCompositionVersion(newUid, TestRm.At(2)),
                TestWrites.UpdateCompositionVersion(existingUid, 2, TestRm.At(2), "never", TestRm.VersionId(existingUid, 9)),
            ]);
        IngestionWrite ingestion = TestWrites.Ingestion(receipt, ehr.EhrId, newUid, TestRm.At(2));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, ingestion, CancellationToken.None);

        result.ShouldBeOfType<CommitResult.VersionConflict>();
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, newUid, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, existingUid, CancellationToken.None))!
            .Version.ShouldBe(1);
        (await stores.Contributions.GetAsync(Tenant1, ehr.EhrId, write.Uid, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetAssociationAsync(Tenant1, receipt.Resource, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenNewEhrContributionWhoseLastVersionFails_WhenCommitted_ThenNoEhrOrSubjectLinkIsCreated()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds existing = await CreateEhrAsync(stores, Tenant1);
        var existingCompositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, existing.EhrId, existingCompositionUid);
        var newEhrId = Guid.NewGuid();
        var newStatusUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.Contribution(
            newEhrId,
            TestRm.At(2),
            [
                TestWrites.CreateEhrStatusVersion(newStatusUid, SubjectB, TestRm.At(2)),
                TestWrites.CreateCompositionVersion(existingCompositionUid, TestRm.At(2)),
            ],
            new NewEhrWrite(newEhrId, TestRm.SystemId, TestRm.At(2)));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.VersionedObjectAlreadyExists(existingCompositionUid));
        (await stores.Ehrs.GetAsync(Tenant1, newEhrId, CancellationToken.None)).ShouldBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectB, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, newEhrId, newStatusUid, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenCompositionOfAnotherEhr_WhenUpdateIsCommittedThroughThisEhr_ThenVersionedObjectNotFound()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds owner = await CreateEhrAsync(stores, Tenant1);
        EhrIds other = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, owner.EhrId, compositionUid);

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            TestWrites.UpdateComposition(other.EhrId, compositionUid, 2, TestRm.At(2)),
            null,
            CancellationToken.None);

        result.ShouldBe(new CommitResult.VersionedObjectNotFound(compositionUid));
    }

    [Fact]
    public async Task GivenNewEhrContributionWhoseAuditCannotBeSerialised_WhenCommitted_ThenItThrowsAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        var statusUid = Guid.NewGuid();
        DateTimeOffset time = TestRm.At(1);
        AuditDetails unserialisable = TestRm.Audit(time);

        // An unpaired surrogate is not valid UTF-16 text, so the audit has no JSON form.
        unserialisable.Description = new DvText { Value = "\uD800" };
        var write = new ContributionWrite(
            Guid.NewGuid(),
            ehrId,
            unserialisable,
            time,
            [TestWrites.CreateEhrStatusVersion(statusUid, SubjectA, time)],
            new NewEhrWrite(ehrId, TestRm.SystemId, time));
        SourceVersionKey receipt = TestWrites.SourceVersion();

        await Should.ThrowAsync<Exception>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, write, TestWrites.Ingestion(receipt, ehrId, statusUid, time), CancellationToken.None));

        (await stores.Ehrs.GetAsync(Tenant1, ehrId, CancellationToken.None)).ShouldBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehrId, statusUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.GetAsync(Tenant1, ehrId, write.Uid, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetAssociationAsync(Tenant1, receipt.Resource, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenExistingEhrContributionWithASubjectChangeAndAFailingVersion_WhenCommitted_ThenTheSubjectLinkIsUnchanged()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        ContributionWrite write = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(2),
            [
                TestWrites.UpdateEhrStatusVersion(ehr.StatusUid, 2, SubjectB, TestRm.At(2)),
                TestWrites.UpdateCompositionVersion(compositionUid, 2, TestRm.At(2), "never", TestRm.VersionId(compositionUid, 9)),
            ]);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBeOfType<CommitResult.VersionConflict>();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehr.EhrId);
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectB, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, ehr.StatusUid, CancellationToken.None))!
            .Version.ShouldBe(1);
    }

    [Fact]
    public async Task GivenReadContribution_WhenTheCallerMutatesItsAudit_ThenTheStoredContributionIsUnchanged()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1));
        CommitResult.Committed committed = await CommitAsync(stores, Tenant1, write);
        ContributionRecord first = (await stores.Contributions.GetAsync(
            Tenant1, ehr.EhrId, write.Uid, CancellationToken.None)).ShouldNotBeNull();

        first.Audit.SystemId = "mutated";
        committed.Contribution.Audit.SystemId = "mutated";
        write.Audit.SystemId = "mutated after commit";

        ContributionRecord second = (await stores.Contributions.GetAsync(
            Tenant1, ehr.EhrId, write.Uid, CancellationToken.None)).ShouldNotBeNull();
        second.ShouldNotBeSameAs(first);
        second.Audit.SystemId.ShouldBe(TestRm.SystemId);
    }

    [Fact]
    public async Task GivenNotModifiableEhr_WhenACompositionIsWrittenWithoutOptingIntoTheCheck_ThenEhrNotModifiableAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, isModifiable: false);
        var compositionUid = Guid.NewGuid();
        ContributionWrite write = new(
            Guid.NewGuid(),
            ehr.EhrId,
            TestRm.Audit(TestRm.At(2)),
            TestRm.At(2),
            [TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(2))]);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.EhrNotModifiable(ehr.EhrId));
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.GetAsync(Tenant1, ehr.EhrId, write.Uid, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenNewEhrCreatedNotModifiable_WhenACompositionIsWrittenWithIt_ThenEhrNotModifiableAndNoEhrExists()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.Contribution(
            ehrId,
            TestRm.At(1),
            [
                TestWrites.CreateEhrStatusVersion(Guid.NewGuid(), SubjectA, TestRm.At(1), isModifiable: false),
                TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(1)),
            ],
            new NewEhrWrite(ehrId, TestRm.SystemId, TestRm.At(1)));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.EhrNotModifiable(ehrId));
        (await stores.Ehrs.GetAsync(Tenant1, ehrId, CancellationToken.None)).ShouldBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehrId, compositionUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.ExistsAsync(Tenant1, write.Uid, CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenNewEhrCreatedModifiable_WhenACompositionIsWrittenWithIt_ThenBothAreCommitted()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();

        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.Contribution(
                ehrId,
                TestRm.At(1),
                [TestWrites.CreateEhrStatusVersion(Guid.NewGuid(), null, TestRm.At(1)), TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(1))],
                new NewEhrWrite(ehrId, TestRm.SystemId, TestRm.At(1))));

        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehrId, compositionUid, CancellationToken.None))
            .ShouldNotBeNull().Version.ShouldBe(1);
    }

    [Fact]
    public async Task GivenNotModifiableEhr_WhenACompositionIsCommittedWithAnIngestionWrite_ThenEhrNotModifiableAndNeitherIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, isModifiable: false);
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion();
        ContributionWrite write = TestWrites.Contribution(
            ehr.EhrId, TestRm.At(2), [TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(2))]);

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1, write, TestWrites.Ingestion(receipt, ehr.EhrId, compositionUid, TestRm.At(2)), CancellationToken.None);

        result.ShouldBe(new CommitResult.EhrNotModifiable(ehr.EhrId));
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.GetAsync(Tenant1, ehr.EhrId, write.Uid, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenNotModifiableEhr_WhenAStatusChangeAndACompositionAreCommittedTogether_ThenNoVersionOrSubjectLinkChangeIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA, isModifiable: false);
        var compositionUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(2),
            [
                TestWrites.UpdateEhrStatusVersion(ehr.StatusUid, 2, SubjectB, TestRm.At(2), isModifiable: true),
                TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(2)),
            ]);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.EhrNotModifiable(ehr.EhrId));
        VersionRecord status = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehr.EhrId, ehr.StatusUid, CancellationToken.None)).ShouldNotBeNull();
        status.Version.ShouldBe(1);
        status.Data.ShouldBeOfType<EhrStatus>().IsModifiable.ShouldBeFalse();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehr.EhrId);
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectB, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.GetAsync(Tenant1, ehr.EhrId, write.Uid, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenNotModifiableEhr_WhenAStatusOnlyContributionMakesItModifiable_ThenItAppliesAndCompositionsAreAcceptedAfterIt()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA, isModifiable: false);
        var compositionUid = Guid.NewGuid();

        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.Contribution(
                ehr.EhrId, TestRm.At(2), [TestWrites.UpdateEhrStatusVersion(ehr.StatusUid, 2, SubjectB, TestRm.At(2), isModifiable: true)]));
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.Contribution(
                ehr.EhrId, TestRm.At(3), [TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(3))]));

        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectB, CancellationToken.None)).ShouldBe(ehr.EhrId);
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))
            .ShouldNotBeNull().Version.ShouldBe(1);
    }

    [Fact]
    public async Task GivenContributionUidUsedInTheTenant_WhenReusedInAnyEhrOfIt_ThenContributionAlreadyExistsAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        EhrIds otherEhr = await CreateEhrAsync(stores, Tenant1, SubjectB);
        ContributionWrite first = TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1));
        await CommitAsync(stores, Tenant1, first);
        var sameEhrUid = Guid.NewGuid();
        var otherEhrUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion();

        CommitResult sameEhr = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            TestWrites.Contribution(
                ehr.EhrId, TestRm.At(2), [TestWrites.CreateCompositionVersion(sameEhrUid, TestRm.At(2))], uid: first.Uid),
            TestWrites.Ingestion(receipt, ehr.EhrId, sameEhrUid, TestRm.At(2)),
            CancellationToken.None);
        CommitResult otherEhrResult = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            TestWrites.Contribution(
                otherEhr.EhrId,
                TestRm.At(2),
                [TestWrites.UpdateEhrStatusVersion(otherEhr.StatusUid, 2, SubjectA, TestRm.At(2)), TestWrites.CreateCompositionVersion(otherEhrUid, TestRm.At(2))],
                uid: first.Uid),
            null,
            CancellationToken.None);

        sameEhr.ShouldBe(new CommitResult.ContributionAlreadyExists(first.Uid));
        otherEhrResult.ShouldBe(new CommitResult.ContributionAlreadyExists(first.Uid));
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, sameEhrUid, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, otherEhr.EhrId, otherEhrUid, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, otherEhr.EhrId, otherEhr.StatusUid, CancellationToken.None))!
            .Version.ShouldBe(1);
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.GetAsync(Tenant1, otherEhr.EhrId, first.Uid, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenContributionUidUsedInOneTenant_WhenUsedInAnotherTenant_ThenItCommits()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr1 = await CreateEhrAsync(stores, Tenant1);
        EhrIds ehr2 = await CreateEhrAsync(stores, Tenant2);
        ContributionWrite first = TestWrites.CreateComposition(ehr1.EhrId, Guid.NewGuid(), TestRm.At(1));
        await CommitAsync(stores, Tenant1, first);

        CommitResult.Committed committed = await CommitAsync(
            stores,
            Tenant2,
            TestWrites.Contribution(
                ehr2.EhrId, TestRm.At(2), [TestWrites.CreateCompositionVersion(Guid.NewGuid(), TestRm.At(2))], uid: first.Uid));

        committed.Contribution.Uid.ShouldBe(first.Uid);
    }

    [Fact]
    public async Task GivenComposition_WhenAnUpdateCommittedEarlierThanItsPredecessorIsCommitted_ThenThrowsArgumentExceptionAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid, minutes: 5);
        ContributionWrite earlier = TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(5).AddMilliseconds(-1));

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, earlier, null, CancellationToken.None));

        await AssertNotAppliedAsync(stores, ehr.EhrId, earlier.Uid, compositionUid, latestVersion: 1);
    }

    [Fact]
    public async Task GivenComposition_WhenADeleteCommittedEarlierThanItsPredecessorIsCommitted_ThenThrowsArgumentExceptionAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid, minutes: 5);
        ContributionWrite earlier = TestWrites.DeleteComposition(ehr.EhrId, compositionUid, 2, TestRm.At(4));

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, earlier, null, CancellationToken.None));

        await AssertNotAppliedAsync(stores, ehr.EhrId, earlier.Uid, compositionUid, latestVersion: 1);
    }

    [Fact]
    public async Task GivenEhrStatus_WhenAnUpdateCommittedEarlierThanItsPredecessorIsCommitted_ThenThrowsArgumentExceptionAndTheLinkIsUnchanged()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA, minutes: 5);
        ContributionWrite earlier = TestWrites.UpdateEhrStatus(ehr.EhrId, ehr.StatusUid, 2, SubjectB, TestRm.At(4));

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, earlier, null, CancellationToken.None));

        await AssertNotAppliedAsync(stores, ehr.EhrId, earlier.Uid, ehr.StatusUid, latestVersion: 1);
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehr.EhrId);
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectB, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenEhr_WhenACreateCommittedEarlierThanTheEhrWasCreatedIsCommitted_ThenThrowsArgumentExceptionAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, minutes: 5);
        var compositionUid = Guid.NewGuid();
        ContributionWrite earlier = TestWrites.Contribution(
            ehr.EhrId, TestRm.At(5), [TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(4))]);

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, earlier, null, CancellationToken.None));

        await AssertNotAppliedAsync(stores, ehr.EhrId, earlier.Uid, compositionUid, latestVersion: null);
    }

    [Fact]
    public async Task GivenEhr_WhenAContributionCommittedEarlierThanTheEhrWasCreatedIsCommitted_ThenThrowsArgumentExceptionAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, minutes: 5);
        var compositionUid = Guid.NewGuid();
        ContributionWrite earlier = TestWrites.Contribution(
            ehr.EhrId, TestRm.At(4), [TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(5))]);

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, earlier, null, CancellationToken.None));

        await AssertNotAppliedAsync(stores, ehr.EhrId, earlier.Uid, compositionUid, latestVersion: null);
    }

    [Fact]
    public async Task GivenNewEhrWhoseStatusIsCommittedEarlierThanTheEhrIsCreated_WhenCommitted_ThenThrowsArgumentExceptionAndNoEhrIsCreated()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        var statusUid = Guid.NewGuid();
        ContributionWrite earlier = TestWrites.Contribution(
            ehrId,
            TestRm.At(5),
            [TestWrites.CreateEhrStatusVersion(statusUid, SubjectA, TestRm.At(4))],
            new NewEhrWrite(ehrId, TestRm.SystemId, TestRm.At(5)));

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, earlier, null, CancellationToken.None));

        (await stores.Ehrs.GetAsync(Tenant1, ehrId, CancellationToken.None)).ShouldBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBeNull();
        await AssertNotAppliedAsync(stores, ehrId, earlier.Uid, statusUid, latestVersion: null);
    }

    [Fact]
    public async Task GivenNewEhrWhoseContributionIsCommittedEarlierThanTheEhrIsCreated_WhenCommitted_ThenThrowsArgumentExceptionAndNoEhrIsCreated()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        var statusUid = Guid.NewGuid();
        ContributionWrite earlier = TestWrites.Contribution(
            ehrId,
            TestRm.At(4),
            [TestWrites.CreateEhrStatusVersion(statusUid, SubjectA, TestRm.At(5))],
            new NewEhrWrite(ehrId, TestRm.SystemId, TestRm.At(5)));

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, earlier, null, CancellationToken.None));

        (await stores.Ehrs.GetAsync(Tenant1, ehrId, CancellationToken.None)).ShouldBeNull();
        await AssertNotAppliedAsync(stores, ehrId, earlier.Uid, statusUid, latestVersion: null);
    }

    [Fact]
    public async Task GivenEhrAndVersionsCommittedAtTheSameInstant_WhenEachCommits_ThenAllAreApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        DateTimeOffset time = TestRm.At(5);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA, minutes: 5);
        var compositionUid = Guid.NewGuid();

        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, compositionUid, time));
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, time));
        await CommitAsync(stores, Tenant1, TestWrites.DeleteComposition(ehr.EhrId, compositionUid, 3, time));
        await CommitAsync(stores, Tenant1, TestWrites.UpdateEhrStatus(ehr.EhrId, ehr.StatusUid, 2, SubjectB, time));

        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))
            .Select(v => (v.Version, v.TimeCommitted)).ShouldBe([(1, time), (2, time), (3, time)]);
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, ehr.StatusUid, CancellationToken.None))
            .ShouldNotBeNull().Version.ShouldBe(2);
    }

    [Theory]
    [InlineData("2026-01-01T10:00:00.000Z", "2026-01-01T10:00:00.001Z")]
    [InlineData("2026-01-01T10:00:00.002Z", "2026-01-01T10:00:00.001Z")]
    [InlineData("2026-01-01T10:00:00.001+01:00", "2026-01-01T10:00:00.001Z")]
    [InlineData("2026-01-01T10:00:00.001", "2026-01-01T10:00:00.001Z")]
    [InlineData("2026-01-01T10:00:00.0010Z", "2026-01-01T10:00:00.001Z")]
    [InlineData("2026-01-01T10:00Z", "2026-01-01T10:00:00.000Z")]
    [InlineData("2026-01-01T10Z", "2026-01-01T10:00:00.000Z")]
    [InlineData("2026-01-01", "2026-01-01T00:00:00.000Z")]
    [InlineData("not a date-time", "2026-01-01T10:00:00.000Z")]
    [InlineData("2026-01-01T10:00:00.000Z", "2026-01-01T10:00:00.0005Z")]
    [InlineData(null, "2026-01-01T10:00:00.000Z")]
    public async Task GivenVersionAuditTimeThatDoesNotNameItsTimeCommittedToTheMillisecond_WhenCommitted_ThenThrowsArgumentExceptionAndNothingIsApplied(
        string? auditTimeCommitted, string timeCommitted)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        DateTimeOffset time = ParseInstant(timeCommitted);
        VersionWrite version = TestWrites.CreateCompositionVersion(compositionUid, time);
        version.CommitAudit.TimeCommitted = auditTimeCommitted is null ? null : new DvDateTime { Value = auditTimeCommitted };
        ContributionWrite write = TestWrites.Contribution(ehr.EhrId, TestRm.At(0), [version]);

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None));

        await AssertNotAppliedAsync(stores, ehr.EhrId, write.Uid, compositionUid, latestVersion: null);
    }

    [Theory]
    [InlineData("2026-01-01T10:00:00.000Z")]
    [InlineData(null)]
    public async Task GivenContributionAuditTimeThatDoesNotNameItsTimeCommitted_WhenCommitted_ThenThrowsArgumentExceptionAndNothingIsApplied(
        string? auditTimeCommitted)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, compositionUid, ParseInstant("2026-01-01T10:00:00.001Z"));
        write.Audit.TimeCommitted = auditTimeCommitted is null ? null : new DvDateTime { Value = auditTimeCommitted };

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None));

        await AssertNotAppliedAsync(stores, ehr.EhrId, write.Uid, compositionUid, latestVersion: null);
    }

    [Fact]
    public async Task GivenAuditTimeThatDoesNotNameItsTimeCommittedAndAnUnknownEhr_WhenCommitted_ThenThrowsArgumentExceptionRatherThanEhrNotFound()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        ContributionWrite write = TestWrites.CreateComposition(Guid.NewGuid(), Guid.NewGuid(), ParseInstant("2026-01-01T10:00:00.001Z"));
        write.Versions[0].CommitAudit.TimeCommitted = new DvDateTime { Value = "2026-01-01T10:00:00.000Z" };

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None));
    }

    [Fact]
    public async Task GivenOnlyTheContributionAuditTimeDoesNotNameItsTimeCommittedAndAnUnknownEhr_WhenCommitted_ThenThrowsArgumentExceptionRatherThanEhrNotFound()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.CreateComposition(ehrId, compositionUid, ParseInstant("2026-01-01T10:00:00.001Z"));
        write.Audit.TimeCommitted = new DvDateTime { Value = "2026-01-01T10:00:00.000Z" };

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None));

        (await stores.Ehrs.GetAsync(Tenant1, ehrId, CancellationToken.None)).ShouldBeNull();
        await AssertNotAppliedAsync(stores, ehrId, write.Uid, compositionUid, latestVersion: null);
    }

    // The first version is valid and the second follows a version committed after it: a store that checked and applied
    // version by version would keep the first.
    [Fact]
    public async Task GivenContributionWhoseLaterVersionIsCommittedEarlierThanItsPredecessor_WhenCommittedWithAnIngestionWrite_ThenThrowsArgumentExceptionAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var existingUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, existingUid, minutes: 5);
        var newUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(5),
            [
                TestWrites.CreateCompositionVersion(newUid, TestRm.At(5)),
                TestWrites.UpdateCompositionVersion(existingUid, 2, TestRm.At(4)),
            ]);

        await AssertRejectedWithIngestionAsync(stores, ehr.EhrId, write, newUid, existingUid);
    }

    // The first version is valid and the second's audit names another instant than its TimeCommitted.
    [Fact]
    public async Task GivenContributionWhoseLaterVersionAuditTimeDoesNotNameItsTimeCommitted_WhenCommittedWithAnIngestionWrite_ThenThrowsArgumentExceptionAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var existingUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, existingUid);
        var newUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.Contribution(
            ehr.EhrId,
            TestRm.At(6),
            [
                TestWrites.CreateCompositionVersion(newUid, TestRm.At(6)),
                TestWrites.UpdateCompositionVersion(existingUid, 2, TestRm.At(6)),
            ]);
        write.Versions[1].CommitAudit.TimeCommitted = new DvDateTime { Value = "2026-01-01T00:06:00.001Z" };

        await AssertRejectedWithIngestionAsync(stores, ehr.EhrId, write, newUid, existingUid);
    }

    [Fact]
    public async Task GivenAuditTimesInAnotherOffsetNamingTheSameInstant_WhenCommitted_ThenItCommitsAndTheAuditsAreStoredAsWritten()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        DateTimeOffset time = ParseInstant("2026-01-01T10:00:00.001Z");
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, compositionUid, time);
        write.Audit.TimeCommitted = new DvDateTime { Value = "2026-01-01T23:00:00.001+13:00" };
        write.Versions[0].CommitAudit.TimeCommitted = new DvDateTime { Value = "2026-01-01T05:30:00.001-04:30" };

        await CommitAsync(stores, Tenant1, write);

        VersionRecord version = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
        version.TimeCommitted.ShouldBe(time);
        version.CommitAudit.TimeCommitted.ShouldNotBeNull().Value.ShouldBe("2026-01-01T05:30:00.001-04:30");
        ContributionRecord contribution = (await stores.Contributions.GetAsync(
            Tenant1, ehr.EhrId, write.Uid, CancellationToken.None)).ShouldNotBeNull();
        contribution.TimeCommitted.ShouldBe(time);
        contribution.Audit.TimeCommitted.ShouldNotBeNull().Value.ShouldBe("2026-01-01T23:00:00.001+13:00");
    }

    [Fact]
    public async Task GivenAuditTimesWithoutAFractionNamingAWholeSecond_WhenCommitted_ThenItCommits()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), ParseInstant("2026-01-01T10:00:00.000Z"));
        write.Audit.TimeCommitted = new DvDateTime { Value = "2026-01-01T10:00:00Z" };
        write.Versions[0].CommitAudit.TimeCommitted = new DvDateTime { Value = "20260101T100000.0+0000" };

        await CommitAsync(stores, Tenant1, write);
    }

    private static DateTimeOffset ParseInstant(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.None);

    private Task<VersionRecord?> VersionAtAsync(OpenEhrStoreSet stores, Guid ehrId, Guid versionedObjectUid, DateTimeOffset time) =>
        stores.VersionedObjects.GetVersionAtTimeAsync(Tenant1, ehrId, versionedObjectUid, time, CancellationToken.None);

    // In Tenant1: the contribution is not stored, and the versioned object's latest version is still latestVersion (null:
    // the object does not exist).
    private async Task AssertNotAppliedAsync(
        OpenEhrStoreSet stores, Guid ehrId, Guid contributionUid, Guid versionedObjectUid, int? latestVersion)
    {
        (await stores.Contributions.ExistsAsync(Tenant1, contributionUid, CancellationToken.None)).ShouldBeFalse();
        VersionRecord? latest = await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehrId, versionedObjectUid, CancellationToken.None);
        if (latestVersion is null)
        {
            latest.ShouldBeNull();
        }
        else
        {
            latest.ShouldNotBeNull().Version.ShouldBe(latestVersion.Value);
        }
    }

    // Commits write (whose first version creates firstUid and whose later version, changing version 1 of laterUid, is
    // invalid) with a receipt, an association to firstUid and a checkpoint: it throws, and neither versioned object,
    // the contribution, nor any of the ingestion bookkeeping is applied.
    private async Task AssertRejectedWithIngestionAsync(
        OpenEhrStoreSet stores, Guid ehrId, ContributionWrite write, Guid firstUid, Guid laterUid)
    {
        SourceVersionKey receipt = TestWrites.SourceVersion();

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(
                Tenant1, write, TestWrites.Ingestion(receipt, ehrId, firstUid, TestRm.At(9)), CancellationToken.None));

        (await stores.Contributions.ExistsAsync(Tenant1, write.Uid, CancellationToken.None)).ShouldBeFalse();
        (await stores.VersionedObjects.GetVersionedObjectAsync(
            Tenant1, ehrId, firstUid, CancellationToken.None)).ShouldBeNull();
        IReadOnlyList<VersionRecord> laterVersions = await stores.VersionedObjects.GetVersionsAsync(
            Tenant1, ehrId, laterUid, CancellationToken.None);
        laterVersions.Count.ShouldBe(1);
        laterVersions[0].Version.ShouldBe(1);
        VersionRecord latest = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehrId, laterUid, CancellationToken.None)).ShouldNotBeNull();
        latest.Uid.Value.ShouldBe(laterVersions[0].Uid.Value);
        latest.Version.ShouldBe(1);
        (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetAssociationAsync(Tenant1, receipt.Resource, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, receipt.Resource.SourceEndpoint, CancellationToken.None)).ShouldBeNull();
    }

    private static string AlreadyDeletedLatestUid(CommitResult result, Guid versionedObjectUid)
    {
        CommitResult.AlreadyDeleted deleted = result.ShouldBeOfType<CommitResult.AlreadyDeleted>();
        deleted.VersionedObjectUid.ShouldBe(versionedObjectUid);
        return deleted.LatestVersionUid.Value!;
    }

    // Replaces the content's root uid after the write was built, which the write cannot see.
    private static void ChangeContentUid(VersionWrite version, ContentUidChange change)
    {
        Locatable data = version.Data.ShouldNotBeNull();
        ObjectVersionId uid = version.Uid;
        data.Uid = change switch
        {
            ContentUidChange.AnotherObjectsVersion => TestRm.VersionId(Guid.NewGuid(), uid.TrunkVersion),
            ContentUidChange.PrecedingVersion => version.ExpectedPrecedingVersionUid.ShouldNotBeNull(),
            ContentUidChange.Removed => null,
            ContentUidChange.HierObjectIdWithTheVersionUidText => new HierObjectId { Value = uid.Value },
            _ => throw new ArgumentOutOfRangeException(nameof(change), change, "Unknown content uid change."),
        };
    }

    // The status version is built from the content alone: the subject link must come from what the stored status names.
    private static ContributionWrite NewEhrWithStatus(Guid ehrId, EhrStatus status)
    {
        var statusUid = Guid.NewGuid();
        ObjectVersionId uid = TestRm.VersionId(statusUid, 1);
        status.Uid = uid;
        DateTimeOffset time = TestRm.At(1);
        var version = new VersionWrite(
            VersionedObjectKind.EhrStatus,
            statusUid,
            VersionOperation.Create,
            uid,
            null,
            TestRm.Audit(time),
            OpenEhrTerms.Complete,
            time,
            status);
        return TestWrites.Contribution(ehrId, time, [version], new NewEhrWrite(ehrId, TestRm.SystemId, time));
    }
}
