// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Tags;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

// What the contract suite cannot see through the ports: the ports read tags only through targets that exist, and a
// purged uid is never created again, so a tag left behind by a purge would be invisible yet still held.
public sealed class InMemoryPhysicalDeleteTests
{
    private static readonly TenantId Tenant = new(1);
    private static readonly PurgeAudit Audit = new("admin", PurgeReason.GdprErasure);

    [Fact]
    public async Task GivenTaggedTargets_WhenACompositionAndThenItsEhrArePurged_ThenNoTagOfThemIsLeftBehind()
    {
        var store = new InMemoryOpenEhrStore(new HmacSourceKeyDigester(new TestPurgeKeyProvider(TestPurgeKeyProvider.FirstKey)), TimeProvider.System);
        Guid ehrId = Guid.NewGuid(), statusUid = Guid.NewGuid(), purged = Guid.NewGuid(), kept = Guid.NewGuid();
        Guid otherEhr = Guid.NewGuid(), otherComposition = Guid.NewGuid();
        await CommitAsync(store, OpenEhrTestWrites.NewEhr(ehrId, statusUid, null, OpenEhrTestRm.At(0)));
        await CommitAsync(store, OpenEhrTestWrites.CreateComposition(ehrId, purged, OpenEhrTestRm.At(1)));
        await CommitAsync(store, OpenEhrTestWrites.CreateComposition(ehrId, kept, OpenEhrTestRm.At(1)));
        await CommitAsync(store, OpenEhrTestWrites.NewEhr(otherEhr, Guid.NewGuid(), null, OpenEhrTestRm.At(0)));
        await CommitAsync(store, OpenEhrTestWrites.CreateComposition(otherEhr, otherComposition, OpenEhrTestRm.At(1)));
        var status = new ItemTagTarget(VersionedObjectKind.EhrStatus, statusUid);
        var keptTarget = new ItemTagTarget(VersionedObjectKind.Composition, kept);
        var otherTarget = new ItemTagTarget(VersionedObjectKind.Composition, otherComposition);
        await TagAsync(store, ehrId, new ItemTagTarget(VersionedObjectKind.Composition, purged));
        await TagAsync(store, ehrId, new ItemTagTarget(VersionedObjectKind.Composition, purged, OpenEhrTestRm.VersionId(purged, 1).Value));
        await TagAsync(store, ehrId, status);
        await TagAsync(store, ehrId, keptTarget);
        await TagAsync(store, otherEhr, otherTarget);

        (await store.PurgeAsync(Tenant, PurgeTarget.Composition(ehrId, purged), Audit, 100, CancellationToken.None)).ShouldBeOfType<PurgeResult.Purged>();
        store.TaggedTargets(Tenant).ShouldBe([status, keptTarget, otherTarget], ignoreOrder: true);

        (await store.PurgeAsync(Tenant, PurgeTarget.Ehr(ehrId), Audit, 100, CancellationToken.None)).ShouldBeOfType<PurgeResult.Purged>();
        store.TaggedTargets(Tenant).ShouldBe([otherTarget]);
    }

    private static async Task CommitAsync(InMemoryOpenEhrStore store, Domain.Storage.ContributionWrite contribution) =>
        (await store.CommitAsync(Tenant, contribution, null, CancellationToken.None)).ShouldBeOfType<Domain.Storage.CommitResult.Committed>();

    private static async Task TagAsync(InMemoryOpenEhrStore store, Guid ehrId, ItemTagTarget target) =>
        (await store.ReplaceAsync(Tenant, ehrId, target, [new ItemTag("k", "v", null)], CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.TagList>();
}
