# Ignixa.OpenEhr.Domain

The storage ports (`Ignixa.OpenEhr.Domain.Storage`, which every storage provider implements) and the optional ports a store
implements once it subscribes to their opt-in contract suites in `Ignixa.OpenEhr.DataLayer.TestSupport`. Revision 1 of
the port contract (C-DOMAIN@1) is in [ADR 2612](../../../docs/adr/adr-2612-ignixa-openehr-architecture.md); this file
records the later revisions where they add to it.

## C-DOMAIN@3 (template lifecycle and template revisions)

Additive: a store that implements none of it keeps the v0.1 behaviour (the application then refuses to replace or delete
templates and keeps refusing a re-upload of a taken template id with different text).

| Member | Contract |
| --- | --- |
| `TemplateRevision.Of(string)` | The revision of a stored template: lower-case hex SHA-256 of its text as strict UTF-8 (no BOM added, no normalisation). The one definition the application and every store use. |
| `ContributionWrite.ExpectedTemplates` | The revision each template of the contribution must still have; stated only to a unit of work that declares `IEnforcesTemplateRevisions`, checked last of the preconditions, `CommitResult.TemplateChanged` with nothing applied otherwise. |
| `ITemplateLifecycle.ReplaceAsync` | Replaces a template unless it is missing (`NotFound`), its text is the stored text (`Unchanged`, nothing written), or it is referenced or protected (`Referenced`), decided in that order and atomically with the change. |
| `ITemplateLifecycle.DeleteAsync` | Deletes a template unless it is missing (`NotFound`) or referenced or protected (`Referenced`). |
| `ITemplateLifecycle.ProtectAsync` | Replaces one owner's protected set of the tenant's templates by exactly the stated template ids, provided each exists with exactly the stated revision; otherwise changes nothing and answers the mismatched ids (`TemplateProtectionResult`, ordinal order). Atomic with `ReplaceAsync` and `DeleteAsync`, idempotent; an empty map releases the owner. Owners are independent (a template stays protected while any owner's set names it), and protected sets are kept apart from the composition references, so a release never frees a referenced template. |
| `ITemplateLifecycle.ProvisionAsync` | Stores and reserves, in one atomic step with `ReplaceAsync`, `DeleteAsync` and `ProtectAsync`, the templates an owner depends on: per record (ids ordinal, each once; a repeated id is an `ArgumentException`), an absent template is stored and added to the owner's set (`Added`), one with the same revision is added to the set with its stored record kept (`Existing`), one with another revision changes nothing (`Differs`; a template the tenant had is never claimed unless it is the same text). The other records apply whatever one answers; the set only grows (`ProtectAsync` replaces or releases it). Answers one `TemplateProvisionOutcome` per record, in order (`TemplateProvisionResult`). |

*Referenced* means some COMPOSITION version stored in the tenant, in any EHR and at any point of its history, names the
template id (ordinal) as `archetype_details.template_id`. *Protected* means some owner's protected set names it: the FHIR
integration's bootstrap is the owner `fhir-connect`, protecting every template its installed FHIR Connect engine was
built over, and each reload is a pending owner of its own (`fhir-connect:pending:` and a fresh GUID) for the templates it
provisions until it has published or given up. A protected template is refused exactly as a referenced one:
`TemplateChangeResult.Referenced` covers composition references and an owner's protection alike.

The lifecycle and commits must be serialised per tenant and template (the in-memory store's tenant lock does it; a SQL
store needs an exclusive lock per tenant and template id in both paths, see `IEnforcesTemplateRevisions`). A persistent
`ProtectAsync` must in addition serialise the replacement of a whole (tenant, owner) protected set, an empty release
included, since two calls naming disjoint templates take no common template lock, and coordinate it with the
replacements and deletions of every template the old or new set names; a tenant-wide exclusive transaction lock suffices
for both; `ProvisionAsync` takes the same tenant-wide lock. A persistent
store keeps protected sets across restarts, so its host must reconcile them at start: it releases the `fhir-connect`
owner of every served tenant without a FHIR integration, and every owner whose name starts with the pending prefix (the
Application's `BootstrapFhirConnectHandler.PendingOwnerPrefix`, `fhir-connect:pending:`; the leftovers of a reload a crash
interrupted), since nothing else does.

Contract suites: `TemplateLifecycleContractTests` (the port, protection included) and
`TemplateRevisionPreconditionContractTests` (the precondition, which a subscribing store's unit of work declares with
`IEnforcesTemplateRevisions`); the in-memory store subscribes to both, the SQL Server store to neither yet.

## C-DOMAIN@3 (EHR directory)

Additive: a store that implements none of it is never given a FOLDER version nor asked for one (the application answers
every directory request, and every contribution with a FOLDER version, 501 first; a contribution's delete without data
reads its preceding version first, and answers 501 if that is a directory), so it keeps its behaviour.

| Member | Contract |
| --- | --- |
| `VersionedObjectKind.Folder` (3) | The EHR's directory FOLDER: versioned like the other kinds, and deletable (a data-less delete version), as a COMPOSITION is. `VersionWrite` requires its data to be a `Folder`. |
| `ContributionWrite` | Holds at most one FOLDER version (`ArgumentException` on construction); `RequiresModifiableEhr` is true for a contribution that writes a COMPOSITION or a FOLDER. |
| `CommitResult.DirectoryAlreadyExists(EhrId)` | A FOLDER create in an EHR that already has a directory (also one whose latest version is a deletion); checked with the version's preconditions, before `VersionedObjectAlreadyExists` (so also for a create reusing the directory's uid); nothing applied. |
| `IFolderStore : IVersionedObjectStore, IOpenEhrUnitOfWork` | The optional capability, found by type check on the versioned object store (reads) and the unit of work too (writes). The store keeps each EHR's directory link, set atomically with the FOLDER create, at most one per EHR, never removed by a logical delete (an update after the deletion restores the same object). |
| `IFolderStore.GetDirectoryUidAsync` | The EHR's directory uid, or null when the EHR has none or does not exist (callers check the EHR first). |

