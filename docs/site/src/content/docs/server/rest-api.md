---
title: REST API
description: The openEHR REST API 1.1.0 surface of the server (implemented and planned), its headers, versioning rules and content negotiation.
---

The v0.1 target is the [openEHR REST API](https://specifications.openehr.org/releases/ITS-REST/latest) (ITS-REST)
1.1.0, CORE profile. Today the server implements one endpoint of it, `OPTIONS /`, together with content negotiation; the
rest of the CORE endpoint set below is planned. Every route lives under a base route:

| Base route | When |
| --- | --- |
| `/tenant/{tenantId}/openehr/v1` | Always. |
| `/openehr/v1` | Only in `SingleTenant` mode; it addresses the single tenant. |

Both base routes serve the same endpoints. See [Tenancy](/ignixa-openehr/server/tenancy/).

## v0.1 endpoints

This is the v0.1 CORE endpoint set from ADR 2612, decision 5. Paths are relative to the base route.

| Resource | Method and path | Status |
| --- | --- | --- |
| System | `OPTIONS /` | Implemented |
| Template (ADL 1.4) | `POST /definition/template/adl1.4` | Planned |
| Template (ADL 1.4) | `GET /definition/template/adl1.4` (list) | Planned |
| Template (ADL 1.4) | `GET /definition/template/adl1.4/{template_id}` (OPT XML) | Planned |
| EHR | `POST /ehr` | Planned |
| EHR | `PUT /ehr/{ehr_id}` | Planned |
| EHR | `GET /ehr/{ehr_id}` | Planned |
| EHR | `GET /ehr?subject_id={id}&subject_namespace={namespace}` | Planned |
| EHR_STATUS | `GET /ehr/{ehr_id}/ehr_status` (latest, or `version_at_time`) | Planned |
| EHR_STATUS | `GET /ehr/{ehr_id}/ehr_status/{version_uid}` | Planned |
| EHR_STATUS | `PUT /ehr/{ehr_id}/ehr_status` | Planned |
| EHR_STATUS | `GET /ehr/{ehr_id}/versioned_ehr_status` and its `revision_history` and versions | Planned |
| COMPOSITION | `POST /ehr/{ehr_id}/composition` | Planned |
| COMPOSITION | `GET /ehr/{ehr_id}/composition/{uid_based_id}` (latest, by version, or `version_at_time`) | Planned |
| COMPOSITION | `PUT /ehr/{ehr_id}/composition/{versioned_object_uid}` | Planned |
| COMPOSITION | `DELETE /ehr/{ehr_id}/composition/{preceding_version_uid}` | Planned |
| COMPOSITION | `GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}` and its `revision_history` and versions | Planned |
| CONTRIBUTION | `POST /ehr/{ehr_id}/contribution` | Planned |
| CONTRIBUTION | `GET /ehr/{ehr_id}/contribution/{contribution_uid}` | Planned |
| Query | `GET /query/aql` and `POST /query/aql` (ad-hoc AQL) | Planned |

Deferred beyond v0.1: canonical XML, FLAT and STRUCTURED formats, web templates, DIRECTORY, tags, stored queries, openEHR
REST admin endpoints and the demographic API. The FHIR integration's own admin endpoints (mapping reload, sync failures)
are planned separately; see [Operations](/ignixa-openehr/fhir-integration/operations/).

The [`Ignixa.OpenEhr.Client`](/ignixa-openehr/core-sdk/client/) library already implements the client side of these
endpoints.

## `OPTIONS /` (system information)

`OPTIONS /` is anonymous (the spec declares `security: []`) and tenant-agnostic: the host never resolves its tenant, so
the outcome is the same for every route-valid tenant id, whether or not the tenant exists, and an unauthenticated caller
cannot learn which tenants exist. A successful response carries the document below and sets `Allow: OPTIONS`. Content
negotiation runs before the handler, so an unacceptable `Accept` (406), or a request body with an unsupported content
type (415), is answered instead, equally for every tenant id.

```json
{
  "solution": "Ignixa openEHR",
  "solution_version": "0.1.0",
  "vendor": "Ignixa",
  "restapi_specs_version": "1.1.0",
  "conformance_profile": "CORE",
  "endpoints": []
}
```

`solution_version` is the Api assembly's informational version without build metadata. `conformance_profile` names the
profile the server targets; it is not a test result (see [Conformance](/ignixa-openehr/conformance/)). `endpoints` lists
only the endpoint groups that are implemented; a path is never advertised before it exists, so the list is empty today.

## Headers

:::note[Planned]
These headers belong to the endpoints above, which are not implemented yet. This is the design from ADR 2612,
decision 5, following the openEHR REST specification.
:::

| Header | Direction | Use |
| --- | --- | --- |
| `Prefer` | Request | `return=minimal`, `return=representation` or `return=identifier`. |
| `ETag` | Response | Weak, carrying the version uid. |
| `If-Match` | Request | The preceding version uid, for optimistic concurrency. |
| `Location` | Response | On 201 only. |
| `Last-Modified` | Response | |
| `openehr-version` | Both | Version attributes of a commit. The legacy name is also accepted. |
| `openehr-audit-details` | Both | Audit details of a commit. The legacy name is also accepted. |

## Versioning and CONTRIBUTIONs

:::note[Planned]
This is the design from ADR 2612, decision 5. No versioned resource is stored yet.
:::

- **Every write is a CONTRIBUTION.** A direct `POST`, `PUT` or `DELETE` on a versioned resource creates a one-version
  contribution. The default `change_type` is 249 for `POST`, 251 for `PUT` and 523 for `DELETE`, and the default
  lifecycle state is 532.
- **Version uids** are `OBJECT_VERSION_ID` values of the form `uuid::system_id::N` (trunk only). `system_id` is
  configured per tenant. `COMPOSITION.uid` copies the version uid.
- **Concurrency** is optimistic. `If-Match` must name the latest version uid; a mismatch returns 412, and the `ETag`
  carries the latest version.
- **Formats.** RM payloads (EHR, EHR_STATUS, COMPOSITION, CONTRIBUTION) use canonical JSON only in v0.1. An AQL
  result set is a JSON envelope (`meta`, `name`, `q`, `columns`, `rows`) whose cells can be primitives, null or
  canonical RM objects. Template provisioning exchanges the OPT as XML.

## Content negotiation

Every endpoint in an openEHR route group runs `OpenEhrContentNegotiationFilter`, which checks the media types the
endpoint declares (`OpenEhrMediaTypesMetadata`). An endpoint without a declaration consumes and produces
`application/json`. Endpoints declare other types with `WithOpenEhrMediaTypes(consumes, produces)`; each must be a
concrete `type/subtype` without wildcards or parameters, or mapping the endpoint throws.

| Check | Rule | Failure |
| --- | --- | --- |
| `Accept` | A request without `Accept` is acceptable. Otherwise some produced type must be accepted with `q` greater than 0. For each produced type, the most specific matching range (`type/subtype`, then `type/*`, then `*/*`) decides its quality, as RFC 9110 section 12.5.1 describes. | 406 |
| `Content-Type` | When the request can carry a body, its content type must be one the endpoint consumes. | 415 |

Media type parameters (such as `charset`) are ignored, and type names compare case-insensitively. The 406 and 415
responses use the [openEHR error body](/ignixa-openehr/server/errors/) and name the supported types:

```json
{ "message": "The requested media type is not supported; this resource produces application/json.", "code": 406, "errors": [] }
```
