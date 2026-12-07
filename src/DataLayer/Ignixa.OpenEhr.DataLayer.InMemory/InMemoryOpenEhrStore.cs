// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.DataLayer.InMemory;

/// <summary>
/// A non-durable, thread-safe implementation of every storage port over one shared state, for development and tests.
/// Data is partitioned by tenant and each tenant has its own lock (see <see cref="TenantState"/>), so tenants never
/// contend and nothing crosses a tenant boundary. RM payloads are stored as canonical JSON and rebuilt on every read.
/// Operations complete synchronously; failures, such as the default <see cref="TenantId"/>, surface through the
/// returned task. Arguments are otherwise trusted to honour their nullability.
/// </summary>
public sealed class InMemoryOpenEhrStore :
    IOpenEhrUnitOfWork,
    IEhrStore,
    ISubjectLinkStore,
    IVersionedObjectStore,
    IContributionStore,
    ITemplateStore,
    IIngestionStore
{
    private readonly ConcurrentDictionary<TenantId, TenantState> _tenants = new();

    /// <inheritdoc />
    public Task<CommitResult> CommitAsync(
        TenantId tenantId,
        ContributionWrite contribution,
        IngestionWrite? ingestion,
        CancellationToken cancellationToken) =>
        Write(tenantId, state => state.Commit(contribution, ingestion), cancellationToken);

    /// <inheritdoc />
    public Task<EhrRecord?> GetAsync(TenantId tenantId, Guid ehrId, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.GetEhr(ehrId), cancellationToken);

    /// <inheritdoc />
    public Task<Guid?> FindEhrIdAsync(TenantId tenantId, SubjectKey subject, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.FindEhrId(subject), cancellationToken);

    /// <inheritdoc />
    public Task<VersionedObjectRecord?> GetVersionedObjectAsync(
        TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.GetVersionedObject(ehrId, uid), cancellationToken);

    /// <inheritdoc />
    public Task<VersionRecord?> GetLatestVersionAsync(
        TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.GetLatestVersion(ehrId, uid), cancellationToken);

    /// <inheritdoc />
    public Task<VersionRecord?> GetVersionAsync(
        TenantId tenantId, Guid ehrId, ObjectVersionId versionUid, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.GetVersion(ehrId, versionUid), cancellationToken);

    /// <inheritdoc />
    public Task<VersionRecord?> GetVersionAtTimeAsync(
        TenantId tenantId, Guid ehrId, Guid uid, DateTimeOffset time, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.GetVersionAtTime(ehrId, uid, time), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<VersionRecord>> GetVersionsAsync(
        TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
        ReadList(tenantId, state => state.GetVersions(ehrId, uid), cancellationToken);

    /// <inheritdoc />
    public Task<ContributionRecord?> GetAsync(
        TenantId tenantId, Guid ehrId, Guid contributionUid, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.GetContribution(ehrId, contributionUid), cancellationToken);

    /// <inheritdoc />
    public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
        Write(tenantId, state => state.AddTemplate(templateRecord), cancellationToken);

    /// <inheritdoc />
    public Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.GetTemplate(templateId), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<TemplateRecord>> ListAsync(TenantId tenantId, CancellationToken cancellationToken) =>
        ReadList(tenantId, state => state.ListTemplates(), cancellationToken);

    /// <inheritdoc />
    public Task<SourceReceipt?> GetReceiptAsync(
        TenantId tenantId, SourceVersionKey key, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.GetReceipt(key), cancellationToken);

    /// <inheritdoc />
    public Task<SourceReceipt> RecordFailureAsync(
        TenantId tenantId,
        SourceVersionKey key,
        string errorMessage,
        int maxAttempts,
        CancellationToken cancellationToken) =>
        Write(
            tenantId,
            state =>
            {
                ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);
                return state.RecordFailure(key, errorMessage, maxAttempts);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<SourceAssociation?> GetAssociationAsync(
        TenantId tenantId, SourceResourceKey key, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.GetAssociation(key), cancellationToken);

    /// <inheritdoc />
    public Task<DateTimeOffset?> GetCheckpointAsync(
        TenantId tenantId, string sourceEndpoint, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.GetCheckpoint(sourceEndpoint), cancellationToken);

    // A read never creates a tenant: an unknown tenant simply has no data, so it answers "not found".
    private Task<T?> Read<T>(TenantId tenantId, Func<TenantState, T?> read, CancellationToken cancellationToken) =>
        InMemoryTask.Run(
            () =>
            {
                TenantId.ThrowIfDefault(tenantId);
                return _tenants.TryGetValue(tenantId, out TenantState? state) ? read(state) : default;
            },
            cancellationToken);

    private Task<IReadOnlyList<T>> ReadList<T>(
        TenantId tenantId, Func<TenantState, IReadOnlyList<T>> read, CancellationToken cancellationToken) =>
        InMemoryTask.Run(
            () =>
            {
                TenantId.ThrowIfDefault(tenantId);
                return _tenants.TryGetValue(tenantId, out TenantState? state) ? read(state) : [];
            },
            cancellationToken);

    private Task<T> Write<T>(TenantId tenantId, Func<TenantState, T> write, CancellationToken cancellationToken) =>
        InMemoryTask.Run(
            () =>
            {
                TenantId.ThrowIfDefault(tenantId);
                return write(_tenants.GetOrAdd(tenantId, static _ => new TenantState()));
            },
            cancellationToken);
}
