// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// Delegates to another store, but can run an action right after the latest version of one object has been read:
/// a deterministic stand-in for a concurrent writer that commits between a handler's read and its commit.
/// </summary>
public sealed class InterleavingVersionedObjectStore(IVersionedObjectStore inner) : IVersionedObjectStore
{
    private Guid _interleaveUid;
    private Func<Task>? _interleave;

    public void AfterNextLatestRead(Guid uid, Func<Task> action)
    {
        _interleaveUid = uid;
        _interleave = action;
    }

    public async Task<VersionRecord?> GetLatestVersionAsync(
        TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken)
    {
        VersionRecord? latest = await inner.GetLatestVersionAsync(tenantId, ehrId, uid, cancellationToken);
        if (uid == _interleaveUid && _interleave is { } action)
        {
            _interleave = null;
            await action();
        }

        return latest;
    }

    public Task<VersionedObjectRecord?> GetVersionedObjectAsync(
        TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
        inner.GetVersionedObjectAsync(tenantId, ehrId, uid, cancellationToken);

    public Task<VersionRecord?> GetVersionAsync(
        TenantId tenantId, Guid ehrId, ObjectVersionId versionUid, CancellationToken cancellationToken) =>
        inner.GetVersionAsync(tenantId, ehrId, versionUid, cancellationToken);

    public Task<VersionRecord?> GetVersionAtTimeAsync(
        TenantId tenantId, Guid ehrId, Guid uid, DateTimeOffset time, CancellationToken cancellationToken) =>
        inner.GetVersionAtTimeAsync(tenantId, ehrId, uid, time, cancellationToken);

    public Task<IReadOnlyList<VersionRecord>> GetVersionsAsync(
        TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
        inner.GetVersionsAsync(tenantId, ehrId, uid, cancellationToken);
}