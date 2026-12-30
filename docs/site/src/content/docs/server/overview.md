---
title: Server overview
description: How the Ignixa openEHR server is composed, what it implements, and how to choose its storage provider.
---

The Ignixa openEHR server is an openEHR Clinical Data Repository. It stores openEHR data natively in SQL Server, serves
the openEHR REST API 1.1.0 (CORE profile), and converts between FHIR R4 resources and openEHR compositions with FHIR
Connect mappings. The design is [ADR 2612](/ignixa-openehr/adr/adr-2612-ignixa-openehr-architecture/).

:::caution[v0.1 in development]
Implemented: the [openEHR REST endpoints](/ignixa-openehr/server/rest-api/), RM and template validation on every
composition create and update, two storage providers, SQL Server and
in-memory, the FHIR Connect operations (`$toopenehr`, `$commit`, `$tofhir`) with a per-tenant bootstrap and reload, and
the hosted sync job from a tenant's FHIR source into openEHR, with its failed-receipts listing.
A docker compose reference deployment, with an Ignixa FHIR server that tenant 1 syncs from, is in `deploy/`; see
[Getting Started](/ignixa-openehr/getting-started/).
Planned: per-tenant databases. The openEHR conformance (CNF)
CORE suites run against the server; the latest report is on the [Conformance](/ignixa-openehr/conformance/) page.
:::

## Architecture

The server mirrors Ignixa's clean architecture: `Api -> Application -> Domain <- DataLayer`.

| Project | Role | Status |
| --- | --- | --- |
| `Ignixa.OpenEhr.Web` | The host: Kestrel, Autofac, OpenTelemetry, health checks, storage selection, log redaction, and the FHIR sync job's scheduler (`FhirSyncHostedService`). | Implemented |
| `Ignixa.OpenEhr.Api` | Minimal API endpoints, routing, tenancy, authentication, errors, headers, content negotiation. | Implemented |
| `Ignixa.OpenEhr.Application` | Medino CQRS handlers: template provisioning and the template catalog, EHR, EHR_STATUS, compositions, contributions, AQL execution; the FHIR Connect operations and their bootstrap; one FHIR sync run per `RunFhirSyncCommand`. | Implemented |
| `Ignixa.OpenEhr.Domain` | EHR, versioned object, version and contribution records; storage ports, including `IAqlExecutor`. | Implemented |
| `Ignixa.OpenEhr.DataLayer.InMemory` | Non-durable store for development and tests. Executes no AQL. | Implemented |
| `Ignixa.OpenEhr.DataLayer.SqlServer` | Schema migrations, the store, the node index and the AQL-to-SQL compiler and executor. | Implemented |

Endpoints contain no business logic: they read the request, call one Medino request with the resolved tenant, and map
its result or `OpenEhrProblem` to the response. Each project's detail is on its reference page:
[Api](/ignixa-openehr/reference/api/), [Application](/ignixa-openehr/reference/application/) and
[SQL Server](/ignixa-openehr/reference/sqlserver/).

## Storage providers

`OpenEhr:Storage:Provider` selects the data layer, in one place (`OpenEhrServerModule`). The value compares
case-insensitively; anything else fails startup.

| Provider | Store | AQL | Use |
| --- | --- | --- | --- |
| `InMemory` (default) | `InMemoryOpenEhrStore`: not durable; everything is lost when the process stops. The host logs a warning at startup. | Executes none: a query that parses and passes the `ehr_id` checks is 501. | Development and tests. |
| `SqlServer` | Durable `SqlServerOpenEhrStore`. | `SqlServerAqlExecutor`. | Durable deployments; see [SQL Server operations](/ignixa-openehr/server/sql-server-operations/). |

