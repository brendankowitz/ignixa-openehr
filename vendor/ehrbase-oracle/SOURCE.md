# EHRbase 2.39.0 differential-oracle captures

Responses that EHRbase 2.39.0 returned for the vendored openEHR CNF fixtures and an original AQL corpus. They are captured once by a developer and normalized so that they can be committed (task m1-12a). This folder is a **dev-only** oracle. No ignixa-openehr runtime, build, test or CI step starts EHRbase or needs Docker because of it. Read `README.md` for what the captures show.

| | |
|---|---|
| Upstream project | https://github.com/ehrbase/ehrbase |
| Pinned release | tag `v2.39.0`: annotated tag object `e8b014ec9c9927ef2a7994737b4863c2200ae481` → commit `2aa979b77b9118f8e7ef7caea05af1928eeb6763` (tagged 2026-11-27T08:32:46Z) |
| EHRbase image | `ehrbase/ehrbase:2.39.0@sha256:ffc2c879b9c770f0b49357881a07778a37ae3fb2c6c4e1c9c58a2212f7427976` (multi-platform index digest; the run pulled the `linux/amd64` member) |
| Database image | `ehrbase/ehrbase-v2-postgres:16.2@sha256:abe14e8f9ba33cabc9946c6c17c5aa95b64b35387f266cd20a894149203196d7`. The database tag is the one used by `docker-compose.yml` at the pinned commit |
| Versions reported by the server | `captures/server/status.json`: EHRbase 2.39.0, openEHR SDK 2.36.0, Archie 3.13.0, JVM Eclipse Adoptium 25.0.5.1+2-LTS, PostgreSQL 16.2. The host OS is normalized to `{{HOST_OS}}` |
| Input fixtures | `vendor/openehr-cnf-templates` and `vendor/openehr-cnf-compositions`. Both are pinned to openEHR/specifications-CNF commit `239dfb4ed2c634ca713aee95df074604a6f5ab56` and are Apache-2.0 (see their `SOURCE.md`). `captures/inventory.json` gives every file of both folders with its sha256 and what the oracle did with it |
| License | `LICENSE` and `NOTICE` are verbatim copies of the upstream repository-root files at the pinned commit (Apache License 2.0; NOTICE attributes Vitasystems GmbH and Hannover Medical School). See "Redistribution terms" |
| Generated | 2026-12-17; AQL corpus extended and recaptured in task m1-12c. Docker Desktop engine 29.10.1 (`linux/amd64`), Python 3.12.10, on Windows |
| Modifications | The captures are server output with normalized placeholders (see "Normalization"). `LICENSE` and `NOTICE` are unmodified |
| Files | `LICENSE`, `NOTICE`, `SOURCE.md`, `README.md`, `.gitattributes`, `tools/` (generator, compose file, AQL corpus, `.env.example`), and `captures/`. `captures/` holds 700 files and 4,689,800 bytes, including `captures/manifest.json`, which lists the other 699 files |

## Redistribution terms

- `LICENSE` is upstream `LICENSE` at `2aa979b7` (git blob `7a4a3ea2424c09fbe48d455aed1eaa94d9124835`, 11,357 bytes, SHA-256 `58d1e17ffe5109a7ae296caafcadfdbe6a7d176f0bc4ab01e12a689b0499d8bd`).
- `NOTICE` is upstream `NOTICE` at `2aa979b7` (git blob `c8ab65c3259db4d79e45c30e6ea62f629e51c07e`, 35,705 bytes, SHA-256 `36879169c713e1b6caf9c5c114ec656ea5e154bab3ab6affbf18d72f87b92daf`).
- No EHRbase source code or binary is vendored. Only the server's responses are committed. They are kept under the EHRbase Apache-2.0 legal metadata because they are EHRbase output: web templates, re-serializations, and error messages.
- The clinical content inside the captures comes from the CNF fixtures and stays under their Apache-2.0 terms (`vendor/openehr-cnf-templates/LICENSE`, `vendor/openehr-cnf-compositions/LICENSE`: "Copyright (c) 2019 Vitasystems GmbH and Hannover Medical School").
- `captures/templates/web-templates/all_types/ehrn_vital_signs.v2.opt.webtemplate.json` is derived from the CNF file that carries the notice X1 in `vendor/openehr-cnf-templates/SOURCE.md` (`<copyright>@HealtheLifeVentures LLP</copyright>`). EHRbase does not copy that element into the web template; the attribution applies to the derived file all the same.
- The AQL corpus (`tools/aql_corpus.json`), the generator and the compose file are original to this repository.

