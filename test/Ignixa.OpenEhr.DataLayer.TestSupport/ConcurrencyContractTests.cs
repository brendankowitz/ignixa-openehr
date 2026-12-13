// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of <see cref="IOpenEhrUnitOfWork"/> under contention: when parallel commits race for the same precondition
/// (an object's latest version, a subject, a contribution uid, a source version's receipt), exactly one is committed and
/// every other one fails that precondition as a result, never as an exception. The contenders are admitted together once
/// every one of them is ready. A caller changing an EHR_STATUS while it is committed never splits the stored status from
/// its subject link. Each round races fresh data in <see cref="OpenEhrStoreContractTestBase.Tenant1"/>, so the
/// rounds share one allocation.
/// </summary>
public abstract class ConcurrencyContractTests : OpenEhrStoreContractTestBase
{
    /// <summary>Gets the number of independent races per test (at least 1); a slower store may run fewer.</summary>
    protected virtual int Rounds => 50;

    /// <summary>Gets the number of commits racing in each round (at least 2).</summary>
    protected virtual int ParallelCommits => 32;

    [Fact]
    public async Task GivenParallelUpdatesWithTheSamePrecedingVersion_WhenCommitted_ThenExactlyOneWinsAndTheRestConflict()
    {
        OpenEhrStoreSet stores = await CreateRaceStoresAsync();

        for (int round = 0; round < Rounds; round++)
        {
            EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
            var compositionUid = Guid.NewGuid();
            await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);

            CommitResult[] results = await RaceAsync(
                stores, i => TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2), $"writer {i}"));

            results.OfType<CommitResult.Committed>().Count().ShouldBe(1, $"round {round}");
            string latest = VersionText(compositionUid, 2);
            results.OfType<CommitResult.VersionConflict>()
                .ShouldAllBe(r => r.VersionedObjectUid == compositionUid && r.LatestVersionUid.Value == latest);
            results.OfType<CommitResult.VersionConflict>().Count().ShouldBe(ParallelCommits - 1, $"round {round}");
            (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))
                .Count.ShouldBe(2, $"round {round}");
        }
    }

    [Fact]
    public async Task GivenParallelNewEhrsWithTheSameSubject_WhenCommitted_ThenExactlyOneIsLinkedAndTheRestAreSubjectAlreadyLinked()
    {
        OpenEhrStoreSet stores = await CreateRaceStoresAsync();

        for (int round = 0; round < Rounds; round++)
        {
            var subject = new SubjectKey("test-ns", $"contended-{Guid.NewGuid():N}");
            Guid[] ehrIds = [.. Enumerable.Range(0, ParallelCommits).Select(_ => Guid.NewGuid())];

            CommitResult[] results = await RaceAsync(
                stores, i => TestWrites.NewEhr(ehrIds[i], Guid.NewGuid(), subject, TestRm.At(0)));

            Guid winner = results.OfType<CommitResult.Committed>().ShouldHaveSingleItem($"round {round}").Contribution.EhrId;
            results.OfType<CommitResult.SubjectAlreadyLinked>()
                .ShouldAllBe(r => r == new CommitResult.SubjectAlreadyLinked(subject, winner));
            results.OfType<CommitResult.SubjectAlreadyLinked>().Count().ShouldBe(ParallelCommits - 1, $"round {round}");
            (await stores.Subjects.FindEhrIdAsync(Tenant1, subject, CancellationToken.None)).ShouldBe(winner, $"round {round}");
            foreach (Guid loser in ehrIds.Where(id => id != winner))
            {
                (await stores.Ehrs.GetAsync(Tenant1, loser, CancellationToken.None)).ShouldBeNull($"round {round}");
            }
        }
    }

    [Fact]
    public async Task GivenParallelCommitsReusingOneContributionUid_WhenCommitted_ThenExactlyOneWinsAndTheRestAreContributionAlreadyExists()
    {
        OpenEhrStoreSet stores = await CreateRaceStoresAsync();

        for (int round = 0; round < Rounds; round++)
        {
            EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
            var contributionUid = Guid.NewGuid();
            Guid[] compositionUids = [.. Enumerable.Range(0, ParallelCommits).Select(_ => Guid.NewGuid())];

            CommitResult[] results = await RaceAsync(
                stores,
                i => TestWrites.Contribution(
                    ehr.EhrId,
                    TestRm.At(1),
                    [TestWrites.CreateCompositionVersion(compositionUids[i], TestRm.At(1))],
                    uid: contributionUid));

            CommitResult.Committed committed = results.OfType<CommitResult.Committed>().ShouldHaveSingleItem($"round {round}");
            results.OfType<CommitResult.ContributionAlreadyExists>()
                .ShouldAllBe(r => r == new CommitResult.ContributionAlreadyExists(contributionUid));
            results.OfType<CommitResult.ContributionAlreadyExists>().Count().ShouldBe(ParallelCommits - 1, $"round {round}");
            Guid winner = Guid.Parse(committed.Contribution.Versions.ShouldHaveSingleItem().Uid.ObjectIdPart);
            foreach (Guid loser in compositionUids.Where(uid => uid != winner))
            {
                (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, loser, CancellationToken.None))
                    .ShouldBeNull($"round {round}");
            }
        }
    }

    [Fact]
    public async Task GivenParallelContributionsCarryingOneSourceVersion_WhenCommitted_ThenExactlyOneWinsAndTheRestAreReceiptAlreadyCommitted()
    {
        OpenEhrStoreSet stores = await CreateRaceStoresAsync();

        for (int round = 0; round < Rounds; round++)
        {
            EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
            SourceVersionKey receipt = TestWrites.SourceVersion(logicalId: $"contended-{Guid.NewGuid():N}");
            Guid[] compositionUids = [.. Enumerable.Range(0, ParallelCommits).Select(_ => Guid.NewGuid())];

            CommitResult[] results = await RaceAsync(
                stores,
                i => TestWrites.CreateComposition(ehr.EhrId, compositionUids[i], TestRm.At(1)),
                i => TestWrites.Ingestion(receipt, ehr.EhrId, compositionUids[i]));

            CommitResult.Committed committed = results.OfType<CommitResult.Committed>().ShouldHaveSingleItem($"round {round}");
            results.OfType<CommitResult.ReceiptAlreadyCommitted>()
                .ShouldAllBe(r => r == new CommitResult.ReceiptAlreadyCommitted(receipt));
            results.OfType<CommitResult.ReceiptAlreadyCommitted>().Count().ShouldBe(ParallelCommits - 1, $"round {round}");
            Guid winner = Guid.Parse(committed.Contribution.Versions.ShouldHaveSingleItem().Uid.ObjectIdPart);
            (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None)).ShouldNotBeNull().ShouldSatisfyAllConditions(
                r => r.State.ShouldBe(ReceiptState.Committed, $"round {round}"),
                r => r.ContributionUid.ShouldBe(committed.Contribution.Uid, $"round {round}"));
            (await stores.Ingestion.GetAssociationAsync(Tenant1, receipt.Resource, CancellationToken.None))
                .ShouldBe(new SourceAssociation(receipt.Resource, ehr.EhrId, winner), $"round {round}");
            foreach (Guid loser in compositionUids.Where(uid => uid != winner))
            {
                (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, loser, CancellationToken.None))
                    .ShouldBeNull($"round {round}");
            }
        }
    }

    // A caller that changes the status while the store captures it must not split the stored status from the subject
    // link: the store derives the subject from the very snapshot it stores, so whichever subject the snapshot caught is
    // the linked one. Each round flips the subject id continuously on another thread for the whole commit.
    [Fact]
    public async Task GivenEhrStatusWhoseSubjectIsChangedDuringTheCommit_WhenCommitted_ThenTheLinkIsTheSubjectTheStoredStatusNames()
    {
        OpenEhrStoreSet stores = await CreateRaceStoresAsync();

        for (int round = 0; round < Rounds; round++)
        {
            var first = new SubjectKey("test-ns", $"flip-a-{Guid.NewGuid():N}");
            var second = new SubjectKey("test-ns", $"flip-b-{Guid.NewGuid():N}");
            var ehrId = Guid.NewGuid();
            var statusUid = Guid.NewGuid();
            ContributionWrite write = TestWrites.NewEhr(ehrId, statusUid, first, TestRm.At(0));
            ObjectId subjectId = write.Versions[0].Data.ShouldBeOfType<EhrStatus>().Subject!.ExternalRef!.Id!;

            CommitResult result = await CommitWhileFlippingAsync(stores, write, subjectId, first.Id, second.Id);

            result.ShouldBeOfType<CommitResult.Committed>($"round {round}");
            await AssertLinkFollowsTheStoredStatusAsync(stores, Tenant1, ehrId, statusUid, first, second);
        }
    }

    // A race needs at least one round of at least two contenders; a subclass that configures less would pass vacuously.
    private async Task<OpenEhrStoreSet> CreateRaceStoresAsync()
    {
        Rounds.ShouldBeGreaterThanOrEqualTo(1, "a race needs at least one round");
        ParallelCommits.ShouldBeGreaterThanOrEqualTo(2, "a race needs at least two contenders");
        return await CreateStoresAsync();
    }

    // Builds every write before any contender starts, so nothing can fail between a contender starting and reporting
    // ready. Each contender then reports ready and waits asynchronously at the start gate, which opens only once every
    // contender is ready: the commits are admitted together, however slowly the pool starts the tasks, and no contender
    // holds a pool thread while it waits. Any exception from a commit fails the test through Task.WhenAll.
    private async Task<CommitResult[]> RaceAsync(
        OpenEhrStoreSet stores, Func<int, ContributionWrite> write, Func<int, IngestionWrite>? ingestion = null)
    {
        TenantId tenant = Tenant1;
        (ContributionWrite Contribution, IngestionWrite? Ingestion)[] writes =
            [.. Enumerable.Range(0, ParallelCommits).Select(i => (write(i), ingestion?.Invoke(i)))];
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

    // The flipper starts before the commit and stops only after it, so the subject id keeps changing for the whole commit.
    // Any exception from either side fails the test.
    private async Task<CommitResult> CommitWhileFlippingAsync(
        OpenEhrStoreSet stores, ContributionWrite write, ObjectId subjectId, string firstId, string secondId)
    {
        using var stop = new CancellationTokenSource();
        var flipping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task flipper = Task.Run(() =>
        {
            flipping.SetResult();
            while (!stop.IsCancellationRequested)
            {
                subjectId.Value = secondId;
                subjectId.Value = firstId;
            }
        });

        await flipping.Task;
        try
        {
            return await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);
        }
        finally
        {
            await stop.CancelAsync();
            await flipper;
        }
    }
}
