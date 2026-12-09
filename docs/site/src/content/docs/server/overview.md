---
title: Server overview
description: How the Ignixa openEHR server host is composed, and what is implemented today.
---

The Ignixa openEHR server is an openEHR Clinical Data Repository. It is designed to store openEHR data natively in SQL
Server, serve the openEHR REST API 1.1.0 (CORE profile), and convert between FHIR resources and openEHR compositions
with FHIR Connect mappings. The design is [ADR 2612](/ignixa-openehr/adr/adr-2612-ignixa-openehr-architecture/).

:::caution[v0.1 in development]
Only the host skeleton exists today: routing, tenancy, authentication and authorization, the openEHR error body,
content negotiation, health checks and `OPTIONS /`. The storage, the other REST endpoints and the FHIR integration are
planned.
:::

## Architecture

The server mirrors Ignixa's clean architecture: `Api -> Application -> Domain <- DataLayer`.

| Project | Role | Status |
| --- | --- | --- |
| `Ignixa.OpenEhr.Web` | The host: Kestrel, Autofac, OpenTelemetry, health checks. | Implemented |
| `Ignixa.OpenEhr.Api` | Minimal API endpoints, routing, tenancy, authentication, errors, content negotiation. | Implemented (skeleton) |
| `Ignixa.OpenEhr.Application` | Medino CQRS handlers, template provisioning, AQL execution, FHIR integration, sync job. | Planned |
| `Ignixa.OpenEhr.Domain` | EHR, versioned objects, contributions, audit, storage ports. | Planned |
| `Ignixa.OpenEhr.DataLayer.InMemory` | Development and test store (no AQL). | Planned |
| `Ignixa.OpenEhr.DataLayer.SqlServer` | Schema, repositories, node index, AQL-to-SQL compiler. | Planned |

Endpoints contain no business logic; they will call Medino requests only. The Api already registers Medino, but no
handlers exist yet.

## Host composition

`Program.cs` in `Ignixa.OpenEhr.Web` wires the host:

- **Kestrel.** The `Server` header is off. `Kestrel:Limits:MaxRequestBodySize` is applied explicitly (30,000,000 bytes
  in `appsettings.json`); without it Kestrel's default applies.
- **Container.** Autofac is the service provider. `OpenEhrApiModule` registers the Api's own services (the tenant
  registry); `AddOpenEhrApi` registers options, Medino, authentication and authorization.
- **Configuration.** `AddOpenEhrApi` binds two option sections, `OpenEhr:Tenancy` and `OpenEhr:Authentication`, and
  validates them at host start; an invalid value in either fails startup. See [Tenancy](/ignixa-openehr/server/tenancy/)
  and [Authentication](/ignixa-openehr/server/authentication/).
- **Telemetry.** OpenTelemetry tracing and metrics for ASP.NET Core and `HttpClient`, with the service name
  `Ignixa.OpenEhr`. The OTLP exporter is enabled only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
- **Startup warnings.** The host logs a warning when authentication is `LocalDemo`, or when it is `JwtBearer` with no
  `Authority` (every bearer token is then rejected).

`UseOpenEhrApi` adds the request pipeline in this order: the exception middleware, status code pages (which give empty
error responses an openEHR error body), routing, authentication, authorization and tenant resolution. `MapOpenEhrApi`
then maps the openEHR route groups.

## Endpoints

| Endpoint | Auth | Status |
| --- | --- | --- |
| `OPTIONS /` under each openEHR base route (system information) | Anonymous | Implemented |
| `GET /health/live` | Anonymous | Implemented |
| `GET /health/ready` | Anonymous | Implemented |
| The rest of the v0.1 openEHR REST API | JWT bearer, unless `LocalDemo` is enabled (Development only) | Planned |
| `$toopenehr`, `$tofhir`, `$commit` under `/tenant/{tenantId}/fhir-connect` | JWT bearer, unless `LocalDemo` is enabled (Development only) | Planned |

See [REST API](/ignixa-openehr/server/rest-api/) for the full v0.1 endpoint set, and
[FHIR operations](/ignixa-openehr/fhir-integration/operations/) for the FHIR Connect operations.

### Health

| Endpoint | Checks | Today |
| --- | --- | --- |
| `/health/live` | Checks tagged `live`: one `self` check that is always healthy. | Returns `Healthy` while the process serves requests. |
| `/health/ready` | Checks tagged `ready`. | No check is tagged `ready` yet, so it returns `Healthy`. |

Both are anonymous and outside the openEHR route groups, so they are not tenant-scoped.

## What is planned

| Capability | Source in ADR 2612 |
| --- | --- |
| EHR, EHR_STATUS, COMPOSITION, CONTRIBUTION and template provisioning endpoints | Decision 5 |
| Versioning with CONTRIBUTIONs, weak ETags and `If-Match` | Decision 5 |
| SQL Server storage with a node index; per-tenant connection strings | Decision 6 |
| AQL subset compiled to SQL | Decision 7 |
| FHIR Connect operations, subject linkage, sync job from Ignixa FHIR | Decision 10 |
| docker compose reference deployment (`deploy/`) | Repository layout |
