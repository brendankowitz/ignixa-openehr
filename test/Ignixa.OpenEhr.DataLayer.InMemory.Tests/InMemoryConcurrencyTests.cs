// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

public sealed class InMemoryConcurrencyTests
{
    private const int Rounds = 50;
    private const int ParallelCommits = 32;

    [Fact]
    public async Task GivenManyParallelUpdatesWithTheSameExpectedPreceding_WhenCommitted_ThenExactlyOneWinsAndTheRestConflict()
    {
        var tenant = new TenantId(1);

        for (int round = 0; round < Rounds; round++)
        {
            OpenEhrStoreSet stores = InMemoryStoreFactory.Create();
            var ehrId = Guid.NewGuid();
            var compositionUid = Guid.NewGuid();
            await stores.UnitOfWork.CommitAsync(
                tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)), null, CancellationToken.None);
            await stores.UnitOfWork.CommitAsync(
                tenant, TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1)), null, CancellationToken.None);

            using var start = new ManualResetEventSlim(false);
            Task<CommitResult>[] commits = Enumerable.Range(0, ParallelCommits)
                .Select(i => Task.Run(() =>
                {
                    ContributionWrite write = TestWrites.UpdateComposition(ehrId, compositionUid, 2, TestRm.At(2), $"writer {i}");
                    start.Wait();
                    return stores.UnitOfWork.CommitAsync(tenant, write, null, CancellationToken.None);
                }))
                .ToArray();
            start.Set();
            CommitResult[] results = await Task.WhenAll(commits);

            results.OfType<CommitResult.Committed>().Count().ShouldBe(1, $"round {round}");
            results.OfType<CommitResult.VersionConflict>().Count().ShouldBe(ParallelCommits - 1, $"round {round}");
            (await stores.VersionedObjects.GetVersionsAsync(tenant, ehrId, compositionUid, CancellationToken.None))
                .Count.ShouldBe(2, $"round {round}");
        }
    }
}
