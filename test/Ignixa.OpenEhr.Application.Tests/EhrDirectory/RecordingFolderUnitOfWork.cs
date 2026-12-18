// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.EhrDirectory;

/// <summary>
/// A directory-capable unit of work that delegates to another <see cref="IFolderStore"/> and records every contribution a
/// handler asks it to commit, so a test can tell a refusal the handler made itself (nothing reached the store) from one
/// the store made.
/// </summary>
public sealed class RecordingFolderUnitOfWork(IFolderStore inner) : IFolderStore
{
    private readonly List<ContributionWrite> _commits = [];

    /// <summary>Gets the contributions passed to <see cref="CommitAsync"/>, in call order, whatever the result.</summary>
    public IReadOnlyList<ContributionWrite> Commits => _commits;

    /// <summary>
    /// Gets or sets a step run once, just before the next commit is forwarded (then cleared): a competing write that lands
    /// after the handler read the latest version and before its own commit reaches the store.
    /// </summary>
    public Func<Task>? BeforeNextCommit { get; set; }

    public async Task<CommitResult> CommitAsync(
        TenantId tenantId, ContributionWrite contribution, IngestionWrite? ingestion, CancellationToken cancellationToken)
    {
        _commits.Add(contribution);
        if (BeforeNextCommit is { } competing)
        {
            BeforeNextCommit = null;
            await competing();
        }

        return await inner.CommitAsync(tenantId, contribution, ingestion, cancellationToken);
    }

    public Task<Guid?> GetDirectoryUidAsync(TenantId tenantId, Guid ehrId, CancellationToken cancellationToken) =>
        inner.GetDirectoryUidAsync(tenantId, ehrId, cancellationToken);

    public Task<VersionedObjectRecord?> GetVersionedObjectAsync(TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
        inner.GetVersionedObjectAsync(tenantId, ehrId, uid, cancellationToken);

    public Task<VersionRecord?> GetLatestVersionAsync(TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
        inner.GetLatestVersionAsync(tenantId, ehrId, uid, cancellationToken);

    public Task<VersionRecord?> GetVersionAsync(TenantId tenantId, Guid ehrId, ObjectVersionId versionUid, CancellationToken cancellationToken) =>
        inner.GetVersionAsync(tenantId, ehrId, versionUid, cancellationToken);

    public Task<VersionRecord?> GetVersionAtTimeAsync(
        TenantId tenantId, Guid ehrId, Guid uid, DateTimeOffset time, CancellationToken cancellationToken) =>
        inner.GetVersionAtTimeAsync(tenantId, ehrId, uid, time, cancellationToken);

    public Task<IReadOnlyList<VersionRecord>> GetVersionsAsync(TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
        inner.GetVersionsAsync(tenantId, ehrId, uid, cancellationToken);
}
