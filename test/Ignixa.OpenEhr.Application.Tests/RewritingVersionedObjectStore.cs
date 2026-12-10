// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// Delegates to another store, but reports the latest version of one object rewritten by a function: a stand-in for a
/// state the store cannot reach in a test, such as a version numbered <see cref="int.MaxValue"/>.
/// </summary>
public sealed class RewritingVersionedObjectStore(IVersionedObjectStore inner, Guid rewrittenUid, Func<VersionRecord, VersionRecord> rewrite)
    : IVersionedObjectStore
{
    public async Task<VersionRecord?> GetLatestVersionAsync(
        TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken)
    {
        VersionRecord? latest = await inner.GetLatestVersionAsync(tenantId, ehrId, uid, cancellationToken);
        return latest is not null && uid == rewrittenUid ? rewrite(latest) : latest;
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
