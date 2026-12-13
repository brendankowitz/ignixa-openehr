# openEHR CNF Robot conformance runner

Runs the CORE suites of the official openEHR conformance suite
([specifications-CNF](https://github.com/openEHR/specifications-CNF), an EHRbase-derived Robot Framework suite) against
this repository's server and writes a report. It is the evidence for ADR 2612 Appendix B AC6: the CNF Robot suites for
template provisioning, EHR, EHR_STATUS, COMPOSITION and CONTRIBUTION pass against the server, **or each failure is
recorded as a named exception with a reason**. Tenant 0 must be unreachable; the runner checks that too.

It is not a .NET project (it has no csproj) and is not part of `dotnet test`.

## Prerequisites

- The .NET SDK named in `global.json` (the runner builds and starts `Ignixa.OpenEhr.Web`).
- Python 3.12 on `PATH` (used to create `test/conformance/.venv`, which the runner manages itself).
- Network access to a Python package feed on the first run (the pinned requirements are installed once; they are
  reinstalled when `requirements.txt` changes).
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

Exit code: `0` when no test has outcome `fail` and every runner check passed; `1` otherwise; `2` for runner or setup
errors (server did not start, Robot data error, invalid configuration or named exceptions, staged path too long).

| Option | Meaning |
| --- | --- |
| `--suite <id>` | Run only this suite (repeatable): `I_DEFINITION_ADL14`, `I_EHR_SERVICE`, `I_EHR_STATUS`, `I_EHR_COMPOSITION`, `I_EHR_CONTRIBUTION`. |
| `--port <n>` | Server port (default 8090). The run fails fast if it is already in use. |
| `--storage InMemory\|SqlServer` | Storage provider (default `InMemory`), see "SQL Server". |
| `--sqlserver-env <VAR>` | Environment variable that holds the SQL Server connection string (default `IGNIXA_OPENEHR_CNF_SQLSERVER`). |
| `--compat Key=Value` | Compatibility setting under `OpenEhr:` (repeatable), see "Compatibility settings". |
| `--configuration Debug\|Release` | `dotnet build` configuration (default `Release`). |
| `--no-build` | Skip `dotnet build` (the DLL must already exist). |
| `--no-layout-shim` | Disable adaptation RA-4. |
| `--keep-work` | Keep the staged `robot/` tree. By default it is deleted after the report is written; `results/` (logs, `output.xml`), `server.log` and `run.json` always stay. |
| `--report-only <stage dir>` | Rebuild the report from an existing run directory without starting anything. Use it to iterate on named exceptions. |
| `--loglevel <level>` | Robot log level (default `DEBUG`; tenant isolation is verified from the request URLs it records). |
| `--config <file>` | Alternative runner configuration (default `conformance.json`). |

Settings live in `conformance.json`: the pinned CNF commit, vendor folders, the ordered suites, the port, the system id
(`ignixa-openehr-cnf`), storage, compatibility settings, the base path template and the report paths.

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

After staging the runner measures the longest absolute path in the stage. On Windows, more than 250 characters is an
error (exit 2) that names the path, because the tools involved fail on paths near 260. Use a shorter checkout path (the
worktree prefix counts) when it triggers.

## Runner adaptations

The upstream suites are EHRbase-flavoured. The runner adapts them from outside, never by editing vendored files. Each
adaptation has an id and is listed in the report under `runner.adaptations`.

| Id | Adaptation | Why |
| --- | --- | --- |
| RA-1 | Variable file `ignixa_variables.py` (`--variablefile`, which outranks the suite's `sut_config.py` import): `SECURITY_AUTHTYPE=NONE`, `AUTHORIZATION={}` (LocalDemo needs no header), `NODENAME`/`CREATING_SYSTEM_ID` = the configured system id, `CONTROL_MODE=NONE` (remote SUT), and the data-set path variables. | Upstream builds the data-set paths from `${PROJECT_ROOT}/tests/robot/...`, which is wrong after upstream's own relocation. `BASEURL`/`BASE_URL` are deliberately not set here, see RA-3. |
| RA-2 | Pre-run modifier `ignixa_prerun.py` removes only the suite setups and teardowns `startup SUT` and `shutdown SUT`. The number removed is reported. | They control EHRbase's docker and postgres, parse an EHRbase `pom.xml` and expect an EHRbase-only heartbeat body. Other setups and teardowns (including `restart SUT`, a no-op with `CONTROL_MODE=NONE`) stay. |
| RA-3 | Tenant per leaf suite file: `ignixa_tenants.py` (a pre-run modifier) defines `${BASEURL}` and `${BASE_URL}` in each leaf file's own variable table. Leaf files with tests get tenants `1..N` in sorted staged-path order, over all configured suites (so ids do not change with `--suite`). | The ITS-REST specification makes a 409 on template re-upload optional and the server answers it, while EHRbase's test SUT allowed overwrite; upstream also expects a fresh SUT per top-level run. A listener cannot do this: Robot runs a suite's imports before it calls a listener, and `Library REST ${BASE_URL}` fixes its URL at import, so relative `REST.POST /ehr` calls would silently go to a shared tenant. The suite's own variable table is read before imports, so the value reaches the library too. |
| RA-4 | Layout shim (on by default, `--no-layout-shim` disables it). For a literal `Resource` import of the form `../_resources/...` that does not resolve, whose target exists under the staged `robot/_resources`, a stub file is written at the missing path that imports the real file. The affected files are listed in the report. | Upstream moved the `I_DEFINITION_ADL14/<sub>/` leaf files one level deeper without fixing their imports (`Resource ../_resources/keywords/template_opt1.4_keywords.robot` resolves to `I_DEFINITION_ADL14/_resources/...`, which does not exist; evidence: specifications-CNF `239dfb4`, `I_DEFINITION_ADL14/upload_opt/I_DEFINITION_ADL14.upload_opt-valid_opt.robot:39`). |

RA-4 conditions: stubs are written only into the staged tree; it applies only to suites in `layoutShim.allowedSuites`
of `conformance.json` (currently `I_DEFINITION_ADL14`); if the same conditions are met in any other suite the run
fails with exit code 2 naming the suite and file, so the shim cannot spread silently; any other unresolved import is
reported, not fixed. The stub imports the real file by a relative path instead of copying `_resources`, so no suite sees
two copies of the same keyword or library files and no test data is duplicated.

### Tenant-per-file isolation

The server runs with `OpenEhr:Tenancy:Mode=MultiTenant` and one tenant per leaf suite file (103 at the pinned commit).
After the run, the check `tenant-isolation` reads every request URL Robot logged in `output.xml` and fails if a leaf
file sent any request to a tenant other than its own. The check also fails when no request URLs are found at all
(for example with `--loglevel WARN`), so isolation is never assumed.

### Runner checks

- `tenant-zero-unreachable`: with the server running, `OPTIONS /tenant/0/openehr/v1/`, `GET /tenant/0/openehr/v1/ehr/<uuid>`,
  `POST /tenant/0/openehr/v1/ehr` and `GET /tenant/00/openehr/v1/ehr/<uuid>` must all answer 404, and the positive
  control `OPTIONS /tenant/1/openehr/v1/` must answer 200 (otherwise the check fails, it does not pass).
- `tenant-isolation`: see above.

### Expected noise

`suite_settings.robot` imports `libraries/dockerlib.py`, which calls `docker.from_env()` at import and fails without
Docker. Robot logs an import error and continues; the library's keywords are only used by the removed setups. This
`[ ERROR ]` line in `console.txt` and the log is expected.

## Package feed note

`requirements.txt` pins every package exactly and has the option line `--no-binary RESTinstance,python-benedict`. Some
package feeds serve no wheel metadata for those two packages, which makes a wheel install fail with 404; their sdists
build fine. On the public package index the option is harmless. `setuptools` must stay below 81: RESTinstance's
dependency `flex` imports `pkg_resources`, and the suite imports `distutils.util`, which Python 3.12 only provides
through setuptools' shim. The pins differ from upstream's (Robot Framework 4.0.3, psycopg2 2.8.6), which do not run on
Python 3.12; the working set is Robot Framework 6.1.1 with RESTinstance 1.5.2.

## Outputs

- `docs/conformance-report.json` (schema 1.0, deterministic ordering and formatting) and `docs/conformance-report.md`
  (generated from the JSON, never edited by hand). Test ids look like
  `I_EHR_SERVICE/get_ehr/I_EHR_SERVICE.get_ehr-existing_ehr_by_ehr_id.robot::Get existing EHR`. Failure messages carry
  only the first line, with identifiers and bodies removed and tokens redacted.
- `.work/<run-id>/results/<suite>/log.html` (and `report.html`, `output.xml`): Robot's own logs, which are **not**
  sanitised and can contain request and response bodies. They stay under `.work/`, which is git-ignored.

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
  Approval: `proposed` until the parent (owner of the conformance decision) approves it, then `approved`.
- `tests` are exact test ids (no wildcards). Validation fails the run (exit 2) on duplicate ids, an unknown category or
  approval, an empty reason or reference, a test listed in two exceptions, or a test id that does not exist in the run.
  With `--suite`, only tests of the suites that ran are checked.
- A listed test that fails is reported as `named-exception`; one that is skipped is `skip`; one that passes is reported
  as **stale** (`staleTests` on the exception, plus a warning) and counts as a pass: remove it from the exception. A
  failing or skipped test that is not listed is a `fail`; nothing is ever skipped silently.
- Iterate with `python test/conformance/run_cnf.py --report-only test/conformance/.work/<run-id>`.

## Compatibility settings

Opt-in server settings that bring behaviour closer to what the suites expect are supplied generically: either a
`compatibility` object in `conformance.json` (keys are configuration paths under `OpenEhr:`, shipped empty) or
`--compat Key=Value` (repeatable, wins over the file). Each becomes the environment variable
`OpenEhr__<key with ':' replaced by '__'>`, and every one in effect is recorded in the report under
`server.compatibility`. Example:

```powershell
python test/conformance/run_cnf.py --compat Api:Compatibility:EmbedEhrStatusInEhr=true
```

Keys that the runner owns (`Tenancy:*`, `Authentication:*`, `Storage:*`, `Application:DefaultSystemId`) and anything
containing `ConnectionString` are refused.

## SQL Server

```powershell
$env:IGNIXA_OPENEHR_CNF_SQLSERVER = "Server=(localdb)\MSSQLLocalDB;Database=IgnixaOpenEhrCnf;Integrated Security=true;TrustServerCertificate=true"
python test/conformance/run_cnf.py --storage SqlServer
```

The database must already exist (the runner does not create it); the server applies its schema at startup
(`OpenEhr:Storage:SqlServer:ApplySchemaOnStartup=true`). The connection string is read only from the named environment
variable, passed to the server only through its environment, and is never accepted on the command line, logged or
echoed. Use any variable name with `--sqlserver-env`.

## Tests of the runner

```powershell
test/conformance/.venv/Scripts/python -m pytest test/conformance/tests -q
```

They cover the pure logic: outcome classification, message sanitising, test ids, named-exception validation, tenant
assignment, the staging overlay, the staged-path length check, the layout shim selection, and the Robot-side
adaptations (each exercised by running Robot on a tiny generated tree).