A physical delete of the EHR (`IPhysicalDelete`, below) removes the directory's versions and the EHR's link in the same
lock or transaction; a physical delete of the directory alone is not offered. Item tags (`ItemTagTarget`) name compositions and EHR_STATUSes only, so no store is asked to tag a FOLDER.
Contract suite: `DirectoryStoreContractTests` (the link, restore after delete, versioned reads, tenant isolation, the
modifiability lock, a FOLDER create beside a version the store refuses, in either order, which leaves nothing of the
contribution, and the races of two creates, two updates, an update and a delete, two deletes, two restores, and a
write and an EHR_STATUS lock); the in-memory store subscribes, the SQL Server store not yet (its obligations are in the
Application README, "EHR directory").

## C-DOMAIN@3 (physical delete)

Additive: a store that does not implement it answers 501 for every physical delete (the application refuses first and
reads nothing), so it keeps its behaviour. ADR 2613 Goals M1.4 and decision 3.

| Member | Contract |
| --- | --- |
| `IPhysicalDelete : IOpenEhrUnitOfWork` | The optional capability and the store's capability marker (ADR 2613: "each store declares its capability with a marker, as `IEnforces*` does"), found by type check on the unit of work, as `IFolderStore` is. The store is constructed with the shared `ISourceKeyDigester` and a clock; no secret crosses the port. |
| `IPhysicalDelete.PurgeAsync(tenant, target, audit, maxRows)` | Removes the target with its closure (below) and writes its tombstone, all or nothing, under one tenant lock or serialisable transaction. Outcomes in order: `AlreadyPurged` (a tombstone covers the target; for a composition, also its EHR's tombstone when that purge removed it), `EhrNotFound`, `CompositionNotFound` (no COMPOSITION with the uid in that EHR), `PendingReceipt`, `LimitExceeded` (the rows, `PurgeCounts.Rows`, exceed `maxRows`), `Purged`; every outcome but `Purged` changed nothing. |
| `IPhysicalDelete.GetTombstoneAsync` | The tombstone that covers a target, as `AlreadyPurged` names it, or null. Admin-only: no request exposes it in M1. |
| `IPhysicalDelete.IsSourceVersionTombstonedAsync` | Additive: whether the tenant keeps the version digest of that source version (it was erased) or the resource digest of its source (the whole source was erased), under every kept key id: the check the store itself makes on an ingestion commit and a failure record (below). Keyless and false with no digest kept; a withdrawn kept key id throws (fail closed). |
| `IPhysicalDelete.IsSourceTombstonedAsync` | Whether a tombstone of the tenant holds the resource digest of a source resource (its last owner was purged; see "Tombstone digests"; any version), matched under the key id of every digest kept, so a key rotation never lets a purged source back in; a lookup costs one HMAC and one indexed membership test per key id the tenant's digests name, whatever their number. With no digest kept it answers false without a key; a kept digest whose key the provider no longer has throws `PurgeKeyUnavailableException` (fail closed). The store checks it for a source ingested without a version id and for a new EHR's FHIR Patient (below). |
| `PurgeTarget(EhrId, CompositionUid?)` | The EHR (`CompositionUid` null) or one composition of it. |
| `PurgeAudit(ActorId, Reason)` | The actor (not blank, at most 256 UTF-16 code units, no control character, no unpaired surrogate; `IsValidActorId`) and a `PurgeReason` (`GdprErasure` = 1, `AdministrativeCorrection` = 2). |
| `PurgeTombstone(TenantId, Target, DeletedAt, Audit, SourceKeys, SourceVersionKeys)` | The M1 audit record of the delete: no clinical content, no raw source identifier. `DeletedAt` is UTC, whole milliseconds (`DeletionTimeOf`); `SourceKeys` (resource digests) and `SourceVersionKeys` (version digests) immutable, distinct, ordered copies; equal when every part is. |
| `SourceKeyDigest(KeyId, Hmac)` | A keyed digest: the purge key id (`PurgeKey.IsValidKeyId`: 1 to 64 of ASCII letters, digits, `.`, `_`, `-`, `:`) and 64 lower-case hex digits. |
| `PurgeCounts` | The rows of the closure by class, one logical row per record whatever the store's layout: versions, versioned objects, contributions removed and trimmed, item tags, receipts, associations, and for an EHR purge the EHR record, its directory link and its subject link (one each when present). Rows a store derives from versions (a node index, a path-index side table, the in-memory template reference counts) are not counted; they follow from `Versions`. `Rows` is their sum, the bound's measure, so the bound means the same on every store. |
| `PurgeResult` | Closed: `Purged(Tombstone, Counts)`, `AlreadyPurged(Tombstone)`, `EhrNotFound`, `CompositionNotFound`, `PendingReceipt`, `LimitExceeded(Counts)`. |
| `ISourceKeyDigester` / `HmacSourceKeyDigester` | The one digest definition: HMAC-SHA256 with the tenant's `PurgeKey` over the parts `ignixa-openehr/purge-source-key/v1`, the tenant number (invariant decimal), the source endpoint, the resource type and the logical id, each written as its UTF-16 code unit count (32-bit little-endian) then its UTF-16 code units (little-endian, unpaired surrogates kept as they are): injective and total, so any key a store accepts digests, nothing throws and no two texts collapse; the version is excluded. The encoding is part of the cross-store contract (a store digests with `HmacSourceKeyDigester` itself, never a re-implementation); it replaced a strict UTF-8 encoding before any tombstone was stored on main, so none needs migrating. `CurrentKeyId` (the current key's id, or null: the snapshot a purge takes first, whatever its target, and makes every digest with), `Digest` (a resource digest under the current key or a named retained key; a version digest, over `ignixa-openehr/purge-source-version/v1` and the version id too, under a named key, never equal to a resource digest), `Matches` (under the digest's own key id). A missing key is `PurgeKeyUnavailableException`; a purge without a current key throws it before its target is looked at. |
| `IPurgeKeyProvider` / `PurgeKey` / `NoPurgeKeys` | The host-owned key source: each tenant's current key and its retained keys by id. `PurgeKey` holds at least 32 bytes, copied, never printed. `NoPurgeKeys` (no key for any tenant) is the default, so a purge fails closed until the host supplies keys. |
| `SubjectLinkIdentity.FhirPatientSource` | A FHIR Patient link (scheme `fhir`, party type `PERSON`) as the source key ingestion uses for that Patient: the namespace as endpoint, `Patient`, the id value. |
| `CommitResult.SourcePurged(Key)` | Additive (a new case of the closed hierarchy; only an `IPhysicalDelete` store answers it): the commit ingests a source a physical delete erased, nothing applied but the removal of the refused version's own Pending or Failed receipt. `Key` is the source refused (the receipt's resource, the ingested source, or the Patient). |
| `ContributionWrite.IngestedSource` | Additive, optional: the FHIR source a contribution without an `IngestionWrite` ingests (a source without a version id gets no receipt), so an `IPhysicalDelete` store checks its resource digest and keeps it with the committed contribution as the source's provenance (a purge candidate and owner, below); any other store ignores it. `ContributionRecord` does not carry it. |
| `SourcePurgedException` | Additive: what `IIngestionStore.RecordFailureAsync` of an `IPhysicalDelete` store throws for an erased source version, recording nothing. Fixed message, no source named. |

