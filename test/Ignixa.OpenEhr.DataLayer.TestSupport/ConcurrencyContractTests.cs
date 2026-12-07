// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of <see cref="IOpenEhrUnitOfWork"/> under contention: when parallel commits race for the same precondition,
/// exactly one is committed and every other one fails that precondition as a result, never as an exception. Each round
/// races fresh data in <see cref="OpenEhrStoreContractTestBase.Tenant1"/>, so the rounds share one allocation.
/// </summary>
public abstract class ConcurrencyContractTests : OpenEhrStoreContractTestBase
{
    /// <summary>Gets the number of independent races per test; a slower store may run fewer.</summary>
    protected virtual int Rounds => 50;

    /// <summary>Gets the number of commits racing in each round.</summary>
    protected virtual int ParallelCommits => 32;

    [Fact]
    public async Task GivenParallelUpdatesWithTheSamePrecedingVersion_WhenCommitted_ThenExactlyOneWinsAndTheRestConflict()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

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
                .ShouldAllBe(r => r.VersionedObjectUid == compositionUid && r.LatestVersionUid!.Value == latest);
            results.OfType<CommitResult.VersionConflict>().Count().ShouldBe(ParallelCommits - 1, $"round {round}");
            (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))
                .Count.ShouldBe(2, $"round {round}");
        }
    }

    [Fact]
    public async Task GivenParallelNewEhrsWithTheSameSubject_WhenCommitted_ThenExactlyOneIsLinkedAndTheRestAreSubjectAlreadyLinked()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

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
        OpenEhrStoreSet stores = await CreateStoresAsync();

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

    // Builds every write first, then releases all commits at once so they contend for the same precondition. Any
    // exception from a commit fails the test through Task.WhenAll.
    private async Task<CommitResult[]> RaceAsync(OpenEhrStoreSet stores, Func<int, ContributionWrite> write)
    {
        using var start = new ManualResetEventSlim(false);
        TenantId tenant = Tenant1;
        Task<CommitResult>[] commits = [.. Enumerable.Range(0, ParallelCommits)
            .Select(i =>
            {
                ContributionWrite contribution = write(i);
                return Task.Run(() =>
                {
                    start.Wait();
                    return stores.UnitOfWork.CommitAsync(tenant, contribution, null, CancellationToken.None);
                });
            })];
        start.Set();
        return await Task.WhenAll(commits);
    }
}
