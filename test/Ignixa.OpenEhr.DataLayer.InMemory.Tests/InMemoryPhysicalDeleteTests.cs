// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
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

    [Fact]
    public async Task GivenDigestsUnderTwoKeys_WhenASourceIsChecked_ThenItIsDigestedOncePerRetainedKeyId()
    {
        var keys = new TestPurgeKeyProvider(TestPurgeKeyProvider.FirstKey);
        var digester = new CountingDigester(new HmacSourceKeyDigester(keys));
        var store = new InMemoryOpenEhrStore(digester, TimeProvider.System);
        Guid ehrId = Guid.NewGuid();
        await CommitAsync(store, OpenEhrTestWrites.NewEhr(ehrId, Guid.NewGuid(), null, OpenEhrTestRm.At(0)));
        for (int i = 0; i < 6; i++)
        {
            var composition = Guid.NewGuid();
            await CommitAsyncWithSource(store, ehrId, composition, OpenEhrTestWrites.SourceVersion($"obs-{i}", "1"));
            if (i == 3)
            {
                keys.Rotate(TestPurgeKeyProvider.SecondKey);
            }

            (await store.PurgeAsync(Tenant, PurgeTarget.Composition(ehrId, composition), Audit, 100, CancellationToken.None))
                .ShouldBeOfType<PurgeResult.Purged>();
        }

        digester.KeyedDigests.Clear();

        (await store.IsSourceTombstonedAsync(Tenant, OpenEhrTestWrites.SourceVersion("obs-99").Resource, CancellationToken.None)).ShouldBeFalse();

        digester.KeyedDigests.Order(StringComparer.Ordinal).ShouldBe([TestPurgeKeyProvider.FirstKey.KeyId, TestPurgeKeyProvider.SecondKey.KeyId]);
        (await store.IsSourceTombstonedAsync(Tenant, OpenEhrTestWrites.SourceVersion("obs-5").Resource, CancellationToken.None)).ShouldBeTrue();
        (await store.IsSourceTombstonedAsync(Tenant, OpenEhrTestWrites.SourceVersion("obs-0").Resource, CancellationToken.None)).ShouldBeTrue();
    }

    [Fact]
    public async Task GivenManyTombstoneDigests_WhenSourcesAndVersionsAreChecked_ThenNoLookupEnumeratesTheStoredDigests()
    {
        var keys = new TestPurgeKeyProvider(TestPurgeKeyProvider.FirstKey);
        var store = new InMemoryOpenEhrStore(new HmacSourceKeyDigester(keys), TimeProvider.System);
        Guid ehrId = Guid.NewGuid();
        await CommitAsync(store, OpenEhrTestWrites.NewEhr(ehrId, Guid.NewGuid(), null, OpenEhrTestRm.At(0)));
        for (int i = 0; i < 20; i++)
        {
            var composition = Guid.NewGuid();
            await CommitAsyncWithSource(store, ehrId, composition, OpenEhrTestWrites.SourceVersion($"obs-{i}", "1"));
            if (i == 10)
            {
                keys.Rotate(TestPurgeKeyProvider.SecondKey);
            }

            (await store.PurgeAsync(Tenant, PurgeTarget.Composition(ehrId, composition), Audit, 100, CancellationToken.None))
                .ShouldBeOfType<PurgeResult.Purged>();
        }

        (await store.IsSourceTombstonedAsync(Tenant, OpenEhrTestWrites.SourceVersion("obs-99").Resource, CancellationToken.None)).ShouldBeFalse();
        (await store.IsSourceTombstonedAsync(Tenant, OpenEhrTestWrites.SourceVersion("obs-3").Resource, CancellationToken.None)).ShouldBeTrue();
        (await store.IsSourceVersionTombstonedAsync(Tenant, OpenEhrTestWrites.SourceVersion("obs-99"), CancellationToken.None)).ShouldBeFalse();
        (await store.IsSourceVersionTombstonedAsync(Tenant, OpenEhrTestWrites.SourceVersion("obs-15"), CancellationToken.None)).ShouldBeTrue();

        // A lookup probes each key id's set by membership; it never walks the digests stored in it.
        store.TombstoneDigestEnumerations(Tenant).ShouldBe(0);
    }

    [Fact]
    public async Task GivenManyTombstoneDigests_WhenIngestionsAndFailuresAreChecked_ThenTheyAreDigestedOncePerKindAndKeyIdAndNoDigestIsEnumerated()
    {
        var keys = new TestPurgeKeyProvider(TestPurgeKeyProvider.FirstKey);
        var digester = new CountingDigester(new HmacSourceKeyDigester(keys));
        var store = new InMemoryOpenEhrStore(digester, TimeProvider.System);
        Guid ehrId = Guid.NewGuid();
        await CommitAsync(store, OpenEhrTestWrites.NewEhr(ehrId, Guid.NewGuid(), null, OpenEhrTestRm.At(0)));
        for (int i = 0; i < 20; i++)
        {
            var composition = Guid.NewGuid();
            await CommitAsyncWithSource(store, ehrId, composition, OpenEhrTestWrites.SourceVersion($"obs-{i}", "1"));
            if (i == 10)
            {
                keys.Rotate(TestPurgeKeyProvider.SecondKey);
            }

            (await store.PurgeAsync(Tenant, PurgeTarget.Composition(ehrId, composition), Audit, 100, CancellationToken.None))
                .ShouldBeOfType<PurgeResult.Purged>();
        }

        digester.KeyedDigests.Clear();
        var fresh = Guid.NewGuid();
        await CommitAsyncWithSource(store, ehrId, fresh, OpenEhrTestWrites.SourceVersion("obs-99", "1"));

        // A receipt is checked by its version and resource digests under each of the two retained key ids.
        digester.KeyedDigests.Count.ShouldBe(4);
        (await store.CommitAsync(
            Tenant,
            OpenEhrTestWrites.CreateComposition(ehrId, Guid.NewGuid(), OpenEhrTestRm.At(3)),
            OpenEhrTestWrites.Ingestion(OpenEhrTestWrites.SourceVersion("obs-4", "2")),
            CancellationToken.None)).ShouldBe(new Domain.Storage.CommitResult.SourcePurged(OpenEhrTestWrites.SourceVersion("obs-4").Resource));
        await Should.ThrowAsync<SourcePurgedException>(
            () => store.RecordFailureAsync(Tenant, OpenEhrTestWrites.SourceVersion("obs-15", "3"), "refused", 3, CancellationToken.None));
        store.TombstoneDigestEnumerations(Tenant).ShouldBe(0);
    }

    [Fact]
    public async Task GivenManyReceiptsAndAPurgeWithNoCandidateSource_WhenItRuns_ThenOwnerDiscoveryVisitsNoReceiptAndTracksNothing()
    {
        var store = new InMemoryOpenEhrStore(new HmacSourceKeyDigester(new TestPurgeKeyProvider(TestPurgeKeyProvider.FirstKey)), TimeProvider.System);
        Guid ehrId = Guid.NewGuid();
        await CommitAsync(store, OpenEhrTestWrites.NewEhr(ehrId, Guid.NewGuid(), null, OpenEhrTestRm.At(0)));
        for (int i = 0; i < 10; i++)
        {
            await CommitAsyncWithSource(store, ehrId, Guid.NewGuid(), OpenEhrTestWrites.SourceVersion($"obs-{i}", "1"));
        }

        var unsourced = Guid.NewGuid();
        await CommitAsync(store, OpenEhrTestWrites.CreateComposition(ehrId, unsourced, OpenEhrTestRm.At(1)));
        Guid bareEhr = Guid.NewGuid();
        await CommitAsync(store, OpenEhrTestWrites.NewEhr(bareEhr, Guid.NewGuid(), null, OpenEhrTestRm.At(0)));

        (await store.PurgeAsync(Tenant, PurgeTarget.Composition(ehrId, unsourced), Audit, 100, CancellationToken.None)).ShouldBeOfType<PurgeResult.Purged>();
        store.PurgeOwnerDiscovery(Tenant).ShouldBe((ReceiptsVisited: 0, TrackedSources: 0));
        (await store.PurgeAsync(Tenant, PurgeTarget.Ehr(bareEhr), Audit, 100, CancellationToken.None)).ShouldBeOfType<PurgeResult.Purged>();
        store.PurgeOwnerDiscovery(Tenant).ShouldBe((ReceiptsVisited: 0, TrackedSources: 0));
    }

    [Fact]
    public async Task GivenManyUnrelatedReceipts_WhenAPurgedSourceIsOwnedByAnotherReceipt_ThenOwnerTrackingHoldsOnlyThatCandidate()
    {
        var store = new InMemoryOpenEhrStore(new HmacSourceKeyDigester(new TestPurgeKeyProvider(TestPurgeKeyProvider.FirstKey)), TimeProvider.System);
        Guid ehrId = Guid.NewGuid();
        await CommitAsync(store, OpenEhrTestWrites.NewEhr(ehrId, Guid.NewGuid(), null, OpenEhrTestRm.At(0)));
        for (int i = 0; i < 10; i++)
        {
            await CommitAsyncWithSource(store, ehrId, Guid.NewGuid(), OpenEhrTestWrites.SourceVersion($"unrelated-{i}", "1"));
        }

        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        await CommitAsyncWithSource(store, ehrId, first, OpenEhrTestWrites.SourceVersion("obs-1", "1"));
        await CommitAsyncWithSource(store, ehrId, second, OpenEhrTestWrites.SourceVersion("obs-1", "2"));

        PurgeTombstone tombstone = (await store.PurgeAsync(Tenant, PurgeTarget.Composition(ehrId, second), Audit, 100, CancellationToken.None))
            .ShouldBeOfType<PurgeResult.Purged>().Tombstone;

        tombstone.SourceKeys.ShouldBeEmpty();
        store.PurgeOwnerDiscovery(Tenant).TrackedSources.ShouldBe(1);
    }

    private static async Task CommitAsyncWithSource(InMemoryOpenEhrStore store, Guid ehrId, Guid composition, SourceVersionKey source) =>
        (await store.CommitAsync(
            Tenant,
            OpenEhrTestWrites.CreateComposition(ehrId, composition, OpenEhrTestRm.At(1)),
            OpenEhrTestWrites.Ingestion(source, ehrId, composition),
            CancellationToken.None)).ShouldBeOfType<Domain.Storage.CommitResult.Committed>();

    private static async Task CommitAsync(InMemoryOpenEhrStore store, Domain.Storage.ContributionWrite contribution) =>
        (await store.CommitAsync(Tenant, contribution, null, CancellationToken.None)).ShouldBeOfType<Domain.Storage.CommitResult.Committed>();

    private static async Task TagAsync(InMemoryOpenEhrStore store, Guid ehrId, ItemTagTarget target) =>
        (await store.ReplaceAsync(Tenant, ehrId, target, [new ItemTag("k", "v", null)], CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.TagList>();

    // Records the key id of every keyed digest (the lookup's HMACs), passing every call on.
    private sealed class CountingDigester(ISourceKeyDigester inner) : ISourceKeyDigester
    {
        public List<string> KeyedDigests { get; } = [];

        public string? CurrentKeyId(TenantId tenantId) => inner.CurrentKeyId(tenantId);

        public SourceKeyDigest Digest(TenantId tenantId, SourceResourceKey key) => inner.Digest(tenantId, key);

        public SourceKeyDigest Digest(TenantId tenantId, SourceResourceKey key, string keyId)
        {
            KeyedDigests.Add(keyId);
            return inner.Digest(tenantId, key, keyId);
        }

        public SourceKeyDigest Digest(TenantId tenantId, SourceVersionKey key, string keyId)
        {
            KeyedDigests.Add(keyId);
            return inner.Digest(tenantId, key, keyId);
        }

        public bool Matches(TenantId tenantId, SourceResourceKey key, SourceKeyDigest digest) => inner.Matches(tenantId, key, digest);
    }
}
