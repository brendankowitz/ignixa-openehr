# openEHR CNF Robot conformance runner

Runs the CORE suites of the official openEHR conformance suite
([specifications-CNF](https://github.com/openEHR/specifications-CNF), an EHRbase-derived Robot Framework suite) against
this repository's server and writes a report. The suites cover template provisioning, EHR, EHR_STATUS, COMPOSITION and
CONTRIBUTION. The separate STANDARD configuration runs the upstream stored-query, AQL and DIRECTORY suites; the
upstream simplified-format tests remain in the COMPOSITION suite. The reports provide evidence for
[ADR 2613](../../docs/adr/adr-2613-competitive-cdr-fhir-bridge.md):
named exclusions explain what the upstream suite did not prove; unclassified failures remain failures. The runner
also verifies that tenant 0 is unreachable.

It is not a .NET project (it has no csproj) and is not part of `dotnet test`.

## Prerequisites

- The .NET SDK named in `global.json` (the runner builds and starts `Ignixa.OpenEhr.Web`).
- Python 3.12 on `PATH` (used to create `test/conformance/.venv`, which the runner manages itself).
- Network access to a Python package feed on the first run (the pinned requirements are installed once; they are
  reinstalled, on every start, when the hash of `requirements.txt` differs from the installed one, also when
  `.venv/Scripts/python run_cnf.py` is started directly).
- A short checkout path on Windows: the staged tree must stay below 250 characters per path (see "Path length").

## Usage

```powershell
python test/conformance/run_cnf.py
```

The first run creates `test/conformance/.venv`, installs `requirements.txt` (re-installing when its SHA-256 differs
from `.venv/.requirements.sha256`) and re-runs itself with the venv interpreter. A run then:
builds the Web project, stages a run directory, starts the server, checks that tenant 0 is unreachable, runs Robot once
per top-level CORE suite, stops the server, checks tenant isolation, and writes `docs/conformance-report.json` and
`docs/conformance-report.md`. The generated reports are not committed automatically.

Exit code: `0` when no test has outcome `fail` and every runner check passed, in the primary run and every variant
run; `1` otherwise; `2` for runner or setup
errors (bootstrap, package install, filesystem or subprocess failures, server did not start, Robot data error, Robot
results that do not cover exactly the staged tests, incomplete run evidence on `--report-only`, `--variant` without
`--report-only` or a variant of another server commit, invalid configuration
or named exceptions, a `--loglevel` above INFO, staged path too long).

| Option | Meaning |
| --- | --- |
| `--suite <id>` | Run only this suite (repeatable): `I_DEFINITION_ADL14`, `I_EHR_SERVICE`, `I_EHR_STATUS`, `I_EHR_COMPOSITION`, `I_EHR_CONTRIBUTION`. |
| `--port <n>` | Server port (default 8090). The run fails fast if it is already in use. |
| `--storage InMemory\|SqlServer` | Storage provider (default `InMemory`), see "SQL Server". |
| `--sqlserver-env <VAR>` | Environment variable that holds the SQL Server connection string (default `IGNIXA_OPENEHR_CNF_SQLSERVER`). |
| `--compat Key=Value` | Compatibility setting under `OpenEhr:` (repeatable), see "Compatibility settings". |
| `--enable-aql` | Enable the server's AQL endpoints (`OpenEhr:Api:Aql:Enabled=true`; same as `"aqlEnabled": true` in `conformance.json`); recorded in the report as `server.aqlEnabled`. |
| `--configuration Debug\|Release` | `dotnet build` configuration (default `Release`). |
| `--no-build` | Skip `dotnet build` (the DLL must already exist). |
| `--no-layout-shim` | Disable adaptation RA-4. |
| `--keep-work` | Keep the staged `robot/` tree. By default it is deleted after the report is written; `results/` (logs, `output.xml`), `server.log` and `run.json` always stay. |
| `--report-only <stage dir>` | Rebuild the report from an existing run directory without starting anything. To iterate on named exceptions for an official report, commit the registry changes locally first. |
| `--variant <run dir>` | Only with `--report-only` (repeatable): add another completed run of the same server commit, for example SQL Server with AQL on, as a labelled variant run; see "Variant runs". |
| `--write-evidence <exception id>` | Only with `--report-only <run dir>` (and without `--variant`): regenerate that named exception's NOT RUN evidence file from the run; no report is written. See "Named exceptions". |
| `--loglevel <level>` | Robot log level (default `DEBUG`). Only `TRACE`, `DEBUG` or `INFO` (optionally `LEVEL:DEFAULT`) are accepted; anything above INFO (`WARN`, `ERROR`, `NONE`) stops the run with exit code 2, because vacuous-pass detection and the tenant evidence read messages Robot records only at INFO or lower. |
| `--config <file>` | Alternative runner configuration (default `conformance.json`). |

Settings live in `conformance.json`: the pinned CNF commit, vendor folders, the ordered suites, the port, the system id
(`ignixa-openehr-cnf`), storage, compatibility settings, the base path template, the report paths and the optional
`aqlEnabled` (default `false`).

Run STANDARD separately with its own database connection string (see "SQL Server"):

```powershell
python test/conformance/run_cnf.py --config test/conformance/standard.json
```

STANDARD defaults to SQL Server with AQL enabled and `TemplateUpload:Reupload=Reject`. It reads
`standard-exceptions.json` and writes `docs/conformance-report.standard.json` and
`docs/conformance-report.standard.md` without overwriting CORE. Use `--suite` for individual STANDARD suite IDs
(`I_DEFINITION_QUERY`, `I_QUERY_SERVICE`, `I_EHR_DIRECTORY`).

## What is staged where

Test data is split across three vendor folders at the same CNF commit:

- `vendor/openehr-cnf-robot/robot/**`: the suites, resources, libraries and the remaining test data sets.
- `vendor/openehr-cnf-templates/{valid_templates,invalid_templates}/**`
- `vendor/openehr-cnf-compositions/{compositions,contributions,data_load,ehr,query}/**`

Each run creates `test/conformance/.work/<run-id>/` (run id `MMDDTHHMMSS`, UTC, kept short because of path length):

```text
.work/<run-id>/
  robot/                      copy of vendor/openehr-cnf-robot/robot, with the two sibling folders' data directories
                              overlaid into robot/_resources/test_data_sets/ (their LICENSE, SOURCE.md and dotfiles are
                              not copied; an overlay that would overwrite a file with different bytes fails the run)
  results/<suite>/            output.xml, log.html, report.html, console.txt per top-level suite
  server.log                  server stdout and stderr
  tenants.json, run.json      tenant map and run metadata (what --report-only reads)
```

Robot runs with the stage as its working directory, so the suites' hard-coded `${EXECDIR}/robot/_resources/...` paths
resolve. Upstream tests write temporary files into `test_data_sets`, which is why `vendor/` is never the working
directory and is never modified.

### Path length

Before copying anything, the runner computes the longest planned absolute path (vendored tree plus the overlays) and
measures the staged tree again afterwards. On Windows, more than 250 characters is an error (exit 2) that names the
path, because the tools involved fail on paths near 260. The STANDARD query fixtures are staged even for CORE; use a
short checkout root such as `C:\src\ignixa-openehr` (33 characters or fewer with the default staging layout).

## Runner adaptations

The upstream suites are EHRbase-flavoured. The runner adapts them from outside, never by editing vendored files. Each
adaptation has an id and is listed in the report under `runner.adaptations`.

| Id | Adaptation | Why |
| --- | --- | --- |
| RA-1 | Variable file `ignixa_variables.py` (`--variablefile`, which outranks the suite's `sut_config.py` import): `SECURITY_AUTHTYPE=NONE`, `AUTHORIZATION={}` (LocalDemo needs no header), `NODENAME`/`CREATING_SYSTEM_ID` = the configured system id, `CONTROL_MODE=NONE` (remote SUT), and the data-set path variables. Every EHRbase-only URL that upstream's `sut_config.py` defines with a host points at a host under the RFC 6761 reserved top-level domain `.invalid`, which never resolves: `ECISURL` (`http://ecis-not-supported.invalid/ehrbase/rest/ecis/v1`), `ADMIN_BASEURL` (`http://admin-not-supported.invalid/ehrbase/rest/admin`), `HEARTBEAT_URL` (`http://heartbeat-not-supported.invalid/`), `KEYCLOAK_URL`, `KC_AUTH_URL`, `KC_ACCESS_TOKEN_URL` and `JWT_ISSUERURI` (`http://keycloak-not-supported.invalid/auth...`). A test checks the list against the vendored `sut_config.py`. | Upstream builds the data-set paths from `${PROJECT_ROOT}/tests/robot/...`, which is wrong after upstream's own relocation. The EHRbase-only URLs default to `http://localhost:8080/ehrbase/...` and `http://localhost:8081/auth`; the FLAT tests call the ECIS URL, and no request may reach any server (it fails on name resolution instead, whatever listens on this machine). `BASEURL`/`BASE_URL` are deliberately not set here, see RA-3. |
| RA-2 | Pre-run modifier `ignixa_prerun.py` removes only the suite setups and teardowns `startup SUT` and `shutdown SUT`. The number removed is reported. | They control EHRbase's docker and postgres, parse an EHRbase `pom.xml` and expect an EHRbase-only heartbeat body. Other setups and teardowns (including `restart SUT`, a no-op with `CONTROL_MODE=NONE`) stay. |
| RA-3 | Tenant per leaf suite file: `ignixa_tenants.py` (a pre-run modifier) defines `${BASEURL}` and `${BASE_URL}` in each leaf file's own variable table. Leaf files with tests get consecutive tenants in sorted staged-path order, over all configured suites (so ids do not change with `--suite`), starting at `1` for the in-memory store. With `--storage SqlServer` the first id is drawn at random with `secrets` from `[1,000,000, 2,000,000,000 - N]`, because SQL Server keeps tenant data between runs and the runner never deletes data; before any suite runs the runner checks that every tenant in the range lists no templates (see "SQL Server"). The first id is recorded in `run.json`, in the RA-3 entry (`firstTenantId`) and in the `tenant-isolation` detail. | State left by one leaf must not affect another. Tests in the same leaf still share state: duplicate ADL 1.4 template uploads must return 409 (NE-010 and NE-013). A listener cannot set the tenant URL: Robot runs imports before the listener, and `Library REST ${BASE_URL}` fixes its URL at import. The suite's own variable table is read before imports, so the value reaches the library too. |
| RA-4 | Layout shim (on by default, `--no-layout-shim` disables it). For a literal `Resource` import of the form `../_resources/...` that does not resolve, whose target exists under the staged `robot/_resources`, a stub file is written at the missing path that imports the real file. The affected files are listed in the report. | Upstream moved the `I_DEFINITION_ADL14/<sub>/` leaf files one level deeper without fixing their imports (`Resource ../_resources/keywords/template_opt1.4_keywords.robot` resolves to `I_DEFINITION_ADL14/_resources/...`, which does not exist; evidence: specifications-CNF `239dfb4`, `I_DEFINITION_ADL14/upload_opt/I_DEFINITION_ADL14.upload_opt-valid_opt.robot:39`). |
| RA-5 | For `I_QUERY_SERVICE`, load each leaf's upstream query data over HTTP into the leaf's own tenant. Use the upstream blueprint and seeding keywords, with staged data paths. Disable shared PostgreSQL dump/restore and explicitly skip the dump-only cleanup case. | The upstream cache refers to a global Docker container and fixed `/tmp` paths; it cannot be trusted to hold the current tenant's data or used with this SQL Server runner. No query, expected result, or response assertion is changed. |

RA-4 conditions: stubs are written only into the staged tree; it applies only to suites in `layoutShim.allowedSuites`
of `conformance.json` (currently `I_DEFINITION_ADL14`), which may only name a subset of the ceiling
`{I_DEFINITION_ADL14}` fixed in code (`layout_shim.RA4_SUITE_CEILING`): a configuration naming any other suite exits
2 at startup, and `plan_layout_shim` checks the ceiling again itself; if the same conditions are met in any other suite the run
fails with exit code 2 naming the suite and file, so the shim cannot spread silently; any other unresolved import is
reported, not fixed. The stub imports the real file by a relative path instead of copying `_resources`, so no suite sees
two copies of the same keyword or library files and no test data is duplicated.

### Tenant-per-file isolation

The server runs with `OpenEhr:Tenancy:Mode=MultiTenant` and one tenant per leaf suite file (103 in CORE at the pinned commit).
After the run, the check `tenant-isolation` reads the requests Robot logged in `output.xml` and fails if a leaf file
sent any request to a tenant other than its own. Only real requests count: messages logged inside a keyword of an
HTTP client library, identified by the enclosing keyword's library name in `output.xml` (RequestsLibrary, which
upstream imports `WITH NAME R`, and RESTinstance, imported as `REST`; the urllib3 and http.client debug lines are
logged under their keywords). A message from BuiltIn `Log` or any other library never counts, whatever its text.
Within those, only the exact, anchored log formats
of the `send: b'<METHOD> /tenant/<n>/... HTTP/1.1\r\nHost: <host:port>\r\n...` debug line (it carries only a path, so
the `Host` header that http.client always sends first gives the host; a send line without it is skipped), urllib3's
`http://host:port "<METHOD> /tenant/<n>/... HTTP/1.1" <status>` line, RequestsLibrary's `<METHOD> Request :
url=http://host:port/tenant/<n>/...` message, and RESTinstance's request JSON (parsed; only `request.url` counts, never
a response body); `Creating Session using ... url=...` lines, responses and any other text that merely mentions a
tenant path never match. A request is evidence only when its authority (`scheme://host:port`) is exactly the runner's
server (`http://127.0.0.1:<port>`) and its path starts with `/tenant/<n>/openehr/v1`. A request to any other host
(for example EHRbase's ECIS URL, see RA-1) is never evidence; the check's detail reports them as `foreign-host
requests: N`. The check fails when a request goes to a foreign tenant, when no request is found at all, and when a
leaf file with at least one passed test made no request (a passing conformance test must have exercised the server).
Leaf files with no request and no pass are listed in the check's detail (informational).

### Runner checks

- `tenant-zero-unreachable`: with the server running, `OPTIONS /tenant/0/openehr/v1/`, `GET /tenant/0/openehr/v1/ehr/<uuid>`,
  `POST /tenant/0/openehr/v1/ehr` and `GET /tenant/00/openehr/v1/ehr/<uuid>` must all answer 404, and the positive
  control `OPTIONS` on the run's first served tenant (tenant 1 unless SQL Server) must answer 200 (otherwise the check
  fails, it does not pass).
- `tenant-isolation`: see above.

The runner's own requests (readiness, `tenant-zero-unreachable`, the SQL Server preflight) use a urllib opener with an
empty `ProxyHandler`, so no proxy from the environment or the Windows registry is ever used for them.

After each suite the runner also checks that Robot's results hold exactly the staged tests: every test of the staged
leaf files, parsed with `robot.api.TestSuiteBuilder` after the runner's pre-run modifiers (RA-2's in its no-logging
mode, so the removal count is not doubled). A missing test (for example one filtered out by Robot options) or an extra
one stops the run with exit code 2. The verified inventory is recorded in `run.json` for `--report-only`.