## Generation

All commands run from the repository root. Docker Desktop (Linux engine) must be running. The generator owns the compose project `oehr-oracle` and does not touch any other project.

```powershell
# Offline safety checks of the generator (no Docker):
python vendor/ehrbase-oracle/tools/test_generate_oracle.py
# One-time: tools/.env is created with random throwaway secrets when absent (ignored by *.env).
python vendor/ehrbase-oracle/tools/generate_oracle.py run --out vendor/ehrbase-oracle/captures --replace
# Second fresh run into scratch, then a byte-for-byte comparison of the two trees:
python vendor/ehrbase-oracle/tools/generate_oracle.py run --out agent-working/<scratch>/runB
python vendor/ehrbase-oracle/tools/generate_oracle.py compare vendor/ehrbase-oracle/captures agent-working/<scratch>/runB
# Remove a leftover oehr-oracle project (for example after a killed run). `run` never removes resources it did not start:
python vendor/ehrbase-oracle/tools/generate_oracle.py down
```

Output safety:

- `run` writes into a sibling staging directory (`.captures.staging`, ignored by `vendor/ehrbase-oracle/.gitignore`). It moves the result into `--out` only after all three stacks have finished and the staged tree validates against its own manifest.
- `--out` must be absent or empty. The exception is `--replace` with an intact capture tree: one whose `manifest.json` names this generator and whose files match the manifest inventory and sha256s exactly.
- `--replace` approves only the tree that was present when the run started, identified by a fingerprint of every path and its sha256. Just before installing, the generator moves the destination aside and checks it again. It installs only if that tree still validates and still has the approved fingerprint; otherwise it moves the tree back. A destination that was absent or empty at start must still be absent or empty. A destination replaced by a symlink or junction is never followed. On any refusal, the new capture stays in the staging directory and the destination is left as it was.
- The repository root, `tools/`, `.git`, the CNF source folders and any directory containing them are refused as destinations.
- A failed run leaves the existing `--out` untouched.
- `compare` accepts only two intact, non-empty capture trees.
- Every HTTP response body, whether the status is success or error, is read up to `MAX_RESPONSE_BYTES` (16 MiB, more than 60 times the largest captured file). A larger body aborts the run.
- AQL corpus ids must match `^[a-z0-9][a-z0-9-]*$` and be unique. They are checked before Docker or `.env` is touched. Every capture write must be a relative POSIX path made of portable segments: no `..`, drive letters, backslashes, control characters, trailing dots or spaces, or Windows device names. It must stay inside the capture root once resolved, and it may not pass through an existing symlink or junction or overwrite a hard-linked file.
- Every captured path, relative to `captures/`, is at most 109 characters (`MAX_CAPTURE_PATH`), so the repository-relative path stays within 140 characters for Windows checkouts. Composition folders are named by case id (the file name cut to 40 characters, then `-` and 8 hex digits of the sha256 of the source path). `stages.json`, `summary.json` and `manifest.json` map each case id back to its full CNF source path. A write over budget aborts the run.
- Lossy diagnostic payloads, readbacks and stage logs, plus the `emitter-fields.json` measurement, are written only under `captures/diagnostics/`. The README explains why none of them is an expectation.

Each run uses three fresh stacks, in the order A, C, B, and each stack is owned by the run. If any container, network or volume already carries the project label, the run refuses to start and leaves it alone. Every stack the run started, including one whose `up` failed, ends with a `down -v` that the generator verifies against the project label:

