---
title: Getting Started
description: Build Ignixa openEHR from source and run the server locally.
---

:::note[Planned]
The getting-started guide for the reference deployment (docker compose with Ignixa FHIR, SQL Server and the Ignixa
openEHR server) is not written yet, because `deploy/` does not exist yet. Until then you can build the solution, run the
tests and run the server host locally, as below.
:::

## Prerequisites

- The .NET 10 SDK. `global.json` pins `10.0.401` and rolls forward to the latest feature band.
- Git.

## Build and test

Run these from the repository root.

```shell
dotnet restore All.slnx
dotnet build All.slnx -warnaserror
dotnet test All.slnx --filter "Category!=Integration&Category!=E2E"
```

The build treats warnings as errors, runs analyzers at `latest-All` and audits NuGet packages, transitive ones included,
so a vulnerable dependency fails it. The `dotnet test` filter is what CI runs: it skips tests that need SQL Server,
containers or a running stack.

## Run the server host

The host is `src/Application/Ignixa.OpenEhr.Web`. Its `LocalDemo` launch profile runs it in the Development environment
with `OpenEhr__Authentication__Mode=LocalDemo`, which authenticates every request as a fixed `local-demo` principal.

```shell
dotnet run --project src/Application/Ignixa.OpenEhr.Web --launch-profile LocalDemo
```

The host listens on `https://localhost:7141` and `http://localhost:5141`. The default `appsettings.json` configures
`SingleTenant` mode with tenant 1, so both `/openehr/v1` and `/tenant/1/openehr/v1` are mapped, and the `InMemory`
store, so everything is lost when the host stops (it logs a warning saying so).

```shell
curl -i -X OPTIONS http://localhost:5141/openehr/v1/
curl -i http://localhost:5141/health/live
```

`OPTIONS /` returns the system information document:

```json
{"solution":"Ignixa openEHR","solution_version":"0.1.0","vendor":"Ignixa","restapi_specs_version":"1.1.0","conformance_profile":"CORE","endpoints":["/definition","/ehr"]}
```

`endpoints` lists the mapped route groups; `/query` joins them when AQL is enabled. `/health/live` returns `Healthy`.

Create an EHR:

```shell
curl -i -X POST http://localhost:5141/openehr/v1/ehr -H "Prefer: return=representation"
```

The answer is `201 Created`, with the EHR id as a weak `ETag`, a `Location` of `/openehr/v1/ehr/{ehr_id}` and the EHR
resource in the body. To store compositions, upload their operational template first
(`POST /definition/template/adl1.4`); see [REST API](/ignixa-openehr/server/rest-api/).

:::caution
`LocalDemo` disables authentication. The host refuses to start with it outside the Development environment. Never put it
in an appsettings file; use the launch profile. See [Authentication](/ignixa-openehr/server/authentication/).
:::

Without the `LocalDemo` profile the host uses `JwtBearer` authentication. With no `Authority` configured it logs a
warning and rejects every bearer token, so every endpoint except `OPTIONS /` and the health endpoints answers 401.

## Use SQL Server

To keep data across restarts and run AQL queries, point the host at a SQL Server database you have created (compatibility
level 130 or higher). For a local database, set these environment variables, which also let the host apply the schema at
startup and enable the AQL endpoints:

```text
OpenEhr__Storage__Provider=SqlServer
OpenEhr__Storage__SqlServer__ConnectionString="Server=localhost;Database=openehr;Integrated Security=true;TrustServerCertificate=true"
OpenEhr__Storage__SqlServer__ApplySchemaOnStartup=true
OpenEhr__Api__Aql__Enabled=true
```

Supply the connection string from the environment or a secret store, never a committed file. Before enabling AQL where
tenants share a database, read [SQL workload isolation](/ignixa-openehr/server/rest-api/#sql-workload-isolation). Every
setting is on the [Configuration](/ignixa-openehr/server/configuration/) page.

## Next steps

- [ADR 2612](/ignixa-openehr/adr/adr-2612-ignixa-openehr-architecture/): the architecture and the v0.1 scope.
- [Server overview](/ignixa-openehr/server/overview/): the host, storage providers, what is implemented and what is
  planned.
- [Core SDK overview](/ignixa-openehr/core-sdk/overview/): the reusable libraries.