**Physical-delete closure.** A COMPOSITION purge removes the versioned object and all its versions (logical deletions
included); the item tags on the object and on each version; its references from every contribution (a contribution
left with other references keeps its uid, audit, time and the order of the rest; one left empty is removed); the
associations pointing at it; the versionless ingestion provenance of every contribution holding a removed version (removed with it, or cleared from a trimmed one; no row of its own in `PurgeCounts`); the receipts attributable to it (a committed receipt by the contribution it committed:
one that held a removed version, removed or trimmed, whatever its source's association says now, since that may have
moved to another EHR; a Pending or Failed receipt, which has no contribution, by its source's association; and every other Pending or Failed receipt of a source the purge erases at resource scope, below, so no receipt keeps an erased source's raw ids; all counted in `Receipts`); one template reference per removed
COMPOSITION version naming a template; and any data the store derives per version (a node index, a path-index side
table), in the same transaction. The EHR stays, and so do the items of its FOLDER versions that reference the purged
composition's uid (an object reference, no clinical content); the uid is reserved, so the reference never resolves
again. An EHR purge removes every versioned object of the EHR (compositions,
EHR_STATUS, FOLDER) with the same dependent rows, every contribution of the EHR, the directory link, the subject link
(both directions) and the EHR record. Kept: ingestion checkpoints, templates and their protections, stored queries, and
every other EHR's data.

