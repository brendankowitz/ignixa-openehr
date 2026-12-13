// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>Contract of <see cref="IIngestionStore"/> and of the ingestion write applied by the unit of work.</summary>
public abstract class IngestionStoreContractTests : OpenEhrStoreContractTestBase
{
    [Fact]
    public async Task GivenNothingRecorded_WhenRead_ThenReceiptAssociationAndCheckpointAreNull()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        SourceVersionKey receipt = TestWrites.SourceVersion();

        (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetAssociationAsync(Tenant1, receipt.Resource, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenCommitWithIngestion_WhenRead_ThenReceiptIsCommittedAndAssociationAndCheckpointAreSet()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion();
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1));

        await CommitAsync(stores, Tenant1, write, TestWrites.Ingestion(receipt, ehr.EhrId, compositionUid, TestRm.At(9)));

        (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None)).ShouldNotBeNull().ShouldSatisfyAllConditions(
            r => r.State.ShouldBe(ReceiptState.Committed),
            r => r.ContributionUid.ShouldBe(write.Uid),
            r => r.Key.ShouldBe(receipt));
        (await stores.Ingestion.GetAssociationAsync(Tenant1, receipt.Resource, CancellationToken.None))
            .ShouldBe(new SourceAssociation(receipt.Resource, ehr.EhrId, compositionUid));
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBe(TestRm.At(9));
    }

    [Fact]
    public async Task GivenCommitWithoutAssociationOrCheckpoint_WhenRead_ThenOnlyTheReceiptIsRecorded()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        SourceVersionKey receipt = TestWrites.SourceVersion();

        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1)),
            TestWrites.Ingestion(receipt));

        (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None))!.State.ShouldBe(ReceiptState.Committed);
        (await stores.Ingestion.GetAssociationAsync(Tenant1, receipt.Resource, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAssociationAndCheckpoint_WhenANewerVersionIsCommitted_ThenBothAreReplacedPerKey()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var firstUid = Guid.NewGuid();
        var secondUid = Guid.NewGuid();
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, firstUid, TestRm.At(1)),
            TestWrites.Ingestion(TestWrites.SourceVersion(versionId: "1"), ehr.EhrId, firstUid, TestRm.At(10)));
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, secondUid, TestRm.At(2)),
            TestWrites.Ingestion(TestWrites.SourceVersion(versionId: "2"), ehr.EhrId, secondUid, TestRm.At(20)));
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(3)),
            TestWrites.Ingestion(
                TestWrites.SourceVersion("obs-2", "1", "https://other.example/r4"),
                checkpoint: TestRm.At(30)));

        SourceResourceKey resource = TestWrites.SourceVersion().Resource;
        (await stores.Ingestion.GetAssociationAsync(Tenant1, resource, CancellationToken.None))!
            .VersionedObjectUid.ShouldBe(secondUid);
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBe(TestRm.At(20));
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, "https://other.example/r4", CancellationToken.None)).ShouldBe(TestRm.At(30));
    }

    [Fact]
    public async Task GivenCommittedReceipt_WhenTheSameReceiptIsCommittedAgain_ThenReceiptAlreadyCommittedAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var firstUid = Guid.NewGuid();
        var secondUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion();
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, firstUid, TestRm.At(1)),
            TestWrites.Ingestion(receipt, ehr.EhrId, firstUid, TestRm.At(10)));
        ContributionWrite replay = TestWrites.CreateComposition(ehr.EhrId, secondUid, TestRm.At(2));

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1, replay, TestWrites.Ingestion(receipt, ehr.EhrId, secondUid, TestRm.At(20)), CancellationToken.None);

        result.ShouldBe(new CommitResult.ReceiptAlreadyCommitted(receipt));
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, secondUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.GetAsync(Tenant1, ehr.EhrId, replay.Uid, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetAssociationAsync(Tenant1, receipt.Resource, CancellationToken.None))!
            .VersionedObjectUid.ShouldBe(firstUid);
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBe(TestRm.At(10));
    }

    [Fact]
    public async Task GivenFailedReceipt_WhenItsVersionIsCommitted_ThenTheReceiptBecomesCommitted()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        SourceVersionKey receipt = TestWrites.SourceVersion();
        await stores.Ingestion.RecordFailureAsync(Tenant1, receipt, "boom", 1, CancellationToken.None);
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1));

        await CommitAsync(stores, Tenant1, write, TestWrites.Ingestion(receipt));

        SourceReceipt stored = (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None)).ShouldNotBeNull();
        stored.State.ShouldBe(ReceiptState.Committed);
        stored.ContributionUid.ShouldBe(write.Uid);
    }

    [Fact]
    public async Task GivenFailuresBelowTheMaximum_WhenRecorded_ThenTheReceiptStaysPendingWithTheAttemptCountAndLastError()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        SourceVersionKey receipt = TestWrites.SourceVersion();

        await stores.Ingestion.RecordFailureAsync(Tenant1, receipt, "first", 3, CancellationToken.None);
        SourceReceipt second = await stores.Ingestion.RecordFailureAsync(Tenant1, receipt, "second", 3, CancellationToken.None);

        second.ShouldBe(new SourceReceipt(receipt, ReceiptState.Pending, 2, "second", null));
        (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None)).ShouldBe(second);
    }

    [Fact]
    public async Task GivenFailuresReachingTheMaximum_WhenRecorded_ThenTheReceiptIsFailed()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        SourceVersionKey receipt = TestWrites.SourceVersion();

        await stores.Ingestion.RecordFailureAsync(Tenant1, receipt, "first", 2, CancellationToken.None);
        SourceReceipt second = await stores.Ingestion.RecordFailureAsync(Tenant1, receipt, "second", 2, CancellationToken.None);

        second.ShouldBe(new SourceReceipt(receipt, ReceiptState.Failed, 2, "second", null));
    }

    [Fact]
    public async Task GivenMaximumOfOne_WhenTheFirstFailureIsRecorded_ThenTheReceiptIsFailedImmediately()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        SourceVersionKey receipt = TestWrites.SourceVersion();

        SourceReceipt result = await stores.Ingestion.RecordFailureAsync(Tenant1, receipt, "only", 1, CancellationToken.None);

        result.State.ShouldBe(ReceiptState.Failed);
        result.Attempts.ShouldBe(1);
    }

    [Fact]
    public async Task GivenCommittedReceipt_WhenAFailureIsRecorded_ThenTheReceiptIsReturnedUnchanged()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        SourceVersionKey receipt = TestWrites.SourceVersion();
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1)),
            TestWrites.Ingestion(receipt));
        SourceReceipt committed = (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None))!;

        SourceReceipt result = await stores.Ingestion.RecordFailureAsync(Tenant1, receipt, "late", 1, CancellationToken.None);

        result.ShouldBe(committed);
        (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None)).ShouldBe(committed);
    }

    [Fact]
    public async Task GivenAssociationToAnExistingVersionedObjectOfTheEhr_WhenAnotherVersionIsCommitted_ThenTheAssociationIsStored()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        SourceVersionKey receipt = TestWrites.SourceVersion(versionId: "2");

        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2)),
            TestWrites.Ingestion(receipt, ehr.EhrId, compositionUid));

        (await stores.Ingestion.GetAssociationAsync(Tenant1, receipt.Resource, CancellationToken.None))
            .ShouldBe(new SourceAssociation(receipt.Resource, ehr.EhrId, compositionUid));
    }

    [Fact]
    public async Task GivenAssociationOfAnotherEhr_WhenCommitted_ThenThrowsAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        EhrIds other = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion();
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1));

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(
                Tenant1, write, TestWrites.Ingestion(receipt, other.EhrId, compositionUid), CancellationToken.None));

        await AssertNothingAppliedAsync(stores, ehr.EhrId, write.Uid, compositionUid, receipt);
    }

    [Fact]
    public async Task GivenAssociationToAnUnknownVersionedObject_WhenCommitted_ThenThrowsAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion();
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1));

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(
                Tenant1, write, TestWrites.Ingestion(receipt, ehr.EhrId, Guid.NewGuid()), CancellationToken.None));

        await AssertNothingAppliedAsync(stores, ehr.EhrId, write.Uid, compositionUid, receipt);
    }

    [Fact]
    public async Task GivenAssociationToAVersionedObjectOfAnotherEhr_WhenCommitted_ThenThrowsAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        EhrIds other = await CreateEhrAsync(stores, Tenant1);
        var otherCompositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, other.EhrId, otherCompositionUid);
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion();
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(2));

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(
                Tenant1, write, TestWrites.Ingestion(receipt, ehr.EhrId, otherCompositionUid), CancellationToken.None));

        await AssertNothingAppliedAsync(stores, ehr.EhrId, write.Uid, compositionUid, receipt);
    }

    private static async Task AssertNothingAppliedAsync(
        OpenEhrStoreSet stores, Guid ehrId, Guid contributionUid, Guid compositionUid, SourceVersionKey receipt)
    {
        (await stores.VersionedObjects.GetVersionedObjectAsync(stores.Tenant1, ehrId, compositionUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.GetAsync(stores.Tenant1, ehrId, contributionUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(stores.Tenant1, receipt, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetAssociationAsync(stores.Tenant1, receipt.Resource, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenMaximumBelowOne_WhenAFailureIsRecorded_ThenThrows()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => stores.Ingestion.RecordFailureAsync(Tenant1, TestWrites.SourceVersion(), "x", 0, CancellationToken.None));
    }
}
