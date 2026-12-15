---
title: Getting Started
description: Start Ignixa openEHR with the docker compose reference deployment, or build and run it from source.
---

The quickest way to try the server is the docker compose reference deployment in `deploy/`: SQL Server and the Ignixa
openEHR server, with tenants 1 and 2 and AQL enabled.

- **[Getting started with the compose stack](/ignixa-openehr/guides/getting-started/)** starts the stack and walks
  through the first template, EHR, composition and AQL query, the same calls with the .NET client, tenants, the E2E
  tests against the stack, and the conformance runner.
- **[`deploy/README.md`](https://github.com/brendankowitz/ignixa-openehr/blob/main/deploy/README.md)** is the
  deployment's reference: its services, the `deploy/.env` settings and credentials, the switch to `JwtBearer`
  authentication for production, and troubleshooting.

:::caution
The stack runs with `LocalDemo` authentication, so there is no token, and uses the SQL Server `sa` login. It is for
development and local use only.
:::

:::note[Planned]
The stack does not include Ignixa FHIR yet. The FHIR integration's end-to-end setup is planned; until then the FHIR
Connect operations are described under [Operations](/ignixa-openehr/fhir-integration/operations/).
:::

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