**Tombstone digests.** All made under the one key the purge snapshots first (`CurrentKeyId`), and of two kinds:

- *Version digests*: one for every committed receipt the purge removes (the source version that receipt committed),
  always, whatever else survives. `IsSourceVersionTombstonedAsync` matches it for that version only.
- *Resource digests*: for each candidate source resource (the source of an association the purge removes, the source of
  a committed receipt it removes, the source a removed or trimmed contribution recorded as ingested without a version id, and, for an EHR purge, the FHIR Patient (`FhirPatientSource`) of every subject link its
  EHR_STATUS versions name), written only when the purge removes the candidate's last owner. Its owners, judged under
  the purge's lock after the removal it plans, are: an association of that source the purge does not remove; a committed
  receipt of that source the purge does not remove (any version, in any EHR); a versionless provenance of that source on a contribution the purge neither removes nor trims; and, for a Patient-typed source however it
  became a candidate, an EHR subject link with that subject key (namespace = endpoint, id = logical id, whatever the
  scheme) the purge does not remove (any EHR's for a composition purge, another EHR's for an EHR purge).
  `IsSourceTombstonedAsync` and `IsSourceVersionTombstonedAsync` match it for every version of the source.

Pending and Failed receipts are neither candidates nor owners, and leave no version digest. A source ingested without a
version id has no receipt (every receipt key names a version) and so no association: its provenance on the contribution
stands for both, no version digest arises from it, and only the resource rule applies, through that ordinary
versionless provenance (a candidate and an owner as above) as well as, for a Patient, through a subject link. A
re-ingest of it, with or without a version id, is refused once the purge that removes its last owner writes the
resource digest. While another owner survives the purge writes no resource digest, so nothing is refused resource-wide,
but a retry naming a version whose committed receipt a purge removed is still refused by that version's digest. So,
exactly: no resource digest is written while, at
purge time, an association, a committed receipt, a versionless provenance or (for a Patient) a subject link of the source survives the purge; and
none is ever removed, so an owner created later does not lift it. Surviving data without such an owner does not hold its
source back: when one contribution under one receipt created two compositions and one is purged, the receipt goes with
the trimmed contribution, so the source is tombstoned although the other composition survives (its data stays; only a
re-ingest of the source is refused). A version digest refuses only that version, never the
source's surviving versions (their receipts still replay) or a new version; no digest is written when there is no
qualifying receipt, association, versionless provenance, or FHIR Patient subject link in the purged EHR's history (an EHR purge digests the FHIR
Patient its EHR_STATUS history names even when it has no receipt or association).