| Capability | `InMemory` | `SqlServer` (schema `0008`) |
| --- | --- | --- |
| Stored query definitions | Yes | Yes |
| AQL execution (ad hoc and stored; opt-in) | No | Yes, for [supported queries](/ignixa-openehr/core-sdk/aql/#execution) |
| Item tags | Yes | Yes |
| Template lifecycle (replace or delete if unreferenced and unprotected) | Yes | Yes |
| [Web Template and template example reads](/ignixa-openehr/server/rest-api/#templates) | Yes | Yes |
| [FLAT and STRUCTURED composition reads and writes, and contribution input](/ignixa-openehr/server/rest-api/#simplified-formats) | Yes | Yes |
| DIRECTORY | Yes | Yes |
| [Physical delete](/ignixa-openehr/server/rest-api/#physical-delete-tenant-admin) | Yes, with [purge keys](/ignixa-openehr/server/configuration/#purge-keys); tombstones are lost on restart | Yes, from [schema `0008`](/ignixa-openehr/server/sql-server-operations/#upgrade-to-schema-0008), with purge keys; tombstones survive restart |

With `SqlServer`:

- **Connection string.** `OpenEhr:Storage:SqlServer:ConnectionString` is required and is a secret: supply it from a
  secret store or the environment variable `OpenEhr__Storage__SqlServer__ConnectionString`, never a committed file. It
  is never logged. Prefer Managed Identity over a password.
- **Database.** The database must exist, at compatibility level 130 or higher; the server never creates one. Every
  tenant uses this one database, and the store binds the tenant into every statement.
- **Schema.** The schema is the embedded, ordered migrations of the data layer (`SchemaDeployer`). With
  `OpenEhr:Storage:SqlServer:ApplySchemaOnStartup` `true`, the host applies pending migrations before it serves
  requests. With `false` (the default) it never changes the schema: deploy it out of band, for example from a release
  step that calls `SchemaDeployer.DeployAsync` with a principal allowed DDL. The runtime principal needs `SELECT` on
  `dbo.SchemaVersion` so the startup probe can confirm that the required migration is recorded.
- **AQL.** The executor's limits are under `OpenEhr:Storage:SqlServer:Aql`; see
  [AQL limits](/ignixa-openehr/server/rest-api/#aql-limits).

Every setting is listed on the [Configuration](/ignixa-openehr/server/configuration/) page.

## Host composition

`Program.cs` in `Ignixa.OpenEhr.Web` wires the host:

- **Kestrel.** The `Server` header is off. The whole `Kestrel:Limits` section is bound; `appsettings.json` sets
  `MaxRequestBodySize` to 30,000,000 bytes.
- **Container.** Autofac is the service provider. `OpenEhrApiModule` and `AddOpenEhrApi` register the Api;
  `OpenEhrServerModule` and `AddOpenEhrServer` register the Application layer and the selected data layer.
- **Configuration.** The `OpenEhr` sections are bound and validated at host start; an invalid value fails startup. See
  [Configuration](/ignixa-openehr/server/configuration/).
- **Logging.** The logger factory redacts request data before any provider sees it; see
  [Logging and redaction](#logging-and-redaction).
- **Telemetry.** OpenTelemetry tracing and metrics for ASP.NET Core and `HttpClient`, with the service name
  `Ignixa.OpenEhr`. The OTLP exporter is enabled only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
- **FHIR Connect bootstrap.** Before the host serves requests, it bootstraps each tenant of
  `OpenEhr:FhirIntegration:Tenants` from its bootstrap folder, after the schema deployment when that is on; a failure
  fails startup. See [Startup failures](/ignixa-openehr/fhir-integration/operations/#startup-failures).
- **FHIR sync job.** Once the host has started, `FhirSyncHostedService` runs one loop for each enabled tenant of
  `OpenEhr:FhirSync:Tenants`, and `Program.cs` adds the job's meter, `Ignixa.OpenEhr.FhirSync`, to the metrics
  pipeline. See [Sync job](/ignixa-openehr/fhir-integration/operations/#sync-job).
- **Startup warnings.** The host logs a warning when authentication is `LocalDemo`, when it is `JwtBearer` with no
  `Authority` (every bearer token is then rejected), and when storage is `InMemory`.

`UseOpenEhrApi` adds the request pipeline in this order: the exception middleware, status code pages (which give empty
error responses an openEHR error body), routing, authentication, authorization and tenant resolution. `MapOpenEhrApi`
then maps the openEHR route groups, the FHIR Connect routes and the FHIR sync admin route.

## Endpoints

| Endpoint | Auth | Status |
| --- | --- | --- |
| `OPTIONS /` under each openEHR base route (system information) | Anonymous | Implemented |
| `GET /health/live`, `GET /health/ready` | Anonymous | Implemented |
| The v0.1 openEHR REST API: templates, EHR, EHR_STATUS, COMPOSITION, CONTRIBUTION | JWT bearer, unless `LocalDemo` is enabled (Development only) | Implemented |
| `GET` and `POST /query/aql` | As above | Implemented; mapped only when `OpenEhr:Api:Aql:Enabled` is `true` |
| `$toopenehr`, `$tofhir`, `$commit` under `/tenant/{tenantId}/fhir-connect` | As above | Implemented |
| `$reload` under `/tenant/{tenantId}/admin/fhir-connect` | As above, plus the `OpenEhrAdmin` policy: with `JwtBearer` the caller must also hold the admin role (`AdminRole`); `LocalDemo` (Development only) does not require it. See [Admin endpoints](/ignixa-openehr/server/authentication/#admin-endpoints). | Implemented |
| `GET /tenant/{tenantId}/admin/fhir-sync/failed-receipts` | As above, plus the `OpenEhrAdmin` policy | Implemented; see [Failed receipts](/ignixa-openehr/fhir-integration/operations/#failed-receipts) |

See [REST API](/ignixa-openehr/server/rest-api/) for the endpoints and
[FHIR operations](/ignixa-openehr/fhir-integration/operations/) for the FHIR Connect operations.

### Health

| Endpoint | Checks | Behaviour |
| --- | --- | --- |
| `/health/live` | Checks tagged `live`: one `self` check that is always healthy. | Returns `Healthy` while the process serves requests. |
| `/health/ready` | SQL schema at startup and traffic admission, when using `SqlServer`. | Returns `200` with `Healthy` when ready (always with `InMemory`). With `SqlServer`, a non-ready host returns `503` with `Retry-After: 1` and a JSON error. See [SQL Server operations](/ignixa-openehr/server/sql-server-operations/#readiness-and-standby) for exact messages. |

Both are anonymous and outside the openEHR route groups, so they are not tenant-scoped.

## Logging and redaction

Query strings carry patient and query data: `GET /ehr?subject_id=&subject_namespace=` a patient identifier, and
`GET /query/aql` the query text and parameter values. The host keeps them out of logs and traces:

- **Request logs.** The Web host's logger factory (`RequestDataRedactingLoggerFactory`) wraps the framework categories
  that log request URIs, so an event is redacted before any level filter or provider sees it. A query string in the
  hosting request events becomes `?[redacted]`, and a request line, target or header that Kestrel rejects is cut to
  `'[redacted]'`. No logging setting brings them back. Paths are not redacted, so route values such as `/ehr/{ehr_id}`
  stay in request logs.
- **Traces.** ASP.NET Core instrumentation records `url.query` with every value replaced by `Redacted`, keeping
  parameter names. No [setting](/ignixa-openehr/server/configuration/#host) turns that off: the server overrides it or refuses
  to start.
- **Database failures.** A request that fails with a database exception is answered with the generic 500 and logged as
  one fixed line with the exception types and SQL Server error numbers, never the message, which can name the server,
  database or login. Schema deployment failures are logged the same way.
- **Defense in depth.** `appsettings.json` keeps `Microsoft.AspNetCore` and `Microsoft.AspNetCore.Hosting.Diagnostics`
  at `Warning`.

The exact events and categories are in the [Api reference](/ignixa-openehr/reference/api/#configuration).

## What is planned

| Capability | Source |
| --- | --- |
| Per-tenant connection strings | ADR 2612, decision 6; [Api reference, Storage](/ignixa-openehr/reference/api/#storage) |
| A Domain tenant store in place of the configured tenant list | The `ITenantRegistry` seam |
| The template list's filter and paging parameters (`template_id`, `concept`, `version`, `offset`, `fetch`) | [Api reference, Definition endpoints](/ignixa-openehr/reference/api/#definition-endpoints) |
| A `patient` parameter on `$tofhir` | [Api reference, FHIR Connect](/ignixa-openehr/reference/api/#fhir-connect) |
| A separate connection string, and SQL Server workload group, for AQL | [Api reference, SQL workload isolation](/ignixa-openehr/reference/api/#sql-workload-isolation) |
| Streaming the AQL `RESULT_SET` to slow readers | [Api reference, Known limitations](/ignixa-openehr/reference/api/#known-limitations) |
