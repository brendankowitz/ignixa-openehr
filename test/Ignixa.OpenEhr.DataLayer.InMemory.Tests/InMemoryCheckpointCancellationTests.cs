// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

/// <summary>
/// The in-memory checkpoint compare-and-set waits for the tenant's lock synchronously, so a cancellation that arrives
/// while it waits must still be honoured once it holds the lock, before it changes anything. A commit whose audit is
/// read under the lock (<see cref="ReentrantIdentifierList"/>) holds the lock for as long as the test needs.
/// </summary>
public sealed class InMemoryCheckpointCancellationTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly TenantId Tenant = new(1);

    [Fact]
    public async Task GivenACompareAndSetWaitingForTheTenantsLock_WhenCanceledBeforeItGetsTheLock_ThenOperationCanceledAndTheCheckpointIsUnchanged()
    {
        var store = new InMemoryOpenEhrStore();
        var ehrId = Guid.NewGuid();
        await store.CommitAsync(Tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)), null, CancellationToken.None);
        (await store.TryAdvanceCheckpointAsync(Tenant, TestWrites.SourceEndpoint, null, TestRm.At(10), CancellationToken.None)).ShouldBeTrue();
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        AuditDetails audit = TestRm.Audit(TestRm.At(1));
        audit.Committer = new PartyIdentified
        {
            Name = "Lock holder",
            Identifiers = new ReentrantIdentifierList(
                [new DvIdentifier { Id = "holder" }],
                () =>
                {
                    held.Set();
                    release.Wait(Timeout).ShouldBeTrue();
                }),
        };
        var holding = new ContributionWrite(Guid.NewGuid(), ehrId, audit, TestRm.At(1), [TestWrites.CreateCompositionVersion(Guid.NewGuid(), TestRm.At(1))]);
        Task<CommitResult>? commit = null;
        var holder = new Thread(() => commit = store.CommitAsync(Tenant, holding, null, CancellationToken.None));
        holder.Start();
        held.Wait(Timeout).ShouldBeTrue();
        using var canceled = new CancellationTokenSource();
        Task<bool>? advance = null;
        var advancer = new Thread(
            () => advance = store.TryAdvanceCheckpointAsync(Tenant, TestWrites.SourceEndpoint, TestRm.At(10), TestRm.At(20), canceled.Token));
        advancer.Start();

        // The advancer passed its entry check and blocks on the lock the holder has.
        SpinWait.SpinUntil(() => (advancer.ThreadState & ThreadState.WaitSleepJoin) != 0, Timeout).ShouldBeTrue();
        await canceled.CancelAsync();
        release.Set();
        holder.Join(Timeout).ShouldBeTrue();
        advancer.Join(Timeout).ShouldBeTrue();

        (await commit.ShouldNotBeNull()).ShouldBeOfType<CommitResult.Committed>();
        await Should.ThrowAsync<OperationCanceledException>(() => advance.ShouldNotBeNull());
        (await store.GetCheckpointAsync(Tenant, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBe(TestRm.At(10));
    }
}
