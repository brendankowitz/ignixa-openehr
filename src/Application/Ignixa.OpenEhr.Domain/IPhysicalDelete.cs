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
/// it; and, once the purge knows the sources it erases at resource scope (see Tombstone), every other Pending or Failed
/// receipt of those sources, so no receipt names an erased source; all counted as receipts towards the bound, while only
/// the association decides which Pending receipt refuses the purge); the versionless ingestion provenance (<see cref="ContributionWrite.IngestedSource"/>) of every contribution
/// holding a removed version (gone with a removed contribution, cleared from a trimmed one, which counts no extra row);
/// one template reference per removed COMPOSITION version
/// that names a template (a template left unreferenced can be replaced and deleted again); and any data the store
/// derives per version (a node index, a path-index side table). The EHR stays, and so do the items of its FOLDER
/// versions that reference the purged uid (an object reference, no clinical content; the uid is reserved, so it never
/// resolves again). An EHR purge removes every versioned
/// object of the EHR (compositions, EHR_STATUS, FOLDER) with the same dependent rows, every contribution of the EHR, the
/// directory link, the subject link (both directions), and the EHR record. A purge keeps ingestion checkpoints,
/// templates and template protections, stored queries, and every other EHR's data.
/// </para>
/// <para>
/// <b>Tombstone.</b> The tombstone holds the tenant, the target, the time, the actor and the reason, and two kinds of
/// digest, no clinical content and no raw source identifier. A <em>version digest</em>
/// (<see cref="ISourceKeyDigester.Digest(TenantId, SourceVersionKey, string)"/>) of every committed receipt the purge
/// removes, always, whatever else survives. A <em>resource digest</em>
/// (<see cref="ISourceKeyDigester.Digest(TenantId, SourceResourceKey, string)"/>) of each candidate source resource (the
/// source of an association the purge removes, the source of a committed receipt it removes, the source a removed or
/// trimmed contribution recorded as ingested without a version id, and, for an EHR purge, the
/// FHIR Patient of every subject link its EHR_STATUS versions name, <see cref="SubjectLinkIdentity.FhirPatientSource"/>),
/// written only when the purge removes the candidate's last owner. Its owners, judged under the purge's lock against the
/// removal it plans: an association of that source the purge does not remove; a committed receipt of that source (any
/// version, any EHR) the purge does not remove; a versionless provenance of that source on a contribution the purge
/// neither removes nor trims; and, for a Patient-typed source however it became a candidate, an EHR
/// subject link with that subject key (namespace = endpoint, id = logical id, whatever the scheme) the purge does not
/// remove (any EHR's for a composition purge, another EHR's for an EHR purge). Pending and Failed receipts are neither
/// candidates nor owners and leave no version digest. A source ingested without a version id has no receipt (every
/// receipt key names a version) and so no association: its provenance stands for both, and only the resource rule
/// applies to it. The guarantee is exactly this: no resource digest is written while, at purge time, one of those owners
/// survives (an association, a committed receipt, a versionless provenance or, for a Patient, a subject link the purge
/// does not remove). Surviving
/// data without such an owner does not hold its source back: when one contribution under one receipt created two
/// compositions and one of them is purged, the receipt goes with the trimmed contribution, so the source is tombstoned
/// although the other composition survives (its data stays; a re-ingest of the source is what is refused). An owner
/// created after the purge does not lift a digest: digests are never removed. A version digest refuses that version
/// only, never the source's surviving versions (their receipts still replay) nor a new version; no digest is written when
/// there is no qualifying receipt, association, versionless provenance, or FHIR Patient subject link in the purged data's history (an EHR purge
/// digests the FHIR Patient its EHR_STATUS history names even without a receipt or association).
/// <see cref="IsSourceVersionTombstonedAsync"/> matches either kind,
/// <see cref="IsSourceTombstonedAsync"/> the resource digest only.
/// </para>
/// <para>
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
/// (<see cref="CommitResult.EhrNotFound"/>, <see cref="CommitResult.VersionedObjectNotFound"/>, or the two above) and never
/// recreates the purged EHR or objects. It does not stop a later commit that creates new objects, with new uids, in an EHR
/// that survives: that is new data, and for FHIR ingestion the digest checks govern it.
/// </para>
/// <para>
/// <b>Ingestion enforcement.</b> The store refuses to ingest an erased source again, under the same lock (or transaction)
/// that applies the write, so a purge and an ingestion of the same source are serialised: the ingestion either committed
/// first and the purge removed it, or it is refused. <see cref="IOpenEhrUnitOfWork.CommitAsync"/> answers
/// <see cref="CommitResult.SourcePurged"/>, applying nothing of the write (no version, contribution, receipt, association or
/// checkpoint), when the <see cref="IngestionWrite.Receipt"/> names a version whose version digest, or whose source's
/// resource digest, is kept (<see cref="IsSourceVersionTombstonedAsync"/>); when
/// <see cref="ContributionWrite.IngestedSource"/> (a source without a version id, so without a receipt) has a kept
/// resource digest (<see cref="IsSourceTombstonedAsync"/>); or when the contribution is a FHIR writer's (it carries an
/// ingestion write or an <see cref="ContributionWrite.IngestedSource"/>, or states a
/// <see cref="ContributionWrite.ExpectedSubjectLink"/>), creates a new EHR, and the EHR_STATUS it is created with names a
/// FHIR Patient link (<see cref="SubjectLinkIdentity.FhirPatientSource"/>, as the purge derives it) whose Patient has a
/// kept resource digest. The receipt is checked first, then the ingested source, then the Patient. The check runs after
/// the programmer-error checks a commit makes before any precondition (the association's EHR and target, the stated
/// link's key, the captures, the stated templates' coverage: <see cref="ArgumentException"/>) and before every
/// precondition (the checks that throw later in the order, such as a commit time earlier than the EHR's creation, come
/// after it), so an erased source answers <see cref="CommitResult.SourcePurged"/> whatever else (a purged EHR or object,
/// a contribution uid in use, a receipt already committed, an association conflict) the commit would have met: the
/// refusal is terminal, a retry cannot change it.
/// A contribution with none of those markers (the REST API's) is never checked. <see cref="IIngestionStore.RecordFailureAsync"/>
/// records nothing for an erased source version and throws <see cref="SourcePurgedException"/>. Either refusal also
/// removes, in the same atomic step, the refused version's own Pending or Failed receipt if one exists (the ingestion
/// write's receipt key; never a committed receipt, never another version's), so a refused version never stays Pending
/// and no raw-key receipt remains for it; receipts the purge could not attribute go this way when they are retried. Each check is a lookup in
/// the store's digest index (one HMAC per digest kind per kept key id), never a scan; with no tombstone kept in the tenant
/// it needs no key, and with one kept under a key id the provider no longer has it throws
/// <see cref="PurgeKeyUnavailableException"/> (fail closed), changing nothing, even when the source matches under another
/// key id: every kept key id is digested before any answer.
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
    /// Gets a value indicating whether a tombstone of the tenant holds the resource digest of <paramref name="key"/> (any version of
    /// the source resource), matched under the key id of every digest the tenant keeps, so a key rotation never lets a
    /// purged source back in. With no tombstone digest in the tenant it answers false without needing a key.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    /// <exception cref="PurgeKeyUnavailableException">
    /// The tenant keeps a digest under a key id the key provider no longer has: the check fails closed, whatever another key id matches.
    /// </exception>
    Task<bool> IsSourceTombstonedAsync(TenantId tenantId, SourceResourceKey key, CancellationToken cancellationToken);

    /// <summary>
    /// Gets a value indicating whether a tombstone of the tenant holds the version digest of <paramref name="key"/> (that
    /// version was erased) or the resource digest of its source resource (the whole source was erased), each matched under
    /// the key id of every digest the tenant keeps: the check the store itself makes, under its write lock, when it commits
    /// or records a failure of a source version (see "Ingestion enforcement" in the remarks), offered as a read too. With
    /// no tombstone digest in the tenant it answers false without needing a key.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    /// <exception cref="PurgeKeyUnavailableException">
    /// The tenant keeps a digest under a key id the key provider no longer has: the check fails closed, whatever another key id matches.
    /// </exception>
    Task<bool> IsSourceVersionTombstonedAsync(TenantId tenantId, SourceVersionKey key, CancellationToken cancellationToken);
}