**Pending.** "Pending" in C-DOMAIN@3 is a receipt in the Pending state for that target: attributed through its source
resource's association (the EHR, or the composition for a composition purge). A receipt whose source has no association,
or one pointing elsewhere, never blocks; neither does a Failed receipt. A Pending or Failed receipt is removed by the
purge only when its source is associated into the target or the purge erases its source at resource scope; any other is
kept, unattributable (an erased Patient's never-committed resources the sync job failed), and goes when an ingestion
attempt of that version reaches the store's commit and is refused (below): a Failed one only through `$commit`, since
the sync job skips Failed receipts before the store, and a Pending one through a retry that reaches the commit (a retry
that fails before the commit is recorded as an ordinary failure). Until then its raw key remains, and a Failed one stays
listed by `ListFailedFhirReceiptsQuery`: a known M1 limit.

**Reserved ids.** A purged EHR id and the uid of every versioned object a purge removed are never created again in the
tenant: a commit answers `EhrAlreadyExists` / `VersionedObjectAlreadyExists`. A commit planned against the target before
the purge and applied after it therefore fails (`EhrNotFound`, `VersionedObjectNotFound`, or the two above) and never
recreates the purged EHR or objects; it does not stop a later commit that creates new objects, with new uids, in an EHR
that survives (new data, which ingestion's digest checks govern). Contribution uids are not reserved (a replay of one
fails on its EHR or objects).

**Ingestion enforcement.** An `IPhysicalDelete` store refuses to ingest an erased source again, in the lock or
transaction that applies the write, so a purge and an ingestion of the same source serialise. `CommitAsync` answers
`SourcePurged`, applying nothing of the write, when the `IngestionWrite`'s receipt names a version whose version digest, or whose
source's resource digest, is kept; when `IngestedSource` has a kept resource digest; or when a FHIR writer's contribution
(one with an ingestion write, an `IngestedSource` or a stated `ExpectedSubjectLink`) creates a new EHR whose EHR_STATUS
names a FHIR Patient link (`FhirPatientSource`) whose resource digest is kept. Checked in that order, after the
programmer-error checks made before any precondition and before every precondition, so the refusal is terminal. A
contribution without those markers (the REST API's) is never checked. `RecordFailureAsync` throws `SourcePurgedException`
for an erased source version, recording nothing. Either refusal also removes the refused version's own Pending or
Failed receipt, if one exists (never a committed one, never another version's), in the same atomic step, so a refused
entry never stays Pending and no raw-key receipt remains for it. Each check is an index lookup (one HMAC per digest kind per kept key id);
with no digest kept it needs no key, and a kept key id the provider no longer has throws `PurgeKeyUnavailableException`,
nothing applied, even when the source matches under another kept key id (every kept key id is digested before any
answer, by the lookups too).

Contract suite: `PhysicalDeleteContractTests` (the closure, the tombstone, idempotence, reserved ids, the refusals, tenant
isolation, the ingestion enforcement (`PhysicalDeleteIngestionContractTests.cs`), and the races of a purge with a stale
commit, another purge, a re-create, an item tag write, a directory write, an ingestion, a failure record and a replay of
the same source); the in-memory store subscribes, the SQL Server store not yet (its obligations are in the Application README,
"Admin: physical delete").