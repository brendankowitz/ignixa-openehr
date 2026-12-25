---
title: Getting Started
description: Start Ignixa openEHR with the docker compose reference deployment, or build and run it from source.
---

The quickest way to try the server is the docker compose reference deployment in `deploy/`: SQL Server, an Ignixa FHIR
server and the Ignixa openEHR server, with tenants 1 and 2 and AQL enabled. Tenant 1 has the FHIR integration and the
sync job, polling the FHIR server.

- **[Getting started with the compose stack](/ignixa-openehr/guides/getting-started/)** starts the stack and walks
  through the first template, EHR, composition and AQL query, the same calls with the .NET client, tenants, the E2E
  tests against the stack, the conformance runner and, in
  [step 12](/ignixa-openehr/guides/getting-started/#12-fhir-integration), the FHIR integration: a Patient and a blood
  pressure Observation written into FHIR and found as a composition in openEHR, the failed receipts, and the FHIR E2E
  tests.
- **[Reference deployment](/ignixa-openehr/reference/deploy/)** is the deployment's reference, rendered from
  `deploy/README.md`: its services, the `deploy/.env` [settings](/ignixa-openehr/reference/deploy/#configuration) and
  [credentials](/ignixa-openehr/reference/deploy/#credentials), the
  [switch to `JwtBearer` authentication](/ignixa-openehr/reference/deploy/#authentication-and-going-to-production) for
  production, and [troubleshooting](/ignixa-openehr/reference/deploy/#troubleshooting).
- **[SQL Server operations](/ignixa-openehr/server/sql-server-operations/)** covers schema upgrades, runtime grants,
  readiness, and rollback for durable deployments.
- **[Register and run a stored query](/ignixa-openehr/core-sdk/aql/#register-and-run-a-stored-query)** shows how to
  save and execute a versioned AQL query on the stack.

:::caution
The stack runs with `LocalDemo` authentication, so there is no token, its FHIR server runs with its authorization off,
and both servers use the SQL Server `sa` login. It is for development and local use only.
:::

The FHIR server, the integration and the sync job in the stack are described in the
[reference deployment](/ignixa-openehr/reference/deploy/#fhir-server-integration-and-sync); the operations and the
sync job themselves are under [Operations](/ignixa-openehr/fhir-integration/operations/).

## Without Docker

With the .NET 10 SDK, build and test from the repository root (the filter skips the tests that need SQL Server, containers
or a running stack):

```shell
dotnet build All.slnx -warnaserror
dotnet test All.slnx --filter "Category!=Integration&Category!=E2E"
```

Run the host with its `LocalDemo` launch profile, which authenticates every request as `local-demo` in the Development
environment:

```shell
dotnet run --project src/Application/Ignixa.OpenEhr.Web --launch-profile LocalDemo
```

It listens on `http://localhost:5141` and `https://localhost:7141`, serves tenant 1 on `/openehr/v1`, and uses the
in-memory store, so its data is lost when it stops. To keep data, select SQL Server under
[Configuration](/ignixa-openehr/server/configuration/#storage).
