// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// Physically deletes an EHR with everything of it, or one COMPOSITION with its whole history (ADR 2613, C-DOMAIN@3 and
/// decision 3), leaving a <see cref="PurgeTombstone"/>: audited, tenant-scoped, and refused while a receipt for the target
/// is pending. Distinct from a logical delete, which is a version. An optional capability of the store that implements
/// <see cref="IOpenEhrUnitOfWork"/>, and its capability marker (as the <c>IEnforces*</c> interfaces are): the application
/// finds it on the unit of work (<c>unitOfWork as IPhysicalDelete</c>), and a store without it answers 501 for every
/// physical delete, never a partial behaviour. Implementations are singletons and must be thread-safe (see
/// <see cref="ITemplateStore"/>); data is tenant-scoped. The store is constructed with the shared
/// <see cref="ISourceKeyDigester"/> and a clock: it stamps <see cref="PurgeTombstone.DeletedAt"/>
/// (<see cref="PurgeTombstone.DeletionTimeOf"/>) and computes the digests; no secret crosses this port.
/// </summary>
/// <remarks>
/// <para>
/// It is not in the <c>Ignixa.OpenEhr.Domain.Storage</c> namespace, whose interfaces every storage provider registers: a
/// store implements it once it subscribes to the DataLayer test support's opt-in <c>PhysicalDeleteContractTests</c> suite.
/// </para>
/// <para>
/// <b>Physical-delete closure.</b> One tenant lock (or one serialisable transaction under the tenant's exclusive lock)
/// covers the checks, the discovery of every row, the tombstone write and the removal, and everything is staged before
/// the first mutation: a refusal or an exception changes nothing. A COMPOSITION purge removes the versioned object and
/// all its versions (logical deletions included); the ITEM_TAGs on the object and on each of its versions; its version
/// references from every contribution (a contribution left with other references is kept with its uid, audit, time and
/// the order of its remaining references; one left empty is removed); the source associations that point at it; the
/// ingestion receipts attributable to it (a committed receipt by the contribution it committed: one that held a removed
/// version, whether the contribution goes or is trimmed, whatever its source's association says now, since that may have
/// moved to another EHR; a Pending or Failed receipt, which has no contribution, by its source's association pointing at
/// it); one template reference per removed COMPOSITION version
/// that names a template (a template left unreferenced can be replaced and deleted again); and any data the store
/// derives per version (a node index, a path-index side table). The EHR stays. An EHR purge removes every versioned
/// object of the EHR (compositions, EHR_STATUS, FOLDER) with the same dependent rows, every contribution of the EHR, the
/// directory link, the subject link (both directions), and the EHR record. A purge keeps ingestion checkpoints,
/// templates and template protections, stored queries, and every other EHR's data.
/// </para>
/// <para>
/// <b>Tombstone.</b> The tombstone holds the tenant, the target, the time, the actor and the reason, and the digests
/// (<see cref="ISourceKeyDigester.Digest(TenantId, SourceResourceKey)"/>) of the source resources the purge erases: those
/// whose associations it removes, those whose committed receipts it removes (associated or not), and, for an EHR purge,
/// the FHIR Patients of its subject links (<see cref="SubjectLinkIdentity.FhirPatientSource"/>): the current link, and
/// each earlier link its EHR_STATUS history names that no other EHR links now by that subject key (one that does is the
/// other EHR's live link), decided under the same lock. A source that keeps a
/// surviving owner after the purge (an association or a committed receipt the purge does not remove, in another EHR or
/// for a surviving composition; or, for a Patient however it became a candidate, an EHR subject link with its subject key
/// that the purge does not remove) is not erased and gets no digest, so the erasure never blocks ingestion for the data
/// that survives; the last purge that removes its last owner tombstones it. Besides these resource digests, the
/// tombstone keeps a version digest (<see cref="ISourceKeyDigester.Digest(TenantId, SourceVersionKey, string)"/>) of every
/// committed receipt the purge removes, whatever survives, so an erased source version is recognised even while its
/// source keeps an owner (<see cref="IsSourceVersionTombstonedAsync"/>). A source ingested without a version id has no
/// receipt (every receipt key names a version), so only the resource rule applies to it. No clinical content and no raw
/// source identifier.
/// Every purge needs the tenant's current purge key, whatever its target: the store takes its id first, before the
/// target is looked at, as the one key all the purge's digests are made with (<see cref="ISourceKeyDigester.CurrentKeyId"/>),
/// and throws <see cref="PurgeKeyUnavailableException"/> without one, or when that key is withdrawn before the digests
/// are made; nothing changes either way.
/// </para>
/// <para>
/// <b>Reserved ids.</b> A purged EHR id, and the uid of every versioned object a purge removed (an EHR purge's included),
/// can never be created again in the tenant: <see cref="IOpenEhrUnitOfWork.CommitAsync"/> answers
/// <see cref="CommitResult.EhrAlreadyExists"/> and <see cref="CommitResult.VersionedObjectAlreadyExists"/> for them, as for
/// a taken id. A commit planned against the target before the purge and applied after it therefore fails
/// (<see cref="CommitResult.EhrNotFound"/>, <see cref="CommitResult.VersionedObjectNotFound"/>) and never resurrects it.
/// </para>
/// </remarks>
public interface IPhysicalDelete : IOpenEhrUnitOfWork
{
    /// <summary>
    /// Physically deletes <paramref name="target"/> and writes its tombstone, all or nothing, unless an outcome refuses it.
    /// The outcomes are decided in this order, under the tenant's lock: a tombstone covers the target
    /// (<see cref="PurgeResult.AlreadyPurged"/>: the target's own, or for a composition the tombstone of its EHR's purge
    /// when that removed it); the EHR does not exist (<see cref="PurgeResult.EhrNotFound"/>); the EHR has no COMPOSITION
    /// with the uid (<see cref="PurgeResult.CompositionNotFound"/>; another kind's uid included); a receipt in the Pending
    /// state exists for a source resource whose association points into the target (<see cref="PurgeResult.PendingReceipt"/>;
    /// a receipt whose source has no association, or one into another target, never blocks); the rows the purge would
    /// remove (<see cref="PurgeCounts.Rows"/>: every logical row of the closure, the EHR record, directory link and subject
/// link included, derived per-version rows excluded) exceed <paramref name="maxRows"/> (<see cref="PurgeResult.LimitExceeded"/>);
    /// otherwise <see cref="PurgeResult.Purged"/>.
    /// </summary>
    /// <param name="tenantId">The tenant whose data it is.</param>
    /// <param name="target">The EHR or composition to delete.</param>
    /// <param name="audit">The actor and reason the tombstone keeps.</param>
    /// <param name="maxRows">The most rows the purge may remove; above it the purge is refused with nothing changed.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> or <paramref name="audit"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxRows"/> is zero or negative.</exception>
    /// <exception cref="PurgeKeyUnavailableException">The tenant has no current purge key (checked first, whatever the target), or it was withdrawn during the purge; nothing changed.</exception>
    Task<PurgeResult> PurgeAsync(
        TenantId tenantId, PurgeTarget target, PurgeAudit audit, int maxRows, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the tombstone that covers <paramref name="target"/>, as <see cref="PurgeAsync"/> would answer
    /// <see cref="PurgeResult.AlreadyPurged"/> with it, or null when none does. An admin-only read: no request exposes it
    /// in M1, and any later one is admin-gated.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    Task<PurgeTombstone?> GetTombstoneAsync(TenantId tenantId, PurgeTarget target, CancellationToken cancellationToken);

    /// <summary>
    /// Gets a value indicating whether a tombstone of the tenant holds the digest of <paramref name="key"/> (any version of
    /// the source resource), matched under the key id of every digest the tenant keeps, so a key rotation never lets a
    /// purged source back in. With no tombstone digest in the tenant it answers false without needing a key.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    /// <exception cref="PurgeKeyUnavailableException">
    /// The tenant keeps a digest under a key id the key provider no longer has: the check fails closed.
    /// </exception>
    Task<bool> IsSourceTombstonedAsync(TenantId tenantId, SourceResourceKey key, CancellationToken cancellationToken);

    /// <summary>
    /// Gets a value indicating whether a tombstone of the tenant holds the version digest of <paramref name="key"/> (that
    /// version was erased) or the resource digest of its source resource (the whole source was erased), each matched under
    /// the key id of every digest the tenant keeps. The check FHIR ingestion makes before committing a source version: it
    /// refuses when either matches. With no tombstone digest in the tenant it answers false without needing a key.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    /// <exception cref="PurgeKeyUnavailableException">
    /// The tenant keeps a digest under a key id the key provider no longer has: the check fails closed.
    /// </exception>
    Task<bool> IsSourceVersionTombstonedAsync(TenantId tenantId, SourceVersionKey key, CancellationToken cancellationToken);
}
