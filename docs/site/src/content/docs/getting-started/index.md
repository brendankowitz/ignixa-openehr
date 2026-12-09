---
title: Getting Started
description: Build Ignixa openEHR from source and run the server host locally.
---

:::note[Planned]
The getting-started guide for the reference deployment (docker compose with Ignixa FHIR, SQL Server and the Ignixa
openEHR server) is not written yet, because `deploy/` does not exist yet. Until then you can build the solution, run the
tests and run the server host, which today serves only `OPTIONS /` (system information) and the health endpoints.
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
`SingleTenant` mode with tenant 1, so both `/openehr/v1` and `/tenant/1/openehr/v1` are mapped.

```shell
curl -i -X OPTIONS http://localhost:5141/openehr/v1/
curl -i http://localhost:5141/health/live
```

`OPTIONS /` returns the system information document:

```json
{"solution":"Ignixa openEHR","solution_version":"0.1.0","vendor":"Ignixa","restapi_specs_version":"1.1.0","conformance_profile":"CORE","endpoints":[]}
```

`endpoints` lists only the endpoint groups the server implements, so it is empty today. `/health/live` returns `Healthy`.

:::caution
`LocalDemo` disables authentication. The host refuses to start with it outside the Development environment. Never put it
in an appsettings file; use the launch profile. See [Authentication](/ignixa-openehr/server/authentication/).
:::

Without the `LocalDemo` profile the host uses `JwtBearer` authentication. With no `Authority` configured it logs a
warning and rejects every bearer token, so every endpoint except `OPTIONS /` and the health endpoints answers 401.

## Next steps

- [ADR 2612](/ignixa-openehr/adr/adr-2612-ignixa-openehr-architecture/): the architecture and the v0.1 scope.
- [Server overview](/ignixa-openehr/server/overview/): the host, what is implemented and what is planned.
- [Core SDK overview](/ignixa-openehr/core-sdk/overview/): the reusable libraries you can use today.
