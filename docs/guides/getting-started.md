# Getting started with the compose stack

This guide starts the reference deployment (SQL Server, the Ignixa FHIR server and the Ignixa openEHR server, in docker
compose) and takes you
through the first template, EHR, composition and AQL query. Every command was run against a stack started as described
in step 2.

> **Development and local use only.** The stack runs with `OpenEhr__Authentication__Mode=LocalDemo`: there is no token
> and no tenant authorization, and every request runs as a fixed `local-demo` principal. It also uses the SQL Server
> `sa` login with a password from an env file. Do not expose it to a network or put real data in it. For production
> authentication (`JwtBearer`) see [Authentication and going to production](../../deploy/README.md#authentication-and-going-to-production)
> and [Authentication and tenant authorization](../../src/Application/Ignixa.OpenEhr.Api/README.md#authentication-and-tenant-authorization).

## 1. What you get and what you need

The stack runs the openEHR REST API 1.1 (templates, EHR, EHR_STATUS, compositions, contributions and AQL) on SQL Server,
with two tenants (1 and 2) and AQL enabled. It also runs an Ignixa FHIR server and, for tenant 1, the built-in FHIR
integration (step 12). Data is kept in a docker volume until you delete it.

You need:

- Docker Desktop, or Docker Engine with the Compose v2 plugin (`docker compose`).
- About 4 GB of memory available to Docker: SQL Server needs roughly 2 to 3 GB.
- A clone of this repository. Run every command from its root.
- Optional: the .NET 11 SDK (`global.json`) for the client example (step 8) and the E2E tests (step 10), and Python 3.12
  for the conformance runner (step 11).

The `curl` commands below work in PowerShell and in bash. In Windows PowerShell and PowerShell 7 write `curl.exe`
(`curl` is an alias of `Invoke-WebRequest` in Windows PowerShell 5.1). Where the shells differ the guide shows both.

## 2. Start the stack

**Copy the example env file.** Copy it only if `deploy/.env` does not exist yet, so an existing file (and the password
in it) is never overwritten:

```powershell
if (-not (Test-Path deploy/.env)) { Copy-Item deploy/.env.example deploy/.env }
```

```bash
[ -f deploy/.env ] || cp deploy/.env.example deploy/.env
```

`deploy/.env` is git-ignored; never commit it.

**Set the password before the first start.** Open `deploy/.env` and set `MSSQL_SA_PASSWORD`, the SQL Server `sa`
password. The example ships it empty on purpose, so no password lives in this repository, and compose refuses to start
while it is empty (`MSSQL_SA_PASSWORD` is a required variable). SQL Server fixes the password when it first creates its
data volume and ignores later changes, so choose it now. Two checks apply to it:

- `config-check` enforces the length (8 to 128 characters) and the character rule: printable ASCII without spaces,
  excluding `;` `'` `"` `{` `}` and `$` (the first five break the server's connection string, and compose interpolates
  `$`).
- SQL Server enforces its own complexity policy (three of: upper case, lower case, digit, symbol) when it first
  initialises. A password that fails it stops the `sqlserver` container from becoming healthy; the reason is in
  `docker compose -f deploy/compose.yaml --env-file deploy/.env logs sqlserver`.

Set `NUGET_SOURCE` in the same file if the image build cannot reach `api.nuget.org` (for example behind a proxy that
intercepts TLS); see [Troubleshooting](#14-troubleshooting).

**Build and start.**

```shell
docker compose -f deploy/compose.yaml --env-file deploy/.env up -d --build --wait
```

The first build takes a few minutes. `--wait` returns when `sqlserver`, `net`, `fhir` and `openehr` are healthy and the
one-shot services have exited with 0. Check the state:

```shell
docker compose -f deploy/compose.yaml --env-file deploy/.env ps -a
```

| Service | What it does | Expected state |
| --- | --- | --- |
| `config-check` | One-shot, no network: validates `OPENEHR_SQL_DATABASE`, `IGNIXA_FHIR_SQL_DATABASE` (and that the two differ) and `MSSQL_SA_PASSWORD` before SQL Server initialises its volume. | `Exited (0)` |
| `sqlserver` | SQL Server 2022, data in the volume `sqlserver-data`. Published on `127.0.0.1:14333`. | `Up (healthy)` |
| `db-init` | One-shot: creates both servers' databases if they are missing (the openEHR server never creates its own). | `Exited (0)` |
| `net` | Holds the network namespace `fhir` and `openehr` share and publishes their host ports; runs nothing else (step 12). | `Up (healthy)` |
| `fhir` | The Ignixa FHIR server, tenant 1, the source of the FHIR integration. Published on `127.0.0.1:18081`. | `Up (healthy)` |
| `openehr` | The openEHR server (`Ignixa.OpenEhr.Web`), tenants 1 and 2, AQL on, schema applied on startup; tenant 1 has the FHIR integration. Published on `127.0.0.1:18080`. | `Up (healthy)` |

Every variable in `deploy/.env` is described in [`deploy/README.md`](../../deploy/README.md#configuration).

## 3. Check that it answers

```shell
curl http://localhost:18080/health/live
curl -X OPTIONS http://localhost:18080/tenant/1/openehr/v1/
```

The first answers `Healthy`. The second answers 200 with the system information document, which needs no
authentication in any mode:

```json
{"solution":"Ignixa openEHR","solution_version":"0.1.0","vendor":"Ignixa","restapi_specs_version":"1.1.0","conformance_profile":"CORE","endpoints":["/definition","/ehr","/query"]}
```

`/query` is listed because AQL is enabled in this stack. All openEHR routes are under `/tenant/{tenantId}/openehr/v1`;
this stack is multi-tenant, so `/openehr/v1` without a tenant answers 404.

For the rest of the guide set a variable for the tenant 1 base URL.

```powershell
$base = "http://localhost:18080/tenant/1/openehr/v1"
```

```bash
BASE=http://localhost:18080/tenant/1/openehr/v1
```

Every command from here on is given for both shells, with that shell's variable names (`$base` and `$ehrId` in
PowerShell, `$BASE` and `$EHR_ID` in bash).

## 4. Upload a template

Compositions are validated against an operational template (OPT, ADL 1.4), so upload one first. The repository vendors
the CNF `nested` template:

```powershell
curl.exe -i -X POST "$base/definition/template/adl1.4" -H "Content-Type: application/xml" --data-binary "@vendor/openehr-cnf-templates/valid_templates/nested/nested.opt"
```

```bash
curl -i -X POST "$BASE/definition/template/adl1.4" -H "Content-Type: application/xml" --data-binary "@vendor/openehr-cnf-templates/valid_templates/nested/nested.opt"
```

A new template answers `201 Created` with `Location: /tenant/1/openehr/v1/definition/template/adl1.4/nested.en.v1`. **409
means the template is already there** (the E2E tests upload the same one), which is fine: carry on.

List the templates of the tenant:

```powershell
curl.exe "$base/definition/template/adl1.4"
```

```bash
curl "$BASE/definition/template/adl1.4"
```

```json
[{"template_id":"nested.en.v1","concept":"nested","archetype_id":"openEHR-EHR-COMPOSITION.nesting.v1","created_timestamp":"2026-12-15T08:55:23.504Z"}]
```

`GET {base}/definition/template/adl1.4/nested.en.v1` returns the OPT XML itself. Ask for the **Web Template** instead to
get the template as a JSON tree, whose `id` values build the paths of the FLAT format (step 6):

```powershell
curl.exe "$base/definition/template/adl1.4/nested.en.v1" -H "Accept: application/openehr.wt+json"
```

```bash
curl "$BASE/definition/template/adl1.4/nested.en.v1" -H "Accept: application/openehr.wt+json"
```

```json
{"templateId":"nested.en.v1","version":"2.3","defaultLanguage":"en","languages":["en"],"tree":{"id":"nested.en.v1","rmType":"COMPOSITION","...":"..."}}
```

## 5. Create an EHR

```powershell
curl.exe -i -X POST "$base/ehr" -H "Prefer: return=representation"
```

```bash
curl -i -X POST "$BASE/ehr" -H "Prefer: return=representation"
```

```text
HTTP/1.1 201 Created
ETag: W/"6e970f68-5a50-4505-9dd3-5bffd91074ed"
Location: /tenant/1/openehr/v1/ehr/6e970f68-5a50-4505-9dd3-5bffd91074ed
Preference-Applied: return=representation

{"_type":"EHR","system_id":{...,"value":"ignixa-openehr"},"ehr_id":{"_type":"HIER_OBJECT_ID","value":"6e970f68-5a50-4505-9dd3-5bffd91074ed"},"ehr_status":{...},"time_created":{...}}
```

The `ETag` and the last segment of `Location` are the EHR id; so is `ehr_id.value` in the body. Without a `Prefer` header
the body is empty (`return=minimal`). Keep the id; yours differs from the one shown:

```powershell
$ehrId = "6e970f68-5a50-4505-9dd3-5bffd91074ed"      # replace with your ehr_id
```

```bash
EHR_ID=6e970f68-5a50-4505-9dd3-5bffd91074ed          # replace with your ehr_id
```

To capture it without copying, in PowerShell use
`$ehrId = (Invoke-RestMethod -Method Post -Uri "$base/ehr" -Headers @{ Prefer = "return=representation" }).ehr_id.value`.

## 6. Commit a composition

Commit the canonical JSON composition that matches the `nested.en.v1` template:

```powershell
curl.exe -i -X POST "$base/ehr/$ehrId/composition" -H "Content-Type: application/json" -H "Prefer: return=minimal" --data-binary "@vendor/openehr-cnf-compositions/compositions/CANONICAL_JSON/nested.en.v1__full_without_links.json"
```

```bash
curl -i -X POST "$BASE/ehr/$EHR_ID/composition" -H "Content-Type: application/json" -H "Prefer: return=minimal" --data-binary "@vendor/openehr-cnf-compositions/compositions/CANONICAL_JSON/nested.en.v1__full_without_links.json"
```

```text
HTTP/1.1 201 Created
ETag: W/"d8c5d8ea-8825-4851-8ffa-c8c38f8d4451::ignixa-openehr::1"
Location: /tenant/1/openehr/v1/ehr/6e970f68-.../composition/d8c5d8ea-8825-4851-8ffa-c8c38f8d4451::ignixa-openehr::1
```

The `ETag` is the **version uid**, `{object_id}::{system_id}::{version}`. Save it, and read the composition back by it:

```powershell
$versionUid = "d8c5d8ea-8825-4851-8ffa-c8c38f8d4451::ignixa-openehr::1"   # replace with your ETag, without W/ and quotes
curl.exe "$base/ehr/$ehrId/composition/$versionUid"
```

```bash
VERSION_UID=d8c5d8ea-8825-4851-8ffa-c8c38f8d4451::ignixa-openehr::1        # replace with your ETag, without W/ and quotes
curl "$BASE/ehr/$EHR_ID/composition/$VERSION_UID"
```

The answer is 200 with the COMPOSITION as canonical JSON. Using the versioned object uid (the part before the first
`::`) instead returns the latest version.

To commit a new version, `PUT` to the versioned object uid with an `If-Match` header naming the version you are
replacing. This example re-sends the same file, which still creates version 2:

```powershell
$objectUid = ($versionUid -split "::")[0]
curl.exe -i -X PUT "$base/ehr/$ehrId/composition/$objectUid" -H "Content-Type: application/json" -H "If-Match: `"$versionUid`"" -H "Prefer: return=minimal" --data-binary "@vendor/openehr-cnf-compositions/compositions/CANONICAL_JSON/nested.en.v1__full_without_links.json"
```

```bash
OBJECT_UID=${VERSION_UID%%::*}
curl -i -X PUT "$BASE/ehr/$EHR_ID/composition/$OBJECT_UID" -H "Content-Type: application/json" -H "If-Match: \"$VERSION_UID\"" -H "Prefer: return=minimal" --data-binary "@vendor/openehr-cnf-compositions/compositions/CANONICAL_JSON/nested.en.v1__full_without_links.json"
```

The answer is `204 No Content` with the new `ETag` (`...::2`). A missing `If-Match` is 400. A version that is no longer
the latest is `412 Precondition Failed`, and its `ETag` header is the current version uid.

### The same in FLAT

The simplified FLAT format names each value by its path in the Web Template (step 4), so a form does not have to build
canonical JSON. A FLAT write names its template in the `openehr-template-id` header; the `ctx/` fields fill in the
language, territory, composer and time wherever the composition needs them:

```powershell
@'
{
  "ctx/language": "en",
  "ctx/territory": "GB",
  "ctx/composer_name": "Dr Example",
  "ctx/time": "2026-01-15T10:30:00Z",
  "nested.en.v1/category|code": "433",
  "nested.en.v1/category|value": "event",
  "nested.en.v1/category|terminology": "openehr",
  "nested.en.v1/context/setting|code": "238",
  "nested.en.v1/context/setting|value": "other care",
  "nested.en.v1/context/setting|terminology": "openehr",
  "nested.en.v1/nested:0/nested:0/narrative": "Example instruction",
  "nested.en.v1/nested:0/nested:0/current_activity/timing": "P1D",
  "nested.en.v1/nested:0/nested:0/current_activity/timing|formalism": "ISO8601",
  "nested.en.v1/nested:0/nested:0/current_activity/action_archetype_id": "openEHR-EHR-ACTION.sample_action.v1",
  "nested.en.v1/nested:0/nested:0/current_activity/nested:0/text": "Hello from FLAT",
  "nested.en.v1/nested:0/nested:0/current_activity/nested:0/nested2:0/count": 3
}
'@ | curl.exe -i -X POST "$base/ehr/$ehrId/composition" -H "Content-Type: application/openehr.wt.flat+json" -H "openehr-template-id: nested.en.v1" -H "Prefer: return=minimal" --data-binary "@-"
```

```bash
curl -i -X POST "$BASE/ehr/$EHR_ID/composition" -H "Content-Type: application/openehr.wt.flat+json" -H "openehr-template-id: nested.en.v1" -H "Prefer: return=minimal" --data-binary @- <<'JSON'
{
  "ctx/language": "en",
  "ctx/territory": "GB",
  "ctx/composer_name": "Dr Example",
  "ctx/time": "2026-01-15T10:30:00Z",
  "nested.en.v1/category|code": "433",
  "nested.en.v1/category|value": "event",
  "nested.en.v1/category|terminology": "openehr",
  "nested.en.v1/context/setting|code": "238",
  "nested.en.v1/context/setting|value": "other care",
  "nested.en.v1/context/setting|terminology": "openehr",
  "nested.en.v1/nested:0/nested:0/narrative": "Example instruction",
  "nested.en.v1/nested:0/nested:0/current_activity/timing": "P1D",
  "nested.en.v1/nested:0/nested:0/current_activity/timing|formalism": "ISO8601",
  "nested.en.v1/nested:0/nested:0/current_activity/action_archetype_id": "openEHR-EHR-ACTION.sample_action.v1",
  "nested.en.v1/nested:0/nested:0/current_activity/nested:0/text": "Hello from FLAT",
  "nested.en.v1/nested:0/nested:0/current_activity/nested:0/nested2:0/count": 3
}
JSON
```

The answer is `201 Created` with an `ETag`, as before: the server stores one canonical composition, whatever format it
arrived in. Compositions can also be read as FLAT by version uid, including the one committed as canonical JSON above (406
if one cannot be represented in that format):

```powershell
curl.exe "$base/ehr/$ehrId/composition/$versionUid" -H "Accept: application/openehr.wt.flat+json"
```

```bash
curl "$BASE/ehr/$EHR_ID/composition/$VERSION_UID" -H "Accept: application/openehr.wt.flat+json"
```

A value the template or its terminology cannot resolve is refused with 422, and nothing is stored. The nested
STRUCTURED format (`application/openehr.wt.structured+json`) works the same way; the rules of both are in the
[Api README](../../src/Application/Ignixa.OpenEhr.Api/README.md#simplified-formats).

## 7. Query with AQL

`POST /query/aql` takes the query in `q` and its parameters in `query_parameters`. This query lists the compositions
of one EHR; `$ehr_id` is bound to the id from step 5 (never build the id into the query text).

```powershell
@"
{
  "q": "SELECT c/uid/value AS composition_uid, c/name/value AS name FROM EHR e CONTAINS COMPOSITION c WHERE e/ehr_id/value = `$ehr_id",
  "query_parameters": { "ehr_id": "$ehrId" }
}
"@ | curl.exe -X POST "$base/query/aql" -H "Content-Type: application/json" --data-binary "@-"
```

```bash
curl -X POST "$BASE/query/aql" -H "Content-Type: application/json" \
  -d '{"q":"SELECT c/uid/value AS composition_uid, c/name/value AS name FROM EHR e CONTAINS COMPOSITION c WHERE e/ehr_id/value = $ehr_id","query_parameters":{"ehr_id":"'"$EHR_ID"'"}}'
```

The answer is a RESULT_SET (abridged) with the latest version of each composition from step 6: the one you updated
(`...::2`) and the one you committed in FLAT. The row order is not fixed without an `ORDER BY`:

```json
{
  "meta": { "_type": "RESULT_SET", "resultsize": 2, "_schema_version": "1.1.0", "...": "..." },
  "q": "SELECT c/uid/value AS composition_uid, ...",
  "columns": [
    { "name": "composition_uid", "path": "/uid/value" },
    { "name": "name", "path": "/name/value" }
  ],
  "rows": [
    ["d8c5d8ea-8825-4851-8ffa-c8c38f8d4451::ignixa-openehr::2", "Nesting"],
    ["dc2357c8-3d98-4481-b78c-470afc194b15::ignixa-openehr::1", "Nesting"]
  ]
}
```

Columns without an `AS` alias are named `#0`, `#1` and so on. Paging (`offset`, `fetch`), the `openehr-ehr-id` header
and the limits are in the [Api README](../../src/Application/Ignixa.OpenEhr.Api/README.md#aql).

To save an AQL query for reuse, see [Register and run a stored query](https://brendankowitz.github.io/ignixa-openehr/core-sdk/aql/#register-and-run-a-stored-query).
For an existing database, see [SQL Server operations](https://brendankowitz.github.io/ignixa-openehr/server/sql-server-operations/)
before upgrading the host.

## 8. The same with the .NET client

[`Ignixa.OpenEhr.Client`](../../src/Core/Ignixa.OpenEhr.Client/README.md) is a typed `HttpClient` wrapper for these
calls. This console program creates an EHR, commits the same composition and queries it (the template from step 4 must
be in tenant 1; run it from the repository root, with a project that references
`src/Core/Ignixa.OpenEhr.Client/Ignixa.OpenEhr.Client.csproj`):

```csharp
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

using var http = new HttpClient();
var client = new OpenEhrClient(
    http,
    OpenEhrServiceAddress.ForTenant(new Uri("http://localhost:18080"), tenantId: 1));

OpenEhrWriteResponse<Ehr> ehr = await client.CreateEhrAsync();
string ehrId = ehr.ETag!;

byte[] json = await File.ReadAllBytesAsync(
    "vendor/openehr-cnf-compositions/compositions/CANONICAL_JSON/nested.en.v1__full_without_links.json");
Composition composition = OpenEhrJson.Deserialize<Composition>(json);
OpenEhrWriteResponse<Composition> stored = await client.CreateCompositionAsync(ehrId, composition);
Console.WriteLine($"Version uid: {stored.ETag}");

OpenEhrResponse<OpenEhrResultSet> result = await client.ExecuteAqlAsync(
    new OpenEhrAqlQuery("SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c WHERE e/ehr_id/value = $ehr_id")
    {
        Parameters = new Dictionary<string, object> { ["ehr_id"] = ehrId },
    });

foreach (var row in result.Value.Rows)
{
    Console.WriteLine(row[0].GetString());
}
```

`ForTenant` addresses `{root}/tenant/{id}/openehr/v1/`. A non-2xx answer throws `OpenEhrApiException` with the status
code. Authentication, `Prefer`, versions and errors are in the client README.

## 9. Tenants

Tenant 1 and tenant 2 share one database but are separate data spaces: templates, EHRs, compositions and AQL results
of one are never visible to the other.

```powershell
curl.exe -s -o NUL -w "%{http_code}\n" "http://localhost:18080/tenant/1/openehr/v1/ehr/$ehrId"    # 200
curl.exe -s -o NUL -w "%{http_code}\n" "http://localhost:18080/tenant/2/openehr/v1/ehr/$ehrId"    # 404
```

```bash
curl -s -o /dev/null -w "%{http_code}\n" "http://localhost:18080/tenant/1/openehr/v1/ehr/$EHR_ID"    # 200
curl -s -o /dev/null -w "%{http_code}\n" "http://localhost:18080/tenant/2/openehr/v1/ehr/$EHR_ID"    # 404
```

The same AQL query under `/tenant/2/openehr/v1/query/aql` returns `"rows": []`.

Tenant 0 is reserved and never exposed: `/tenant/0/...` answers 404, including `OPTIONS /tenant/0/openehr/v1/`.

```powershell
curl.exe -i "http://localhost:18080/tenant/0/openehr/v1/ehr/$ehrId"
```

```bash
curl -i "http://localhost:18080/tenant/0/openehr/v1/ehr/$EHR_ID"
```

Templates are per tenant too, so a tenant needs its own upload before it can store compositions.

## 10. Run the tests against the stack

The E2E tests in [`test/Ignixa.OpenEhr.E2ETests`](../../test/Ignixa.OpenEhr.E2ETests) drive the running stack through
the client, in tenants 1 and 2:

```shell
dotnet test test/Ignixa.OpenEhr.E2ETests/Ignixa.OpenEhr.E2ETests.csproj
```

They read the server address from `IGNIXA_OPENEHR_E2E_BASEURL` (default `http://localhost:18080`). They are skipped, not
failed, only when no stack is there: connection refused, host not found, network unreachable, or not one byte of a
response from `/health/live` within 2 seconds. Every other outcome fails them with the URL and what was seen: a non-2xx
status (redirects are not followed, so a 3xx fails too), a response that starts and then stalls before its headers are
complete, a malformed or aborted response, a TLS error, or a
`IGNIXA_OPENEHR_E2E_BASEURL` that is set but is not an absolute http(s) URL without user info, query or fragment (an
empty value counts: only an absent variable means the default). The probe and E2E requests connect directly to the configured URL and ignore system and
environment proxy settings. Use an endpoint reachable directly from the test process. They
write data to tenants 1 and 2 (each run uploads its own uniquely named template), so use a stack you do not mind writing
to. To point them elsewhere:

```powershell
$env:IGNIXA_OPENEHR_E2E_BASEURL = "http://localhost:19090"
```

```bash
export IGNIXA_OPENEHR_E2E_BASEURL=http://localhost:19090
```

The FHIR scenarios need the FHIR server as well; their settings are in [step 12](#12-fhir-integration).

## 11. Run the conformance suite

The CNF conformance runner runs the official openEHR conformance suite (Robot Framework) against a server it builds
and starts itself on port 8090, not against this stack. It needs the .NET SDK and Python 3.12:

```shell
python test/conformance/run_cnf.py
```

It writes `docs/conformance-report.md` and `.json`; the current results and the named exceptions are in the
[conformance report](../conformance-report.md), and the options are in
[`test/conformance/README.md`](../../test/conformance/README.md).

## 12. FHIR integration

The server converts between FHIR resources and openEHR compositions with FHIR Connect mappings, and a sync job copies
FHIR resources into openEHR (one way, FHIR to openEHR; see [ADR 2612](../adr/adr-2612-ignixa-openehr-architecture.md)
decision 10). This section writes a blood pressure Observation into FHIR and finds it as a composition in openEHR. Every
request below was run against the stack from step 2; the full contract is in the
[Api README](../../src/Application/Ignixa.OpenEhr.Api/README.md#fhir-connect), not repeated here.

### What the stack runs

- An Ignixa FHIR server (`fhir`), the FHIR system of record and the source. On the host it answers at
  `http://localhost:18081/tenant/1`. It runs with its authorization off, like the openEHR server.
- openEHR tenant 1 has the FHIR Connect engine and the sync job, polling FHIR tenant 1 every 5 seconds. It maps one
  template, `Blood Pressure`, bootstrapped from read-only mounts of the vendored fixtures. Tenant 2 has no FHIR
  integration, so its FHIR Connect routes answer 501.
- `fhir` and `openehr` share a network namespace, held by the `net` service. The sync job refuses a plain `http` source
  unless its host is loopback, and a dev stack has no TLS, so the job reads the source at
  `http://localhost:8081/tenant/1`, which is where `fhir` listens inside the namespace. In production the source is
  `https` on its own host and nothing is shared. Why `net` exists, what a restart does and the image pin are in
  [`deploy/README.md`](../../deploy/README.md#fhir-server-integration-and-sync).

Set variables for this section. `$base` (the openEHR tenant 1 base) is the one from step 3; `$fhir` is the FHIR base as
the host sees it:

```powershell
$base = "http://localhost:18080/tenant/1/openehr/v1"
$fhir = "http://localhost:18081/tenant/1"
$patientId = "bp-demo-1"
```

```bash
BASE=http://localhost:18080/tenant/1/openehr/v1
FHIR=http://localhost:18081/tenant/1
PATIENT_ID=bp-demo-1
```

### Check the FHIR Connect engine

The engine is built at startup from the bootstrap folder. Rebuild it and read the counts:

```powershell
curl.exe -X POST 'http://localhost:18080/tenant/1/admin/fhir-connect/$reload'
```

```bash
curl -X POST 'http://localhost:18080/tenant/1/admin/fhir-connect/$reload'
```

```json
{"engineRegistered":true,"templatesProvisioned":0,"templatesUnchanged":1,"mappingDocumentsLoaded":3,"mappableTemplates":1,"warnings":0}
```

`mappableTemplates` is 1: the `Blood Pressure` template. The OPT was already provisioned at startup, so it counts as
unchanged (the very first start logs 1 provisioned). A tenant without FHIR integration answers 501
(`POST /tenant/2/admin/fhir-connect/$reload`). Keep the single quotes: `$reload` is not a variable.

> **Development only.** `$reload` and the failed-receipts listing below are admin routes. `LocalDemo` admits every
> caller, so they need no token here. With `JwtBearer` they require the `OpenEhrAdmin` policy; see
> [Authentication and tenant authorization](../../src/Application/Ignixa.OpenEhr.Api/README.md#authentication-and-tenant-authorization).

### First sync

**1. Write the Patient and the Observation into FHIR.** Put a Patient with an id you choose, then post a blood pressure
Observation (LOINC panel 85354-9: systolic 125 and diastolic 85 mm[Hg]) whose subject names it. The helper builds the
Observation body from a subject reference; it has no `id` and no `meta`, which the FHIR server assigns:

```powershell
function Get-BpObservation($subject) {
@"
{"resourceType":"Observation","status":"final",
 "code":{"coding":[{"system":"http://loinc.org","code":"85354-9","display":"Blood pressure panel with all children optional"}],"text":"Blood pressure"},
 "subject":{"reference":"$subject"},
 "effectiveDateTime":"2024-05-01T09:30:00+02:00",
 "component":[
  {"code":{"coding":[{"system":"http://loinc.org","code":"8480-6"}]},"valueQuantity":{"value":125,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}},
  {"code":{"coding":[{"system":"http://loinc.org","code":"8462-4"}]},"valueQuantity":{"value":85,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}]}
"@
}

@"
{"resourceType":"Patient","id":"$patientId","name":[{"family":"Demo"}]}
"@ | curl.exe -i -X PUT "$fhir/Patient/$patientId" -H "Content-Type: application/fhir+json" --data-binary "@-"

Get-BpObservation "Patient/$patientId" | curl.exe -i -X POST "$fhir/Observation" -H "Content-Type: application/fhir+json" --data-binary "@-"
```

```bash
bp_observation() {
  cat <<EOF
{"resourceType":"Observation","status":"final",
 "code":{"coding":[{"system":"http://loinc.org","code":"85354-9","display":"Blood pressure panel with all children optional"}],"text":"Blood pressure"},
 "subject":{"reference":"$1"},
 "effectiveDateTime":"2024-05-01T09:30:00+02:00",
 "component":[
  {"code":{"coding":[{"system":"http://loinc.org","code":"8480-6"}]},"valueQuantity":{"value":125,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}},
  {"code":{"coding":[{"system":"http://loinc.org","code":"8462-4"}]},"valueQuantity":{"value":85,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}]}
EOF
}

curl -i -X PUT "$FHIR/Patient/$PATIENT_ID" -H "Content-Type: application/fhir+json" \
  -d '{"resourceType":"Patient","id":"'"$PATIENT_ID"'","name":[{"family":"Demo"}]}'

bp_observation "Patient/$PATIENT_ID" | curl -i -X POST "$FHIR/Observation" -H "Content-Type: application/fhir+json" --data-binary @-
```

Both answer `201 Created` for a new resource. The Observation's `Location` header ends with its server-assigned id (32
hex characters) and `/_history/1`. The subject is the relative reference `Patient/{id}`; see
[Patient references](#patient-references) for the other forms.

**2. Wait a few seconds.** The sync job runs 5 seconds after the previous run ended and reads the FHIR history up to 2
seconds before now. About 6 seconds from the write to the EHR is typical; allow 15 to 20.

**3. Find the EHR by its subject.** The job created an EHR for the Patient and linked it with the subject's external
reference: namespace `http://localhost:8081/tenant/1`, scheme `fhir`, id the Patient's id.

```powershell
curl.exe "$base/ehr?subject_id=$patientId&subject_namespace=http%3A%2F%2Flocalhost%3A8081%2Ftenant%2F1"
```

```bash
curl "$BASE/ehr?subject_id=$PATIENT_ID&subject_namespace=http%3A%2F%2Flocalhost%3A8081%2Ftenant%2F1"
```

The answer is 200 with the EHR. Keep its id for the next step:

```powershell
$bpEhrId = (Invoke-RestMethod "$base/ehr?subject_id=$patientId&subject_namespace=http%3A%2F%2Flocalhost%3A8081%2Ftenant%2F1").ehr_id.value
```

```bash
BP_EHR_ID=...      # the ehr_id.value of the answer
```

A 404 means the job has not run since the write (wait and ask again), or the Patient reference was not linkable (see
[Patient references](#patient-references)).

The `subject_namespace` is `http://localhost:8081/tenant/1`, **not** the `18081` URL you wrote to. It is the tenant's
`SourceBaseUrl`, the source as the sync job sees it through the shared namespace, and it is the namespace of every EHR
subject the job and `$commit` create. Asking with the `18081` URL finds nothing.

**4. Query the composition.** The job committed the Observation as a `Blood Pressure` composition in that EHR:

```powershell
@"
{
  "q": "SELECT c/uid/value AS uid, c/name/value AS name, c/archetype_details/template_id/value AS template FROM EHR e CONTAINS COMPOSITION c WHERE e/ehr_id/value = `$ehr_id",
  "query_parameters": { "ehr_id": "$bpEhrId" }
}
"@ | curl.exe -X POST "$base/query/aql" -H "Content-Type: application/json" --data-binary "@-"
```

```bash
curl -X POST "$BASE/query/aql" -H "Content-Type: application/json" \
  -d '{"q":"SELECT c/uid/value AS uid, c/name/value AS name, c/archetype_details/template_id/value AS template FROM EHR e CONTAINS COMPOSITION c WHERE e/ehr_id/value = $ehr_id","query_parameters":{"ehr_id":"'"$BP_EHR_ID"'"}}'
```

One row per composition (a second run of this section against the same Patient adds a second one):

```json
"rows": [["<uuid>::ignixa-openehr::1", "Blood Pressure", "Blood Pressure"]]
```

Read the composition by that uid, as in step 6, and look at its `feeder_audit`: the `FEEDER_AUDIT` records where it came
from. Its `originating_system_audit.system_id` is the source base (`http://localhost:8081/tenant/1`), its `subject` is
the Patient the composition was committed for (the same `PARTY_SELF` with the external reference as the EHR subject), and
its `originating_system_item_ids` holds one `DV_IDENTIFIER` of type `fhir-resource` whose `id` is
`Observation/{observation id}/_history/1`. That is how a later version of the Observation finds and updates this
composition. The sync job also records the entry's instant there.

```powershell
$compositionUid = "<uuid>::ignixa-openehr::1"      # replace with the uid from your row
curl.exe "$base/ehr/$bpEhrId/composition/$compositionUid"
```

```bash
COMPOSITION_UID=<uuid>::ignixa-openehr::1          # replace with the uid from your row
curl "$BASE/ehr/$BP_EHR_ID/composition/$COMPOSITION_UID"
```

### Direct `$commit`

The sync job is one way to put a FHIR resource into openEHR; `$commit` is the other. It takes the resource in the
request, converts it with the template named in `templateId` and commits it as the sync job would, without reading the
FHIR server:

```powershell
Get-BpObservation "Patient/$patientId" | curl.exe -i -X POST 'http://localhost:18080/tenant/1/fhir-connect/$commit?templateId=Blood%20Pressure' -H "Content-Type: application/fhir+json" --data-binary "@-"
```

```bash
bp_observation "Patient/$PATIENT_ID" | curl -i -X POST 'http://localhost:18080/tenant/1/fhir-connect/$commit?templateId=Blood%20Pressure' -H "Content-Type: application/fhir+json" --data-binary @-
```

The answer is `201 Created` for a new composition (`200` for an update or a replay) with a Parameters resource: `ehr_id`,
`composition_uid`, `status` (`created`) and `receiptRecorded`. The body above has no `id` or version, so `receiptRecorded`
is `false`, the answer carries a warning that the commit is not idempotent, and sending it again creates another
composition in the same EHR. A resource with an `id` and a `meta.versionId` is recorded in a receipt and a second commit
of the same version is a replay. `$commit` trusts its caller to speak for the FHIR source: it files the resource under
the Patient it names without asking the FHIR server whether that Patient exists, so it is for the source (or a test
that plays it), not for end users.

> **Submit versions in order.** `$commit` is unordered in v0.1. Unlike the sync job, it does not compare the version it
> commits with the composition's stored source version, and its `FEEDER_AUDIT` records no instant. So it may replace a
> newer version the sync job committed: `$commit` of `Observation/bp` version 2 after the job committed version 3 makes
> version 2 the latest composition. A later sync run that reads version 3 finds its receipt committed and replays it,
> writing nothing, so the re-read does not repair the composition. It is replaced only by a newer source version (one
> the job applies, ordered against version 2's version id as a number since `$commit` recorded no instant, and failed
> as unorderable when either id is not an integer; or another `$commit`). Ordering `$commit` against the stored
> `FEEDER_AUDIT` is follow-up F178. See
> the "Order" paragraph of [`$commit`](../../src/Application/Ignixa.OpenEhr.Application/README.md#commit-commitfhircommand).

`$toopenehr` and `$tofhir` are the conversions without a commit (Api README,
[FHIR Connect](../../src/Application/Ignixa.OpenEhr.Api/README.md#fhir-connect); contract in the Application README,
[`$commit`](../../src/Application/Ignixa.OpenEhr.Application/README.md#commit-commitfhircommand)).

### Patient references

openEHR links a resource to its Patient only when the reference names the tenant's source, `http://localhost:8081/tenant/1`.
So `subject.reference` is one of:

| `subject.reference` | Result |
| --- | --- |
| `Patient/{id}` (relative) | linked: taken to be on the source |
| `http://localhost:8081/tenant/1/Patient/{id}` | linked: the absolute form of the source |
| `http://localhost:18081/tenant/1/Patient/{id}` | **not linked**: another FHIR server as far as openEHR is concerned |

The third form is the same server through the host port, and the FHIR server stores it as written (201), but openEHR
reads the base `http://localhost:18081/tenant/1` as a different server. `$toopenehr` converts the entries unlinked
(`PARTY_SELF` with no external reference) with the warning `The source's Patient belongs to another FHIR server, so the
entries are not linked to it.`; `$commit` answers 422 `The FHIR source's Patient belongs to another FHIR server.`; the
sync job refuses the version and no EHR appears. Use the relative form when you write to FHIR from outside the stack.
The reasoning, and what `Fhir__BaseUri` does and does not change, is in
[`deploy/README.md`](../../deploy/README.md#fhir-server-integration-and-sync).

### Failed receipts

A version the sync job cannot commit is retried until `MaxAttempts` (2 in this stack) and then recorded as a failed
receipt, so the job moves on. The usual cause is a dangling Patient: an Observation whose subject the FHIR server does
not have (it accepts the reference, 201):

```powershell
Get-BpObservation "Patient/no-such-patient" | curl.exe -i -X POST "$fhir/Observation" -H "Content-Type: application/fhir+json" --data-binary "@-"
```

```bash
bp_observation "Patient/no-such-patient" | curl -i -X POST "$FHIR/Observation" -H "Content-Type: application/fhir+json" --data-binary @-
```

About 10 seconds later it is listed:

```powershell
curl.exe "http://localhost:18080/tenant/1/admin/fhir-sync/failed-receipts"
```

```bash
curl "http://localhost:18080/tenant/1/admin/fhir-sync/failed-receipts"
```

```json
{"receipts":[{"resourceType":"Observation","id":"<observation id>","versionId":"1","attempts":2,"lastError":"The FHIR source has no Patient the resource names (404 or 410)."}],"next":null}
```

With nothing failed it is `{"receipts":[],"next":null}`. Receipts stay across runs and are keyed by the FHIR id, so
filter by the id of the Observation you posted. The route is **admin-only** (`OpenEhrAdmin`; `LocalDemo` admits it in
this dev stack) and pages with `limit` and `after`; see
[Failed receipts](../../src/Application/Ignixa.OpenEhr.Api/README.md#failed-receipts). An Observation that references the
`18081` form fails with a different `lastError` (`The FHIR resource version was refused: not admitted, no Patient of
this source, or not conformant to the template.`). The sync job and its log lines (one
`FHIR sync run of tenant 1: ...` per run) are in the
[FHIR sync job](../../src/Application/Ignixa.OpenEhr.Api/README.md#fhir-sync-job) section.

### Tenant language

Each FHIR integration tenant has a `Language` (`OpenEhr:FhirIntegration:Tenants[i]:Language`, the environment variable
`OpenEhr__FhirIntegration__Tenants__0__Language` in `compose.yaml`; default `en`). It is the language of the compositions
the integration builds, and it **must be a language of the tenant's templates**. If it is not, the composition builder
refuses the composition: a fatal `template-constraint` issue at `/name`, and nothing converts. The stack uses `en`, the
language of the Blood Pressure OPT. Check a template's language in its `<language>` element:

```powershell
Select-String -Path "vendor/openfhir-fixtures/blood_pressure/Blood Pressure.opt" -Pattern "<language>" -Context 0,4 -List
```

```bash
grep -m1 -A4 "<language>" "vendor/openfhir-fixtures/blood_pressure/Blood Pressure.opt"
```

The `<code_string>` it shows is `en`. If you bootstrap templates in another language, set the tenant's `Language` to it
(an ISO 639-1 code, two lower-case letters). The other options are in the Application README,
[Configuration](../../src/Application/Ignixa.OpenEhr.Application/README.md#configuration-openehrfhirintegration).

### Bootstrap folder on Kubernetes

The stack mounts the bootstrap tree as bind mounts. On Kubernetes, do not mount a ConfigMap or Secret directly as the
bootstrap folder. Bootstrap refuses links, and a ConfigMap or Secret volume projects its files as links (`file` is a
link to `..data/file`, and `..data` is a link to a timestamped folder), so startup fails with `FHIR Connect bootstrap of
tenant 1 failed`. Instead copy the tree into an `emptyDir` with an init container that dereferences links (`cp -rL`), and
point `BootstrapPath` at the copy; or use a volume type that holds regular files. A `subPath` mount of a single file is a
regular file, but it does not receive ConfigMap updates. Keep the trust model: the copied tree must be writable only by
the operator. The full note, with a manifest sketch, is in
[`deploy/README.md`](../../deploy/README.md#bootstrap-folder).

### Run the FHIR E2E tests

The FHIR scenarios are part of the E2E project:

```shell
dotnet test test/Ignixa.OpenEhr.E2ETests
```

They read two more settings, besides `IGNIXA_OPENEHR_E2E_BASEURL`:

| Variable | Default | Meaning |
| --- | --- | --- |
| `IGNIXA_OPENEHR_E2E_FHIR_BASEURL` | `http://localhost:18081/tenant/1` | The FHIR server's tenant base, as the test process reaches it. |
| `IGNIXA_OPENEHR_E2E_FHIR_SOURCEBASE` | `http://localhost:8081/tenant/1` | The source base as openEHR sees it (the EHR subject namespace). |

When the openEHR stack is unreachable, every E2E test is skipped with a reason. When only the FHIR endpoint is
unreachable, only the `[E2EFhirFact]` scenarios are skipped: the three sync scenarios, the failed-receipt scenario and
the `$commit` test through the host-facing FHIR port. The `$reload` test, the other `$commit` tests and the tenant 2 and
limit tests need only openEHR and still run. A setting that is set but invalid (`IGNIXA_OPENEHR_E2E_FHIR_SOURCEBASE` included)
or a server that answers but is not healthy fails the tests instead of skipping them. As for the openEHR URL (step
10), they connect directly to the configured URLs and ignore system and environment proxy settings. They write Patients
and Observations to FHIR tenant 1 and compositions to openEHR tenant 1, so use a stack you do not mind writing to.

## 13. Stop and clean up

```shell
docker compose -f deploy/compose.yaml --env-file deploy/.env down        # stop and remove the containers; the data stays
docker compose -f deploy/compose.yaml --env-file deploy/.env down -v     # also DELETE the database volume (all data)
```

`up` after a plain `down` finds the data again. Add `-p <name>` to every command to run the stack under another
project name.

## 14. Troubleshooting

- **Port already in use** (`bind: address already in use`): set `OPENEHR_HTTP_PORT`, `FHIR_HTTP_PORT` or
  `OPENEHR_SQL_PORT` in `deploy/.env`, then `up` again. Use the new port in the URLs above. If you change
  `FHIR_HTTP_PORT`, set `IGNIXA_OPENEHR_E2E_FHIR_BASEURL` to match (step 12).
- **Build fails restoring packages** (`NU1301`, TLS or connection errors): the build container cannot reach
  `api.nuget.org`, often behind a TLS-intercepting proxy. Set `NUGET_SOURCE` in `deploy/.env` to a NuGet proxy or
  mirror that is reachable from containers and carries every package in `Directory.Packages.props`, then run
  `up -d --build` again.
- **`MSSQL_SA_PASSWORD` is required** (compose stops at once): `deploy/.env` is missing, or the variable is empty, which
  is how `.env.example` ships it. If the file does not exist, copy `deploy/.env.example` to it as in step 2, then set a
  password. If it already exists, the copy step does nothing, so add or fix `MSSQL_SA_PASSWORD` in the existing file.
- **`config-check` exits 1** (`... is invalid`, or `OPENEHR_SQL_DATABASE and IGNIXA_FHIR_SQL_DATABASE must name different
  databases.`): `OPENEHR_SQL_DATABASE`, `IGNIXA_FHIR_SQL_DATABASE` or `MSSQL_SA_PASSWORD` in `deploy/.env` breaks its
  rules: each database name is 1 to 64 letters, digits or underscores starting with a letter, and the two names differ
  (ignoring case); the password is 8 to 128
  printable ASCII characters without spaces, excluding `;` `'` `"` `{` `}` `$`. The message names the variable and never
  prints its value. Fix `deploy/.env` and run `up` again; `config-check` runs before SQL Server, so nothing else has
  started.
- **`sqlserver` never gets healthy**: SQL Server needs about 2 GB of memory (give Docker 4 GB) and rejects passwords that
  fail its complexity policy. Read `docker compose -f deploy/compose.yaml --env-file deploy/.env logs sqlserver`.
- **Login fails after you changed `MSSQL_SA_PASSWORD`**: SQL Server keeps the password it first initialised the volume
  with. Put the old password back, or run `down -v` (deletes the data) and start again.
- **`openehr` exits at startup**: read `docker compose -f deploy/compose.yaml --env-file deploy/.env logs openehr`.
  Database failures are logged as error numbers only (18456 login failed, 4060 cannot open the database).

More in [`deploy/README.md`](../../deploy/README.md#troubleshooting).