1. **Stack A** records server status, uploads templates and captures web templates (`templates/`), then runs the composition format captures (`compositions/`), including the exact, ctx-adapted and LOSSY diagnostic FLAT re-ingest stages described in `README.md`.
2. **Stack C** POSTs each duplicate-id variant OPT as the only holder of its template id (`variants/uploads.json`). It then replays every format-capture fixture of those ids through the same stages (`variants/compositions/`).
3. **Stack B** uploads the primary templates again. It then seeds 10 EHRs from the CNF `query/data_load/ehrs` statuses and 45 CNF query compositions (EHR01–EHR09 get five each; EHR10 gets none). It updates `EHR01/minimal_evaluation_1` twice, to version 3. The two `all_types` compositions are attempted and rejected. All of this is logged in `aql/seed.json`. It then runs every query in `tools/aql_corpus.json` (`aql/results/`, `aql/summary.json`).

`manifest.json` records the sha256 of `tools/compose.oracle.yml`, `tools/aql_corpus.json` and `tools/generate_oracle.py` that produced the tree. It also records the sha256, byte count, stage and request of every captured file, plus its CNF source fixture or AQL corpus id where one applies, so it serves as the per-file provenance record. A change to any of these three inputs must be followed by a fresh capture and a second-run `compare` against the committed tree. `tools/test_generate_oracle.py` is not an input to the captures.

The stack publishes only `127.0.0.1:18380` (EHRbase) and `127.0.0.1:15432` (PostgreSQL). Secrets live only in `tools/.env`, which the compose file reads as required `${VAR:?}` interpolation. They are never passed in argv, printed or captured. `tools/.env.example` lists the keys with empty values. A missing `tools/.env` is created exclusively (`O_EXCL`) with mode `0600`; an existing one is never rewritten. Windows applies only the read-only bit of that mode, so there the file inherits the directory ACL.

The HTTP client sends Basic credentials only to `http://127.0.0.1:18380`:

- It refuses any URL whose host is not `127.0.0.1`.
- Its opener has no proxy handler, so `HTTP(S)_PROXY`, `ALL_PROXY` and the Windows proxy settings are ignored.
- Its opener has no redirect handler. Any 3xx response aborts the request instead of being followed, even to loopback.

`tools/test_generate_oracle.py` checks all three behaviours against in-process loopback servers, using dummy credentials.

`down -v`, whether run by `run` or by the explicit `down` command, removes the project's containers, network and volumes. It does not remove the two pinned images, which stay in the local Docker image store (untagged, under their digests) so the next run does not pull them again. To reclaim the space, run `docker image rm ehrbase/ehrbase@sha256:ffc2c879b9c770f0b49357881a07778a37ae3fb2c6c4e1c9c58a2212f7427976 ehrbase/ehrbase-v2-postgres@sha256:abe14e8f9ba33cabc9946c6c17c5aa95b64b35387f266cd20a894149203196d7` once no oracle run is active.

## Normalization

Server-generated values become named placeholders so that two runs produce identical bytes. The same server value always maps to the same name within its scope (one fixture, or the AQL stack), so cross-references inside and across files survive.

| Placeholder | Meaning |
|---|---|
| `{{EHR:key}}`, `{{EHR_STATUS:key}}` | EHR id and EHR_STATUS versioned-object id. `key` is `fixture` for format captures and `EHR01`…`EHR10` for the AQL seed |
| `{{COMPOSITION:name}}` | composition versioned-object id: `canonical` (the CNF upload), `flat-reingest`/`structured-reingest`/`flat-ctx-adapted-reingest`/`flat-lossy-diagnostic-reingest` (re-ingest stages), or `EHRnn/<fixture>` in the AQL seed |
| `{{CONTRIBUTION:…}}`, `{{TIME:…}}` | contribution ids and commit/creation instants, keyed by the object and version they belong to |
| `{{TIME:<re-ingest>:sdk_default_context_start_time}}` | the EVENT_CONTEXT `start_time` that the SDK adds (the time of the request) when a re-ingested composition had no context |
| `{{SYSTEM_ID}}` | the server's system id `ehrdb` |
| `{{AQL_RESULT_CREATED}}` | the `meta._created` timestamp of an AQL result set |
| `{{HOST_OS}}` | the host OS string in `server/status.json` |

