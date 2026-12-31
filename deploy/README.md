# Ignixa openEHR reference deployment (docker compose)

A single-host stack for trying the server, running the E2E tests and developing against SQL Server:

| Service | What it is |
| --- | --- |
| `config-check` | One-shot, runs first with no network: validates `OPENEHR_SQL_DATABASE`, `IGNIXA_FHIR_SQL_DATABASE` and `MSSQL_SA_PASSWORD` before SQL Server initialises its volume. |
| `sqlserver` | SQL Server 2022 (`mcr.microsoft.com/mssql/server:2022-latest`), data in the named volume `sqlserver-data`. |
| `db-init` | One-shot: creates both servers' databases if they do not exist (the openEHR server never creates its own) and waits until each accepts logins. |
| `net` | Holds the network namespace `fhir` and `openehr` share (like a Kubernetes pod's pause container) and publishes both servers' host ports; it runs nothing else. Its health check probes both servers and `sqlserver` from that namespace (see [FHIR server, integration and sync](#fhir-server-integration-and-sync)). |
| `fhir` | The Ignixa FHIR server (`ghcr.io/brendankowitz/ignixa-fhir`, pinned by digest), tenant 1 on SQL Server, listening on 8081 in the `net` namespace. |
| `openehr` | `Ignixa.OpenEhr.Web`, built from [`Dockerfile`](Dockerfile), image `ignixa-openehr:local`. SQL Server storage, tenants 1 and 2, AQL enabled, schema applied on startup; tenant 1 has the FHIR integration and the FHIR sync job, polling `fhir`. |

> **Development and local use only.** The stack runs with `OpenEhr__Authentication__Mode=LocalDemo`: **there is no
> authentication**, and every request runs as a fixed `local-demo` principal. The FHIR server runs with its
> authorization off, so it admits every request too. Both use the SQL Server `sa` login with a password from an env
> file. Every port is bound to `127.0.0.1`, but do not expose this stack to a network and do not use it for real data.
> See [Authentication](#authentication-and-going-to-production).

## Prerequisites

- Docker with the Compose plugin (Compose v2, BuildKit; tested on Docker Desktop 29).
- About 3 GB of free memory for SQL Server, and access to a NuGet feed while building (see
  [Troubleshooting](#troubleshooting)).

## Start

Run from the repository root. Copy the example env file only if `deploy/.env` does not exist yet, so an existing file
(and the password in it) is never overwritten:

```powershell
if (-not (Test-Path deploy/.env)) { Copy-Item deploy/.env.example deploy/.env }
```

```bash
[ -f deploy/.env ] || cp deploy/.env.example deploy/.env
```

**Set `MSSQL_SA_PASSWORD` in `deploy/.env` before the first start.** The example leaves it empty on purpose, so no
password ships in this repository, and compose refuses to start while it is empty (`MSSQL_SA_PASSWORD` is a required
variable). Choose your own value; the rules are under [Configuration](#configuration). SQL Server keeps the password it
first initialises its volume with, so choose it now. Then start the stack:

```powershell
docker compose -f deploy/compose.yaml --env-file deploy/.env up -d --build
```

`deploy/.env` is git-ignored (the root `*.env` rule); never commit it. `up` returns once `openehr` has started. Wait
until everything is healthy:

```powershell
docker compose -f deploy/compose.yaml --env-file deploy/.env up -d --build --wait   # waits for health (the one-shot services exit 0)
docker compose -f deploy/compose.yaml --env-file deploy/.env ps -a                  # net, sqlserver, fhir, openehr: healthy; config-check, db-init: Exited (0)
curl http://localhost:18080/health/live                                              # Healthy
curl http://localhost:18081/tenant/1/metadata                                        # the FHIR server's CapabilityStatement
```

On first start the server applies its schema (`ApplySchemaOnStartup=true`); the log says
`The SQL Server schema is at version 8.` (the number grows as migrations are added). A restart finds nothing pending and
changes nothing. The FHIR server deploys its own schema into its database on first use (Development only).

## Use the API

Base URL: `http://localhost:18080/tenant/1/openehr/v1/` (tenant 2 works the same; tenant 0 is reserved and answers 404).

```powershell
curl -X OPTIONS http://localhost:18080/tenant/1/openehr/v1/                          # system info; lists /definition, /ehr, /query
curl -X POST http://localhost:18080/tenant/1/openehr/v1/ehr -H "Prefer: return=representation"   # create an EHR (201)
```

Tenants share the one database but never see each other's data: an EHR created under tenant 1 is 404 under tenant 2.

The SQL Server instance is published on `127.0.0.1:14333` (user `sa`, the password from `deploy/.env`).

## FHIR server, integration and sync

`fhir` is the FHIR system of record; `openehr` tenant 1 reads it. FHIR base for clients on the host:
`http://localhost:18081/tenant/1/` (for example `PUT /tenant/1/Patient/{id}`, `POST /tenant/1/Observation`,
`GET /tenant/1/_history`). The FHIR server's tenant 1 is the openEHR server's tenant 1; openEHR tenant 2 has no FHIR
integration, so its FHIR Connect routes answer 501.

- **FHIR Connect.** The engine is bootstrapped at startup from `/bootstrap` inside `openehr`, which holds read-only bind
  mounts of the vendored blood pressure fixtures (never copies; on Kubernetes see [Bootstrap folder](#bootstrap-folder)): `vendor/openfhir-fixtures/blood_pressure/Blood
  Pressure.opt` at `/bootstrap/1/templates/` and `vendor/openfhir-fixtures/ported/blood_pressure` at
  `/bootstrap/1/mappings`. `POST http://localhost:18080/tenant/1/admin/fhir-connect/$reload` rebuilds it and answers
  the counts (`"mappableTemplates":1`). `$toopenehr`, `$commit` and `$tofhir` are under
  `http://localhost:18080/tenant/1/fhir-connect/` (Api README, "FHIR Connect").
- **Sync job.** Every 5 s the job reads tenant 1's FHIR history (up to 2 s before now; the first run from
  `2020-01-01T00:00:00Z`) and commits what the `Blood Pressure` template maps: a blood pressure Observation whose
  subject is a Patient of the FHIR server lands as a composition in that Patient's EHR, found with
  `GET /tenant/1/openehr/v1/ehr?subject_id={patient id}&subject_namespace=http://localhost:8081/tenant/1`. A version
  that fails twice (`MaxAttempts` 2), such as an Observation whose Patient the FHIR server does not have, is failed for
  good and listed at `GET /tenant/1/admin/fhir-sync/failed-receipts`. Deletions are ignored. Each run logs one
  `FHIR sync run of tenant 1: ...` line (Api README, "FHIR sync job").
- **Patient references.** openEHR links a resource to its Patient only when the reference names the tenant's source,
  `http://localhost:8081/tenant/1`. Reference the Patient **relatively** (`Patient/{id}`, taken to be on the source) or
  **absolutely with the in-namespace base** (`http://localhost:8081/tenant/1/Patient/{id}`). An absolute reference with
  the host-facing port (`http://localhost:18081/tenant/1/Patient/{id}`) names another FHIR server as far as openEHR is
  concerned, although it is the same server. The FHIR server accepts it (201, stored as written), but:
  - the sync job refuses that version (one run counts it `failed`, the next `poison`), creates no EHR and lists a failed
    receipt with `lastError` `The FHIR resource version was refused: not admitted, no Patient of this source, or not
    conformant to the template.`;
  - `$toopenehr` converts it with the entries unlinked (`PARTY_SELF` without `external_ref`) and the warning `The source's
    Patient belongs to another FHIR server, so the entries are not linked to it.`;
  - `$commit` answers 422 `The FHIR source's Patient belongs to another FHIR server.`

  `Fhir__BaseUri` (set to `http://localhost:8081` on `fhir`) does not change any of this: the FHIR server stores
  references as written, and the job reads them as stored. It only decides which absolute references the FHIR server
  itself takes for its own, reconciling them with the relative form (for example in `?subject=` searches). Set to the
  in-namespace root, the FHIR server agrees with openEHR: `8081` references are its own and `18081` ones are foreign.
  Unset, the FHIR server takes the base from each request's `Host` header, so requests through port 18081 take
  `18081` references for its own on the FHIR side while openEHR still refuses them.
- **Why the two servers share a network namespace.** The sync job refuses a plain `http` FHIR source unless its host is
  loopback (Application README, "Configuration (`OpenEhr:FhirSync`)"), and a dev stack has no TLS. So `fhir` and
  `openehr` both run in the network namespace of the `net` service (`network_mode: "service:net"`), and `openehr`
  reads the source at `http://localhost:8081/tenant/1`, which is also the namespace of the EHR subjects it creates. The
  FHIR server listens on 8081 there and openEHR keeps 8080; both host ports (`OPENEHR_HTTP_PORT`, `FHIR_HTTP_PORT`)
  are published by `net`, since a service in another's namespace cannot publish ports. `net` runs nothing but a
  `sleep`, so it is not restarted with either server: restarting or recreating `fhir` or `openehr` alone leaves the
  other reachable, and `sqlserver` resolves from both (`net` is on the stack's network). Restarting or recreating `net`
  itself strands both servers in the old namespace, where their own health checks still pass; so `net`'s health check
  probes, from the new namespace, openEHR's `/health/live` on 8080, the FHIR server's `/tenant/1/metadata` on 8081 and
  that `sqlserver` resolves, and `net` turns unhealthy (see [Troubleshooting](#troubleshooting)). Its start period
  (2400 s) covers the worst case of everything that starts after it, one after another: `sqlserver`, `db-init`'s waits
  for both databases (every `sqlcmd` there has a login and a query timeout) and the two servers, each up to its start
  period plus retries × (interval + timeout), 2360 s in all; `DeployFhirServiceTests` derives that sum from
  `compose.yaml` and the Dockerfile's `HEALTHCHECK`, and fails if the start period stops covering it. A container is
  healthy at its first passing probe, so this costs a normal start nothing and `up --wait` returns as soon as the stack
  is up. **In production the FHIR
  source is `https` on its own host** (with `Bearer` or `ClientCredentials` auth), and the two servers need no shared
  namespace.
- **Image.** Pinned by digest in [`compose.yaml`](compose.yaml) (tag `release`, OCI revision
  `e6d85eb379ea251fa039e27e4f586d630f3d87c0` of [ignixa-fhir](https://github.com/brendankowitz/ignixa-fhir)). It runs in
  `Development`, which lets it use the `sa` password connection string and deploy its schema; its health check probes
  `/tenant/1/metadata` (the image has no health endpoint).

For a walk through writing a Patient and an Observation and finding the composition, see the
[getting-started guide](../docs/guides/getting-started.md#12-fhir-integration).

## Bootstrap folder

The FHIR Connect engine of a tenant is built from `{BootstrapPath}/{tenantId}/templates/*.opt` and
`{BootstrapPath}/{tenantId}/mappings/**` (Application README, "Bootstrap and reload"). Compose supplies the tree as
read-only bind mounts. The bootstrap treats the tree as operator-owned configuration and **refuses links**: a
`BootstrapPath` that is a link, and any link inside the tree (the tenant folder, `templates`, `mappings`, an OPT file,
what the loader finds below `mappings`). It does not detect hard links (follow-up F162), so the tree must be created by
the operator, writable by no one else, and hold no hard link to a file others own.

**Kubernetes ConfigMaps and Secrets.** A ConfigMap or Secret volume projects each file as a link (`file` points at
`..data/file`, and `..data` at a timestamped folder, which the kubelet swaps on an update). Mounted directly as the
bootstrap folder, the tree is all links and startup fails with `FHIR Connect bootstrap of tenant 1 failed`. Do one of
these instead:

- **Copy the tree into an `emptyDir` with an init container**, dereferencing the links (`cp -rL`), and point
  `BootstrapPath` at the copy. The copies are regular files, and `cp -L` creates no hard links.
- **Use a volume type that holds regular files**, such as a persistent volume or an image layer that contains the tree.

A `subPath` mount of a single ConfigMap key is a regular file, so it is not refused, but it does not receive ConfigMap
updates: the mounted file stays as it was when the container started. It also gives one file at a time, so it suits a
single OPT but not a `mappings` tree.

A sketch of the first option (written from the Kubernetes volume rules and not run against a cluster here; adapt names
and the image). The projected volume lays the keys out as `1/templates/...` and `1/mappings/...`; a ConfigMap key cannot
hold a `/` or a space, so `items[].path` builds the folders:

```yaml
spec:
  initContainers:
    - name: bootstrap-copy
      image: busybox:1.36
      command: ["sh", "-c", "cp -rL /config/1 /bootstrap/ && chmod -R go-w /bootstrap"]
      volumeMounts:
        - { name: bootstrap-config, mountPath: /config, readOnly: true }
        - { name: bootstrap, mountPath: /bootstrap }
  containers:
    - name: openehr
      env:
        - { name: OpenEhr__FhirIntegration__BootstrapPath, value: /bootstrap }
      volumeMounts:
        - { name: bootstrap, mountPath: /bootstrap, readOnly: true }
  volumes:
    - name: bootstrap-config
      projected:
        sources:
          - configMap:
              name: openehr-fhir-templates
              items: [{ key: blood-pressure.opt, path: 1/templates/blood-pressure.opt }]
          - configMap:
              name: openehr-fhir-mappings
              items:
                - { key: simple-blood-pressure.context.yml, path: 1/mappings/simple-blood-pressure.context.yml }
                - { key: blood-pressure.model.yml, path: 1/mappings/blood-pressure.model.yml }
                - { key: blood-pressure-parent.model.yml, path: 1/mappings/blood-pressure-parent.model.yml }
    - name: bootstrap
      emptyDir: {}
```

Keep the trust model on the copy: the init container writes it once and the server container mounts it read-only, so no
container of the pod can change it afterwards; do not mount the `emptyDir` writable anywhere else, and keep the
ConfigMaps, whose content becomes configuration, editable only by the operator (Kubernetes RBAC). The copy is made when
the pod starts, so a changed ConfigMap reaches the server on the next pod start (a rollout), not through
`POST /tenant/{tenantId}/admin/fhir-connect/$reload` alone.

## Configuration

Everything is in [`.env.example`](.env.example):

| Variable | Default | Meaning |
| --- | --- | --- |
| `MSSQL_SA_PASSWORD` | none, required; empty in `.env.example` | SQL Server `sa` password (dev only). You must set it before the first start: compose refuses an empty value. 8 to 128 characters of printable ASCII without spaces, excluding `;` `'` `"` `{` `}` `$`, and SQL Server's complexity policy. The first five break the connection string; whitespace (Unicode spaces such as U+00A0 included) is trimmed by its parser; compose interpolates `$` (a bare `$name` is expanded before the check, so do not use `$` at all). `config-check` refuses a bad value and the stack stops before SQL Server starts. Set once: SQL Server keeps the password it first initialised the volume with. |
| `OPENEHR_SQL_DATABASE` | `IgnixaOpenEhr` | Database name, `^[A-Za-z][A-Za-z0-9_]{0,63}$`: 1 to 64 letters, digits or underscores, starting with a letter. Enforced by `config-check`. |
| `IGNIXA_FHIR_SQL_DATABASE` | `IgnixaFhir` | The FHIR server's database on the same SQL Server. Same rule, and it must differ from `OPENEHR_SQL_DATABASE` (ignoring case): each server deploys its own schema. Enforced by `config-check`. |
| `OPENEHR_HTTP_PORT` | `18080` | Host port for the openEHR server (127.0.0.1), published by the `net` service. |
| `FHIR_HTTP_PORT` | `18081` | Host port for the FHIR server (127.0.0.1), published by the `net` service. |
| `OPENEHR_SQL_PORT` | `14333` | Host port for SQL Server (127.0.0.1). |
| `NUGET_SOURCE` | `https://api.nuget.org/v3/index.json` | NuGet feed for the image build. |
| `OPENEHR_PURGE_HTTP_PORT` | `18083` | [Purge overlay](#purge-overlay) only: host port for `openehr-purge` (127.0.0.1). |
| `OIDC_HTTP_PORT` | `18082` | Purge overlay only: host port for the mock issuer `oidc` (127.0.0.1). |
| `OPENEHR_PURGE_KEY_MATERIAL` | none, required by the overlay; empty in `.env.example` | Purge overlay only: Base64 of at least 32 random bytes, the material of `openehr-purge`'s one purge key. Keep it while that server's database exists. |

The server settings (tenancy, storage, AQL, simplified-format terminology rows, FHIR integration, FHIR sync) are
environment variables in [`compose.yaml`](compose.yaml); their meaning is in
[`src/Application/Ignixa.OpenEhr.Api/README.md`](../src/Application/Ignixa.OpenEhr.Api/README.md). AQL is enabled so
the stack exercises `/query`: read its "SQL workload isolation" section before enabling AQL for tenants that do not
trust each other. The server bundles no terminology, so `compose.yaml` configures the English openEHR
`composition category` rows (`OpenEhr:Application:Sdt:TerminologyRows`, see
[`src/Application/Ignixa.OpenEhr.Application/README.md`](../src/Application/Ignixa.OpenEhr.Application/README.md)) that
a generated template example (`GET .../definition/template/adl1.4/{template_id}/example`) needs; without them it is
400 `unresolved-term`.

## Credentials

This is a development-only stack that runs as the SQL Server `sa` login. A separate least-privilege health-check login
is deliberately not used: it would add setup for a stack that already trusts `sa` throughout.

- The password never appears in a process's arguments. The `sqlserver` health check and `db-init` pass it to `sqlcmd`
  through the `SQLCMDPASSWORD` environment variable (expanded inside the container from `MSSQL_SA_PASSWORD`), not as a
  `-P` argument, so it does not show up in the host's process list. A test (`DeployCredentialArgumentTests`) fails if a
  file under `deploy/` passes a password argument.
- The password does live in `deploy/.env` and in the containers' environment, and both servers' connection strings
  carry it too (environment values, never arguments), so `docker inspect` and `docker compose config` show it. Protect
  `deploy/.env` and access to the Docker daemon
  like any secret: keep the file out of version control and out of shared locations, and do not give other users access
  to the Docker socket.

## Authentication and going to production

`LocalDemo` is the only no-token mode the server has, and it is accepted only when `ASPNETCORE_ENVIRONMENT` is
`Development`; any other environment fails startup. To run with real authentication, replace these variables on the
`openehr` service:

```yaml
ASPNETCORE_ENVIRONMENT: Production
OpenEhr__Authentication__Mode: JwtBearer
OpenEhr__Authentication__Authority: https://login.example.com/realms/ehr   # your OIDC issuer
OpenEhr__Authentication__Audience: ignixa-openehr                           # required with an Authority
OpenEhr__Authentication__TenantClaim: tenant_id                             # claim listing the caller's tenants
```

and put TLS in front of the server (`RequireHttpsMetadata` must be `true` outside Development). Also replace the `sa`
connection string with a least-privilege login (or Managed Identity) taken from a secret store, and see the Api README
for the rest ("Authentication and tenant authorization", "Storage"). For the FHIR side, run the FHIR server with its
own production configuration (authentication on, its Managed Identity storage; see the ignixa-fhir repository), point
`OpenEhr__FhirIntegration__Tenants__0__SourceBaseUrl` at its `https` tenant base, set
`OpenEhr__FhirSync__Tenants__0__Auth__*` to `Bearer` or `ClientCredentials`, and drop `network_mode`.

## Stop

```powershell
docker compose -f deploy/compose.yaml --env-file deploy/.env down        # stop and remove containers; data is kept
docker compose -f deploy/compose.yaml --env-file deploy/.env down -v     # also DELETE the database volume
```

Use `-p <name>` on every command to run the stack under another project name. With the [purge overlay](#purge-overlay),
name both files (`-f deploy/compose.yaml -f deploy/compose.purge.yaml`) so `down` removes its services too.

## End-to-end tests

`test/Ignixa.OpenEhr.E2ETests` runs against a running stack. It reads the server address from
`IGNIXA_OPENEHR_E2E_BASEURL` (default `http://localhost:18080`, so a stack started as above needs nothing set). The
tests are skipped only when no stack is there (connection refused, host not found, network unreachable, or not one byte
of an answer from `/health/live` within 2 seconds); a non-2xx status (a redirect included), an answer that starts and
then stalls, a broken response, a TLS error or an invalid address fails them with the reason. The probe and E2E requests connect directly to the configured URL: they
ignore system and environment proxy settings and do not follow redirects, so the URL must be reachable directly from the
test process and must answer at the address named. The tests create data in tenants 1 and 2, so use a stack you do not
mind writing to.

The FHIR scenarios also read `IGNIXA_OPENEHR_E2E_FHIR_BASEURL` (default `http://localhost:18081/tenant/1`) and
`IGNIXA_OPENEHR_E2E_FHIR_SOURCEBASE` (default `http://localhost:8081/tenant/1`), and they also write to FHIR tenant 1.
If you change `FHIR_HTTP_PORT`, change the first to match. See
[FHIR integration](../docs/guides/getting-started.md#12-fhir-integration) in the getting-started guide.

The purge API checks (`PurgeE2ETests`) use the [purge overlay](#purge-overlay). They read
`IGNIXA_OPENEHR_E2E_PURGE_BASEURL` (default `http://localhost:18083`) and `IGNIXA_OPENEHR_E2E_OIDC_BASEURL` (default
`http://localhost:18082`); change them with `OPENEHR_PURGE_HTTP_PORT` and `OIDC_HTTP_PORT`. Overlay checks skip only
when both endpoints are unreachable. A partial overlay, a failed probe, or an invalid URL fails the checks.
When sending a bearer token, the purge client requires HTTPS or a loopback HTTP URL. It does not follow redirects.
The E2E tests check HTTP statuses and subsequent reads, not physical row removal or audit rows. The SQL-backed Web tests
in [`SqlServerPurgeHostTests`](../test/Ignixa.OpenEhr.Web.Tests/ClientRoundTrip/SqlServerPurgeHostTests.cs), added in
[#125](https://github.com/brendankowitz/ignixa-openehr/pull/125), verify row removal and the purge audit tombstone.

CI runs all of them in [`e2e.yml`](../.github/workflows/e2e.yml), on every push to `main`, on manual start, and on
pull requests that change what it uses, such as `src/`, `deploy/` or the E2E tests (its `paths` filter). It starts this
stack with the purge overlay, using a password and a purge key generated for the run, and fails if any E2E test is
skipped.

## Purge overlay

The base stack answers 403 to a purge request (`DELETE /tenant/{tenantId}/admin/ehr/{ehr_id}`) under `LocalDemo`.
[`compose.purge.yaml`](compose.purge.yaml) adds a separate server and issuer for exercising the authorized API,
for development only:

| Service | What it is |
| --- | --- |
| `oidc` | A mock OIDC issuer (`ghcr.io/navikt/mock-oauth2-server`, pinned by digest) on `127.0.0.1:18082` (`OIDC_HTTP_PORT`). Issuer `e2e`: a `client_credentials` token request gets `sub` `e2e-purge-admin`, audience `ignixa-openehr`, `tenant_id` `1` and role `openehr.admin`. It signs a token for anyone who asks. |
| `purge-db-init` | One-shot: creates the database `IgnixaOpenEhrPurge` and waits until it accepts logins. |
| `openehr-purge` | A second `ignixa-openehr:local` server on `127.0.0.1:18083` (`OPENEHR_PURGE_HTTP_PORT`): `JwtBearer` against `oidc`, tenant 1 only, its own database, schema applied on startup, and a one-key purge ring whose material is `OPENEHR_PURGE_KEY_MATERIAL`. |

The server needs its own database: a SQL host holds its database's template authority alone, so a second server on
`openehr`'s database would stay not ready (the SQL Server data layer README, "one active SQL host per database"). Set
`OPENEHR_PURGE_KEY_MATERIAL` in `deploy/.env` first (the overlay refuses to start without it; `.env.example` says how
to generate it), then name both files on every command:

```powershell
docker compose -f deploy/compose.yaml -f deploy/compose.purge.yaml --env-file deploy/.env up -d --build --wait
```

The issuer puts the request's `Host` in a token's `iss`, and `openehr-purge` discovers it as `http://oidc:8080/e2e`.
So a caller on the host asks `http://localhost:18082/e2e/token` with the header `Host: oidc:8080`
(`grant_type=client_credentials`, any `client_id` and `client_secret`) and sends the token as `Authorization: Bearer`.

## Troubleshooting

- **Build fails restoring packages** (`NU1301`, TLS or connection errors): the build container cannot reach
  `api.nuget.org`, often behind a TLS-intercepting proxy. Set `NUGET_SOURCE` in `deploy/.env` to a feed that is
  reachable from containers and carries every package in `Directory.Packages.props` (a corporate NuGet proxy or
  mirror), then `up -d --build` again.
- **Port already in use**: change `OPENEHR_HTTP_PORT`, `FHIR_HTTP_PORT` or `OPENEHR_SQL_PORT` in `deploy/.env`.
- **`net` is unhealthy, or `fhir` and `openehr` cannot reach anything, after `net` was restarted or recreated**: both
  servers live in the `net` container's network namespace, which goes away with that container, so they are stranded
  in the old one (their own health checks still pass there; `net`'s, run in the new one, does not). `net` turns
  unhealthy only once its start period and retries have passed (start period + retries × interval, 2400 s + 3 × 10 s:
  about 40 minutes after the restart; the start period is that long because it must cover a cold start of the whole
  stack, see [FHIR server, integration and sync](#fhir-server-integration-and-sync)). Do not wait for it: after
  restarting or recreating `net`, recreate both servers:
  `docker compose -f deploy/compose.yaml --env-file deploy/.env up -d --force-recreate fhir openehr` (or `down` and
  `up` the stack); `net` is healthy again at its next probe. Restarting `fhir` or `openehr` alone needs nothing more.
- **`openehr` exits at startup with `FHIR Connect bootstrap of tenant 1 failed`**: the bootstrap refused the mounted
  tree or could not load a mapping; the lines before it name the file relative to `/bootstrap/1`. An image built
  without the vendored FHIR Connect schemas fails the same way (`FhirConnectSchema.Load` in the stack frames): the
  Dockerfile copies them from `vendor/fhirconnect-spec/schemas`, and `DeployDockerBuildContextTests` checks it does.
- **`MSSQL_SA_PASSWORD` is required** (compose stops at once): `deploy/.env` is missing, or the variable is empty, which is
  how `.env.example` ships it. Set a value of your own in `deploy/.env` (create the file as in [Start](#start) if it
  does not exist). Edit an existing file rather than copying the example over it: SQL Server keeps the password it first
  initialised the volume with, so replacing the file can lock you out.
- **`config-check` exits 1 with "... is invalid"** (or "... must name different databases"): `OPENEHR_SQL_DATABASE`,
  `IGNIXA_FHIR_SQL_DATABASE` or `MSSQL_SA_PASSWORD` in `deploy/.env`
  breaks the rules above. The message names the variable and never prints its value. `config-check` runs before SQL
  Server, so a rejected value stops the stack before SQL Server initialises its volume; fix `deploy/.env` and `up`
  again.
- **Changed `MSSQL_SA_PASSWORD` and the stack now fails to log in** (`sqlserver` unhealthy, `db-init` or `openehr`
  login errors): SQL Server sets the `sa` password once, when it first initialises the volume, and ignores later
  changes. Either put the old password back in `deploy/.env`, or run `down -v` (this deletes the database) and start
  again.
- **`sqlserver` never gets healthy**: SQL Server rejects passwords that fail its complexity policy, and needs about 2 GB
  of memory. Check `docker compose ... logs sqlserver`.
- **`openehr` exits at startup**: `docker compose ... logs openehr`. Database failures are logged as error numbers
  only (for example 18456 login failed, 4060 cannot open database), never with the connection string.
- **Rebuild after changing the server**: `up -d --build`. The build runs the repository's own policy (warnings are
  errors, analyzers on).
- **Image and build context**: the context is the repository root, filtered by
  [`Dockerfile.dockerignore`](Dockerfile.dockerignore) to `src/`, the vendored FHIR Connect schemas and the build
  policy files.
  The container runs as the image's non-root `app` user; its health probe is bash `/dev/tcp` (the base image has no
  `curl`).
