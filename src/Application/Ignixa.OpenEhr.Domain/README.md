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
every directory request 501 first), so it keeps its behaviour.

| Member | Contract |
| --- | --- |
| `VersionedObjectKind.Folder` (3) | The EHR's directory FOLDER: versioned like the other kinds, and deletable (a data-less delete version), as a COMPOSITION is. `VersionWrite` requires its data to be a `Folder`. |
| `ContributionWrite` | Holds at most one FOLDER version (`ArgumentException` on construction); `RequiresModifiableEhr` is true for a contribution that writes a COMPOSITION or a FOLDER. |
| `CommitResult.DirectoryAlreadyExists(EhrId)` | A FOLDER create in an EHR that already has a directory (also one whose latest version is a deletion); checked with the version's preconditions, before `VersionedObjectAlreadyExists` (so also for a create reusing the directory's uid); nothing applied. |
| `IFolderStore : IVersionedObjectStore, IOpenEhrUnitOfWork` | The optional capability, found by type check on the versioned object store (reads) and the unit of work too (writes). The store keeps each EHR's directory link, set atomically with the FOLDER create, at most one per EHR, never removed by a logical delete (an update after the deletion restores the same object). |
| `IFolderStore.GetDirectoryUidAsync` | The EHR's directory uid, or null when the EHR has none or does not exist (callers check the EHR first). |

A physical delete (not implemented) must remove the directory's link, versions and contributions in one lock or
transaction, and a physical delete of an EHR must remove that EHR's link in the same lock or transaction (else an EHR
created again with the same id inherits a dangling link). Item tags (`ItemTagTarget`) name compositions and EHR_STATUSes only, so no store is asked to tag a FOLDER.
Contract suite: `DirectoryStoreContractTests` (the link, restore after delete, versioned reads, tenant isolation, the
modifiability lock, and the races of two creates, two updates, an update and a delete, two deletes, two restores, and a
write and an EHR_STATUS lock); the in-memory store subscribes, the SQL Server store not yet (its obligations are in the
Application README, "EHR directory").
