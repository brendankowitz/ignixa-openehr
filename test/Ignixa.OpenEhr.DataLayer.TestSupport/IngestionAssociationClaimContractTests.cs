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
/// Contract of the association precondition of an ingestion write (<see cref="IngestionWrite.ExpectedAssociation"/>):
/// a commit applies only while the stored association of the receipt's resource is the one the writer read, and
/// otherwise returns <see cref="CommitResult.AssociationConflict"/> with nothing applied, also when parallel first
/// writers of one resource race. Every store must enforce the precondition; a DataLayer subscribes (subclasses this
/// suite) once its store does, and every test then fails if it does not. A DataLayer whose store does not enforce it
/// yet does not subclass it, so it runs none of these tests rather than passing them vacuously: this repository uses
/// xUnit 2, which has no runtime skip. The SQL Server store subscribes when it enforces the precondition (p22b), and its
/// unit of work then declares <see cref="IEnforcesCommitPreconditions"/>, which this suite checks.
/// </summary>
public abstract class IngestionAssociationClaimContractTests : OpenEhrStoreContractTestBase
{
    /// <summary>Gets the number of independent races (at least 1); a slower store may run fewer.</summary>
    protected virtual int Rounds => 50;

    /// <summary>Gets the number of first writers racing in each round (at least 2).</summary>
    protected virtual int ParallelCommits => 32;

