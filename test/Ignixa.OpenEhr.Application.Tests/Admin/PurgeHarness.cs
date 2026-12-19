// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Admin;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.Tests.Admin;

/// <summary>
/// The two purge handlers over one <see cref="InMemoryOpenEhrStore"/> whose digester has the fixed test purge key, and a
/// <see cref="ManualTimeProvider"/> that stamps tombstones. Data is written straight to the store.
/// </summary>
internal sealed class PurgeHarness
{
    public static readonly TenantId TenantA = new(1);
    public static readonly TenantId TenantB = new(2);

    public PurgeHarness()
    {
        Digester = new HmacSourceKeyDigester(Keys);
        Store = new InMemoryOpenEhrStore(Digester, Time);
        PurgeEhr = new PurgeEhrHandler(Store, Digester, Options);
        PurgeComposition = new PurgeCompositionHandler(Store, Digester, Options);
    }

    public ManualTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 18, 2, 3, 4, 567, TimeSpan.Zero));

    public TestPurgeKeyProvider Keys { get; } = new(TestPurgeKeyProvider.FirstKey);

    public HmacSourceKeyDigester Digester { get; }

    public InMemoryOpenEhrStore Store { get; }

    /// <summary>Gets the options both handlers read per request; a test may change them.</summary>
    public PhysicalDeleteOptions Options { get; } = new();

    public PurgeEhrHandler PurgeEhr { get; }

    public PurgeCompositionHandler PurgeComposition { get; }

    public async Task<Guid> CreateEhrAsync(TenantId tenantId, Guid? ehrId = null)
    {
        Guid id = ehrId ?? Guid.NewGuid();
        await CommitAsync(tenantId, OpenEhrTestWrites.NewEhr(id, Guid.NewGuid(), null, OpenEhrTestRm.At(0)));
        return id;
    }

    public async Task<Guid> CreateCompositionAsync(TenantId tenantId, Guid ehrId, SourceVersionKey? source = null, Guid? uid = null)
    {
        Guid composition = uid ?? Guid.NewGuid();
        await CommitAsync(
            tenantId,
            OpenEhrTestWrites.CreateComposition(ehrId, composition, OpenEhrTestRm.At(1)),
            source is null ? null : OpenEhrTestWrites.Ingestion(source, ehrId, composition));
        return composition;
    }

    public Task<OpenEhrResult<PurgeView>> PurgeEhrAsync(
        TenantId tenantId, Guid ehrId, string actorId = "admin-1", PurgeReason reason = PurgeReason.GdprErasure) =>
        PurgeEhr.HandleAsync(new PurgeEhrCommand(tenantId, ehrId, actorId, reason), CancellationToken.None);

    public Task<OpenEhrResult<PurgeView>> PurgeCompositionAsync(
        TenantId tenantId, Guid ehrId, string uid, string actorId = "admin-1", PurgeReason reason = PurgeReason.GdprErasure) =>
        PurgeComposition.HandleAsync(new PurgeCompositionCommand(tenantId, ehrId, uid, actorId, reason), CancellationToken.None);

    private async Task CommitAsync(TenantId tenantId, ContributionWrite contribution, IngestionWrite? ingestion = null) =>
        (await Store.CommitAsync(tenantId, contribution, ingestion, CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();
}
