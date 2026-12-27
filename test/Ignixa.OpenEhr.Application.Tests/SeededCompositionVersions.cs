// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// Versions written straight to an <see cref="InMemoryOpenEhrStore"/>, bypassing every Application check: data a store
/// may already hold from before a rule was enforced (a composition whose archetype drifted between versions, say).
/// </summary>
public static class SeededCompositionVersions
{
    /// <summary>
    /// Commits the next version of the composition <paramref name="compositionUid"/>: its latest content changed by
    /// <paramref name="change"/>, a minute after the latest version, by the store alone. Returns the new version's uid.
    /// </summary>
    public static async Task<ObjectVersionId> AppendAsync(
        InMemoryOpenEhrStore store, TenantId tenantId, Guid ehrId, Guid compositionUid, Action<Composition> change)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(change);
        VersionRecord latest = (await store.GetLatestVersionAsync(tenantId, ehrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
        Composition composition = latest.Data.ShouldBeOfType<Composition>();
        change(composition);
        ObjectVersionId uid = ObjectVersionId.Create(compositionUid.ToString("D"), OpenEhrTestRm.SystemId, latest.Version + 1);
        composition.Uid = ObjectVersionId.Parse(uid.Value!);
        DateTimeOffset time = latest.TimeCommitted.AddMinutes(1);
        var write = new VersionWrite(
            VersionedObjectKind.Composition,
            compositionUid,
            VersionOperation.Update,
            uid,
            latest.Uid,
            OpenEhrTestRm.Audit(time, OpenEhrTerms.Modification, OpenEhrTerms.ModificationRubric),
            OpenEhrTerms.Complete,
            time,
            composition);
        CommitResult result = await store.CommitAsync(tenantId, OpenEhrTestWrites.Contribution(ehrId, time, [write]), null, CancellationToken.None);
        result.ShouldBeOfType<CommitResult.Committed>();
        return uid;
    }
}
