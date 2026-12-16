// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of the subject-link precondition of a contribution (<see cref="ContributionWrite.ExpectedSubject"/>): a
/// commit applies only while its EHR is linked to the subject the writer looked up (for a new EHR, the subject its
/// EHR_STATUS names), and otherwise returns <see cref="CommitResult.SubjectLinkMismatch"/> with nothing applied, the
/// ingestion write included. Every store must enforce the precondition; a DataLayer subscribes (subclasses this suite)
/// once its store does, and every test then fails if it does not. A DataLayer whose store does not enforce it yet does
/// not subclass it, so it runs none of these tests rather than passing them vacuously: this repository uses xUnit 2,
/// which has no runtime skip. A subscribing store's unit of work declares <see cref="IEnforcesCommitPreconditions"/>,
/// which this suite checks. The precondition compares the subject key alone; a store that also compares the link's scheme
/// and party type (<see cref="ContributionWrite.ExpectedSubjectLink"/>) subscribes to
/// <see cref="SubjectLinkIdentityPreconditionContractTests"/> too.
/// </summary>
public abstract class SubjectLinkPreconditionContractTests : OpenEhrStoreContractTestBase
{
    [Fact]
    public async Task GivenAStoreThatEnforcesThePrecondition_WhenItsUnitOfWorkIsInspected_ThenItDeclaresIt()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        stores.UnitOfWork.ShouldBeAssignableTo<IEnforcesCommitPreconditions>();
    }

    [Fact]
    public async Task GivenAnEhrLinkedToTheSubject_WhenACommitExpectsIt_ThenItIsCommitted()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        var compositionUid = Guid.NewGuid();

        await CommitAsync(stores, Tenant1, Expecting(TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1)), SubjectA));

        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenTheEhrRelinkedToAnotherSubjectAfterTheWriterLookedItUp_WhenTheCommitExpectsTheFirst_ThenSubjectLinkMismatchAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion(versionId: "1");

        // The writer looks the subject up and plans; then a concurrent EHR_STATUS update links the EHR to another subject.
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehr.EhrId);
        ContributionWrite planned = Expecting(TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(2)), SubjectA);
        IngestionWrite ingestion = TestWrites.Ingestion(receipt, ehr.EhrId, compositionUid, TestRm.At(10));
        await CommitAsync(stores, Tenant1, TestWrites.UpdateEhrStatus(ehr.EhrId, ehr.StatusUid, 2, SubjectB, TestRm.At(1)));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, planned, ingestion, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
        await AssertNothingAppliedAsync(stores, ehr.EhrId, planned, compositionUid, receipt);
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectB, CancellationToken.None)).ShouldBe(ehr.EhrId);
    }

    [Fact]
    public async Task GivenAnEhrLinkedToNoSubject_WhenACommitWithoutAReceiptExpectsOne_ThenSubjectLinkMismatchAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, subject: null);
        var compositionUid = Guid.NewGuid();
        ContributionWrite write = Expecting(TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1)), SubjectA);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.GetAsync(Tenant1, ehr.EhrId, write.Uid, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenTheSubjectLinkedToAnEhrOnlyInAnotherTenant_WhenACommitExpectsIt_ThenSubjectLinkMismatch()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        await CreateEhrAsync(stores, Tenant2, SubjectA);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectB);
        ContributionWrite write = Expecting(TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1)), SubjectA);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
    }

    [Fact]
    public async Task GivenANewEhrCreatedWithTheSubject_WhenItsFirstContributionExpectsIt_ThenItIsCommittedAndLinked()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();

        await CommitAsync(stores, Tenant1, Expecting(NewEhrWithComposition(ehrId, SubjectA, compositionUid), SubjectA));

        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehrId);
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenANewEhrCreatedWithAnotherSubject_WhenItsFirstContributionExpectsTheSubject_ThenSubjectLinkMismatchAndNoEhrIsCreated()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1, Expecting(NewEhrWithComposition(ehrId, SubjectB, Guid.NewGuid()), SubjectA), null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehrId));
        (await stores.Ehrs.GetAsync(Tenant1, ehrId, CancellationToken.None)).ShouldBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectB, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenACommitThatStatesNoExpectedSubject_WhenItsEhrIsLinkedToAnotherSubject_ThenItIsCommittedUnchecked()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectB);
        var compositionUid = Guid.NewGuid();

        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1)));

        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenAnEhrRelinkedAndMadeUnmodifiable_WhenACommitExpectsTheFirstSubject_ThenSubjectLinkMismatchIsReportedBeforeEhrNotModifiable()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.Contribution(
                ehr.EhrId, TestRm.At(1), [TestWrites.UpdateEhrStatusVersion(ehr.StatusUid, 2, SubjectB, TestRm.At(1), isModifiable: false)]));
        ContributionWrite write = Expecting(TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(2)), SubjectA);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
    }

    // F165: the subject precondition comes before every precondition other than the EHR's existence, the duplicate
    // contribution uid included, so a writer that lost the EHR to another subject learns that rather than a uid clash.
    [Fact]
    public async Task GivenAnEhrRelinkedToAnotherSubject_WhenACommitExpectsTheFirstSubjectWithAContributionUidAlreadyUsed_ThenSubjectLinkMismatchIsReportedBeforeContributionAlreadyExists()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        ContributionWrite relink = TestWrites.UpdateEhrStatus(ehr.EhrId, ehr.StatusUid, 2, SubjectB, TestRm.At(1));
        await CommitAsync(stores, Tenant1, relink);
        var compositionUid = Guid.NewGuid();
        ContributionWrite write = Expecting(
            TestWrites.Contribution(ehr.EhrId, TestRm.At(2), [TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(2))], uid: relink.Uid),
            SubjectA);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldBeNull();
    }

    // F167: a backdated write is a programmer error that a store throws, but only once the preconditions before it have
    // passed. The subject precondition is one of them (CheckEhr, the subject link, the contribution uid, then the
    // backdating checks), so a write that is both backdated and names a mismatching subject reports the mismatch. The
    // control in each case (the same write stating no subject) shows the write is backdated: it throws.
    [Fact]
    public async Task GivenAContributionCommittedBeforeItsExistingEhrWasCreated_WhenItExpectsAMismatchingSubject_ThenSubjectLinkMismatchIsReportedBeforeTheBackdatingIsThrown()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectB, minutes: 5);
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion(versionId: "1");
        ContributionWrite backdated = TestWrites.Contribution(
            ehr.EhrId, TestRm.At(4), [TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(4))]);
        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, backdated, null, CancellationToken.None));

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            Expecting(backdated, SubjectA),
            TestWrites.Ingestion(receipt, ehr.EhrId, compositionUid, TestRm.At(10)),
            CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
        await AssertNothingAppliedAsync(stores, ehr.EhrId, backdated, compositionUid, receipt);
    }

    [Fact]
    public async Task GivenAVersionCommittedBeforeTheVersionItFollows_WhenItExpectsAMismatchingSubject_ThenSubjectLinkMismatchIsReportedBeforeTheBackdatingIsThrown()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectB);
        var compositionUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(5)));
        ContributionWrite backdated = TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(4));
        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, backdated, null, CancellationToken.None));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, Expecting(backdated, SubjectA), null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
        (await stores.Contributions.GetAsync(Tenant1, ehr.EhrId, backdated.Uid, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))
            .ShouldNotBeNull().Version.ShouldBe(1);
    }

    [Fact]
    public async Task GivenANewEhrWhoseContributionIsCommittedBeforeItIsCreated_WhenItExpectsAMismatchingSubject_ThenSubjectLinkMismatchIsReportedBeforeTheBackdatingIsThrown()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        ContributionWrite backdated = TestWrites.Contribution(
            ehrId,
            TestRm.At(4),
            [TestWrites.CreateEhrStatusVersion(Guid.NewGuid(), SubjectB, TestRm.At(5))],
            new NewEhrWrite(ehrId, TestRm.SystemId, TestRm.At(5)));
        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, backdated, null, CancellationToken.None));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, Expecting(backdated, SubjectA), null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehrId));
        (await stores.Ehrs.GetAsync(Tenant1, ehrId, CancellationToken.None)).ShouldBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectB, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnEhrThatDoesNotExist_WhenACommitExpectsASubject_ThenEhrNotFoundIsReportedFirst()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        ContributionWrite write = Expecting(TestWrites.CreateComposition(ehrId, Guid.NewGuid(), TestRm.At(1)), SubjectA);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.EhrNotFound(ehrId));
    }

    // The F165 order applies only to a commit that states a subject: one that states none keeps the duplicate
    // contribution uid first, so a repeated EHR creation is a uid clash rather than an existing EHR.
    [Fact]
    public async Task GivenAnEhrCreatedByAContribution_WhenTheSameCreationIsCommittedAgainWithoutAnExpectedSubject_ThenContributionAlreadyExistsIsReportedBeforeEhrAlreadyExists()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        ContributionWrite creation = NewEhrWithComposition(ehrId, SubjectA, Guid.NewGuid());
        await CommitAsync(stores, Tenant1, creation);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, creation, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.ContributionAlreadyExists(creation.Uid));
    }

    [Fact]
    public async Task GivenAnEhrCreatedByAContribution_WhenTheSameCreationIsCommittedAgainExpectingItsSubject_ThenEhrAlreadyExistsIsReportedBeforeContributionAlreadyExists()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        ContributionWrite creation = Expecting(NewEhrWithComposition(ehrId, SubjectA, Guid.NewGuid()), SubjectA);
        await CommitAsync(stores, Tenant1, creation);

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, creation, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.EhrAlreadyExists(ehrId));
    }

    private static ContributionWrite Expecting(ContributionWrite contribution, SubjectKey subject) =>
        contribution with { ExpectedSubject = subject };

    private static ContributionWrite NewEhrWithComposition(Guid ehrId, SubjectKey subject, Guid compositionUid) =>
        TestWrites.Contribution(
            ehrId,
            TestRm.At(0),
            [TestWrites.CreateEhrStatusVersion(Guid.NewGuid(), subject, TestRm.At(0)), TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(0))],
            new NewEhrWrite(ehrId, TestRm.SystemId, TestRm.At(0)));

    // A refused write leaves no trace: no versioned object, no contribution, no receipt, association or checkpoint.
    private async Task AssertNothingAppliedAsync(
        OpenEhrStoreSet stores, Guid ehrId, ContributionWrite refused, Guid refusedObjectUid, SourceVersionKey refusedReceipt)
    {
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehrId, refusedObjectUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.GetAsync(Tenant1, ehrId, refused.Uid, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, refusedReceipt, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetAssociationAsync(Tenant1, refusedReceipt.Resource, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBeNull();
    }
}