    [Fact]
    public async Task GivenAStoreThatEnforcesThePrecondition_WhenItsUnitOfWorkIsInspected_ThenItDeclaresIt()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        stores.UnitOfWork.ShouldBeAssignableTo<IEnforcesCommitPreconditions>();
    }

    [Fact]
    public async Task GivenNoAssociation_WhenTheFirstWriterExpectsNone_ThenItIsCommittedAndAssociated()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion(versionId: "1");

        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1)),
            ExpectingNone(TestWrites.Ingestion(receipt, ehr.EhrId, compositionUid)));

        (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None))!.State.ShouldBe(ReceiptState.Committed);
        (await stores.Ingestion.GetAssociationAsync(Tenant1, receipt.Resource, CancellationToken.None))
            .ShouldBe(new SourceAssociation(receipt.Resource, ehr.EhrId, compositionUid));
    }

    [Fact]
    public async Task GivenAnAssociation_WhenASecondWriterOfTheResourceExpectsNone_ThenAssociationConflictAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var firstUid = Guid.NewGuid();
        var secondUid = Guid.NewGuid();
        SourceVersionKey first = TestWrites.SourceVersion(versionId: "1");
        SourceVersionKey second = TestWrites.SourceVersion(versionId: "2");
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, firstUid, TestRm.At(1)),
            ExpectingNone(TestWrites.Ingestion(first, ehr.EhrId, firstUid, TestRm.At(10))));
        ContributionWrite late = TestWrites.CreateComposition(ehr.EhrId, secondUid, TestRm.At(2));

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1, late, ExpectingNone(TestWrites.Ingestion(second, ehr.EhrId, secondUid, TestRm.At(20))), CancellationToken.None);

        var current = new SourceAssociation(first.Resource, ehr.EhrId, firstUid);
        result.ShouldBe(new CommitResult.AssociationConflict(current));
        await AssertNothingAppliedAsync(stores, ehr.EhrId, late, secondUid, second, current, TestRm.At(10));
    }

    [Fact]
    public async Task GivenAnAssociation_WhenAWriterExpectsIt_ThenItIsCommitted()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        SourceVersionKey first = TestWrites.SourceVersion(versionId: "1");
        SourceVersionKey second = TestWrites.SourceVersion(versionId: "2");
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1)),
            ExpectingNone(TestWrites.Ingestion(first, ehr.EhrId, compositionUid)));
        var current = new SourceAssociation(first.Resource, ehr.EhrId, compositionUid);

        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2)),
            Expecting(TestWrites.Ingestion(second, ehr.EhrId, compositionUid), current));

        (await stores.Ingestion.GetReceiptAsync(Tenant1, second, CancellationToken.None))!.State.ShouldBe(ReceiptState.Committed);
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).Count.ShouldBe(2);
        (await stores.Ingestion.GetAssociationAsync(Tenant1, second.Resource, CancellationToken.None)).ShouldBe(current);
    }

    [Fact]
    public async Task GivenAnAssociationThatMoved_WhenAWriterExpectsTheOldOne_ThenAssociationConflictAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var oldUid = Guid.NewGuid();
        var newUid = Guid.NewGuid();
        var lateUid = Guid.NewGuid();
        SourceVersionKey first = TestWrites.SourceVersion(versionId: "1");
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, oldUid, TestRm.At(1)),
            ExpectingNone(TestWrites.Ingestion(first, ehr.EhrId, oldUid)));
        var stale = new SourceAssociation(first.Resource, ehr.EhrId, oldUid);
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, newUid, TestRm.At(2)),
            Expecting(TestWrites.Ingestion(TestWrites.SourceVersion(versionId: "2"), ehr.EhrId, newUid, TestRm.At(20)), stale));
        SourceVersionKey third = TestWrites.SourceVersion(versionId: "3");
        ContributionWrite late = TestWrites.CreateComposition(ehr.EhrId, lateUid, TestRm.At(3));

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1, late, Expecting(TestWrites.Ingestion(third, ehr.EhrId, lateUid, TestRm.At(30)), stale), CancellationToken.None);

        var current = new SourceAssociation(first.Resource, ehr.EhrId, newUid);
        result.ShouldBe(new CommitResult.AssociationConflict(current));
        await AssertNothingAppliedAsync(stores, ehr.EhrId, late, lateUid, third, current, TestRm.At(20));
    }

    [Fact]
    public async Task GivenNoAssociation_WhenAWriterExpectsOne_ThenAssociationConflictWithNoCurrentAssociation()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion(versionId: "1");
        var imagined = new SourceAssociation(receipt.Resource, ehr.EhrId, Guid.NewGuid());
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1));

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1, write, Expecting(TestWrites.Ingestion(receipt, ehr.EhrId, compositionUid, TestRm.At(10)), imagined), CancellationToken.None);

        result.ShouldBe(new CommitResult.AssociationConflict(null));
        await AssertNothingAppliedAsync(stores, ehr.EhrId, write, compositionUid, receipt, null, null);
    }

    [Fact]
    public async Task GivenAnAssociationInAnotherTenant_WhenAWriterExpectsNone_ThenItIsCommitted()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds other = await CreateEhrAsync(stores, Tenant2);
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var otherUid = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion(versionId: "1");
        await CommitAsync(
            stores,
            Tenant2,
            TestWrites.CreateComposition(other.EhrId, otherUid, TestRm.At(1)),
            TestWrites.Ingestion(receipt, other.EhrId, otherUid));

        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1)),
            ExpectingNone(TestWrites.Ingestion(receipt, ehr.EhrId, compositionUid)));

        (await stores.Ingestion.GetAssociationAsync(Tenant1, receipt.Resource, CancellationToken.None))
            .ShouldBe(new SourceAssociation(receipt.Resource, ehr.EhrId, compositionUid));
    }

    [Fact]
    public async Task GivenACommittedReceipt_WhenItIsReplayedWithAStalePrecondition_ThenReceiptAlreadyCommitted()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var firstUid = Guid.NewGuid();
        var replayUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion(versionId: "1");
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, firstUid, TestRm.At(1)),
            ExpectingNone(TestWrites.Ingestion(receipt, ehr.EhrId, firstUid)));

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            TestWrites.CreateComposition(ehr.EhrId, replayUid, TestRm.At(2)),
            ExpectingNone(TestWrites.Ingestion(receipt, ehr.EhrId, replayUid)),
            CancellationToken.None);

        result.ShouldBe(new CommitResult.ReceiptAlreadyCommitted(receipt));
    }

    [Fact]
    public async Task GivenParallelFirstWritersOfOneResource_WhenCommitted_ThenExactlyOneWinsAndTheRestAreAssociationConflict()
    {
        Rounds.ShouldBeGreaterThanOrEqualTo(1, "a race needs at least one round");
        ParallelCommits.ShouldBeGreaterThanOrEqualTo(2, "a race needs at least two contenders");
        OpenEhrStoreSet stores = await CreateStoresAsync();

        for (int round = 0; round < Rounds; round++)
        {
            EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
            string logicalId = $"contended-{Guid.NewGuid():N}";
            Guid[] compositionUids = [.. Enumerable.Range(0, ParallelCommits).Select(_ => Guid.NewGuid())];
            SourceVersionKey[] receipts =
                [.. Enumerable.Range(0, ParallelCommits).Select(i => TestWrites.SourceVersion(logicalId, $"{i + 1}"))];

            CommitResult[] results = await RaceAsync(
                stores,
                i => TestWrites.CreateComposition(ehr.EhrId, compositionUids[i], TestRm.At(1)),
                i => ExpectingNone(TestWrites.Ingestion(receipts[i], ehr.EhrId, compositionUids[i])));

            CommitResult.Committed committed = results.OfType<CommitResult.Committed>().ShouldHaveSingleItem($"round {round}");
            int winnerIndex = Array.IndexOf(results, committed);
            var current = new SourceAssociation(receipts[0].Resource, ehr.EhrId, compositionUids[winnerIndex]);
            results.Where((_, i) => i != winnerIndex)
                .ShouldAllBe(r => r == new CommitResult.AssociationConflict(current), $"round {round}");
            (await stores.Ingestion.GetAssociationAsync(Tenant1, current.Key, CancellationToken.None)).ShouldBe(current, $"round {round}");
            for (int i = 0; i < ParallelCommits; i++)
            {
                if (i == winnerIndex)
                {
                    continue;
                }

                (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUids[i], CancellationToken.None))
                    .ShouldBeNull($"round {round}");
                (await stores.Ingestion.GetReceiptAsync(Tenant1, receipts[i], CancellationToken.None)).ShouldBeNull($"round {round}");
            }
        }
    }

    private static IngestionWrite ExpectingNone(IngestionWrite ingestion) =>
        ingestion with { ExpectedAssociation = AssociationPrecondition.NoneExists };

    private static IngestionWrite Expecting(IngestionWrite ingestion, SourceAssociation expected) =>
        ingestion with { ExpectedAssociation = new AssociationPrecondition(expected) };

    // A refused write leaves no trace: no versioned object, no contribution, no receipt, the association and the
    // checkpoint as they were.
    private async Task AssertNothingAppliedAsync(
        OpenEhrStoreSet stores,
        Guid ehrId,
        ContributionWrite refused,
        Guid refusedObjectUid,
        SourceVersionKey refusedReceipt,
        SourceAssociation? association,
        DateTimeOffset? checkpoint)
    {
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehrId, refusedObjectUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.GetAsync(Tenant1, ehrId, refused.Uid, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, refusedReceipt, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetAssociationAsync(Tenant1, refusedReceipt.Resource, CancellationToken.None)).ShouldBe(association);
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBe(checkpoint);
    }

    // The rendezvous of ConcurrencyContractTests: every write is built before any contender starts, each contender
    // reports ready and waits asynchronously at the start gate, which opens once every contender is ready. Any exception
    // from a commit fails the test through Task.WhenAll.
    private async Task<CommitResult[]> RaceAsync(
        OpenEhrStoreSet stores, Func<int, ContributionWrite> write, Func<int, IngestionWrite> ingestion)
    {
        TenantId tenant = Tenant1;
        (ContributionWrite Contribution, IngestionWrite Ingestion)[] writes =
            [.. Enumerable.Range(0, ParallelCommits).Select(i => (write(i), ingestion(i)))];
        var allReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int notReady = writes.Length;
        Task<CommitResult>[] commits = [.. writes.Select(w => Task.Run(async () =>
        {
            if (Interlocked.Decrement(ref notReady) == 0)
            {
                allReady.SetResult();
            }

            await start.Task;
            return await stores.UnitOfWork.CommitAsync(tenant, w.Contribution, w.Ingestion, CancellationToken.None);
        }))];

        await allReady.Task;
        start.SetResult();
        return await Task.WhenAll(commits);
    }
}
