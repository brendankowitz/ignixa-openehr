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
| Query | `GET /query/aql` and `POST /query/aql` (ad-hoc AQL) | Implemented; off by default (see [AQL queries](#aql-queries)) |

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
| `true` | Both endpoints are mapped under both base routes, tenant-scoped like every other endpoint, and `OPTIONS /` lists `/query`. |

The storage provider decides whether a query runs:

| Provider | Outcome |
| --- | --- |
| `SqlServer` | `SqlServerAqlExecutor` compiles the query to SQL and runs it. |
| `InMemory` | Every query that parses, and whose `ehr_id` (if given) exists, is 501 `This server's storage does not execute AQL queries.` A query that does not parse is still 400, and an unknown `ehr_id` 404. |

### Requests

| Endpoint | Request |
| --- | --- |
| `GET /query/aql?q=...[&offset=][&fetch=][&ehr_id=][&{name}={value}...]` | `q` is required and not empty. `offset` and `fetch` are non-negative 32-bit integers of at most ten ASCII digits. Every other key is a query parameter whose value is the string given, so a GET parameter compared with a number or Boolean matches no rows. Each key at most once; keys compare case-insensitively. |
| `POST /query/aql` (`application/json`) | `{"q": "...", "offset": n, "fetch": n, "query_parameters": {"name": value, ...}}`, the spec's `AdhocQueryExecute`. Only these attributes, each at most once; `null` is absent. Parameter values are strings, numbers, Booleans or `null`. Prefer POST for long queries and typed parameters. |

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
| 400 | The request is malformed or over a bound; the query does not parse (`The AQL query is not valid (line L, column C).`); `ehr_id` is given for a query it does not apply to; or the store cannot execute the query or its result is over a cap (`The AQL query uses a construct, value or result size this server cannot execute.`). |
| 404 | The `ehr_id` EHR does not exist in the tenant. |
| 406 | `Accept` excludes JSON. |
| 413 | The `POST` body is over `OpenEhr:Api:MaxJsonBodyBytes`. |
| 415 | The `POST` body is not `application/json`. |
| 501 | The store executes no AQL (`InMemory`). |
| 503 | The executor did not admit the query in time: `The server cannot run the query now; retry later.`, with `Retry-After: 1`. |

A `200` is `application/json; charset=utf-8`:

```json
{"meta":{"_type":"RESULT_SET","_created":"2026-12-11T01:02:03.004Z","_generator":"Ignixa openEHR",
  "fetch":2,"offset":1,"resultsize":2,"_href":"/openehr/v1/query/aql?q=...&offset=1&fetch=2","_schema_version":"1.1.0"},
 "q":"SELECT e/ehr_id/value AS id FROM EHR e","columns":[{"name":"id","path":"/ehr_id/value"}],"rows":[["a"],["b"]]}
```

- `fetch` and `offset` appear only when the request gave them; `resultsize` is the number of rows returned.
- `_href` is written for `GET` only: the request's path and query string under the base route it used. Like `q`, it
  echoes the request to the caller who sent it.
- `_schema_version` is `1.1.0`. `_executed_aql` and `name` are not written.
- Cells are JSON null, strings (temporal values included), Booleans, exact numbers or JSON values.
- `columns[].path` is omitted for an aggregate column.

### AQL limits

The Api bounds each request before it reaches the Application. Over a bound is 400 naming the field and the bound.

| `OpenEhr:Api:Aql:` setting | Default | Range | Bounds |
| --- | --- | --- | --- |
| `MaxQueryLength` | 16384 | 1 to 1,048,576 | Characters of `q`. |
| `MaxQueryParameters` | 64 | 0 to 1,024 | Query parameters one request binds. A `GET` query string may have at most this many keys plus four (`q`, `offset`, `fetch`, `ehr_id`). |
| `MaxQueryParameterValueLength` | 4096 | 1 to 1,048,576 | Characters of one string parameter value. |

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
| `MaxResultBytes` | 8388608 | Bytes of returned values one execution reads. |
| `CommandTimeout` | `00:00:30` | SQL command timeout, rounded up to whole seconds. |

A shape budget or a result cap that is exceeded answers 400 (the query is not executable); a query the command timeout
stops is answered with the generic 500, not the spec's 408.

### SQL workload isolation

The executor's limits bound what one query asks for, not what SQL Server spends on it. When tenants that do not trust
each other share one SQL Server, also put the server's login in a Resource Governor workload group (CPU, memory grant,
`MAX_DOP`, `GROUP_MAX_REQUESTS`), and keep the executor's limits:

- `CommandTimeout` is the hard per-query stop. `REQUEST_MAX_CPU_TIME_SEC` only raises an event unless trace flag 2422 is
  on.
- The store's reads and writes use the same login, so the group caps them too. Size `GROUP_MAX_REQUESTS` above
  (server instances × `MaxConcurrentQueries`) plus the expected concurrent store requests, so that the executor's
  admission (503 at once) refuses excess queries before SQL Server queues them, and commits are not starved.
- Resource Governor is not in every SQL Server edition, and Azure SQL Database has no Resource Governor configuration;
  use elastic pool or service tier limits there.

The [Api reference](/ignixa-openehr/reference/api/#sql-workload-isolation) has an example workload group and classifier.

### Known limitations

- A `200` is serialized whole into buffers before it is sent, and those buffers are held until the client has read
  the response. The admission limits cover running the query only, so many slow readers can each hold a multiple of
  `MaxResultBytes`. Keep `MaxResultBytes` modest and bound connections at the server or a reverse proxy.
- The query `200` carries no `ETag`: results are not cached or addressable.
- Stored queries are not supported; only ad-hoc queries run.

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
