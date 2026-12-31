---
title: REST API
description: The openEHR REST API 1.1.0 endpoints the server implements, their headers, versioning rules, AQL queries and content negotiation.
---

The v0.1 target is the [openEHR REST API](https://specifications.openehr.org/releases/ITS-REST/latest) (ITS-REST)
1.1.0, CORE profile. The server implements the v0.1 CORE endpoint set below: template provisioning, EHR, EHR_STATUS,
COMPOSITION and CONTRIBUTION, and ad-hoc AQL when it is enabled. This page summarizes them; the
[Api reference](/ignixa-openehr/reference/api/) has every status code, message and rule.

For a first request, follow the [FLAT write and read walkthrough](#walkthrough-write-flat-and-read-it-in-two-formats).

Every route lives under a base route:

| Base route | When |
| --- | --- |
| `/tenant/{tenantId}/openehr/v1` | Always. |
| `/openehr/v1` | Only in `SingleTenant` mode; it addresses the single tenant. |

Both base routes serve the same endpoints. See [Tenancy](/ignixa-openehr/server/tenancy/). Every endpoint except
`OPTIONS /` requires an authenticated caller authorized for the tenant; see
[Authentication](/ignixa-openehr/server/authentication/).

Every response from an endpoint that can carry patient data, including errors, carries `Cache-Control: no-store`.
This includes EHR, EHR_STATUS, COMPOSITION, CONTRIBUTION, DIRECTORY, item tags, AQL query execution, FHIR Connect
operations and physical delete. The SQL readiness gate also sends `no-store` on every 503 it returns before routing.

## v0.1 endpoints

This is the v0.1 CORE endpoint set from ADR 2612, decision 5. Paths are relative to the base route.

| Resource | Method and path | Status |
| --- | --- | --- |
| System | `OPTIONS /` | Implemented |
| Template (ADL 1.4) | `POST /definition/template/adl1.4` (OPT XML) | Implemented |
| Template (ADL 1.4) | `GET /definition/template/adl1.4` (list) | Implemented |
| Template (ADL 1.4) | `GET /definition/template/adl1.4/{template_id}` (OPT XML or Web Template JSON) | Implemented |
| Template (ADL 1.4) | `GET /definition/template/adl1.4/{template_id}/example` | Implemented for required input examples |
| Stored query definition | `GET /definition/query[/{pattern}]`, `GET /definition/query/{name}/{version}`, `PUT /definition/query/{name}[/{version}]` | Implemented; independent of the AQL execution switch |
| EHR | `POST /ehr` | Implemented |
| EHR | `PUT /ehr/{ehr_id}` (create with a given id) | Implemented |
| EHR | `GET /ehr/{ehr_id}` | Implemented |
| EHR | `GET /ehr?subject_id={id}&subject_namespace={namespace}` | Implemented |
| EHR_STATUS | `GET /ehr/{ehr_id}/ehr_status` (latest, or `version_at_time`) | Implemented |
| EHR_STATUS | `GET /ehr/{ehr_id}/ehr_status/{version_uid}` | Implemented |
| EHR_STATUS | `PUT /ehr/{ehr_id}/ehr_status` | Implemented |
| EHR_STATUS | `GET /ehr/{ehr_id}/versioned_ehr_status`, `.../revision_history`, `.../version[?version_at_time=]`, `.../version/{version_uid}` | Implemented |
| COMPOSITION | `POST /ehr/{ehr_id}/composition` | Implemented |
| COMPOSITION | `GET /ehr/{ehr_id}/composition/{uid_based_id}` (a version uid, or a versioned object uid for the latest or `version_at_time`) | Implemented |
| COMPOSITION | `PUT /ehr/{ehr_id}/composition/{versioned_object_uid}` | Implemented |
| COMPOSITION | `DELETE /ehr/{ehr_id}/composition/{preceding_version_uid}` | Implemented |
| COMPOSITION | `GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}`, `.../revision_history`, `.../version[?version_at_time=]`, `.../version/{version_uid}` | Implemented |
| CONTRIBUTION | `POST /ehr/{ehr_id}/contribution` | Implemented |
| CONTRIBUTION | `GET /ehr/{ehr_id}/contribution/{contribution_uid}` | Implemented |
| DIRECTORY | `POST`, `PUT`, `DELETE /ehr/{ehr_id}/directory`; `GET /ehr/{ehr_id}/directory` (latest or `version_at_time`) or `GET /ehr/{ehr_id}/directory/{version_uid}`; either GET accepts `path` | Implemented (SQL Server from schema version 7); 501 without directory storage. Repeating DELETE with the current deletion version returns 400. |
| Query | `GET /query/aql` and `POST /query/aql` (ad-hoc AQL) | Implemented; off by default (see [AQL queries](#aql-queries)) |
| Query | `GET /query/{name}[/{version}]` and `POST /query/{name}[/{version}]` (stored AQL) | Implemented; off by default (see [AQL queries](#aql-queries)) |

Experimental standalone item tags use JSON and return 501 if the storage provider does not support item tags:

- `GET /ehr/{ehr_id}/tags` lists tags across targets in the EHR.
- `GET` and `PUT /ehr/{ehr_id}/{target}/{uid_based_id}/tags` list or replace the tag list for a `composition` or `ehr_status` target.
- `DELETE /ehr/{ehr_id}/{target}/{uid_based_id}/tags/{key}` removes tags with that key from the target.

The demographic API is deferred beyond v0.1.

The [`Ignixa.OpenEhr.Client`](/ignixa-openehr/core-sdk/client/) library implements the client side of the openEHR REST
endpoints listed here: system options, templates (and the tenant-admin template replace and delete), EHR, EHR_STATUS,
compositions, the EHR directory, contributions, item tags, ad-hoc AQL and stored queries, and the tenant-admin physical
delete of an EHR or a composition. It sends and reads canonical JSON, or canonical
XML on request.

The FHIR Connect operations and the FHIR sync job's admin route are not part of the openEHR REST API and are mapped
outside its base routes, tenant-qualified only:

| Route | Status |
| --- | --- |
| `POST /tenant/{tenantId}/fhir-connect/$toopenehr`, `$commit` and `$tofhir`, and the admin `POST /tenant/{tenantId}/admin/fhir-connect/$reload` | Implemented; see [Operations](/ignixa-openehr/fhir-integration/operations/#endpoints) |
| The admin `GET /tenant/{tenantId}/admin/fhir-sync/failed-receipts` | Implemented; see [Failed receipts](/ignixa-openehr/fhir-integration/operations/#failed-receipts) |
| Admin `PUT` and `DELETE /tenant/{tenantId}/admin/definition/template/adl1.4/{template_id}` | Replace (OPT XML) or delete an unreferenced template. Requires tenant and admin authorization; returns 501 if storage does not support safe template lifecycle operations. |

## Physical delete (tenant admin)

Physical delete removes history and is distinct from logical deletion, which records a deleted version. These routes
have no unqualified alias, even in single-tenant mode:

| Route | Behavior |
| --- | --- |
| `DELETE /tenant/{tenantId}/admin/ehr/{ehr_id}` | Removes the EHR and its associated data and version history, including its own directory. |
| `DELETE /tenant/{tenantId}/admin/ehr/{ehr_id}/composition/{uid}` | Removes one composition and its history. Use the versioned-object UUID, not a version UID. |
| `DELETE /tenant/{tenantId}/admin/ehr/all` | An authorized, attributable admin gets 405; bulk deletion is not supported. |

The two deletion routes accept one optional `reason` query value: `GdprErasure` (the default when omitted) or
`AdministrativeCorrection`, with exact spelling. Empty, repeated and unknown values return 400. A completed purge and
a repeat covered by its tombstone both return 204 with no body, regardless of the request body or `Accept` header.
An unknown target returns 404; a pending ingestion receipt or a purge over the synchronous limit returns 409 without
deleting anything.

The routes require tenant access and the `OpenEhrAdmin` policy. The authenticated identity must carry a nonblank `oid`
or `sub`; the name-only `LocalDemo` identity is refused. Both `InMemory` and `SqlServer` (from schema `0008`) support
physical delete with a [current purge key](/ignixa-openehr/server/configuration/#purge-keys). An unavailable current key
or an unsupported storage capability returns 501. Purges leave audit tombstones with no read API. SQL Server
tombstones survive restarts; in-memory tombstones do not.

### What physical delete removes

Physical delete affects only the live store. On SQL Server, it does not erase backups, transaction logs, or downstream
copies such as exports. A composition purge does not rewrite surviving `FOLDER` items, which can still hold the
purged composition's UID. Purging the whole EHR removes its own directory.

SQL Server does not backfill source provenance for contributions ingested without a source version ID before schema
`0008`, or by a pre-`0008` binary running after it. Those contributions can be purged, but their source can be ingested
again unless a receipt, an ingestion association or (for a Patient) an `EHR_STATUS` subject link in the purged data
named it. A surviving record that still owns the source prevents a resource-level tombstone.

## `OPTIONS /` (system information)

`OPTIONS /` is anonymous (the spec declares `security: []`) and tenant-agnostic: the host never resolves its tenant, so
the outcome is the same for every route-valid tenant id, whether or not the tenant exists, and an unauthenticated caller
cannot learn which tenants exist. A successful response returns a JSON system information document and sets
`Allow: OPTIONS`. Content negotiation runs before the handler, so an unacceptable `Accept` (406), or a request
body with an unsupported content type (415), is answered instead, equally for every tenant id.

The document identifies the `solution`, `vendor` and `restapi_specs_version`. `solution_version` is the Api
assembly's informational version without build metadata. `conformance_profile` names the
profile the server targets; it is not a test result (see [Conformance](/ignixa-openehr/conformance/)). `endpoints` lists
the route groups and selected mapped route templates. The `/admin` group is served only at tenant-qualified paths.
Stored query definition routes are always listed; `/query` and its execution routes are listed only when
`OpenEhr:Api:Aql:Enabled` is `true`. A `?` inside a route placeholder marks an optional segment. The statement describes route mappings,
not tenant authorization or backend capabilities. `media_types` is an additive Ignixa extension, not an ITS-REST
field. It lists canonical JSON and XML, Web Template, FLAT and STRUCTURED for applicable routes; the OPTIONS response
itself is JSON only.

## Templates

Templates are provisioned per tenant as OPT 1.4 XML and parsed with
[`Ignixa.OpenEhr.Templates`](/ignixa-openehr/core-sdk/templates/).

- **Upload** (`POST`, `application/xml`) answers 201 with a `Location` and no `ETag`. The body follows `Prefer`: none
  (`return=minimal`, the default), `{"template_id": "..."}` (`return=identifier`) or the OPT (`return=representation`).
  It is 400 for a body that is not a valid OPT or cannot be decoded, 413 over `OpenEhr:Api:MaxTemplateUploadBytes`,
  and 415 for another content type. An upload of a `template_id` the tenant already has returns 409, identical text
  included, as the ITS-REST 1.1.0 ADL 1.4 template upload does. Setting
  `OpenEhr:Application:TemplateUpload:Reupload` to `ReplaceUnreferenced` opts in to a deviation from it: identical OPT
  text returns 201 without changing the stored template, and different text replaces an unreferenced, unprotected
  template when storage supports replacement (otherwise 409).
  Use the tenant-admin routes above for explicit replacement or deletion.
- **Encoding.** An upload is decoded strictly (byte order mark, then the `charset` of `Content-Type`, then the XML
  declaration, then UTF-8) and stored exactly. A read serves it in the encoding its XML declaration names, so the
  declaration, the `charset` and the bytes agree.
- **Template ids** are at most `OpenEhr:Application:TemplateIdMaxUtf8Bytes` UTF-8 bytes (256 by default), on upload and
  on the get route. Upload also refuses an id that cannot be one URL path segment: one containing `/`, `\` or a control
  character, or one that is `.` or `..`.
- **List** answers a JSON array of `{template_id, concept, archetype_id, created_timestamp}` in template id order.
- **Get** answers 200 with the OPT as `application/xml` by default, or a Web Template as
  `application/openehr.wt+json` when selected by `Accept`. The Web Template is generated from the tenant's current
  OPT. An unknown template is 404, an unacceptable `Accept` is 406, and a template that cannot be expressed as a
  Web Template is 422 when that representation is requested.

### Template examples

`GET /definition/template/adl1.4/{template_id}/example` generates a composition without a UID and does not store it.
Only `type=input` and `detail_level=required` are supported, and they are the defaults when omitted. Repeated,
unrecognized or unsupported selectors return 400. A 200 defaults to canonical JSON; `Accept` can select canonical
XML, FLAT or STRUCTURED. The route also sends `Cache-Control: no-store` on all responses, and negotiated
responses vary by `Accept`.

An unacceptable `Accept` is 406 before the selector values are validated. An unknown template is 404. If the
example cannot be constructed or validated, including when a required term cannot be resolved from the template
or [configured terminology](/ignixa-openehr/server/configuration/#simplified-data-formats), the response is 400.
If it cannot be represented in the requested format, the response is 406.

No terminology is bundled. Some templates return 400 with `unresolved-term` until you configure a display for
a required code. For example, the OPT in the walkthrough below needs the English display for composition
category `433`. Add this row under `OpenEhr:Application:Sdt:TerminologyRows` in your host configuration and restart:

```json
{
  "Group": "composition category",
  "Language": "en",
  "Code": "433",
  "Display": "event"
}
```

The walkthrough's example request returned 400 without the row and 200 with it. Use the row appropriate to your
template's required term and language; the row above is not a general terminology fallback.

## EHR API

Supported EHR, EHR_STATUS, COMPOSITION and CONTRIBUTION routes negotiate canonical JSON or canonical XML. `Content-Type`
selects the format of a request body; `Accept` selects the response representation where both formats are available,
with JSON as the default. Unsupported request media types are 415 and unacceptable response media types are 406.
`DELETE` does not check `Accept`, because its 204 has no body.

See [Simplified formats](#simplified-formats) for FLAT and STRUCTURED media types, template selection, contribution
payloads, warnings and terminology.

- **Route identifiers.** `ehr_id`, a versioned object uid and a `contribution_uid` must be a canonical hyphenated UUID
  (8-4-4-4-12 hexadecimal digits, nothing around it); a version uid must be an `OBJECT_VERSION_ID`. Malformed
  identifiers normally return 400, naming the parameter. A malformed `ehr_id` returns 404 on the versioned
  EHR_STATUS and versioned COMPOSITION GETs; on the versioned COMPOSITION GETs a malformed `versioned_object_uid`
  also returns the same 404 as an unknown UID.
- **Order of checks.** For writes: route identifiers, then `If-Match`, then the audit headers, then the body (413 over
  `OpenEhr:Api:MaxJsonBodyBytes`); the first that fails is the answer, before anything reaches the Application. On
  versioned COMPOSITION GETs a malformed `versioned_object_uid` is handled before the version selector. If `ehr_id`
  is well formed, the endpoint checks whether the caller can see that EHR before choosing the fixed EHR or COMPOSITION 404.
- **EHR create.** The body is an optional EHR_STATUS (none: the default status). 201 with `Location` `ehr/{ehr_id}` and
  the EHR id as `ETag`. A supplied EHR_STATUS without `subject` is 400 with the fixed message
  `EHR_STATUS.subject is mandatory.` and nothing is committed, on `POST /ehr`, `PUT /ehr/{ehr_id}`,
  `PUT /ehr/{ehr_id}/ehr_status` and an EHR_STATUS version of a contribution (prefixed `versions[i]: `); an absent body
  still gets the default status. See [EHR_STATUS subject](/ignixa-openehr/reference/application/#ehr_status-subject).
  An EHR_STATUS that breaks an RM rule or has an incomplete subject `external_ref` is a content error, answered 400
  (not 422, which the spec's `ehr_create`, `ehr_create_with_id` and `ehr_status_update` do not list) with the message
  `The request content is not acceptable openEHR content.` and its `errors`, on `POST /ehr`, `PUT /ehr/{ehr_id}` and
  `PUT /ehr/{ehr_id}/ehr_status`.
  The EHR resource carries `ehr_status` as an OBJECT_REF; the opt-in `Api:Compatibility:EmbedEhrStatusInEhr` embeds the
  current EHR_STATUS instead (see [Deviations](#deviations-from-the-specification)).
  `GET /ehr` by subject needs both `subject_id` and `subject_namespace`, once each and not empty.
- **Reads** answer 200 with the resource. Reading a deleted composition by `/composition/{uid_based_id}` is 204 with no
  body; through `versioned_composition` a deleted version is 200, with lifecycle state 523 and no `data`.
- **Updates** (`PUT` EHR_STATUS and COMPOSITION) need `If-Match`. They answer 204 (`return=minimal`, the default) or 200
  with `{"uid": ...}` or the committed resource, with the new version's `ETag`, `Location` and `Last-Modified`.
  Updating a deleted composition restores it. On `PUT /ehr/{ehr_id}/ehr_status`, a `subject` that another EHR of the
  tenant already has is 409 without an `ETag`, and nothing is committed (see
  [Deviations](#deviations-from-the-specification)).

## Headers

| Header | Direction | Use |
| --- | --- | --- |
| `Prefer` | Request | The first `return=` preference: `minimal` (the default), `identifier` or `representation`. `Preference-Applied` is set only when the request asked for the preference that was honoured. |
| `ETag` | Response | Always weak, `W/"<uid>"`: the version uid of a versioned resource, the EHR id on an EHR create, the contribution uid on a contribution commit. |
| `If-Match` | Request | Required on `PUT` EHR_STATUS and COMPOSITION: exactly one version uid, as `"uid"`, `W/"uid"` or a legacy unquoted `uid`. Missing or malformed is 400. |
| `Location` | Response | On a 201, and on the 200 or 204 of an update: an absolute path under the base route the request used, never built from `Host`. Not on reads or deletes. |
| `Last-Modified` | Response | The version's commit time (the EHR's creation on an EHR create), RFC 1123. |
| `openehr-version`, `openehr-audit-details` | Request | The audit of a direct write: `key="value"` items such as `lifecycle_state.code_string`, `change_type.code_string`, `description.value` and `committer.name`. The legacy `openEHR-VERSION` and `openEHR-AUDIT_DETAILS` are accepted. Unknown or repeated keys are 400. A contribution ignores them; its audits are in its body. |
| `openehr-template-id` | Request | Required for FLAT and STRUCTURED writes. See [template selection](#template-selection-for-writes). |
| `OpenEhr-Sdt-Warnings` | Response | Ignixa extension: [warning counts](#simplified-format-warnings) on applicable successful responses. |

The `version_at_time` query parameter is an extended ISO 8601 date-time (`2015-01-20T19:30:22.765+01:00`). Its offset
is `Z`, `±hh:mm`, `±hhmm` or `±hh`; with no offset the time is read as UTC, never the server's zone. Fractional seconds
past the seventh digit are dropped. The basic format (`20150120T193022`) and anything else malformed is 400, on every
route that reads it.
`GET /ehr/{ehr_id}`, `GET /ehr?subject_id=...`, the VERSIONED_* and REVISION_HISTORY reads and the contribution read
carry no `ETag` or `Last-Modified`, because their spec responses define none.

## Versioning and CONTRIBUTIONs

- **Versioned-object writes are CONTRIBUTIONs.** A direct write to an EHR, EHR_STATUS or COMPOSITION (an EHR create
  with its first EHR_STATUS, an EHR_STATUS update, or a COMPOSITION create, update or delete) commits one version as a
  contribution whose audit is the version's own, and `POST /contribution` commits its versions as one contribution.
  Template uploads go straight to the template store and create no contribution. For a direct write the default
  `change_type` is 249 (creation) for a create, 251 (modification) for an update and 523 (deleted) for a delete; a
  supplied one must be 249 for a create, 250, 251 or 252 for an update, and 523 for a delete. A contribution's version
  has no default: it must supply its `change_type` (see `POST /contribution`). The default lifecycle state, for a
  direct write or a contribution version alike, is 532 (complete) for a create or update and 523 (deleted) for a
  delete; a create or update may supply 532 or 553 (incomplete), a delete only 523.
- **Version uids** are `OBJECT_VERSION_ID` values of the form `uuid::system_id::N` (trunk only). `system_id` is the
  tenant's, from `OpenEhr:Application:TenantSystemIds`, else `OpenEhr:Application:DefaultSystemId`. A COMPOSITION's
  `uid` is set to its version uid. The server stamps the tenant's system id and the commit time on every audit; a
  client `system_id` or `time_committed` is validated, then replaced.
- **Concurrency** is optimistic. `If-Match` must name the latest version uid; a stale one is 412 with the latest version
  as `ETag`. Deleting a version that is not the latest is 409 with the latest as `ETag`; deleting a deleted composition
  is 400.
- **`POST /contribution`** takes the spec's `NewContribution` (an optional `uid`, `versions` and `audit`) and commits it
  all or nothing. At most `OpenEhr:Api:MaxContributionVersions` versions (500 by default); more is 400. Each version's
  `commit_audit.change_type` decides its operation and is required (400 when absent). The spec's `contribution_create`
  lists 201, 400, 404 and 409. A uid already used in the tenant, a stale `preceding_version_uid` (update or delete) and
  an EHR that is not modifiable are 409 without an `ETag`. A request error is 400, and so is a content error (a
  version's content breaks an RM rule or its template): not 422, which `contribution_create` does not list. A content
  error keeps the message `The request content is not acceptable openEHR content.`, so it can be told from a request
  error (`The request is not valid.`), and each error about one version is prefixed with its `versions[i]` (see
  [Contribution commit errors](#contribution-commit-errors)). `errors` is bounded
  as on every endpoint (the [error-item limits](/ignixa-openehr/server/errors/#error-items)). A version's `signature`
  and non-empty `attestations` are refused (400). The
  [Api reference, Contributions](/ignixa-openehr/reference/api/#contributions) has the detail.
- **Validation on commit.** Every COMPOSITION that is committed is checked with `RmValidator.Validate` and against the
  template its `archetype_details.template_id` names, which the tenant must have provisioned. Any finding,
  `unsupported-constraint` included, is 422 on a COMPOSITION create or update and 400 in a contribution, and nothing is
  committed. Findings are
  reported as fixed sentences with RM paths, never quoting submitted values; the work, findings and templates one
  request may use are bounded (see [Configuration](/ignixa-openehr/server/configuration/#application)).
  An update must also keep the root archetype and persistence of the latest version with content. A mismatch returns
  422 on a direct update or 400 with the `versions[i]` label in a contribution, without committing anything.
- **Committers are client-asserted.** A version's `committer` is what the client sends (or
  `OpenEhr:Application:DefaultCommitterName`); it is not derived from the authenticated principal.

### Contribution commit errors

An error found while reading the body is the Api's: one error naming its field, 400 `The request is not valid.` A body
that reads is then judged in phases, in this order: no versions, planning, templates, the contribution uid, then the
store. The first phase that fails is the answer, and nothing is committed. The
[Api reference, Commit errors](/ignixa-openehr/reference/api/#commit-errors) has what each phase checks, its
exceptions, which errors carry a `versions[i]: ` label, and every message.

## Simplified formats

FLAT is `application/openehr.wt.flat+json`; STRUCTURED is `application/openehr.wt.structured+json`. Neither a
`format` nor a `templateId` query parameter selects the format or template. Prefer media types and the
template header where required.

| Resource | Input | Output |
| --- | --- | --- |
| Direct COMPOSITION GET (latest, at time, or by version UID) | No body; no template header needed. | Canonical JSON (default), XML, FLAT or STRUCTURED. A simplified read uses the tenant's current Web Template for the selected version's template ID. A deleted version remains 204 with no body. |
| COMPOSITION POST and PUT | Canonical JSON or XML, or FLAT or STRUCTURED selected by `Content-Type`. | With `Prefer: return=representation`, a simplified input can return any of the four formats independently of the input format. With canonical input, a simplified-only `Accept` returns 406 before the write; read it back with GET to get a simplified representation. |
| CONTRIBUTION POST | Canonical JSON or XML, or a JSON NewContribution envelope under the selected FLAT or STRUCTURED `Content-Type`. Simplified contributions change only compositions: all `versions[i].data` payloads use the same shape and template, and deletion entries omit `data`. | With `return=representation`, the response contains version references, not the version data, so it has no simplified form. A selected FLAT or STRUCTURED `Accept` gets canonical JSON (`application/json`), unless `Accept` excludes JSON (the most specific range matching it has `q=0`). The response is then canonical XML if acceptable, and otherwise 406, before anything is committed. |
| CONTRIBUTION GET | No body. | Canonical JSON (default) or XML. A selected FLAT or STRUCTURED `Accept` follows the CONTRIBUTION POST rule. |

Writes retain their canonical success statuses, versioning and headers: create and contribution commit are 201;
composition update is 204 for minimal and 200 for identifier or representation. `Prefer: return=minimal` is the default and does not
negotiate a body; identifier remains JSON. Ordinary input and negotiation rules still apply: unsupported input
media types are 415, and a 406 on a write means nothing was committed, whether negotiation failed or the requested
representation could not be rendered. A malformed simplified body (including an invalid envelope or shape) is
400. A body that cannot be validated against the selected template, or exceeds a decode limit, is 422 on
composition POST or PUT and 400 on contribution POST. A simplified composition GET returns 406 if the selected
version's template is unavailable as a Web Template or the composition cannot be represented in the requested format.

The [SDT elapsed-time limit](/ignixa-openehr/server/configuration/#simplified-data-formats) follows the same failure
rules: expiry in Web Template generation is 422 for a Web Template read, and expiry in generation or decoding on a
write is 422 for a composition or 400 for a contribution. Example construction expiry is 400. Expiry in simplified
composition reads or simplified rendering is 406. Elapsed-time expiry is handled as a `work-limit` refusal, though
not every endpoint exposes that code in its error body.

### Template selection for writes

Send exactly one nonblank `openehr-template-id` value on a simplified composition or contribution write. The
deprecated `openEHR-TEMPLATE_ID` is a different header name and is accepted instead, not alongside it. Missing,
blank, repeated or comma-containing values, or sending both names, return 400. A single contribution header
selects the template for every payload; the server does not infer it from an earlier version. The ID is matched
exactly, case included. An ID that fails the template upload path rules or exceeds
`OpenEhr:Application:TemplateIdMaxUtf8Bytes` (256 UTF-8 bytes by default) returns 400. An unknown ID or a template
that cannot be expressed as a Web Template is 422 for a composition write and 400 for a contribution.

The comma check treats a single value containing a comma like repeated values joined by a proxy. Use canonical
JSON or XML to select a stored ID containing a comma. Send non-ASCII header values as UTF-8; the shipped host
rejects invalid UTF-8 with 400 before API dispatch. Some clients cannot send non-ASCII header values by default,
and proxies may change them. HTTP also strips leading and trailing spaces from header values. Use canonical JSON
or XML if the ID starts or ends with a space or otherwise cannot be sent intact.

### Simplified format warnings

`OpenEhr-Sdt-Warnings` is not part of ITS-REST conformance. It carries up to 14 comma-separated `code=count` pairs
and groups unrecognized codes under `other`. It does not echo warning text, paths or submitted values. It is omitted
when no warnings were recorded, on canonical composition reads, and on deleted composition 204 reads.

Successful simplified writes can carry the header even for minimal or identifier responses. Contributions sum
warnings across their payloads but count warnings from the shared Web Template only once; a retry reports only
the successful attempt. Successful simplified composition reads, Web Template reads and template examples can also
carry the header.

To exchange text-only context terms such as EHRbase participation modes, configure
[`OpenEhr:Application:Sdt:TerminologyRows`](/ignixa-openehr/server/configuration/#simplified-data-formats).

### Walkthrough: write FLAT and read it in two formats

Start the [InMemory LocalDemo host](/ignixa-openehr/getting-started/) with the terminology row above. These commands
use a POSIX shell from the repository root. On Windows, run them in Git Bash. LocalDemo needs no token; do not
use that authentication mode in production.

```sh
host=http://localhost:5141
api="$host/openehr/v1"
flat=application/openehr.wt.flat+json
template=minimal_evaluation.en.v1
```

1. Upload the small OPT from the repository's test fixtures, create an EHR, and download a FLAT body for this
   template. The upload and EHR creation each return `201 Created`. The download returns `200 OK` with the
   FLAT media type; it generates data but does not store a composition.

   ```sh
   curl -fsS -i -H 'Content-Type: application/xml' \
     --data-binary @vendor/openehr-cnf-templates/valid_templates/minimal/minimal_evaluation.opt \
     "$api/definition/template/adl1.4"
   curl -fsS -i -X POST "$api/ehr"
   curl -fsS -H "Accept: $flat" -o flat.json \
     "$api/definition/template/adl1.4/$template/example"
   ```

2. Set `ehr_path` to the **EHR creation response's** `Location`. Post the downloaded bytes unchanged, with
   the FLAT `Content-Type` and the exact template ID. The default minimal response is `201 Created` with no
   body, a `Location` for the new composition version, and a weak `ETag`.

   ```sh
   ehr_path='/openehr/v1/ehr/<ehr-id>'
   curl -fsS -i -H "Content-Type: $flat" -H "openehr-template-id: $template" \
     --data-binary @flat.json "$host$ehr_path/composition"
   ```

3. Set `composition_path` to the **composition creation response's** `Location` (including the version UID).
   Change only `Accept` to read the same stored version in each representation; no template header is needed
   on either read.

   ```sh
   composition_path='/openehr/v1/ehr/<ehr-id>/composition/<version-uid>'
   curl -fsS -i -H "Accept: $flat" "$host$composition_path"
   curl -fsS -i -H 'Accept: application/json' "$host$composition_path"
   ```

Both reads returned `200 OK` with the same weak `ETag`. The response excerpts below omit other fields and replace
the generated version UID with `<version-uid>`. FLAT (`application/openehr.wt.flat+json`) uses template paths as
keys:

```json
{
  "minimal_evaluation.en.v1/composer|name": "Example composer",
  "minimal_evaluation.en.v1/_uid": "<version-uid>"
}
```

Canonical JSON (`application/json; charset=utf-8`) uses RM objects:

```json
{
  "_type": "COMPOSITION",
  "uid": { "_type": "OBJECT_VERSION_ID", "value": "<version-uid>" },
  "composer": { "_type": "PARTY_IDENTIFIED", "name": "Example composer" }
}
```

## AQL queries

`GET /query/aql` and `POST /query/aql` run an ad-hoc AQL query for the route's tenant. The query is parsed by
[`Ignixa.OpenEhr.Aql`](/ignixa-openehr/core-sdk/aql/) and run by the storage provider's executor. Full detail:
[Api reference, AQL](/ignixa-openehr/reference/api/#aql) and
[Application reference, AQL execution](/ignixa-openehr/reference/application/#aql-execution).

### Enabling

`OpenEhr:Api:Aql:Enabled` is `false` by default. One query can cost far more than any other request, and the SQL Server
store shares one database across tenants, so running client queries is a deployment decision, taken once the workload
is isolated (see [SQL workload isolation](#sql-workload-isolation)).

| `Enabled` | Behaviour |
| --- | --- |
| `false` (default) | The `/query` routes are not mapped: `GET` and `POST /query/aql` answer like any unmapped route (404 to an authenticated caller, 401 without a token), and `OPTIONS /` does not list `/query`. |
| `true` | Both endpoints are mapped under each mapped base route (in `MultiTenant` mode only the tenant base, `/tenant/{tenantId}/openehr/v1`), tenant-scoped like every other endpoint, and `OPTIONS /` lists `/query`. |

The storage provider decides whether a query runs:

| Provider | Outcome |
| --- | --- |
| `SqlServer` | `SqlServerAqlExecutor` compiles the query to SQL and runs it. |
| `InMemory` | Executes no query. Only after the query parses and, if `ehr_id` is given, passes the `ehr_id` checks below is the answer 501 `This server's storage does not execute AQL queries.` Before that, a query that does not parse is still 400, an `ehr_id` given for a query it does not apply to is 400, and an unknown `ehr_id` is 404. |

### Requests

| Endpoint | Request |
| --- | --- |
| `GET /query/aql?q=...[&offset=][&fetch=][&ehr_id=][&{name}={value}...]` | `q` is required and not empty. `offset` and `fetch` are non-negative 32-bit integers of at most ten ASCII digits. Every other key is a query parameter whose value is the string given, so a GET parameter compared with a number or Boolean matches no rows. Each key at most once. Keys are matched case-insensitively for that rule and for the reserved names `q`, `offset`, `fetch` and `ehr_id`, so `x` and `X` together are a duplicate. Binding is case-sensitive: a key binds only the AQL parameter of exactly that name, so `?Name=` does not bind `$name`. |
| `POST /query/aql` (`application/json`) | `{"q": "...", "offset": n, "fetch": n, "query_parameters": {"name": value, ...}}`, the spec's `AdhocQueryExecute`. Only these attributes, each at most once; `null` is absent. Parameter values are strings, numbers, Booleans or `null`; parameter names compare, and bind, case-sensitively. Prefer POST for long queries and typed parameters. |

- **`ehr_id`.** Both endpoints take an EHR id as the `ehr_id` query parameter or the `openehr-ehr-id` header, at most
  once between them, as a canonical hyphenated UUID. It applies only to a query whose FROM starts with an `EHR` that
  names no EHR id of its own, and scopes it to that EHR (otherwise 400). An EHR the tenant does not have is 404. It is
  not a body attribute of `POST`.
- **Paging.** The query's own `LIMIT` and `OFFSET` select a window of rows; the REST `offset` and `fetch` slice that
  window. A result is never truncated: a result over the executor's row or byte cap is refused with 400.
- **Order of checks.** The request (query string, or body size then body), then `ehr_id`; nothing reaches the
  Application before both pass.

### Responses

Every answer of both endpoints, success or error, carries `Cache-Control: no-store`. Error bodies never quote the query,
a parameter name or a value; a 400's reason is an item in `errors`, under the message `The request is not valid.`

| Status | When |
| --- | --- |
| 200 | The RESULT_SET (below). |
| 400 | The request is malformed or over a bound; its `fetch` or the query's `LIMIT` is above the [configured maximum](/ignixa-openehr/server/configuration/#application-guardrails-and-template-reupload); the query does not parse (`The AQL query is not valid (line L, column C).`); `ehr_id` is given for a query it does not apply to; or the executor refuses the query or result (see below). |
| 404 | The `ehr_id` EHR does not exist in the tenant. |
| 406 | `Accept` excludes JSON. |
| 413 | The `POST` body is over `OpenEhr:Api:MaxJsonBodyBytes`. |
| 415 | The `POST` body is not `application/json`. |
| 408 | The query ran past `CommandTimeout`: `The server stopped the AQL query at its time limit; narrow the query, or retry later.` There is no `Retry-After`. |
| 501 | The store executes no AQL (`InMemory`). |
| 503 | The executor did not admit the query in time: `The server cannot run the query now; retry later.`, with `Retry-After: 1`. |

A `200` is `application/json; charset=utf-8`:

```json
{"meta":{"_type":"RESULT_SET","_created":"2026-12-11T01:02:03.004Z","_generator":"Ignixa openEHR",
  "fetch":2,"offset":1,"resultsize":2,"_href":"/openehr/v1/query/aql?q=...&offset=1&fetch=2","_schema_version":"1.1.0"},
 "q":"SELECT e/ehr_id/value AS id FROM EHR e","columns":[{"name":"id","path":"/ehr_id/value"}],"rows":[["a"],["b"]]}
```

- `fetch` appears when the request supplied it or the server applied `DefaultFetch`. `offset` appears only when the
  request supplied it. `resultsize` is the number of rows returned.
- `_href` is written for `GET` only: the request's path and query string under the base route it used. Like `q`, it
  echoes the request to the caller who sent it.
- `_schema_version` is `1.1.0`. `_executed_aql` and `name` are not written.
- Cells are JSON null, strings (temporal values included), Booleans, exact numbers or JSON values.
- `columns[].path` is omitted for an aggregate column.

### Whole objects in SQL Server AQL

`SELECT` can return a whole COMPOSITION, contained LOCATABLE, EHR_STATUS or FOLDER. It also supports single
object-valued paths within EHR_STATUS and FOLDER, and the whole EHR attributes `e/ehr_id`, `e/system_id`
and `e/ehr_status`. `e/ehr_status` returns the current status document, not a reference. The
current EHR_STATUS decides whether the EHR is queryable even when selecting historical versions.

`CONTAINS` accepts abstract classes such as `ENTRY`, `CARE_ENTRY`, `EVENT` and `CONTENT_ITEM`, matching their
concrete stored descendants. `LOCATABLE` directly under `EHR` or `VERSION` is not supported. Whole documents and
contained objects use the selected version's stored canonical JSON, including the concrete `_type`. That JSON
need not use the spelling in the original request. See [Whole objects](/ignixa-openehr/reference/sqlserver/#whole-objects).

`COUNT(c)` counts bound compositions. A query can select an object and order by a scalar path such as `c/name/value`.
SQL Server does not select a whole EHR, VERSION, VERSIONED_OBJECT or repeated attribute. On a whole-object
operand it refuses `SELECT DISTINCT`, `ORDER BY`, comparisons, `MIN`, `MAX`, `SUM`, `AVG` and scalar functions.
`COUNT(DISTINCT ...)` is supported for a COMPOSITION or contained LOCATABLE, but not for objects read from a
document, such as EHR_STATUS and FOLDER. In `WHERE`, `=`, `!=`, `LIKE` and `MATCHES` on a whole LOCATABLE now
return 400. Previously, these silently matched no rows, or every candidate row when negated with `NOT`.

Structured values under composition nodes, such as `c/context` or a DV_QUANTITY, can also be selected as JSON.
Where supported, `DISTINCT` and `COUNT(DISTINCT ...)` identify duplicate structured values by identical stored
JSON text. Neither form of `DISTINCT` is supported on whole data values in FOLDER or EHR_STATUS documents.
`ORDER BY` uses chronological order for statically typed whole DV_DATE_TIME values in compositions and
folders, for VERSION's `v/commit_audit/time_committed`, and for EHR's `e/time_created`. Composition paths
and those VERSION and EHR paths also support this order with `DISTINCT`. For VERSIONED_OBJECT creation
time, use `time_created/value`. EHR_STATUS's `feeder_audit/originating_system_audit/time` cannot be
ordered, and its `/value` is not supported. Other structured operands are refused. For a mixed or open
composition path, the sort (including with `DISTINCT`) refuses if any matched row holds an object or array,
even outside the requested page. Mixed FOLDER and EHR_STATUS document paths are refused at compile time
for ordering. Comparisons, `LIKE`, `MATCHES`, scalar functions and `MIN`, `MAX`, `SUM` and `AVG` refuse paths
known to hold structured values. Use supported scalar paths such as `c/context/start_time/value` or a
composition quantity's `/magnitude`.

### Dates, times and durations in AQL

A string compared with a DV_DATE_TIME is compared as an instant, not as text, whether it is a literal, a `GET` or
`POST` parameter, a parameter of a stored query or a `MATCHES` item. `2026-01-01T12:00:00+02:00` therefore equals a stored
`2026-01-01T10:00:00Z`. Give a date, a time with seconds and an offset; compact forms, a comma fraction and short offsets
such as `+02` are accepted. In a `GET` query string, encode `+` as `%2B`.

A DV_DATE, DV_TIME or DV_DURATION is compared by value too:

- **Dates:** `2026-01-01` equals `20260101`, and `2026-01` equals `202601`. Against a more precise date, a partial date
  compares only when that date lies outside its month or year: `2026-01` neither equals nor precedes `2026-01-01`, but is
  after `2025-12-31`.
- **Times:** two times with offsets compare as instants of the same day, so `12:00:00+02:00` equals `10:00:00Z`. A time with
  an offset does not match one without.
- **Durations:** compared by their seconds, with the averages openEHR defines: 365.24 days a year and 30.42 days a month.
  `PT60M` equals `PT1H`, but `P12M` (365.04 days) is shorter than `P1Y`. Use one unit, such as months, where that matters.

On a path that can hold several types, such as `value/value` of an ELEMENT, each row is compared by its own type, and a
DV_TEXT by its characters. A string that names no value of the row's type does not match it, whatever the operator, and
`NOT` around such a comparison is true. Only on a path that can hold nothing but one of these types is such a string
refused with 400: for a DV_DATE_TIME, that includes one with no offset or no seconds, an impossible date, and a nonzero
digit past the seventh fractional one.

A string can name values of two types: `2026` is a year and the time 20:26, and `2026-01` is a month and the time 20:26 at
offset `-01`. On a path that holds both, it matches rows of both types. A time with a nonzero digit past the seventh
fractional one names no value.

`NOW()` and `CURRENT_DATE_TIME()` are instants, so they match only a DV_DATE_TIME. `CURRENT_DATE()` and
`CURRENT_TIME()` are the strings `YYYY-MM-DD` and `hh:mm:ss` of the server's local date and time. They compare as any such
string does: with a DV_DATE or a DV_TIME by value, and with a DV_TEXT by characters. `CURRENT_TIME()` has no offset, so of
the DV_TIME values it matches only those without one.

The stored value matters too. A stored DV_DATE_TIME without an offset or without seconds matches no date-time, whatever
the operator: the comparison leaves its row out without an error, and `NOT` around the comparison returns the row. A
stored DV_DATE_TIME or DV_TIME with a comma fraction, in compact form or with an offset without a colon (`+02`,
`+0200`) refuses the whole query with 400 when a comparison reads it, because the server does not yet compare those stored
spellings exactly. So does a DV_TIME or DV_DURATION longer than 1,000 characters. One in an EHR that is not queryable never
affects the query. One in a version that has since been replaced or deleted does so only when the query reads earlier
versions, as `VERSION v[ALL_VERSIONS]` does: then it is refused too.

Previously, a string parameter was compared with these values as text, which returned wrong rows when spellings, offsets
or precisions differed (`P10D` came before `P9D`). A date-time literal never matched a DV_TEXT, and date-only and
time-only literals, `CURRENT_DATE()` and `CURRENT_TIME()` were refused in a comparison with a path. Clients that
relied on any of this now get other rows, or a 400 for the stored spellings above.

### AQL limits

The Api bounds each request before it reaches the Application. Over a bound is 400 naming the field and the bound.

| `OpenEhr:Api:Aql:` setting | Default | Range | Bounds |
| --- | --- | --- | --- |
| `MaxQueryLength` | 16384 | 1 to 1,048,576 | Characters of `q`. |
| `MaxQueryParameters` | 64 | 0 to 1,024 | Query parameters one request binds. A `GET` query string may have at most this many keys plus four (`q`, `offset`, `fetch`, `ehr_id`). |
| `MaxQueryParameterValueLength` | 4096 | 1 to 1,048,576 | Characters of one decoded string parameter value, and of the raw JSON text of one `POST` number value. |

A `GET` query string is parsed by ASP.NET Core before these checks, so what bounds it first is Kestrel's request-line
limit (`Kestrel:Limits:MaxRequestLineSize`, 8 KiB by default). A `POST` body is bounded by `OpenEhr:Api:MaxJsonBodyBytes`.

`SqlServerAqlExecutor` then enforces its own limits, set under `OpenEhr:Storage:SqlServer:Aql`. Each server instance
enforces them independently; they are not cluster-wide.

| `OpenEhr:Storage:SqlServer:Aql:` setting | Default | Limit |
| --- | --- | --- |
| `MaxConcurrentQueries` | 16 | Concurrent queries across all tenants. |
| `MaxConcurrentQueriesPerTenant` | 4 | Concurrent queries of one tenant. |
| `AdmissionWaitTimeout` | `00:00:00.250` | How long a query waits for admission before it is answered 503. |
| `MaxContainmentNodes` | 48 | FROM nodes, Boolean groups included. |
| `MaxJoinUnits` | 128 | Estimated containment and path joins. |
| `MaxProjectedPaths` | 32 | SELECT columns plus ORDER BY paths. |
| `MaxPredicateTerms` | 64 | Predicate terms, Boolean nodes and `MATCHES` values included. |
| `MaxRows` | 1000 | Rows one execution returns. |
| `MaxResultBytes` | 8388608 | Bytes of returned values one execution reads. A whole object counts as the UTF-8 byte length of its JSON text plus 64 bytes. Other JSON objects and arrays, including structured values under composition nodes, count as 16 bytes per character of JSON text. This is a materialization budget, not the size of the HTTP response. |
| `CommandTimeout` | `00:00:30` | SQL command timeout, rounded up to whole seconds. The admission wait, compilation and opening the connection come before the command, so it is not an end-to-end deadline. |

The executor refuses an over-limit result rather than truncating it. The 400 `errors` item for a result above
`MaxRows` or `MaxResultBytes` is `The result of the AQL query is above this server's row or size limit; select fewer or smaller values, or page with a smaller LIMIT or fetch.`
For an unsupported query it is one fixed sentence per kind of construct, such as `The AQL query uses a path or variable that this server does not support.`
A shape budget refusal is `The AQL query is too complex for this server: it uses too many values, paths, containments or nested function calls.`
The [Application reference](/ignixa-openehr/reference/application/) lists every sentence.
The SQL Server executor also exposes `unsupportedFeature` for a feature it does not support at all, such as
`PathComparison`, and for a refused operation on a whole object or structured value, including `ORDER BY` when a mixed
composition path yields a structured value. It omits the field for result limits and other refusals that do not name a
public feature. The field names the feature, not any part of the query. A query the command timeout stops is answered 408.

### SQL workload isolation

The executor's limits bound what one query asks for, not what SQL Server spends on it. When tenants that do not trust
each other share one SQL Server, also put the server's login in a Resource Governor workload group (CPU, memory grant,
`MAX_DOP`, `GROUP_MAX_REQUESTS`), and keep the executor's limits:

- `CommandTimeout` stops a running SQL command, but it is a command timeout, not an end-to-end deadline (see the
  table above). `REQUEST_MAX_CPU_TIME_SEC` only raises an event unless trace flag 2422 is on.
- The store's reads and writes use the same login, so the group caps them too. As guidance, size `GROUP_MAX_REQUESTS`
  above (server instances × `MaxConcurrentQueries`) plus the expected concurrent store requests. The executor then
  refuses excess queries itself, answering 503 when a query is not admitted within `AdmissionWaitTimeout`, before SQL
  Server queues them, which leaves room in the group for store requests. This sizing reduces contention; it does not
  guarantee that commits never wait.
- Resource Governor is not in every SQL Server edition, and Azure SQL Database has no Resource Governor configuration;
  use elastic pool or service tier limits there.

The [Api reference](/ignixa-openehr/reference/api/#sql-workload-isolation) has an example workload group and classifier.

### Known limitations

- A `200` is serialized whole into buffers before it is sent, and those buffers are held until the client has read
  the response. The admission limits cover running the query only, so many slow readers can each hold a multiple of
  `MaxResultBytes`. Keep `MaxResultBytes` modest and bound connections at the server or a reverse proxy.
- The query `200` carries no `ETag`: results are not cached or addressable.
- Stored query definitions are available under `/definition/query`. Stored execution routes under `/query` are mapped
  when AQL is enabled. SQL Server with schema `0006` or later supports both stored definitions and AQL execution; `InMemory`
  supports definitions but does not execute AQL.

## Content negotiation

Every endpoint in an openEHR route group runs `OpenEhrContentNegotiationFilter`, which checks the media types the
endpoint declares (`OpenEhrMediaTypesMetadata`). An endpoint without a declaration consumes and produces
`application/json`. Endpoints declare other types with `WithOpenEhrMediaTypes(consumes, produces)`; each must be a
concrete `type/subtype` without wildcards or parameters, or mapping the endpoint throws.

| Check | Rule | Failure |
| --- | --- | --- |
| `Accept` | When negotiating a representation, a request without `Accept` is acceptable. Otherwise some produced type must be accepted with `q` greater than 0. COMPOSITION POST and PUT negotiate a representation only with `Prefer: return=representation`; `return=minimal` does not check `Accept`, and `return=identifier` checks that JSON is acceptable. For each produced type, the most specific matching range (`type/subtype`, then `type/*`, then `*/*`) decides its quality, as RFC 9110 section 12.5.1 describes. | 406 |
| `Content-Type` | When the request can carry a body, its content type must be one the endpoint consumes. | 415 |

Media type parameters (such as `charset`) are ignored, and type names compare case-insensitively. The 406 and 415
responses use the [openEHR error body](/ignixa-openehr/server/errors/) and name the supported types:

```json
{ "message": "The requested media type is not supported; this resource produces application/json.", "code": 406, "errors": [] }
```

## Deviations from the specification

The server departs from ITS-REST 1.1.0 in these ways; the [Api reference](/ignixa-openehr/reference/api/#deviations-from-the-specification)
gives the reasons.

| Area | Deviation |
| --- | --- |
| Representations | Canonical COMPOSITION writes cannot directly return FLAT or STRUCTURED; use a subsequent GET. CONTRIBUTION responses have no simplified form. See [Simplified formats](#simplified-formats). |
| Template list | The optional `template_id`, `concept`, `version`, `offset` and `fetch` parameters are ignored, and every stored template is returned, not only the latest version of each. |
| EHR resource | `ehr_access` is omitted: the server has no EHR_ACCESS. |
| EHR resource `ehr_status` | Opt-in `Api:Compatibility:EmbedEhrStatusInEhr`: off by default; it embeds the current EHR_STATUS where the spec has an OBJECT_REF, for the openEHR CNF conformance (Robot) suite. Spec clients leave it off. |
| `openehr-audit-details` | `committer.external_ref.id` must be a `HIER_OBJECT_ID`; any other `OBJECT_ID` subtype is 400. |
| Malformed identifiers | A malformed `ehr_id` returns 404 on the versioned EHR_STATUS and versioned COMPOSITION GETs; on other routes it returns 400. A malformed `versioned_object_uid` returns 404 on the versioned COMPOSITION GETs, as an unknown one does, and 400 on COMPOSITION `PUT`. A malformed version uid or `contribution_uid` returns 400. |
| Tags | RM reads and writes ignore `openehr-item-tag` and `openehr-version-item-tag`; use the standalone `/tags` routes instead. |
| Contributions | `signature` and non-empty `attestations` are 400. Only on a version whose `_type` is `ORIGINAL_VERSION`, its `uid` and `contribution` are accepted: they must be a well-formed `OBJECT_VERSION_ID` and `OBJECT_REF` (else 400), and are then ignored, since the server assigns both and never stores or echoes the client's values. Elsewhere they are 400, as unknown attributes. The ORIGINAL_VERSION-only `other_input_version_uids` is 400. A version without `change_type` is 400; other missing required audit fields take the defaults. |
| EHR_STATUS update | A new status whose `subject` another EHR of the tenant already has is 409 (`The EHR_STATUS subject already has an EHR.`, no `ETag`, nothing committed), although the spec's `ehr_status_update` lists only 200, 204, 400, 404 and 412. |
| Deleted versions | A deleted ORIGINAL_VERSION omits `data`, which the spec's schema lists as required. |
| AQL | `ehr_id` is not a `POST` body attribute (use the query parameter or the `openehr-ehr-id` header). `GET` parameter values are strings, and `q`, `offset`, `fetch` and `ehr_id` cannot be parameter names. `GET` keys are checked for duplicates and reserved names case-insensitively, but a key binds only the AQL parameter whose name matches it exactly, case included. The query `200` has no `ETag`. |