### Server environment

The server process gets only what the runner sets plus a minimal allow-list of inherited variables (`PATH`, `PATHEXT`,
`SystemRoot`, `SystemDrive`, `windir`, `COMSPEC`, `TEMP`, `TMP`, `TMPDIR`, `DOTNET_ROOT*`), matched case-insensitively as
Windows requires. Ambient `OpenEhr__*`, `ASPNETCORE_*` and `DOTNET_*` settings and unrelated secrets are not inherited.

### Robot environment

Each Robot process inherits the runner's environment except, in any case, `HTTP_PROXY`, `HTTPS_PROXY`, `ALL_PROXY`,
`FTP_PROXY`, `NO_PROXY` (proxies could route the suites' requests elsewhere) and `ROBOT_OPTIONS`, `ROBOT_SYSLOG_FILE`,
`ROBOT_SYSLOG_LEVEL` (they could change what runs or write elsewhere). It gets `NO_PROXY=*` and `no_proxy=*`, so
requests and urllib bypass every proxy; because the environment then names a proxy setting, urllib does not fall back
to the Windows registry proxy either (a test runs requests in such a child to confirm).

### Expected console noise

Robot's console log (`results/<suite>/console.txt`) may carry a `tzlocal` `UserWarning` about a timezone offset when the
machine's timezone configuration is inconsistent (see "Python packages"); it is harmless.

## Python packages

`requirements.txt` is the complete pinned set (every package, exact versions) and is installed with `pip install
--no-deps -r`: some upstream packages declare bogus dependencies (robotframework-jsonlibrary 0.3.1 requires `tox==3.0.0`
and `coverage`, which conflict with pytest), so nothing is resolved at install time. The hash of the file is checked on
every start; when it differs the packages are reinstalled (delete `.venv` to get exactly the pinned set after
removals). The libraries are aligned with upstream's `vendor/openehr-cnf-robot/requirements.txt` wherever they install
and work on Python 3.12, because the suites depend on their behaviour: for example the upstream keyword `create new EHR
with subject_id (JSON)` ignores the return value of `Update Value To Json` and relies on robotframework-jsonlibrary 0.3.1
changing the JSON in place; version 0.5 returns a copy, so the request body still carried the placeholder subject.

| Package | Upstream pin | Pin here | Reason for a deviation |
| --- | --- | --- | --- |
| robotframework | 4.0.3 | 6.1.1 | 4.0.3 does not run on Python 3.12. |
| tzlocal | 4.0.1 | 5.4.5 | 4.0.1 raises `ValueError: Timezone offset does not match system offset` when the machine's Windows registry `TimeZoneKeyName` disagrees with the effective zone (seen here: `0 != 46800`), which failed most tests that import it; 5.x only warns. |
| psycopg2-binary | 2.8.6 | not installed | No wheel for Python 3.12. Only the database keywords use it, and with `CONTROL_MODE=NONE` they are not run. |
| robotframework-jsonlibrary | 0.3.1 | 0.3.1 | none (sdist only). Regression test: `tests/test_pinned_libraries.py` (0.5 copies instead of updating in place). |
| robotframework-requests | 0.9.1 | 0.9.1 | none (sdist only) |
| robotframework-databaselibrary | 1.2.4 | 1.2.4 | none |
| RESTinstance | 1.1.0 | 1.1.0 | none (sdist only) |
| docker | 4.0.2 | 4.0.2 | none (`docker.from_env()` does not connect, so `dockerlib.py` imports without Docker) |
| deepdiff | 4.3.2 | 4.3.2 | none (sdist only) |
| pyjwt | 1.7.1 | 2.15.0 | Dependabot PR #54, accepted under the rule that a bump is taken when the runner stays green with the same counts (265 tests, 137 pass / 125 named exception / 3 skip / 0 fail, identical per-test outcomes). Caveat: the vendored `libraries/token_decoder.py` calls `jwt.decode(token, verify=False)`, which PyJWT 2.x rejects (`DecodeError: It is required that you pass in a value for the "algorithms" argument when calling decode().`). No vendored suite or resource calls `Decode Token`, so it is unused; `tests/test_vendored_decode_token.py` fails if one starts to. If that happens, pin PyJWT back to 1.7.1 (upstream's pin). |
| setuptools | not pinned | 80.10.2 | Must stay below 81, the limit setuptools itself names for users of `pkg_resources` (82.0.0 removes it): RESTinstance's dependency `flex` imports it. The suites also import `distutils.util`, which Python 3.12 only provides through setuptools' shim. 80.10.2 is the newest version below that limit and closes Dependabot alert 5 (high, fixed in 78.1.1); alerts 8 and 15 stay open, see "Open setuptools alerts". Dependabot PR #55 (84.1.0) is rejected: `pkg_resources` is gone, so `import REST` fails with `ModuleNotFoundError: No module named 'pkg_resources'` and `tests/test_pinned_libraries.py` fails at collection. |
| jsonschema | not pinned (RESTinstance 1.1.0 predates it) | 3.2.0 (with pyrsistent 0.20.0) | RESTinstance 1.1.0 builds draft-04 style schemas where `items` is a list after a keyword addressed an element by index. jsonschema 4.x checks schemas against the 2020-12 metaschema and rejects that (`Array response body minItems=16 maxItems=16` failed with "... is not of type 'object', 'boolean'", although the server's list was right); 3.2.0 accepts it. Regression test: `tests/test_pinned_libraries.py`. |
| python-benedict | not pinned | 0.41.0 | Imported by `composition_validation_lib.py`, which upstream does not declare. |

Sdist only: `requirements.txt` carries `--no-binary` for RESTinstance, python-benedict, robotframework-jsonlibrary,
deepdiff and robotframework-requests. Some package feeds serve no wheel metadata for them (HTTP 404 on a wheel install);
their sdists build fine, and the option is harmless on the public package index. All other packages in the file are
the transitive dependencies those libraries (and pytest, for the runner's own tests) need.

### Open setuptools alerts

Two Dependabot alerts cannot be closed, because their fixes need a version without `pkg_resources`:

| Alert | Fixed in | Affected code | Does the runner reach it? |
| --- | --- | --- | --- |
| 8 (medium, GHSA-h35f-9h28-mq5c) | 83.0.0 | `MANIFEST.in` exclusions when an sdist is built on macOS | No. Robot loads `distutils.filelist` with `distutils.util`, but never calls it. |
| 15 (low, GHSA-xmj3-9gf7-h52w) | 84.1.0 | `setuptools.wheel`, the legacy installation of a wheel as an egg on Windows | No. The module is never loaded. |

Checked on Linux by recording every setuptools function that a CORE run calls. The installation does not use the pinned
version either: pip builds the sdists listed under "Sdist only" in an isolated environment, for which it downloads the
newest setuptools (84.2.1 when this was checked), and it installs wheels itself.

## Outputs

- `docs/conformance-report.json` (schema 1.0, deterministic ordering and formatting) and `docs/conformance-report.md`
  (generated from the JSON, never edited by hand). Test ids look like
  `I_EHR_SERVICE/get_ehr/I_EHR_SERVICE.get_ehr-existing_ehr_by_ehr_id.robot::Get existing EHR`. A failure `message` is
  an allow-list, not a filter: only the first line of Robot's message is considered. It is published verbatim only if
  it is fixed text: one of a few anchored shapes without names (`400 != 201`, `201 is not one of [204]`, `DIFF
  DETECTED!`, `Several failures occurred:`, `Parent/Suite setup/teardown failed:`, ...; see `_SAFE_SHAPES` in
  `report.py`), or a name-bearing message on the closed list `_KNOWN_NAMED_MESSAGES` (exact strings seen in a full
  run, currently only `Resolving variable '${body['uid']['value']}' failed: KeyError: 'uid'`). Names can come from
  data, so no pattern ever publishes one: any other `Expected property '...' was not found.`, `Resolving variable
  '...' failed: Variable '...' not found.`, `Resolving variable '...' failed: KeyError: ...` or `No keyword with name
  '...' found.` is published as its shape with `<withheld>` in place of each name (for example `Expected property
  <withheld> was not found.`). Anything else becomes `Failure message withheld (not a recognised safe shape); see the
  Robot log.` and the run prints how many were withheld. A kept message still has tokens (`Bearer`/`Basic ...`,
  `Authorization: ...`, `token=...`) redacted and UUIDs and version uids replaced by `<uuid>` and `<version-uid>`. Add
  a shape only if it can carry no body, id or token, and a known message only if its names are fixed upstream text.
- `.work/<run-id>/run.json` (schema 1.1) holds everything else the report needs (server commit, storage,
  compatibility, tenant range, adaptations including the RA-4 files, runner checks, Python and Robot versions), the
  effective Robot log level (`robotLogLevel`), overlay roots (`cnf.overlays`) and, per suite, the exact test inventory
  verified after the suite ran (`suites[].tests`, sorted test ids). These fields do not change the public report schema.
  `--report-only` rebuilds the report from it and the Robot results, also after `robot/` was deleted. The configuration
  supplies the exception registry and output paths. Before writing anything it refuses (exit 2) incomplete
  evidence: a log level above INFO, an empty or repeated suite list, a suite without a valid inventory, a recorded
  suite whose `output.xml` is missing or whose test ids differ in any way from its recorded inventory (a test deleted
  from or added to the XML), or runner checks other than exactly one `tenant-zero-unreachable` and one
  `tenant-isolation` result with status PASS or FAIL. A run directory written by an older runner is not migrated:
  `--report-only` exits 2 with "run metadata predates schema 1.1; re-run the suite". Schema 1.1 stages without
  `cnf.overlays` can be replayed only as supplementary diagnostics.
  Official replay also checks `cnf.commit` against the committed profile, requires `server.commit` to be a complete
  commit ID available locally, and checks the registry against the committed file at HEAD. If a historical server
  commit is missing, fetch the branch or pull request head that contains it (for the M1 baseline,
  `git fetch origin refs/pull/154/head`). New stages record `registrySha256` (SHA-256 with LF line endings);
  for older stages the runner reads the registry from the server commit. Replay announces registry changes on the
  console and uses the committed registry at HEAD without changing the report schema.
- `.work/<run-id>/results/<suite>/log.html` (and `report.html`, `output.xml`): Robot's own logs, which are **not**
  sanitised and can contain request and response bodies. They stay under `.work/`, which is git-ignored.

### Variant runs

One report can carry the same server commit tested under other configurations:

```powershell
python test/conformance/run_cnf.py --report-only test/conformance/.work/<in-memory run> --variant test/conformance/.work/<sql server run>
```

- `--variant` is valid only with `--report-only` (otherwise exit 2) and can be repeated; the `--report-only` directory
  is the primary run, which the report's existing keys describe as before.
- Each variant directory is validated exactly like the primary one (run.json schema 1.1, recorded inventory against
  its `output.xml`, runner checks) and classified with the same `named-exceptions.json`, before anything is written.
  Both the primary and every variant must be clean server builds (a server commit ending in `-dirty` exits 2),
  the server commits must be exactly equal, and the CNF
  repository, commit and profile in each run.json must equal the primary's; otherwise exit 2.
- "Clean" is decided when each run starts, from `git status --porcelain --untracked-files=no` of this checkout, so
  any tracked change counts, including the reports. A full run rewrites the tracked `docs/conformance-report.json`
  and `.md`, so a second run started straight after it in the same checkout records the server as `-dirty` even
  though no server source changed, and the comparison later refuses it. Start every run of a comparison from the
  same clean commit. Either restore the generated reports before each run
  (`git restore docs/conformance-report.json docs/conformance-report.md`), or run each configuration in its own
  clean worktree at that commit. Then combine the run directories with `--report-only ... --variant ...`, which reads
  the commit each run recorded and may be run in a checkout with modified reports.
- The JSON gets an additive top-level `variants` array (only when `--variant` is given; every other key and
  `schemaVersion` `1.0` are unchanged). Each entry: `label` (`"<storage>, AQL <on|off>"`), `server` (same shape as the
  top-level `server`), `cnf` (same shape as the top-level `cnf`), `summary` (same keys), `runnerChecks`,
  `identicalOutcomes`, and `differingTests` (`id`, `primary`, `variant` outcome per test id that differs; `null` when
  the test is absent from that run).
- The Markdown gets a "Variant runs" section per variant: its configuration, runner checks and summary, then
  "Outcomes identical to the primary run." or the table of differing tests.
- Exit code `1` also when any variant has a test with outcome `fail` or a runner check that did not pass.

### Supplementary corrected-input runs

These runs never contribute to official counts. The runner records overlay roots and effective compatibility in
`run.json`. Inputs that differ from the profile config at Git `HEAD` (`conformance.json` or `standard.json`) are
automatically supplementary; storage and AQL remain official comparison knobs. Supplementary output filenames
must start with `conformance-supplementary-`. Use the same supplementary config for `--report-only`; marked
stages, dirty server builds, mismatched inputs, and legacy stages without overlay provenance cannot provide official reports, variants,
or `--write-evidence` results. The stage and reporting profile must match for both official and supplementary runs.

From the repository root, point `IGNIXA_OPENEHR_CNF_SQLSERVER` at a fresh dedicated database and run:

```powershell
python test/conformance/prepare_supplementary_fixtures.py core
python test/conformance/run_cnf.py --config test/conformance/conformance-supplementary-core-variant-config.json --suite I_EHR_COMPOSITION
python test/conformance/prepare_supplementary_fixtures.py standard
python test/conformance/run_cnf.py --config test/conformance/conformance-supplementary-standard-variant-config.json --suite I_QUERY_SERVICE
```

The preparation script refuses to overwrite an existing scratch copy. CORE copies the entire templates overlay
to `.work/fixed-opt`. In the unsuffixed, Berlin, no-time-zone and UTC fixtures under `valid_templates/minimal/`,
it replaces only the observation's `archetype_details/archetype_id/value` with
`openEHR-EHR-OBSERVATION.minimal.v1`. The root and the `.v2.xml` fixture stay unchanged. This matches the
observation's `archetype_node_id` and OPT, as required by [RM 1.1.0 LOCATABLE][rm-locatable]. The CORE config
uses `ReplaceUnreferenced` to get past the duplicate-template preconditions, so NE-013 is not carried over;
NE-024 covers only the two unchanged SECTION cases. The malformed UUID cases formerly under NCV-003 now pass
after [#141](https://github.com/brendankowitz/ignixa-openehr/pull/141) and [#150](https://github.com/brendankowitz/ignixa-openehr/pull/150)
made versioned composition reads return 404 for malformed EHR and versioned object identifiers.

STANDARD copies the entire composition overlay to `.work/standard-fixed-seed-both-complete`. In
`query/data_load/compositions/all_types.composition.json` and `all_types_v2.composition.json`, only the
instruction's constrained partial date (`2021-10-18` and `2021-10-20`, respectively) changes to `2021-10`.
Neither OPTs nor expected-result files change. Its registry omits NS-005. A-400, A-500 and A-600 remain
unclassified because they also have independent assertion failures.

#### NE-026: STRUCTURED participation terminology and LINK targets

The unmodified test is `Alternative flow 1 create new persistent COMPOSITION STRUCTURED`. It reads
`compositions/STRUCTURED/persistent_minimal.en.v1__full.json` under the Robot data root. Without terminology,
the POST returns 422 `unresolved-term`. To reproduce the next two stages, generate two **scratch** configurations:

```powershell
python test/conformance/prepare_supplementary_fixtures.py ne-026
python test/conformance/run_cnf.py --config test/conformance/.work/conformance-supplementary-ne-026-terms-only-config.json --suite I_EHR_COMPOSITION --keep-work
python test/conformance/run_cnf.py --config test/conformance/.work/conformance-supplementary-ne-026-terms-and-links-config.json --suite I_EHR_COMPOSITION --keep-work
```

Both set `OpenEhr:Application:Sdt:TerminologyRows:<index>:{Group,Language,Code,Display}` via `compatibility`
keys relative to `OpenEhr:`. Each row's `Group` is `participation mode` and `Language` is `en`:

| Code | Display |
| --- | --- |
| `217` | signing (face-to-face) |
| `203` | teleconference |
| `196` | recorded video |
| `215` | interactive written note |

With terms only, inspect the POST for 422 identifying the two invalid LINK targets. The second config uses
`.work/ne-026-robot` with just `target1` and `target2` replaced by `ehr://example/target1` and
`ehr://example/target2`. Check the POST for 201, not necessarily a passing Robot test: it has other assertions.
The STRUCTURED response uses the template ID `persistent_minimal.en.v1` as its root, as in the
[published Simplified Formats example][sdt-structured]; CNF expects EHRbase's unversioned tree root `persistent_minimal`.
The separate repeat-create test then reaches its `201 != 400` assertion: it assumes an EHR cannot store two persistent
compositions from one template, an assumption already covered by NE-017.
To check round-trip content independently, reissue the test's OPT upload, EHR creation and STRUCTURED POST
against a separately started diagnostic host with the same four rows and a fresh tenant. Send
`openehr-template-id: persistent_minimal.en.v1` on the POST. Before stopping that host, GET the POST's
`Location` with `Accept: application/json`: expect 200, the first two mode code/display pairs above at
`context.participations`, and the last two at `content[0].other_participations`. The runner stops its host at the end of the
run, and the Robot test does not assert all four pairs.

[rm-locatable]: https://specifications.openehr.org/releases/RM/Release-1.1.0/common.html#_locatable_class
[sdt-structured]: https://specifications.openehr.org/releases/ITS-REST/Release-1.1.0/simplified_formats.html#_structured_format

## Named exceptions

A failing test that is expected, with a reason, is listed in `named-exceptions.json`:

```json
{
  "schemaVersion": "1.0",
  "exceptions": [
    {
      "id": "NE-001",
      "title": "Short title",
      "category": "spec-deviation",
      "reason": "Why the server deviates or the test cannot pass.",
      "reference": "src/Application/Ignixa.OpenEhr.Api/README.md#deviations-from-the-specification",
      "approval": "proposed",
      "tests": ["I_EHR_SERVICE/get_ehr/I_EHR_SERVICE.get_ehr-existing_ehr_by_ehr_id.robot::Get existing EHR"]
    }
  ]
}
```

- Categories: `spec-deviation`, `out-of-scope`, `upstream-defect`, `upstream-not-ready`, `sut-configuration`.
  Approval: `proposed` until the parent (owner of the conformance decision) approves it, then `approved`. A
  `proposed` exception is pending: it classifies none of its tests (a failing or skipped test stays `fail`, a passing
  one `pass`, never stale), it is marked `"pending": true` in the JSON and "(pending approval)" in the Markdown, and
  the run exits 1 until it is approved or removed.
- `tests` are exact test ids (no wildcards). Validation fails the run (exit 2) on duplicate ids, an unknown category or
  approval, an empty reason or reference, a test listed in two exceptions, or a test id whose suite is not a configured
  suite. In a full run every id must also exist in the run. With `--suite`, ids of configured suites that did not run
  are skipped (the run prints how many). `tests` may be empty only for category `sut-configuration`, an exception that
  applies to the whole run (the Markdown report says so); NE-011 is one.
- A multi-case exception must have `failureSignatures`, even when proposed. Each keyword signature matches the full keyword name,
  Robot status and a regex matched against the whole first nonblank failure line. `context` can require a containing
  keyword, `count` can require repeated matching failures (default 1), and `suiteSetup: true` matches the recorded
  failed setup of the parent suite rather than the test body. Each signature either lists exact `tests` or covers
  the remaining cases (at most one such default). A test-level Robot `SKIP` with no failing keywords uses `status: "SKIP"`,
  `keyword: ""`, and `count: 0`, and matches the test's own reason. Every case must have exactly one signature; an additional
  independent failing keyword is not covered. Match against local Robot evidence; raw messages are not published.
- `DIFF DETECTED!` also requires complete actual and expected JSON from the same Robot AQL comparison, even for
  a single-case exception. NS-011 and NSV-001 require identical row sets with the reviewed excess multiplicities
  on the actual side. NS-010 and NSV-002 allow only the documented name substitutions. NCV-001 allows only the
  actual comma versus expected period in the fractional seconds. Query text, columns, and all other row values
  must match; top-level query metadata is not compared. Missing, ambiguous, or malformed operands leave the test
  failed. Operand values are not included in published reports or errors.
- A matching approved failure is `named-exception`; a different failure, an unsigned skip under a signed entry,
  or an unlisted failure/skip is `fail`. A listed test that actually passes is **stale** (`staleTests` plus a warning)
  and counts as a pass: remove it from the exception.
- A test whose body executed Robot's `Pass Execution` (directly or in a nested keyword or control structure), or a
  `Pass Execution If` whose condition held, is **not** a conformance pass. This is read from the executed keyword tree
  in `output.xml`, not from the final test message (a teardown can clear the message; a real pass can carry one from
  `Set Test Message`); a `Pass Execution` in a setup or teardown passes only that setup or teardown and does not count.
  Such a test is reported with outcome `skip` when an approved exception covers it (including its signature, if
  required; never stale) and `fail` otherwise, and
  it does not count toward "a leaf with a passing test must make requests" in `tenant-isolation`. NE-012 lists the
  three "NOT APPLICABLE FOR ADL 1.4" placeholders. (`Pass Execution If` is recognised by the message it logs at level
  INFO, which is why the runner refuses a `--loglevel` above INFO.)
- Commit registry changes locally, then iterate with
  `python test/conformance/run_cnf.py --report-only test/conformance/.work/<run-id>`.
- An exception may carry `evidence`, a repository-relative path to a NOT RUN evidence file
  `{test id: [steps not run]}`: for each listed test, the full names of every keyword Robot recorded with status
  `NOT RUN`, at any depth, in execution order (setup, body, teardown; each keyword's body before the next step),
  repeats kept, arguments never included. It is generated mechanically from `output.xml` with
  `python test/conformance/run_cnf.py --report-only <run dir> --write-evidence <exception id>` (no report is written).
  Commit the regenerated evidence before producing an official report; official reporting requires every registered
  evidence file to match HEAD, ignoring only CRLF versus LF line endings.
  Every run and every `--report-only` (variants included) compares each matching test's NOT RUN steps with the recorded
  ones; any difference, a listed test missing from the file or a test in the file that the exception does not list,
  exits 2 naming the exception and test. NE-013 uses `evidence/ne-013-not-run.json`: after the required 409 on duplicate upload
  aborts each test, it lists every step that never ran (for the time-zone tests that includes the teardown `restart
  SUT` database steps, which `Delete All Templates` skips with `CONTROL_MODE=NONE`).

## Compatibility settings

Opt-in server settings that bring behaviour closer to what the suites expect are supplied generically: either a
`compatibility` object in `conformance.json` (keys are configuration paths under `OpenEhr:`) or
`--compat Key=Value` (repeatable, wins over the file). The shipped file enables
`Api:Compatibility:EmbedEhrStatusInEhr` (the CNF keywords read EHRbase's embedded `ehr_status`; the setting is for
interoperability testing only and recorded as NE-011). Each becomes the environment variable
`OpenEhr__<key with ':' replaced by '__'>`, and every one in effect is recorded in the report under
`server.compatibility`. Example:

```powershell
python test/conformance/run_cnf.py --compat Api:Compatibility:EmbedEhrStatusInEhr=true
```

`--enable-aql` (or `"aqlEnabled": true` in `conformance.json`) is the only control for AQL: the one effective value
sets `OpenEhr__Api__Aql__Enabled` (always passed explicitly, `true` or `false`) and the report's `server.aqlEnabled`
(also kept in `run.json`); the default run leaves AQL off.

Keys are `:`-separated names (letters, digits, single underscores) relative to `OpenEhr:` and are compared
case-insensitively, as the configuration system does. A key is refused when it uses another separator or `__`, repeats
`OpenEhr:`, contains `ConnectionString`, falls under a setting the runner owns (`Storage`, `Authentication`,
`Tenancy`, `Kestrel`, `Urls`, `Application:DefaultSystemId`, `Application:TenantSystemIds`), or falls under `Api:Aql`
(so `--compat Api:Aql:Enabled=false --enable-aql` cannot make the report disagree with the server), whatever its case;
two keys that differ only in case are refused too.

## SQL Server

```powershell
# Set IGNIXA_OPENEHR_CNF_SQLSERVER to the connection string for the dedicated database.
python test/conformance/run_cnf.py --storage SqlServer --enable-aql
```

The CORE and STANDARD profiles pin the shipped `Reject` policy explicitly. The
[ITS-REST 1.1.0 OpenAPI operation for ADL 1.4 template upload][adl14-upload] specifies that an existing
`template_id` returns 409; some upstream composition preconditions expect the opposite. Do not override this
policy for the official counts to make those preconditions pass.

The database must already exist (the runner does not create it), must be on SQL Server 2022 or later (compatibility
level 160 or higher), and **must be a dedicated, otherwise unused database**;
the server applies its schema at startup (`OpenEhr:Storage:SqlServer:ApplySchemaOnStartup=true`). The runner never
deletes data. Each SQL Server run draws a random tenant range (see RA-3) and, before any suite runs, asks every tenant
in it for `GET /tenant/{id}/openehr/v1/definition/template/adl1.4`; a non-empty list (or any other answer) stops the
run with exit code 2 and "tenant range not empty; use a dedicated empty database". The range is recorded in `run.json`
and in the report (RA-3 `firstTenantId`, `tenant-isolation` detail), and the data it leaves behind stays in the
database. The template preflight detects reuse only of ranges where a template was uploaded; EHR-only data in an
overlapping range would not be detected, so SqlServer runs require a dedicated, otherwise unused database. The
connection string is read only from the named environment variable, passed to the server only through its
environment, and is never accepted on the command line, logged or echoed. Use any variable name with
`--sqlserver-env`.

[adl14-upload]: https://specifications.openehr.org/releases/ITS-REST/Release-1.1.0/definition.html#tag/ADL1.4/operation/definition_template_adl1.4_upload

## Tests of the runner

```powershell
test/conformance/.venv/Scripts/python -m pytest test/conformance/tests -q
```

They cover the pure logic: outcome classification, message sanitising, test ids, named-exception validation, tenant
assignment, the staging overlay, the staged-path length check, the layout shim selection, and the Robot-side
adaptations (each exercised by running Robot on a tiny generated tree).
