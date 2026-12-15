---
title: Operations
description: The FHIR Connect operations ($toopenehr, $commit, $tofhir), subject linkage, receipts, per-tenant bootstrap and reload, and the planned sync job.
---

The server converts between FHIR R4 and openEHR per tenant with the tenant's FHIR Connect engine. This page summarizes
the operations; the contract (requests, outcomes, fixed texts) is the
[Application reference, FHIR Connect operations](/ignixa-openehr/reference/application/#fhir-connect-operations-api-contract-for-bison-task-23).

| Operation | What it does | Status |
| --- | --- | --- |
| `$toopenehr` | A pure transform of a FHIR R4 source to an openEHR composition. Nothing is stored and no EHR is touched. | Implemented |
| `$commit` | Converts the source as `$toopenehr` does and commits the composition to the EHR of the source's Patient. | Implemented |
| `$tofhir` | Converts one composition, sent inline or named by `ehr_id` and `uid`, to a FHIR R4 collection Bundle. Writes nothing. | Implemented |
| Reload | Rebuilds the tenant's engine from its bootstrap folder. | Implemented |
| Sync job from Ignixa FHIR | Polls Ignixa FHIR and ingests new data as compositions. | Planned (see [Sync job](#sync-job)) |

A served tenant without an engine answers every operation 501 `FHIR Connect is not configured for this tenant.`

## `$toopenehr`

The composition's metadata (composer name, language, territory, setting) comes from the tenant's configuration. The
answer is 200 with a `Parameters` resource: `composition` when there is one, `fidelity`, `outcome` when there are
issues or warnings, and `sourceAdmitted`. A source the engine cannot read within its bounds is reported in `outcome`,
not refused. See [`$toopenehr`](/ignixa-openehr/reference/application/#toopenehr-toopenehrcommand).

## `$commit`

`$commit` converts the source, then checks, in order:

- **Admission.** The engine admitted the source and no issue is fatal or an error; otherwise 422, listing each reason
  by its severity, its category and, when it is one of the fixed codes, its engine code. Entries the engine dropped from an admitted source are warnings.
- **Subject.** The source must name a FHIR Patient. Its EHR is the one whose `EHR_STATUS.subject.external_ref` has the
  namespace `SourceBaseUrl`, a `GENERIC_ID` in the scheme `fhir` holding the Patient's logical id, and the type
  `PERSON`. Only such a FHIR Patient link counts: an EHR found by the same namespace and id with another scheme or party
  type is 422. When the Patient has no EHR, the EHR is created in the same contribution as the composition, so a
  refused commit leaves none behind.
- **Receipt and replay.** A source root with a logical id and a version id gets a receipt keyed by (`SourceBaseUrl`,
  resource type, logical id, version id). Committing the same version again is a replay: 200 with the composition
  version the first commit made, nothing written, and only when that commit is in the requesting Patient's EHR and was
  made for that Patient; otherwise 422. A new resource creates a composition (201); a resource already associated
  with a composition in the Patient's EHR commits its next version (200); one associated with another EHR is 422. A
  root without a logical id and version id commits a new composition each time, with no receipt and a warning.
- **Identity.** The composition's `feeder_audit` names `SourceBaseUrl` and the resource as
  `{type}/{id}/_history/{versionId}`.
- **Concurrency.** A commit invalidated by a concurrent writer is planned again, at most 3 attempts in all, then 409.

`$commit` relies on the store enforcing its commit preconditions. Both stores do; the SQL Server store checks them under
the tenant write lock ([SQL Server reference, Commit preconditions](/ignixa-openehr/reference/sqlserver/#commit-preconditions)).
The outcomes are in [`$commit`](/ignixa-openehr/reference/application/#commit-commitfhircommand).

### Trust model

`SourceBaseUrl`, configured per tenant, carries the trust: the callers of `$toopenehr` and `$commit` are taken to be the
tenant's FHIR source at that URL. The server does not verify where a resource came from. A relative (`Patient/p1`) or
bare Patient reference therefore means that Patient on the tenant's `SourceBaseUrl`; only an absolute reference names
its own server, which must then be the tenant's, or `$commit` answers 422 (`$toopenehr` leaves the entries unlinked,
with a warning).

## `$tofhir`

The source is either `composition` (the COMPOSITION as canonical JSON, at most 8 MiB) or `ehr_id` and `uid` together,
which name a stored composition; `uid` is an Ignixa extension of the IG. A `patient` parameter is refused (400). The
template is the composition's `archetype_details.template_id`, which must be one the tenant's engine maps to.

Each top-level resource gets an id and `fullUrl` computed from the versioned object uid, the mapping name and the
occurrence key, so they are the same on every request and for every revision of the composition. When the conversion
has issues, the Bundle ends with an `OperationOutcome` entry that carries the fidelity. See
[`$tofhir`](/ignixa-openehr/reference/application/#tofhir-tofhirquery).

## Issues

Every operation reports the engine's issues as one `OperationOutcome`: each issue's category (`configuration`,
`source-data`, `limit` or `unclassified`), severity and engine code, with a fixed sentence per category. An issue's
message, FHIR path, openEHR path and mapping name are never written, because they can quote mapping text. See
[Issues in responses](/ignixa-openehr/reference/application/#issues-in-responses).

## Bootstrap and reload

Each tenant's templates and mappings come from its folder under `OpenEhr:FhirIntegration:BootstrapPath`:

```text
{BootstrapPath}/{tenantId}/templates/*.opt     top level only, at most 1,000 files and 64 MiB together
{BootstrapPath}/{tenantId}/mappings/**         FHIR Connect mapping files
```

- **Startup.** Before the host serves requests, it bootstraps every configured tenant; any problem fails startup.
- **Checks first.** Every OPT is checked by the rules an upload applies and the mappings are loaded before anything is
  stored. An OPT the tenant does not have is then provisioned as an upload would; one it has with identical text is
  unchanged. Provisioning is not atomic.
- **Reload.** The admin reload rebuilds one tenant's engine from its folder. A problem keeps the engine in place.
- **No folder.** Without a `BootstrapPath`, or without the tenant's folder, the tenant has no engine.
- **Trust.** The bootstrap tree is operator-owned configuration and must be writable only by the operator. Bootstrap
  refuses links in it, but does not detect hard links.

See [Bootstrap and reload](/ignixa-openehr/reference/application/#bootstrap-and-reload-bootstrapfhirconnectcommand).

## Sync job

:::note[Planned]
The sync job is not implemented; this is the design in ADR 2612, decision 10. A background job will poll a configured
Ignixa FHIR server and ingest new FHIR data as compositions. Automatic sync is one way only: nothing is written back to
Ignixa FHIR.
:::

| Aspect | Design |
| --- | --- |
| Window | `[checkpoint - overlap, now - skew)`, read with `_history?_since&_until&_count`. Every `next` page is consumed before the checkpoint advances. |
| Deduplication | Receipts deduplicate source versions, so a re-run creates no duplicates. |
| Update model | Latest aggregate: each source logical resource maps to one composition, and changes become new versions with `PUT` semantics. |
| Deletes | Configurable: `delete` or `ignore`. |
| References | Referenced Patients are hydrated by a read. |
| Failures | A receipt is marked `Failed` after N attempts and surfaced through metrics and an admin endpoint. |
| Credentials | Outbound credentials come from configuration and are never logged. |

Ignixa FHIR has no Subscriptions engine, so the job polls `_history`. Ignixa's `_since`/`_until` support is verified
before the job relies on it.