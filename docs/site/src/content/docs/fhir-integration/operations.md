---
title: Operations
description: The FHIR Connect operations ($toopenehr, $commit, $tofhir), subject linkage, receipts, per-tenant bootstrap and reload, and the sync job.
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
| Sync job | Polls each configured tenant's FHIR source for its history and commits every resource version as `$commit` does, one way, FHIR to openEHR. | Implemented (see [Sync job](#sync-job)) |

A conversion (`$toopenehr`, `$commit` or `$tofhir`) answers 501 `FHIR Connect is not configured for this tenant.` when
it looks up the tenant's engine and finds none; `$tofhir` refuses a `patient` parameter (400) before that lookup. The
reload answers the same 501 for a tenant the FHIR integration does not configure; for a configured tenant with no
`BootstrapPath` or no folder under it, it answers 200, installs no engine and removes the tenant's current one, unless a
newer concurrent reload has already installed one (see [Bootstrap and reload](#bootstrap-and-reload)).

## Endpoints

| Route | Success |
| --- | --- |
| `POST /tenant/{tenantId}/fhir-connect/$toopenehr?templateId=` | 200, `Parameters` |
| `POST /tenant/{tenantId}/fhir-connect/$commit?templateId=` | 201 with a `Location` of the composition version's openEHR URL, or 200 for an update or replay; `Parameters` |
| `POST /tenant/{tenantId}/fhir-connect/$tofhir` | 200, `Bundle` |
| `POST /tenant/{tenantId}/admin/fhir-connect/$reload` | 200, the bootstrap counts as `application/json` |
| `GET /tenant/{tenantId}/admin/fhir-sync/failed-receipts?limit=&after=` | 200, a page of the sync job's failed receipts as `application/json`; see [Failed receipts](#failed-receipts) |

- **Tenancy.** The routes are tenant-qualified only, also in `SingleTenant` mode, and use the openEHR routes' tenant
  scope: canonical tenant ids, the `OpenEhrTenantAccess` policy and 404 for a tenant the host does not serve. See
  [Tenancy](/ignixa-openehr/server/tenancy/).
- **FHIR R4 only.** A `Content-Type` with no `fhirVersion` parameter, or `4.0`, `4.0.0` or `4.0.1`, is R4. Any other
  version is 415, checked before the body is read.
- **Media types.** For the three conversions, request bodies are `application/fhir+json` or `application/json`; another
  type is 415. Their answers are `application/fhir+json` when `Accept` allows it (no `Accept` does), else
  `application/json` when `Accept` allows that; an `Accept` that allows neither is 406. Reload is different: it takes no
  body and produces only `application/json`, so an `Accept` that does not allow `application/json` (such as
  `application/fhir+json` alone) is 406. Errors are the [openEHR error body](/ignixa-openehr/server/errors/), and
  every answer carries `Cache-Control: no-store`.
- **Body cap.** Bodies are read within `OpenEhr:Api:MaxFhirConnectBodyBytes` (8 MiB by default) at the transport, and
  `$tofhir`'s also within `OpenEhr:Api:MaxJsonBodyBytes`; over it is 413 `Payload Too Large`. The `$toopenehr` and
  `$commit` bodies reach the Application byte for byte, and the engine's own bound is 8 MiB, so raising the cap does not let
  it read more.
- **Parameters.** `templateId` is required and may be given once (400 otherwise). `$tofhir` takes a `Parameters`
  resource with `composition`, `ehr_id`, `uid` and `patient`; an unknown or repeated parameter is 400.
- **Problems** map with no endpoint context: `Invalid` 400, `EhrNotFound` and `NotFound` 404, `NotModifiable` and
  `AlreadyExists` 409, `Unprocessable` 422 and `NotSupported` 501.
- **Reload** requires the `OpenEhrAdmin` policy (see [Authentication](/ignixa-openehr/server/authentication/#admin-endpoints))
  and takes no body (415 `This resource accepts no request body.`). A problem keeps the engine in place: 400 with the
  bootstrap's fixed sentences in `errors`, or 501 for a tenant the FHIR integration does not configure.

The [Api reference, FHIR Connect](/ignixa-openehr/reference/api/#fhir-connect) has every rule and message.

### Who may call `$toopenehr` and `$commit`

The Api treats every caller that passes `OpenEhrTenantAccess` as the tenant's FHIR source (see
[Trust model](#trust-model)), so who that is depends on the modes:

| Authentication and tenancy | Callers admitted |
| --- | --- |
| `JwtBearer`, `MultiTenant` | Tokens with the tenant in their tenant claim. Issue them only to callers that speak for that tenant's source. |
| `JwtBearer`, `SingleTenant` | Every token the host accepts: the tenant claim is not checked, so every such caller must speak for the source. |
| `LocalDemo` | Every caller. Refused outside the Development environment. |

### Startup failures

The host bootstraps every tenant of `OpenEhr:FhirIntegration:Tenants` before it serves requests, after the schema
deployment when that is on:

- A configured tenant the host does not serve fails startup with
  `OpenEhr:FhirIntegration:Tenants[i].TenantId: the tenant is not served by this host.`, before anything is bootstrapped.
  Other invalid settings fail it naming the setting, never the value.
- A bootstrap problem fails startup with `FHIR Connect bootstrap of tenant <id> failed; the host will not start.` and
  the problem's fixed sentences, which name files relative to the tenant's folder.
- An exception from the bootstrap fails startup with the same line, and is logged with its exception types and stack
  frames (or database error numbers), never its messages.

The host's own `Hosting failed to start` entry names no source file of the server; see
[Api reference, Startup failures](/ignixa-openehr/reference/api/#startup-failures).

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
- **Identity.** When the source root has a logical id, the composition's `feeder_audit` names `SourceBaseUrl` and the
  resource as `{type}/{id}/_history/{versionId}`, or as `{type}/{id}` when the root has no version id. A root without a
  logical id adds no source identity.
- **Concurrency.** A commit invalidated by a concurrent writer is planned again, at most 3 attempts in all, then 409.

`$commit` relies on the store enforcing its commit preconditions. Both stores do; the SQL Server store checks them under
the tenant write lock ([SQL Server reference, Commit preconditions](/ignixa-openehr/reference/sqlserver/#commit-preconditions)).
A replacement store whose unit of work does not declare `IEnforcesSubjectLinkIdentity` makes every `$commit` answer 501
`This server's storage cannot commit FHIR sources safely.` That marker extends `IEnforcesCommitPreconditions` and adds
the check of the whole FHIR Patient link (its scheme and party type, not only its key), so a store that declares only
`IEnforcesCommitPreconditions` gets the 501 too. Both shipped stores declare `IEnforcesSubjectLinkIdentity`, and the sync
job requires it as well. After the endpoint's transport checks and request-body read,
this is the first check in the Application handler, before any storage reads or writes.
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

When the composition's `uid` is a version uid (an `OBJECT_VERSION_ID`), each top-level resource gets an id and
`fullUrl` computed from the versioned object uid, the mapping name and the occurrence key, so they are the same on every
request and for every revision of the composition. A composition without a uid, or with a uid that is not an
`OBJECT_VERSION_ID` (an inline composition can be either), yields entries with neither. When the conversion
has issues, the Bundle ends with an `OperationOutcome` entry that carries the fidelity. See
[`$tofhir`](/ignixa-openehr/reference/application/#tofhir-tofhirquery).

## Issues

A conversion's successful response reports the engine's issues as one `OperationOutcome`, in the `outcome` parameter of
`$toopenehr` and `$commit` or as the last entry of `$tofhir`'s Bundle. Each issue carries its category
(`configuration`, `source-data`, `limit` or `unclassified`), its severity and a fixed sentence per category, plus its
engine code only when that code is one of the fixed `FhirConnectIssueCodes`; any other code is left out. A `$commit`
refused at admission is different: it answers 422 with the [openEHR error body](/ignixa-openehr/server/errors/), one
fixed line per reason, and does not otherwise return the engine's issues. An issue's message, FHIR path, openEHR path
and mapping name are never written, because they can quote mapping text. See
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

The server hosts a sync job that copies each configured tenant's FHIR source into openEHR, one way. It polls the
source's system-level history and commits every resource version through the same committer as `$commit`, so receipts,
replay, subject linkage and the `feeder_audit` work as described above. openEHR to FHIR stays on demand, through
`$tofhir`. The job is configured per tenant under `OpenEhr:FhirSync` (see
[Configuration](/ignixa-openehr/server/configuration/#fhir-sync-job)), and each of its tenants must also be a FHIR
integration tenant. The contract is in the
[Application reference, FHIR sync job](/ignixa-openehr/reference/application/#fhir-sync-job-apiweb-contract-for-bison-task-24),
and how the host runs it is in the [Api reference, FHIR sync job](/ignixa-openehr/reference/api/#fhir-sync-job). The
compose stack runs it for tenant 1; see the
[getting-started guide, step 12](/ignixa-openehr/guides/getting-started/#12-fhir-integration).

### Runs

- **Cadence.** The job starts once the host has started, after the schema deployment and the FHIR Connect bootstrap.
  It runs one loop for each tenant whose `Enabled` is `true`: the first run at once, then each next run `Interval`
  after the previous one ended (one minute by default). The host requires `Interval` to be at least one second. A
  refusal, a failed run or an exception is followed by the next run after `Interval`; none of them stops the host or
  another tenant's loop. See [Scheduling](/ignixa-openehr/reference/api/#scheduling).
- **Window.** A run reads one window of history, from `Overlap` before the checkpoint (from `InitialStart` when the
  tenant has none) to `Skew` before now, and moves the checkpoint last. Receipts make the re-read of the overlap a
  no-op, and a backlog larger than one run's bounds is caught up over successive runs. See
  [Window and history walk](/ignixa-openehr/reference/application/#window-and-history-walk-fhirsyncwindow-fhirhistorywalker).
- **Refusals.** A run is refused, with nothing read and the checkpoint unchanged, when the storage cannot run it safely
  (`This server's storage cannot run the FHIR sync job safely.`, see [Storage, metrics and operator rules](#storage-metrics-and-operator-rules)),
  when the tenant has no FHIR Connect engine, or when the engine does not map the sync `TemplateId`. The host logs the
  refusal at Warning and tries again after `Interval`. See
  [Running the job](/ignixa-openehr/reference/application/#running-the-job-runfhirsynccommand).
- **Run outcome.** A `Completed` run handled every entry of its window; the checkpoint advances to the window's end
  unless an entry failed and will be retried, or was deferred. A `Failed` run stopped part way (the source misbehaved,
  or the run's bounds or `RunTimeout` ran out); the checkpoint stays and the next run reads the window again. A failed
  run is a result, not an error: every run that returns logs one Information line with its counts and its reason. See
  [Logging](/ignixa-openehr/reference/api/#logging).

### One runner per tenant

Within one process, a tenant's runs never overlap. There is no lease across instances, so this is the operator's rule:
with several instances, run the job for a tenant on exactly one of them, and set
`OpenEhr:FhirSync:Tenants:{i}:Enabled` to `false` for that tenant on every other instance. The entry stays, so the
configuration is validated alike everywhere. Concurrent runs of a tenant still deduplicate entries by receipt and move
the checkpoint by compare-and-set, but they can apply a resource's versions out of order. See
[Operator rules](/ignixa-openehr/reference/api/#operator-rules).

### HTTP EventSource guard

.NET writes every outbound request to process-wide EventSources that no HTTP client can opt out of, and they would
record the job's request paths (Patient ids) or its credentials. Before each run the job checks `System.Net.Http` and
the `Private.InternalDiagnostics.System.Net.Http`, `.Sockets`, `.Security` and `.Quic` sources. While one is enabled,
at any level and by any session (an in-process `EventListener`, EventPipe tools such as `dotnet-trace`, or ETW), the
job fails closed: that run is skipped and logged at Error with the source's name, and the first interval after the
session ends runs again. `dotnet-counters monitor` on `System.Net.Http` pauses the job too; read the `System.Net.Http`
meter through the OpenTelemetry export instead. A source that cannot be found to check skips every run. The check runs
once per run, before it, so keep these sources off where the job runs. See
[HTTP EventSource guard](/ignixa-openehr/reference/api/#http-eventsource-guard-f172).

### Entries

A run handles its window's entries oldest first and counts each once, under one outcome: committed, updated, replayed,
deleted, skipped, failed, poison or deferred.

- **Skipped** means there is nothing to apply, and nothing is recorded: a stored composition already holds a version of
  the resource that is not older, the version's receipt failed for good in an earlier run, a deletion in `Ignore` mode
  (the default) or with no composition to delete, a history entry the job cannot identify (one without a valid version id
  or instant, say), or a conversion that maps nothing and reports no loss of source data.
- **Failed** means the version cannot be applied now: for example its conversion is refused or reports source data it
  did not carry, or the stored composition's source version cannot be ordered against it. The failure is recorded on
  the version's receipt with a fixed `lastError`, and the receipt stays `Pending`. A `Pending` receipt holds the
  checkpoint, so the next run tries the version again, and newer versions of the same resource in the window are
  **deferred** until it succeeds.
- **Poison** is the attempt that reaches `MaxAttempts` (5 by default): the receipt becomes `Failed`, the version is
  counted poison once, and it no longer holds the checkpoint. Later runs that read it count it skipped.
- **The Patient read.** When the engine names a Patient of the source as the resource's subject, the job reads that
  Patient and converts the two together. Whether a Patient the source does not have, or cannot serve, skips or fails
  the entry depends on what the resource maps on its own; the [Entries](/ignixa-openehr/reference/application/#entries)
  table has each case.
- **A foreign `fullUrl`.** An entry whose `fullUrl` is not the source's URL of its resource fails without touching any
  receipt, so it is not listed with the failed receipts; the run summary reports it.

### Failed receipts

`GET /tenant/{tenantId}/admin/fhir-sync/failed-receipts?limit=&after=` lists the tenant's `Failed` receipts, those that
reached `MaxAttempts`, in key order (resource type, id, version id), one page at a time. `Pending` receipts are not
listed.

- **Access.** Tenant-qualified only, with the `OpenEhrAdmin` policy (see
  [Admin endpoints](/ignixa-openehr/server/authentication/#admin-endpoints)). It takes no request body (415), produces
  only `application/json` (406 otherwise), and every answer carries `Cache-Control: no-store`.
- **Paging.** `limit` is 1 to 1000, 100 by default; `after` is the previous page's `next`. A malformed value, or either
  parameter given twice, is 400.
- **Answer.** For example
  `{"receipts":[{"resourceType":"Observation","id":"bp","versionId":"3","attempts":5,"lastError":"The FHIR resource version could not be committed."}],"next":"Observation/bp/_history/3"}`.
  `lastError` is one of the job's fixed sentences; `next` is set when the page is full and `null` on the last page. The
  keys are FHIR source identifiers, so treat the answer as the source's data.
- **Problems.** 501 `This server's storage cannot list FHIR ingestion receipts.` for a store without the receipt query,
  then 501 `FHIR Connect is not configured for this tenant.` for a tenant the FHIR integration does not serve. On SQL
  Server the listing needs schema v4 (migration `0004`); on an older schema it fails in the database.

See [Failed receipts](/ignixa-openehr/reference/api/#failed-receipts).

### Storage, metrics and operator rules

- **Storage.** The job needs a unit of work that declares `IEnforcesSubjectLinkIdentity`, as `$commit` does, and an
  ingestion store with the checkpoint and receipt-query ports. Both stores, SQL Server and in-memory, provide them. See
  [Storage](/ignixa-openehr/reference/application/#storage).
- **Metrics.** The meter `Ignixa.OpenEhr.FhirSync` is exported over OTLP when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
  Alert on `fhir_sync.items` with `outcome` `poison`, which fires once per version that failed for good. A refused or
  skipped run records nothing. See [Metrics](/ignixa-openehr/reference/application/#metrics-fhirsyncmetrics).
- **Outbound requests** go only to URLs under the tenant's `SourceBaseUrl` (`https` unless its host is loopback), never
  follow a redirect, and authenticate as `Auth:Mode` says: `None`, `Bearer` or `ClientCredentials`. Credentials are
  never logged. See [Outbound security](/ignixa-openehr/reference/application/#outbound-security-summary).
- **Operator rules.** Do not edit compositions the job synced through the openEHR API, since the job orders every write
  against the source version stored on the composition. Keep the job host's clock within `Skew + Overlap` of the
  source's. See [Operator rules](/ignixa-openehr/reference/api/#operator-rules) and
  [Known limits and operator duties](/ignixa-openehr/reference/application/#known-limits-and-operator-duties).
