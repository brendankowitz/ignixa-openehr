# Getting started with the compose stack

This guide starts the reference deployment (SQL Server and the Ignixa openEHR server, in docker compose) and takes you
through the first template, EHR, composition and AQL query. Every command was run against a stack started as described
in step 2.

> **Development and local use only.** The stack runs with `OpenEhr__Authentication__Mode=LocalDemo`: there is no token
> and no tenant authorization, and every request runs as a fixed `local-demo` principal. It also uses the SQL Server
> `sa` login with a password from an env file. Do not expose it to a network or put real data in it. For production
> authentication (`JwtBearer`) see [Authentication and going to production](../../deploy/README.md#authentication-and-going-to-production)
> and [Authentication and tenant authorization](../../src/Application/Ignixa.OpenEhr.Api/README.md#authentication-and-tenant-authorization).

## 1. What you get and what you need

The stack runs the openEHR REST API 1.1 (templates, EHR, EHR_STATUS, compositions, contributions and AQL) on SQL Server,
with two tenants (1 and 2) and AQL enabled. Data is kept in a docker volume until you delete it.

You need:

- Docker Desktop, or Docker Engine with the Compose v2 plugin (`docker compose`).
- About 4 GB of memory available to Docker: SQL Server needs roughly 2 to 3 GB.
- A clone of this repository. Run every command from its root.
- Optional: the .NET 10 SDK (`global.json`) for the client example (step 8) and the E2E tests (step 10), and Python 3.12
  for the conformance runner (step 10).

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
intercepts TLS); see [Troubleshooting](#13-troubleshooting).

**Build and start.**

```shell
docker compose -f deploy/compose.yaml --env-file deploy/.env up -d --build --wait
```

The first build takes a few minutes. `--wait` returns when `sqlserver` and `openehr` are healthy and the one-shot
services have exited with 0. Check the state:

```shell
docker compose -f deploy/compose.yaml --env-file deploy/.env ps -a
```

| Service | What it does | Expected state |
| --- | --- | --- |
| `config-check` | One-shot, no network: validates `OPENEHR_SQL_DATABASE` and `MSSQL_SA_PASSWORD` before SQL Server initialises its volume. | `Exited (0)` |
| `sqlserver` | SQL Server 2022, data in the volume `sqlserver-data`. Published on `127.0.0.1:14333`. | `Up (healthy)` |
| `db-init` | One-shot: creates the database if it is missing (the server never creates it). | `Exited (0)` |
| `openehr` | The openEHR server (`Ignixa.OpenEhr.Web`), tenants 1 and 2, AQL on, schema applied on startup. Published on `127.0.0.1:18080`. | `Up (healthy)` |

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

`GET {base}/definition/template/adl1.4/nested.en.v1` returns the OPT XML itself.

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

The answer is a RESULT_SET (abridged; if you did the update in step 6 the row shows `...::2`, the latest version):

```json
{
  "meta": { "_type": "RESULT_SET", "resultsize": 1, "_schema_version": "1.1.0", "...": "..." },
  "q": "SELECT c/uid/value AS composition_uid, ...",
  "columns": [
    { "name": "composition_uid", "path": "/uid/value" },
    { "name": "name", "path": "/name/value" }
  ],
  "rows": [
    ["d8c5d8ea-8825-4851-8ffa-c8c38f8d4451::ignixa-openehr::2", "Nesting"]
  ]
}
```

Columns without an `AS` alias are named `#0`, `#1` and so on. Paging (`offset`, `fetch`), the `openehr-ehr-id` header
and the limits are in the [Api README](../../src/Application/Ignixa.OpenEhr.Api/README.md#aql).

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
failed, only when no stack is there: connection refused, host not found, network unreachable, or no status line from
`/health/live` within 2 seconds. Every other outcome fails them with the URL and what was seen: a non-2xx status
(redirects are not followed, so a 3xx fails too), a malformed or aborted response, a TLS error, or a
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

The CNF conformance runner runs the official openEHR conformance suite (Robot Framework) against a server it builds
and starts itself on port 8090, not against this stack. It needs the .NET SDK and Python 3.12:

```shell
python test/conformance/run_cnf.py
```

It writes `docs/conformance-report.md` and `.json`; the current results and the named exceptions are in the
[conformance report](../conformance-report.md), and the options are in
[`test/conformance/README.md`](../../test/conformance/README.md).

## 11. Stop and clean up

```shell
docker compose -f deploy/compose.yaml --env-file deploy/.env down        # stop and remove the containers; the data stays
docker compose -f deploy/compose.yaml --env-file deploy/.env down -v     # also DELETE the database volume (all data)
```

`up` after a plain `down` finds the data again. Add `-p <name>` to every command to run the stack under another
project name.

## 12. FHIR integration

This section is added with the FHIR integration (Ignixa FHIR in the compose stack and `$toopenehr`/`$tofhir`); see
[ADR 2612](../adr/adr-2612-ignixa-openehr-architecture.md) decision 10.

## 13. Troubleshooting

- **Port already in use** (`bind: address already in use`): set `OPENEHR_HTTP_PORT` or `OPENEHR_SQL_PORT` in
  `deploy/.env`, then `up` again. Use the new port in the URLs above.
- **Build fails restoring packages** (`NU1301`, TLS or connection errors): the build container cannot reach
  `api.nuget.org`, often behind a TLS-intercepting proxy. Set `NUGET_SOURCE` in `deploy/.env` to a NuGet proxy or
  mirror that is reachable from containers and carries every package in `Directory.Packages.props`, then run
  `up -d --build` again.
- **`MSSQL_SA_PASSWORD` is required** (compose stops at once): `deploy/.env` is missing, or the variable is empty, which
  is how `.env.example` ships it. If the file does not exist, copy `deploy/.env.example` to it as in step 2, then set a
  password. If it already exists, the copy step does nothing, so add or fix `MSSQL_SA_PASSWORD` in the existing file.
- **`config-check` exits 1** (`... is invalid`): `OPENEHR_SQL_DATABASE` or `MSSQL_SA_PASSWORD` in `deploy/.env` breaks its
  rules: the database name is 1 to 64 letters, digits or underscores starting with a letter; the password is 8 to 128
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
