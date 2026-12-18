// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Queries;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Tags;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Rm;
using ItemTag = Ignixa.OpenEhr.Domain.Tags.ItemTag;

namespace Ignixa.OpenEhr.DataLayer.InMemory;

/// <summary>
/// A non-durable, thread-safe implementation of every storage port over one shared state, for development and tests.
/// Data is partitioned by tenant and each tenant has its own lock (see <see cref="TenantState"/>), so tenants never
/// contend and nothing crosses a tenant boundary. RM payloads are stored as canonical JSON and rebuilt on every read.
/// Operations complete synchronously; failures, such as the default <see cref="TenantId"/> or a null
/// argument, surface through the returned task. The physical delete (<see cref="IPhysicalDelete"/>) digests source keys
/// with the <see cref="ISourceKeyDigester"/> it is constructed with and stamps tombstones with its clock; tombstones, like
/// everything else, last as long as the process.
/// </summary>
public sealed class InMemoryOpenEhrStore :
    IEnforcesSubjectLinkIdentity,
    IEnforcesTemplateRevisions,
    IPhysicalDelete,
    IEhrStore,
    ISubjectLinkStore,
    IVersionedObjectStore,
    IFolderStore,
    IContributionStore,
    ITemplateStore,
    ITemplateSummaryStore,
    ITemplateLifecycle,
    IStoredQueryStore,
    IItemTagStore,
    IIngestionStore,
    IIngestionCheckpointStore,
    IIngestionReceiptQuery
{
    private static readonly TenantState NoData = new();

    private readonly ConcurrentDictionary<TenantId, TenantState> _tenants = new();
    private readonly ISourceKeyDigester _digester;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="InMemoryOpenEhrStore"/> class with no purge keys
    /// (<see cref="NoPurgeKeys"/>) and the system clock: a physical delete that needs a source key digest throws.
    /// </summary>
    public InMemoryOpenEhrStore()
        : this(new HmacSourceKeyDigester(NoPurgeKeys.Instance), TimeProvider.System)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="InMemoryOpenEhrStore"/> class.</summary>
    /// <param name="digester">The source key digester the physical delete digests and matches with (the application's).</param>
    /// <param name="timeProvider">The clock that stamps tombstones.</param>
    public InMemoryOpenEhrStore(ISourceKeyDigester digester, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(digester);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _digester = digester;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public Task<CommitResult> CommitAsync(
        TenantId tenantId,
        ContributionWrite contribution,
        IngestionWrite? ingestion,
        CancellationToken cancellationToken) =>
        Write(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(contribution);
                return state.Commit(tenantId, contribution, ingestion, _digester);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<EhrRecord?> GetAsync(TenantId tenantId, Guid ehrId, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.GetEhr(ehrId), cancellationToken);

    /// <inheritdoc />
    public Task<Guid?> FindEhrIdAsync(TenantId tenantId, SubjectKey subject, CancellationToken cancellationToken) =>
        Read(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(subject);
                return state.FindEhrId(subject);
            },
            cancellationToken);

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
        Read(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(versionUid);

                // The caller's object is mutable: its value is read once, and only the parsed copy is used after that.
                return ObjectVersionId.TryParse(versionUid.Value, out ObjectVersionId? selector)
                    ? state.GetVersion(ehrId, selector)
                    : throw new ArgumentException("The version uid is not a valid OBJECT_VERSION_ID.", nameof(versionUid));
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<VersionRecord?> GetVersionAtTimeAsync(
        TenantId tenantId, Guid ehrId, Guid uid, DateTimeOffset time, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.GetVersionAtTime(ehrId, uid, time), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<VersionRecord>> GetVersionsAsync(
        TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
        ReadList(tenantId, state => state.GetVersions(ehrId, uid), cancellationToken);

    /// <inheritdoc />
    public Task<Guid?> GetDirectoryUidAsync(TenantId tenantId, Guid ehrId, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.GetDirectoryUid(ehrId), cancellationToken);

    /// <inheritdoc />
    public Task<ContributionRecord?> GetAsync(
        TenantId tenantId, Guid ehrId, Guid contributionUid, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.GetContribution(ehrId, contributionUid), cancellationToken);

    /// <inheritdoc />
    public Task<bool> ExistsAsync(TenantId tenantId, Guid contributionUid, CancellationToken cancellationToken) =>
        Read(tenantId, state => state.ContributionExists(contributionUid), cancellationToken);

    /// <inheritdoc />
    public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
        Write(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(templateRecord);
                return state.AddTemplate(templateRecord);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
        Read(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(templateId);
                return state.GetTemplate(templateId);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<TemplateRecord>> ListAsync(TenantId tenantId, CancellationToken cancellationToken) =>
        ReadList(tenantId, state => state.ListTemplates(), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken) =>
        ReadList(tenantId, state => state.ListTemplateSummaries(), cancellationToken);

    /// <inheritdoc />
    public Task<TemplateChangeResult> ReplaceAsync(TenantId tenantId, TemplateRecord replacement, CancellationToken cancellationToken) =>
        Write(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(replacement);
                return state.ReplaceTemplate(replacement);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<TemplateChangeResult> DeleteAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
        Write(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(templateId);
                return state.DeleteTemplate(templateId);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<TemplateProtectionResult> ProtectAsync(
        TenantId tenantId, string owner, IReadOnlyDictionary<string, TemplateRevision> templates, CancellationToken cancellationToken) =>
        Write(
            tenantId,
            state =>
            {
                ArgumentException.ThrowIfNullOrEmpty(owner);
                ArgumentNullException.ThrowIfNull(templates);

                // The caller's map is read once, into an ordinal copy checked here, so the state never holds what it can change.
                Dictionary<string, TemplateRevision> copy = new(templates, StringComparer.Ordinal);
                if (copy.Values.Any(revision => revision is null))
                {
                    throw new ArgumentNullException(nameof(templates), "A template revision to protect must not be null.");
                }

                return state.ProtectTemplates(owner, copy);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<TemplateProvisionResult> ProvisionAsync(
        TenantId tenantId, string owner, IReadOnlyList<TemplateRecord> templates, CancellationToken cancellationToken) =>
        Write(
            tenantId,
            state =>
            {
                ArgumentException.ThrowIfNullOrEmpty(owner);
                ArgumentNullException.ThrowIfNull(templates);

                // The caller's list is read once, into a copy checked here; the revisions are taken before the tenant lock.
                TemplateRecord[] copy = [.. templates];
                if (copy.Any(template => template is null))
                {
                    throw new ArgumentNullException(nameof(templates), "A template to provision must not be null.");
                }

                if (copy.DistinctBy(template => template.TemplateId, StringComparer.Ordinal).Count() != copy.Length)
                {
                    throw new ArgumentException("A template id must not be provisioned twice in one call.", nameof(templates));
                }

                return state.ProvisionTemplates(owner, [.. copy.Select(StoredTemplate.Of)]);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<bool> AddAsync(TenantId tenantId, StoredQueryRecord query, CancellationToken cancellationToken) =>
        Write(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(query);
                return state.AddStoredQuery(query);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<StoredQueryRecord?> GetAsync(
        TenantId tenantId, QualifiedQueryName name, QueryVersionPattern version, CancellationToken cancellationToken) =>
        Read(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(name);
                return state.GetStoredQuery(name, version);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<StoredQueryRecord>> ListAsync(
        TenantId tenantId, string? namePattern, CancellationToken cancellationToken) =>
        ReadList(tenantId, state => state.ListStoredQueries(namePattern), cancellationToken);

    /// <inheritdoc />
    public Task<ItemTagResult> ReplaceAsync(
        TenantId tenantId,
        Guid ehrId,
        ItemTagTarget target,
        IReadOnlyList<ItemTag> tags,
        CancellationToken cancellationToken) =>
        Write(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(target);
                ArgumentNullException.ThrowIfNull(tags);
                return state.ReplaceItemTags(ehrId, target, tags);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<ItemTagResult> ListAsync(
        TenantId tenantId, Guid ehrId, ItemTagTarget target, CancellationToken cancellationToken) =>
        ReadAlways(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(target);
                return state.ListItemTags(ehrId, target);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<ItemTagResult> DeleteAsync(
        TenantId tenantId, Guid ehrId, ItemTagTarget target, string key, CancellationToken cancellationToken) =>
        Write(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(target);
                ArgumentNullException.ThrowIfNull(key);
                return state.DeleteItemTag(ehrId, target, key);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<ItemTagResult> ListByEhrAsync(
        TenantId tenantId, Guid ehrId, ItemTagFilter filter, CancellationToken cancellationToken) =>
        ReadAlways(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(filter);
                return state.ListEhrItemTags(ehrId, filter);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<SourceReceipt?> GetReceiptAsync(
        TenantId tenantId, SourceVersionKey key, CancellationToken cancellationToken) =>
        Read(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(key);
                return state.GetReceipt(key);
            },
            cancellationToken);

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
                ArgumentNullException.ThrowIfNull(key);
                ArgumentNullException.ThrowIfNull(errorMessage);
                ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);
                return state.RecordFailure(tenantId, key, errorMessage, maxAttempts, _digester);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<SourceAssociation?> GetAssociationAsync(
        TenantId tenantId, SourceResourceKey key, CancellationToken cancellationToken) =>
        Read(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(key);
                return state.GetAssociation(key);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<DateTimeOffset?> GetCheckpointAsync(
        TenantId tenantId, string sourceEndpoint, CancellationToken cancellationToken) =>
        Read(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(sourceEndpoint);
                return state.GetCheckpoint(sourceEndpoint);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<bool> TryAdvanceCheckpointAsync(
        TenantId tenantId,
        string sourceEndpoint,
        DateTimeOffset? expected,
        DateTimeOffset nextCheckpoint,
        CancellationToken cancellationToken) =>
        Write(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(sourceEndpoint);
                return state.TryAdvanceCheckpoint(sourceEndpoint, expected, nextCheckpoint, cancellationToken);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<SourceReceipt>> ListReceiptsAsync(
        TenantId tenantId,
        ReceiptState state,
        string? sourceEndpoint,
        int limit,
        SourceVersionKey? after,
        CancellationToken cancellationToken) =>
        ReadList(
            tenantId,
            tenant =>
            {
                ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, IIngestionReceiptQuery.MaxLimit);
                return tenant.ListReceipts(state, sourceEndpoint, limit, after);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<PurgeResult> PurgeAsync(
        TenantId tenantId, PurgeTarget target, PurgeAudit audit, int maxRows, CancellationToken cancellationToken) =>
        Write(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(target);
                ArgumentNullException.ThrowIfNull(audit);
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRows);
                return state.Purge(tenantId, target, audit, maxRows, _digester, _timeProvider);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<PurgeTombstone?> GetTombstoneAsync(TenantId tenantId, PurgeTarget target, CancellationToken cancellationToken) =>
        Read(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(target);
                return state.GetTombstone(target);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<bool> IsSourceTombstonedAsync(TenantId tenantId, SourceResourceKey key, CancellationToken cancellationToken) =>
        Read(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(key);
                return state.IsSourceTombstoned(tenantId, key, _digester);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<bool> IsSourceVersionTombstonedAsync(TenantId tenantId, SourceVersionKey key, CancellationToken cancellationToken) =>
        Read(
            tenantId,
            state =>
            {
                ArgumentNullException.ThrowIfNull(key);
                return state.IsSourceVersionTombstoned(tenantId, key, _digester);
            },
            cancellationToken);

    /// <summary>
    /// Returns, for <paramref name="tenantId"/>, the receipts the purges' owner discovery examined (summed over purges) and
    /// the number of sources the last purge's owner tracking held. For tests: a purge with no candidate source examines no
    /// receipt, and owner tracking holds the purge's candidate sources only, never the tenant's.
    /// </summary>
    internal (int ReceiptsVisited, int TrackedSources) PurgeOwnerDiscovery(TenantId tenantId)
    {
        TenantId.ThrowIfDefault(tenantId);
        return (_tenants.GetValueOrDefault(tenantId) ?? NoData).PurgeOwnerDiscovery();
    }

    /// <summary>
    /// Returns how often a tombstone lookup of <paramref name="tenantId"/> walked the stored digests. For tests: a lookup
    /// probes by membership only, so this stays zero however many digests are kept.
    /// </summary>
    internal int TombstoneDigestEnumerations(TenantId tenantId)
    {
        TenantId.ThrowIfDefault(tenantId);
        return (_tenants.GetValueOrDefault(tenantId) ?? NoData).TombstoneDigestEnumerations();
    }

    /// <summary>
    /// Returns every target of <paramref name="tenantId"/> that holds tags, whether or not the target still exists. For
    /// tests: the ports read tags only through existing targets, and a physical delete must leave no tag behind.
    /// </summary>
    internal IReadOnlyList<ItemTagTarget> TaggedTargets(TenantId tenantId)
    {
        TenantId.ThrowIfDefault(tenantId);
        return (_tenants.GetValueOrDefault(tenantId) ?? NoData).TaggedTargets();
    }

    /// <summary>
    /// Returns the owners (ordinal order) that protect any of <paramref name="tenantId"/>'s templates. For tests: no port
    /// lists owners, and a released owner must leave no entry behind.
    /// </summary>
    internal IReadOnlyList<string> ProtectionOwners(TenantId tenantId)
    {
        TenantId.ThrowIfDefault(tenantId);
        return (_tenants.GetValueOrDefault(tenantId) ?? NoData).ProtectionOwners();
    }

    // A read never creates a tenant: an unknown tenant is read as an empty one, so it answers "not found" (and still
    // validates its arguments).
    private Task<T?> Read<T>(TenantId tenantId, Func<TenantState, T?> read, CancellationToken cancellationToken) =>
        InMemoryTask.Run(
            () =>
            {
                TenantId.ThrowIfDefault(tenantId);
                return read(_tenants.GetValueOrDefault(tenantId) ?? NoData);
            },
            cancellationToken);

    private Task<T> ReadAlways<T>(TenantId tenantId, Func<TenantState, T> read, CancellationToken cancellationToken)
        where T : class =>
        InMemoryTask.Run(
            () =>
            {
                TenantId.ThrowIfDefault(tenantId);
                return read(_tenants.GetValueOrDefault(tenantId) ?? NoData);
            },
            cancellationToken);

    private Task<IReadOnlyList<T>> ReadList<T>(
        TenantId tenantId, Func<TenantState, IReadOnlyList<T>> read, CancellationToken cancellationToken) =>
        InMemoryTask.Run(
            () =>
            {
                TenantId.ThrowIfDefault(tenantId);
                return read(_tenants.GetValueOrDefault(tenantId) ?? NoData);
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