Rules (enforced by `Normalizer` in the generator, which fails closed):

- UUIDs that occur in the CNF sources are kept verbatim. A UUID that is neither in the sources nor registered aborts the run.
- Instants within 15 minutes of the run window are server-generated. They must be registered, or the run aborts. Clinical timestamps from the fixtures (2019–2021) are kept as EHRbase returned them.
- `SERVER_NODENAME` is `ehrdb` because the CNF canonical fixtures carry `::ehrdb::1` version uids, and EHRbase refuses a client uid whose system id differs. As a result, `::ehrdb::` inside an echoed source uid is also shown as `::{{SYSTEM_ID}}::`.
- JSON is written as UTF-8 with 2-space indentation and LF line endings. The source number text is kept byte-exact. Rows of an AQL result without `ORDER BY` are sorted by their compact JSON (`ordered: false` in the corpus); ordered results keep server order.
- `.gitattributes` disables text conversion so that the committed bytes match the manifest.
- An AQL result file stores `q` and any `query_parameters` with placeholders, exactly as they appear in the corpus. The values actually sent are resolved at run time and are never written.

## Verification

- The AQL corpus was extended from 172 to 203 original queries and recaptured from the pinned images without changing the generator or Compose file.
  - Two sequential `run --out` commands using separate scratch directories, followed by `compare`, produced identical 700-file trees. The 31 new result files and the two indexes were installed from the first tree; `compare` again reported 700 identical files.
  - Against `208a6621…`, no file was removed and all 667 pre-existing files other than `manifest.json` and `aql/summary.json` are byte-identical. The summary retains the original stack and 172 entries, appends the 31 new entries in corpus order, and reports 141 result, 12 empty and 50 refused.
  - The manifest now records the current generator hash `a6ac7b9b2a983801b93a77fac428b93b3f344b5e3dcf461942e6d38e5bb9f5d5`, superseding the historical hash below. The corpus hash changed; the Compose hash did not.
  - `tools/test_generate_oracle.py`: 48 tests passed. No `oehr-oracle` containers, volumes or networks remained after capture.
- 2026-12-17, source-only hardening after the committed capture (three commits after `81169b47`): bounded HTTP response bodies, corpus-id and capture-path containment, and install-time revalidation for `--replace`. These changes affect only failure handling. None of them changes a request, a normalization rule or the bytes written for an accepted response.
  - The earlier capture kept generator sha256 `5f76b5a928acb13bfeed960e20c258517f4c6a5d45242d932d0fe6c73e960f3b` until the AQL extension recaptured with the hardened generator.
  - The `compose.oracle.yml` and `aql_corpus.json` hashes in the manifest matched the source files at that time.
  - After the change, `validate_capture` accepted the unchanged `captures/` (669 files). `compare` of `captures/` against the earlier scratch run reported "compared 669 vs 669 files: IDENTICAL". `tools/test_generate_oracle.py` passed 48 tests with no skips; the symlink, junction and hard-link cases ran.
  - No Docker run was made. The `oehr-oracle` label filters on containers, volumes and networks were empty.
- 2026-12-17, generator with `query_parameters` support (172-query corpus), the loopback-only no-proxy/no-redirect client and the SDK citations unified on openEHR_SDK `v2.36.0` (`0c0f6de7`):
  - Two fresh runs produced trees with identical file sets and bytes: the committed `captures/` run and a scratch run.
  - Each tree has 669 files, and the longest repository-relative path is 130 characters.
  - `compare` reported "compared 669 vs 669 files: IDENTICAL".
  - `tools/test_generate_oracle.py`: 30 tests OK.
- 2026-12-17, case-id short paths and the `captures/diagnostics/` split: two runs of 668 files each were identical.
- The previous layout (550 files, paths up to 185 characters) and the earlier two-stack generator (437 files, three runs) had likewise reproduced byte-identically.
- After every run, `docker ps -a`, `docker volume ls` and `docker network ls` filtered by `label=com.docker.compose.project=oehr-oracle` returned nothing.
- `LICENSE` and `NOTICE` git blob SHA-1s were recomputed locally and match the upstream blobs above.
