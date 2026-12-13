# openEHR CNF Robot CORE suite

The CORE test suites of the openEHR Conformance (CNF) Robot Framework test suite and their shared `_resources`, vendored so the conformance runner (`test/conformance`) can execute them against Ignixa openEHR (ADR 2612 acceptance criterion 6).

| | |
|---|---|
| Upstream repository | https://github.com/openEHR/specifications-CNF |
| Pinned commit | `239dfb4ed2c634ca713aee95df074604a6f5ab56` (the same commit pinned by `vendor/openehr-cnf-templates` and `vendor/openehr-cnf-compositions`) |
| Upstream paths | under `tests/platform/robot/`: `I_DEFINITION_ADL14/**`, `I_EHR_SERVICE/**`, `I_EHR_STATUS/**`, `I_EHR_COMPOSITION/**`, `I_EHR_CONTRIBUTION/**` and `_resources/**` (minus the exclusions below); plus `tests/LICENSE` and `tests/requirements.txt` |
| Local layout | the upstream path with the `tests/platform/` prefix removed, so `tests/platform/robot/X` is `robot/X` here. The suites resolve `${EXECDIR}/robot/_resources/...`, so the runner uses a staged copy of this folder as Robot's `EXECDIR`. `tests/LICENSE` is `LICENSE` and `tests/requirements.txt` is `requirements.txt` |
| License | Apache-2.0 for the upstream `tests/` tree. `LICENSE` is a verbatim copy of upstream `tests/LICENSE` (blob `ce9b5755c9740e27a269d162fb89e356e25c4a69`), which holds the upstream copyright line "Copyright (c) 2019 Vitasystems GmbH and Hannover Medical School" and the Apache-2.0 boilerplate notice. `LICENSE-Apache-2.0.txt` is the full Apache License 2.0 text (SHA-256 `cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30`), copied byte-for-byte from the sibling vendor folders; it is not an upstream file. The upstream root `LICENSE` (CC BY-SA 3.0) covers the specification documents, not the `tests/` tree. |
| Embedded notices | per-file Apache-2.0 headers and copyright lines, inventoried under "Embedded notices"; no Creative Commons or share-alike content was found |
| Modifications | 1 file renamed (a newline in its upstream name); bytes unchanged. See "Modifications" |
| Excluded | 1 upstream file (`status_report.robot`, hard-coded Slack token). See "Excluded files" |
| Files | 279 upstream files (including `LICENSE` and `requirements.txt`) + `LICENSE-Apache-2.0.txt` + `SOURCE.md` + `.gitattributes` |
| Size | 1,459,813 bytes of upstream files |

## Redistribution terms

- Everything vendored here comes from the upstream `tests/` tree, which `tests/LICENSE` places under Apache-2.0. Redistribution is permitted under that license; keep `LICENSE` and the per-file notices.
- The test sources keep their own Apache-2.0 headers and copyright lines (codes A, C1 to C6, M under "Embedded notices"). They are unmodified, so those notices are retained as published.
- No file carries a Creative Commons, share-alike or other non-Apache license notice. The CC BY-SA 3.0 template fixture that upstream keeps in `_resources/test_data_sets/valid_templates/` is not part of this folder (see "Composition with sibling folders"); `vendor/openehr-cnf-templates` records why it excluded it.
- Upstream has no `NOTICE` file in the `tests/` tree.

## Verification

Every file was extracted with `git cat-file blob` from a clone of the pinned upstream commit (read from the object store, because one upstream path contains a newline and cannot exist on Windows). Its git blob id (SHA-1 of `blob <size>\0<bytes>`) and size were checked against `git ls-tree -r -l` at that commit before and after writing; all 279 files match. The table lists the upstream (SHA-1) blob id. This repository uses SHA-256 object ids, so `git hash-object` here will not reproduce them; recompute SHA-1 over `blob <size>\0<bytes>` instead, or compare against a checkout of the pinned upstream commit. Bytes are not modified: line endings are mixed (LF and CRLF), and `.gitattributes` here sets `-text` so Git on any platform stores them unchanged. The repository root `.gitignore` was checked with `git check-ignore --no-index -v` over every file here and ignores none of them, so this folder needs no `.gitignore` of its own.

34 upstream files have mode `100755` (marked in the table); the executable bit is not preserved and is not meaningful for Robot sources and fixtures.

Upstream `tests/requirements.txt` (vendored here as `requirements.txt`, for reference only) pins Robot Framework 4.0.3 and psycopg2, which do not run on Python 3.12. The runner pins its own set in `test/conformance/requirements.txt`; do not install this file.

## Modifications

One file name differs from upstream; the file's bytes are unchanged.

- Upstream `tests/platform/robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_version-bad_ehr\n.robot` has a literal newline before `.robot`, which cannot exist on Windows. It is written as `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_version-bad_ehr.robot` (newline removed). No other name was invalid on Windows or collided case-insensitively. Names with spaces, parentheses and `__init__ .robot` are kept as upstream has them.

## Known upstream defect: I_DEFINITION_ADL14 resource imports

- At the pinned commit, all 16 leaf files under `robot/I_DEFINITION_ADL14/<sub>/` contain `Resource ../_resources/keywords/template_opt1.4_keywords.robot`. Example: `I_DEFINITION_ADL14/upload_opt/I_DEFINITION_ADL14.upload_opt-valid_opt.robot` line 39.
- From `<sub>/` that import resolves to `I_DEFINITION_ADL14/_resources/...`, which does not exist. Upstream moved the files one level deeper and did not update the import.
- The vendored files are left unmodified. In its staged copy only, the runner (`test/conformance`, adaptation RA-4 "layout shim") does not copy `_resources`: it writes a small forwarding stub resource file at each missing `../_resources/...` import target (for example under `I_DEFINITION_ADL14/_resources/keywords/`), and each stub imports the real staged file, so the imports resolve as written. See `test/conformance/README.md` for the details.

## Composition with sibling folders

The upstream tree keeps all fixtures in `robot/_resources/test_data_sets/`. Two other vendor folders hold parts of it, so this folder deliberately omits them:

- `vendor/openehr-cnf-templates/{valid_templates,invalid_templates}` provides `test_data_sets/valid_templates/**` and `test_data_sets/invalid_templates/**` (169 + 21 upstream files; that folder excludes one CC BY-SA fixture, which is not re-vendored here).
- `vendor/openehr-cnf-compositions/*` provides 68 JSON fixtures under `test_data_sets/` (`compositions/CANONICAL_JSON`, `compositions/valid`, `data_load/compositions`, `query/data_load/**`, `ehr/valid`, `contributions/valid`). All 68 were compared byte-for-byte with the upstream blobs and are identical, so they are not vendored again here.

The runner (`test/conformance`) overlays those folders onto `robot/_resources/test_data_sets/` in its staged copy of this folder to reproduce the upstream tree. This folder alone is not a complete suite.

## Excluded files

- `tests/platform/robot/_resources/status_report.robot` (upstream blob `d95f47bdeaf61bf51f9041f8b6cbe83690247891`) is not vendored. It is a Slack status-reporting helper that embeds a hard-coded Slack OAuth access token (`xoxp-...`) in two keywords. Policy forbids committing credentials, even stale ones, and no CORE suite or vendored resource imports the file (only a commented-out line in `_resources/tools/license_adder/add_license.sh` mentions it). Nothing else is affected.

## Not vendored

Outside the CORE scope of ADR 2612 acceptance criterion 6 (upstream file counts under the pinned commit):

- `tests/ top-level other (README, scripts, Taskfile, db cleanup, tmp docs)`: 9 files
- `platform/manual_testing`: 5 files
- `I_ADMIN_SERVICE`: 8 files
- `I_DEFINITION_QUERY`: 8 files
- `I_EHR_DIRECTORY`: 48 files
- `I_QUERY_SERVICE`: 7 files
- `SECURITY_TESTS`: 8 files
- `ci_test_dummy.robot`: 1 files

`tests/README.md` is not needed. The `_resources/test_data_sets/` fixtures listed under "Composition with sibling folders" are held by the sibling folders.

`_resources/test_data_sets/query/**` is also not vendored, except four files (302 upstream files left out; the `query/data_load/**` JSON fixtures held by `vendor/openehr-cnf-compositions` are unaffected). It is AQL query data used only by the `I_QUERY_SERVICE` suite, which is not vendored (outside CORE); it is left out to keep repository paths short (the longest paths under `query/` were 206 characters). The four kept files are used by the CORE `I_EHR_COMPOSITION/COMPOSITION_WITH_DIFFERENT_TIME_ZONES` suites through `_resources/keywords/aql_query_keywords.robot` lines 39 to 42:

- `query/aql_queries_valid/get_time_from_ehr.json` (`${TIME QUERY DATA SET}`, line 39)
- `query/expected_results/loaded_db/get_time_from_ehr_Berlin_time_zone.json` (`${Berlin Time Zone Expected DATA SET}`, line 40)
- `query/expected_results/loaded_db/get_time_from_ehr_no_time_zone.json` (`${No Time Zone Expected DATA SET}`, line 41)
- `query/expected_results/loaded_db/get_time_from_ehr_utc_time_zone.json` (`${UTC Time Zone Expected DATA SET}`, line 42)

The suites `COMPOSITION_JSON_Berlin_time_zone.robot`, `COMPOSITION_JSON_no_time_zone.robot` and `COMPOSITION_JSON_utc.robot` call `Replace Uid With Actual` and `execute ad-hoc query and check result (loaded DB)` with those variables. No other CORE suite calls a keyword that reads `test_data_sets/query/`: `I_EHR_STATUS/get_versioned_ehr_status/C.6__C)_..._By_Time.robot` and `C.6__D)_..._By_Version.robot` import `aql_query_keywords.robot` but call none of its query keywords.

## Embedded notices

All 279 upstream files were scanned (case-insensitively) for `copyright`, `(c)`, `licen[sc]e`, `creative commons`, `cc-by`, `share-alike`, `attribution`, `apache` and `author`. No Creative Commons, share-alike or attribution-style notice exists. Personal email addresses, if any, are deliberately not reproduced here.

| Code | Notice | Files |
|---|---|---|
| A | Apache-2.0 file header ("Licensed under the Apache License, Version 2.0 ...") | 149 |
| C1 | `Copyright (c) 2019 Wladislaw Wagner (Vitasystems GmbH), Pablo Pazos (Hannover Medical School).` | 125 |
| C2 | `Copyright (c) 2019 Wladislaw Wagner (Vitasystems GmbH), Pablo Pazos (Hannover Medical School), Nataliya Flusman (Solit Clouds), Nikita Danilin (Solit Clouds)` | 7 |
| C3 | `Copyright (c) 2021 Jake Smolka (Hannover Medical School), Wladislaw Wagner (Vitasystems GmbH), Pablo Pazos (Hannover Medical School).` | 10 |
| C4 | `Copyright (c) 2019 Wladislaw Wagner (Vitasystems GmbH), Jake Smolka (Hannover Medical School).` | 3 |
| C5 | `Copyright (c) 2019 Wladislaw Wagner (Vitasystems GmbH).` | 2 |
| C6 | `Copyright (c) 2020 Wladislaw Wagner (www.trustincode.de), (Vitasystems GmbH).` | 2 |
| M | `Metadata Author(s) ...` documentation line naming the upstream authors (not a license notice) | 46 |

### Reader notes

- `LICENSE` is the Apache-2.0 notice itself (no code).
- `robot/_resources/tools/license_adder/license_template` and `add_license.sh` are upstream tooling that writes the Apache header into `.robot` files; `license_template` carries the C-code copyright line shown in the table.
- `robot/_resources/tools/helpers/generate_test_suite.py` carries an `Author: Wladislaw Wagner` docstring line (no license text).
- `copyright = <"">`, `<other_details id="Copyright">` and `original_author` hits in `.opt` / `.oet` files are empty template metadata fields, not notices. The `legal guardian consent author` hits in FLAT JSON are clinical value text.
- `robot/_resources/variables/sut_config.py` holds sample `Authorization` headers, including two Basic-auth values that decode to `ehrbase-user` / `ehrbase-admin` with the upstream sample passwords of the EHRbase demo setup. They are upstream sample configuration for a local test server, not credentials of this project. `suite_settings.robot` only mentions `Authorization` in comments. The runner supplies its own security configuration.

## Files

Paths are relative to this folder. Upstream path = `tests/platform/` + path unless shown. Blob = upstream git blob id (SHA-1) at the pinned commit. License = Apache-2.0 (`LICENSE` and `LICENSE-Apache-2.0.txt` here) for every row. Notice = codes under "Embedded notices". Modification = "none" or the rename. `x` in the Mode column marks upstream mode `100755`.

| File | Upstream path (if different) | Blob (SHA-1) | Size | Mode | Notice | Modification |
|---|---|---|---|---|---|---|
| `LICENSE` | `tests/LICENSE` | `ce9b5755c9740e27a269d162fb89e356e25c4a69` | 586 |  | - | none |
| `requirements.txt` | `tests/requirements.txt` | `e3894228889556fc1b58672d134b7050e5acb821` | 319 | x | none | none |
| `robot/I_DEFINITION_ADL14/__init__.robot` |  | `5280d85eb008a87a97cd212706e02e3de993c5af` | 1242 |  | A, C1, M | none |
| `robot/I_DEFINITION_ADL14/delete_opt/I_DEFINITION_ADL14.delete_opt-delete_existing.robot` |  | `189f64c59b58b78b3cb73ab50bb795381fac4963` | 1080 |  | A, C1 | none |
| `robot/I_DEFINITION_ADL14/delete_opt/I_DEFINITION_ADL14.delete_opt-delete_latest_version.robot` |  | `d73d81094df24e70a13bbaf5e87680bbd5100946` | 1046 |  | A, C1 | none |
| `robot/I_DEFINITION_ADL14/delete_opt/I_DEFINITION_ADL14.delete_opt-delete_non_existing.robot` |  | `096817f419a195478075e6645071d899edeba8e7` | 1043 |  | A, C1 | none |
| `robot/I_DEFINITION_ADL14/delete_opt/I_DEFINITION_ADL14.delete_opt-delete_specific_version.robot` |  | `e207c90888b515b9a05849e0bbe906dcdd75ceea` | 1051 |  | A, C1 | none |
| `robot/I_DEFINITION_ADL14/get_opt/I_DEFINITION_ADL14.get_opt-get_single.robot` |  | `690769ea05984bd6853ad254c70c0d7243a201e4` | 5237 | x | A, C1 | none |
| `robot/I_DEFINITION_ADL14/get_opt/I_DEFINITION_ADL14.get_opt-retrieve_fail.robot` |  | `26fef1142fcf326bf31ea5a2242ea1728e8c9e26` | 2636 | x | A, C1 | none |
| `robot/I_DEFINITION_ADL14/get_opt/I_DEFINITION_ADL14.get_opt-retrieve_latest_version.robot` |  | `3a31ea752195e46ed8d5fd13952814cd169bf250` | 2194 |  | A, C1 | none |
| `robot/I_DEFINITION_ADL14/get_opt/I_DEFINITION_ADL14.get_opt-retrieve_specific_version.robot` |  | `21c95338edff4bf1e64c73fe46d93ffd521afeb2` | 2277 |  | A, C1 | none |
| `robot/I_DEFINITION_ADL14/get_opts/I_DEFINITION_ADL14.get_opts-retrieve_all.robot` |  | `37cf7ce4a94e24d704b50e6435ae537c00e2039f` | 6071 | x | A, C1 | none |
| `robot/I_DEFINITION_ADL14/get_opts/I_DEFINITION_ADL14.get_opts-retrieve_all_no_opts.robot` |  | `738912200195b02b639249de9775dd5072be41b9` | 2211 |  | A, C1 | none |
| `robot/I_DEFINITION_ADL14/upload_opt/I_DEFINITION_ADL14.upload_opt-invalid_opt.robot` |  | `fa4eea33f5cbbdd9eabcb3007cf20757da625b31` | 3143 |  | A, C1 | none |
| `robot/I_DEFINITION_ADL14/upload_opt/I_DEFINITION_ADL14.upload_opt-valid_opt.robot` |  | `e477848b9a7072be146bbcfef800fb4391d01239` | 3850 |  | A, C1 | none |
| `robot/I_DEFINITION_ADL14/upload_opt/I_DEFINITION_ADL14.upload_opt-valid_opt_twice_conflict.robot` |  | `ed9a3463f74af91858931d9e332a15f1dc2d4b52` | 4324 |  | A, C1 | none |
| `robot/I_DEFINITION_ADL14/upload_opt/I_DEFINITION_ADL14.upload_opt-valid_opt_twice_no_conflict.robot` |  | `e252a4f9e1165e5a5d2c63cd15283994c13db283` | 4674 |  | A, C1 | none |
| `robot/I_DEFINITION_ADL14/validate_opt/I_DEFINITION_ADL14.validate_opt-invalid_opt.robot` |  | `9b6a4cefee50fd5dbae4be4d193d32e230314e58` | 4490 |  | A, C1 | none |
| `robot/I_DEFINITION_ADL14/validate_opt/I_DEFINITION_ADL14.validate_opt-valid_opt.robot` |  | `838c28b73ecae2d3aa8e120c90ed2b5892eb8f19` | 7792 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/COMPOSITION_WITH_DIFFERENT_TIME_ZONES/COMPOSITION_JSON_Berlin_time_zone.robot` |  | `d375e5f96c502da37785404de80b005cba4fadb9` | 2253 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/COMPOSITION_WITH_DIFFERENT_TIME_ZONES/COMPOSITION_JSON_no_time_zone.robot` |  | `4b2c3d538c41fd9bf666b9e3d451578e3a84be01` | 2233 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/COMPOSITION_WITH_DIFFERENT_TIME_ZONES/COMPOSITION_JSON_utc.robot` |  | `f5d837b25674841d43bfea37686fe26689765f85` | 2219 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/COMPOSITION_WITH_DIFFERENT_TIME_ZONES/__init__.robot` |  | `feecd1652ee024d8ad2a730a6dc65571c185c027` | 1092 |  | A, C1, M | none |
| `robot/I_EHR_COMPOSITION/__init__.robot` |  | `1ae948cb1a33fd1db658b60eaa07033adccc8e96` | 1114 | x | A, C1, M | none |
| `robot/I_EHR_COMPOSITION/create_composition/I_EHR_COMPOSITION.create_composition-event.robot` |  | `909c4a776ba08a4977e46ae615867230237c7ca4` | 1608 |  | A, C2 | none |
| `robot/I_EHR_COMPOSITION/create_composition/I_EHR_COMPOSITION.create_composition-event_bad_ehr.robot` |  | `7c4f8bb2c4dfcb4e42bee0ae9b26f5d97dade514` | 2182 |  | A, C2 | none |
| `robot/I_EHR_COMPOSITION/create_composition/I_EHR_COMPOSITION.create_composition-event_bad_opt.robot` |  | `1cb177432e962be515f3626073128ba9756ce6c7` | 1986 |  | A, C2 | none |
| `robot/I_EHR_COMPOSITION/create_composition/I_EHR_COMPOSITION.create_composition-invalid_event.robot` |  | `a4d8d550fbe5620b45e9dfb9b90183c6ef0f20bb` | 2401 |  | A, C2 | none |
| `robot/I_EHR_COMPOSITION/create_composition/I_EHR_COMPOSITION.create_composition-invalid_persistent.robot` |  | `1a5ae1e3b37f28aa461d32099aa410921b24343b` | 2527 |  | A, C2 | none |
| `robot/I_EHR_COMPOSITION/create_composition/I_EHR_COMPOSITION.create_composition-persistent.robot` |  | `491a90b4947f63b9c1275ea31f89fb467965d302` | 2469 |  | A, C2 | none |
| `robot/I_EHR_COMPOSITION/create_composition/I_EHR_COMPOSITION.create_composition-same_opt_twice.robot` |  | `b78ae321c355feb52f8f3a1a878c91ebf3f9e791` | 3343 |  | A, C2 | none |
| `robot/I_EHR_COMPOSITION/create_composition/__init__.robot` |  | `06e6ef50f16390dd47d336613ba4137bc0c1a8d3` | 1073 | x | A, C1, M | none |
| `robot/I_EHR_COMPOSITION/delete_composition/I_EHR_COMPOSITION.delete_composition-event.robot` |  | `80310558d063e6e3dc236cbaf6094d489537cbec` | 1256 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/delete_composition/I_EHR_COMPOSITION.delete_composition-non_existent.robot` |  | `a2590f8299b1b4ed061c95a91973fb440bc7183f` | 1149 | x | A, C1 | none |
| `robot/I_EHR_COMPOSITION/delete_composition/I_EHR_COMPOSITION.delete_composition-persistent.robot` |  | `81b4fffb953d7d92e74ef22080e6ced3ea111b2e` | 1236 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/delete_composition/__init__.robot` |  | `68d412266ee1888714d87b948da105a0a1db785e` | 1073 | x | A, C1, M | none |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_at_time-bad_composition.robot` |  | `b5baaa82ae62f10510543b58791fafa2ba67fcbe` | 1340 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_at_time-bad_ehr.robot` |  | `9eefb9d63f7a8e20f763929f4bcba7a909260f7d` | 1380 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_at_time-no_time_arg.robot` |  | `ab7618b222009b18e7f3cfee0ebab7506e404b9a` | 1651 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_at_time.robot` |  | `b43e9b061d03a177d018a1318d5b5d1fb67c8c46` | 1307 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_at_times.robot` |  | `f4dfd2be233c6a7b5e1e6999fcfb3b85af774332` | 3115 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_latest-bad_composition.robot` |  | `baa98bcadc949f368287190e1996de5d8fa113af` | 1141 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_latest-bad_ehr.robot` |  | `5374bbe2b6820c4aa554a3088a48b317a17374f5` | 1252 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_latest.robot` |  | `5c20a3f7c0b70d77a436d1c655dbbc320d5163de` | 2448 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_version-bad_ehr.robot` | `tests/platform/robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_version-bad_ehr\n.robot` | `4547be0032cb321d97c66d88a7b28e52b864f23a` | 1299 |  | A, C1 | renamed: newline removed |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_version-bad_version.robot` |  | `5820350b65cd738c4ded1a55b0130a92e48968f8` | 1304 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_version.robot` |  | `20ca23fd3ae0e6644f7b417fd0fc1472ff576bd9` | 1831 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_composition_versions.robot` |  | `d238843459bde455eb090517c4565dc8c58524ce` | 1624 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_versioned_composition-bad_ehr.robot` |  | `736777657ed204dd45b7bf71592b7494a59a571c` | 1157 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_versioned_composition-non_existent.robot` |  | `7f487096ff59c83c838697bb5d5bb95fd87d6f74` | 1148 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/get_composition/I_EHR_COMPOSITION.get_versioned_composition.robot` |  | `a1573071c19ca017bc593d62bc7ac37baebd1d66` | 1375 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/get_composition/__init__.robot` |  | `91859f5b1e0bbd39cc6aea9184649fdaa6fbd5c1` | 1075 | x | A, C1, M | none |
| `robot/I_EHR_COMPOSITION/get_versioned_composition/C.6__A)_Get_Versioned_COMPOSITION.robot` |  | `c3028934acc6a572af0387e6e90435965f08641b` | 3454 |  | A, C3, M | none |
| `robot/I_EHR_COMPOSITION/get_versioned_composition/C.6__B)_Get_Versioned_COMPOSITION_Revision_History.robot` |  | `bbe1317d3bbd293fb4589d1a5a0f770db5c71b73` | 5212 |  | A, C3, M | none |
| `robot/I_EHR_COMPOSITION/get_versioned_composition/C.6__C)_Get_Versioned_COMPOSITION_By_Time.robot` |  | `54823b0fa918e96822be6d2db3d36580d423769f` | 10396 |  | A, C3, M | none |
| `robot/I_EHR_COMPOSITION/get_versioned_composition/C.6__D)_Get_Versioned_COMPOSITION_By_Version.robot` |  | `dd7bf47c4f1cdb179a152a9e1259f6c5dc6cb793` | 6135 |  | A, C3, M | none |
| `robot/I_EHR_COMPOSITION/get_versioned_composition/__init__ .robot` |  | `f6fc72ef75b9969426360fc6750e3282280fb169` | 1330 |  | A, C3, M | none |
| `robot/I_EHR_COMPOSITION/has_composition/I_EHR_COMPOSITION.has_composition-bad_composition.robot` |  | `420129ddb8993b9c5f9d7d143c800402153de9b4` | 1224 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/has_composition/I_EHR_COMPOSITION.has_composition-bad_ehr.robot` |  | `ac642d93fcfccb9adea4506332d84bca378674b7` | 1251 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/has_composition/I_EHR_COMPOSITION.has_composition.robot` |  | `358929a9b5ff03053ed30e39addafdd6f0c886cd` | 1606 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/update_composition/I_EHR_COMPOSITION.update_composition-event.robot` |  | `7cd9f1433ddb5219ed97c83c6d87aaae56992928` | 1344 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/update_composition/I_EHR_COMPOSITION.update_composition-non_existent.robot` |  | `87acfc3a017c01279eb7f305983f6fc295a455ea` | 1240 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/update_composition/I_EHR_COMPOSITION.update_composition-persistent.robot` |  | `f01e7ace424caf811307c729b2d2a128421a54ac` | 1356 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/update_composition/I_EHR_COMPOSITION.update_composition-wrong_template.robot` |  | `b42134c67647695b91f6c5898a9b74c0ddf72fdb` | 1695 |  | A, C1 | none |
| `robot/I_EHR_COMPOSITION/update_composition/__init__.robot` |  | `b34ddcb54dd97831a29993ba37f505c2edf809f2` | 1073 | x | A, C1, M | none |
| `robot/I_EHR_CONTRIBUTION/__init__.robot` |  | `f0e515ed1b06b9600aaa707acb7670caf576f36a` | 1098 |  | A, C1, M | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/I_EHR_CONTRIBUTION.commit_contribution-delete.robot` |  | `c2ec218a579d956ea323084a879a9bd4026e87cc` | 2851 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/I_EHR_CONTRIBUTION.commit_contribution-empty.robot` |  | `1d3f97123eaa7f7fd1d325985f401f0c35526562` | 1758 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/I_EHR_CONTRIBUTION.commit_contribution-event_composition.robot` |  | `20bbb524924290c562c1e1c62332bf45006c9241` | 2633 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/I_EHR_CONTRIBUTION.commit_contribution-invalid_composition.robot` |  | `9051d5e55f3644389af62a309fb16d048a7ba658` | 1990 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/I_EHR_CONTRIBUTION.commit_contribution-minimal_ehr_status.robot` |  | `6cd281a08f0c20f3e8afd4967c1cc0db8e7c1d2a` | 2176 |  | A, C4 | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/I_EHR_CONTRIBUTION.commit_contribution-non_exiting_opt.robot` |  | `d3846ddeac7459d257c17e9e277bc45c857ceacd` | 1910 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/I_EHR_CONTRIBUTION.commit_contribution-persistent_composition.robot` |  | `630dccd352af74f53fbec6bc3f5473c0f75fe718` | 2794 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/I_EHR_CONTRIBUTION.commit_contribution-two_commits_second_creation.robot` |  | `24d985882896eb17a71aad72282d4c4b5892ff46` | 2880 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/I_EHR_CONTRIBUTION.commit_contribution-two_commits_second_invalid.robot` |  | `7079afb1b86d662f62eba3e2a4555a036188d201` | 2694 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/I_EHR_CONTRIBUTION.commit_contribution-valid_composition.robot` |  | `cb47a4b350c8bf4b15b1e9da08bf1a0a94b0c37c` | 2554 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/I_EHR_CONTRIBUTION.commit_contribution-valid_directory.robot` |  | `9eaf25019f67a51c6c40d46188e68885e58f62b4` | 2561 |  | A, C4 | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/I_EHR_CONTRIBUTION.commit_contribution-valid_invalid_compositions.robot` |  | `84128736ec530fa46643fe80ba3be1da73296bd3` | 2162 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/TODO-I_EHR_CONTRIBUTION.commit_contribution-ehr_status_invalid_change_type.robot` |  | `0555aee15a0973c22811cc609fb51c9115582ebd` | 23 |  | none | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/TODO-I_EHR_CONTRIBUTION.commit_contribution-fail_create_existing_directory.robot` |  | `0555aee15a0973c22811cc609fb51c9115582ebd` | 23 |  | none | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/TODO-I_EHR_CONTRIBUTION.commit_contribution-fail_modify_non_existing_directory.robot` |  | `0555aee15a0973c22811cc609fb51c9115582ebd` | 23 |  | none | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/TODO-I_EHR_CONTRIBUTION.commit_contribution-full_ehr_status.robot` |  | `0555aee15a0973c22811cc609fb51c9115582ebd` | 23 |  | none | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/TODO-I_EHR_CONTRIBUTION.commit_contribution-invalid_ehr_status.robot` |  | `0555aee15a0973c22811cc609fb51c9115582ebd` | 23 |  | none | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/TODO-I_EHR_CONTRIBUTION.commit_contribution-update_existing_directory.robot` |  | `0555aee15a0973c22811cc609fb51c9115582ebd` | 23 |  | none | none |
| `robot/I_EHR_CONTRIBUTION/commit_contribution/__init__.robot` |  | `be9b32283336f869c0ca890ec3f6acb2ef797c42` | 734 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/get_contribution/I_EHR_CONTRIBUTION.get_contribution-bad_contribution.robot` |  | `3954b7a800cd0988e09ff3fc8929388c4ddbc4c4` | 1965 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/get_contribution/I_EHR_CONTRIBUTION.get_contribution-bad_ehr.robot` |  | `f6db53fff2801fb067b800789b302c6c845bacc6` | 1710 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/get_contribution/I_EHR_CONTRIBUTION.get_contribution-empty_ehr.robot` |  | `f449bd9f97c2c8a5943ec274e738fb8427cb9a67` | 1800 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/get_contribution/I_EHR_CONTRIBUTION.get_contribution-existing.robot` |  | `ad1aa1e856e589933c19298e14e7b75ca4a77a4d` | 1837 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/get_contribution/__init__.robot` |  | `67fbab79dd6cee6ad003020fd9d409902dbe6df2` | 731 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/has_contribution/I_EHR_CONTRIBUTION.has_contribution-bad_contribution.robot` |  | `df6ec945204014ff0c2d5ea3b194fc9de86940dc` | 1992 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/has_contribution/I_EHR_CONTRIBUTION.has_contribution-bad_ehr.robot` |  | `058375b76a0fe13655fb0c9e18964d129ebad887` | 1646 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/has_contribution/I_EHR_CONTRIBUTION.has_contribution-empty_ehr.robot` |  | `c4a922ff7d51087c1acee077984a56189b3522f2` | 1747 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/has_contribution/I_EHR_CONTRIBUTION.has_contribution-existing.robot` |  | `b722bda8809276c50e6f9e8d2e2b76f7ddf34b40` | 1902 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/has_contribution/__init__.robot` |  | `031b774d99ce3ae8ae5cd16e11f454beb5ef1481` | 731 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/list_contributions/I_EHR_CONTRIBUTION.list_contributions-empty.robot` |  | `bccf6cc609c9dac158bcbdd750a60fe9ddfaf4f8` | 1759 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/list_contributions/I_EHR_CONTRIBUTION.list_contributions-non_existing_ehr.robot` |  | `8be08386fbafb07f36999ae532e3f0c8bdb2f456` | 1724 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/list_contributions/I_EHR_CONTRIBUTION.list_contributions-post_commit.robot` |  | `169da81fba67860bc3a37f7e6eded4ffa576e83e` | 1916 |  | A, C1 | none |
| `robot/I_EHR_CONTRIBUTION/list_contributions/TODO-I_EHR_CONTRIBUTION.list_contributions-ehr_containing_directory.robot` |  | `0555aee15a0973c22811cc609fb51c9115582ebd` | 23 |  | none | none |
| `robot/I_EHR_CONTRIBUTION/list_contributions/TODO-I_EHR_CONTRIBUTION.list_contributions-ehr_containing_ehr_status.robot` |  | `0555aee15a0973c22811cc609fb51c9115582ebd` | 23 |  | none | none |
| `robot/I_EHR_CONTRIBUTION/list_contributions/__init__.robot` |  | `a540dadc8ea72621b565264c6c715d11e3909425` | 732 |  | A, C1 | none |
| `robot/I_EHR_SERVICE/__init__.robot` |  | `ebcd817ba41fc757e1e113c88834d6c8df798223` | 1083 |  | A, C1, M | none |
| `robot/I_EHR_SERVICE/create_ehr/I_EHR_SERVICE.create_ehr-main.robot` |  | `0812826dd290805e8b32df9c3bb6b0284ebf0055` | 39584 |  | A, C1, M | none |
| `robot/I_EHR_SERVICE/create_ehr/I_EHR_SERVICE.create_ehr-same_ehr_twice.robot` |  | `d8270ecb69e4350dd20ad7f34986d7187f9fc22a` | 2815 |  | A, C1, M | none |
| `robot/I_EHR_SERVICE/create_ehr/I_EHR_SERVICE.create_ehr-two_ehrs_same_patient.robot` |  | `7800c958883c66bd7ea8a16d4bfe86ca8beb4883` | 1590 |  | A, C1, M | none |
| `robot/I_EHR_SERVICE/create_ehr/__init__.robot` |  | `fd402db5a1837d9831d87180f70f7f6a335f1ce1` | 1011 |  | A, C1 | none |
| `robot/I_EHR_SERVICE/get_ehr/I_EHR_SERVICE.get_ehr-existing_ehr_by_ehr_id.robot` |  | `0cbc8f575e9094590f4306cfaacbdbb5e48dbb7a` | 1283 |  | A, C1, M | none |
| `robot/I_EHR_SERVICE/get_ehr/I_EHR_SERVICE.get_ehr-existing_ehr_by_subject_id.robot` |  | `f0ed5cd992c6b1b8f9630e29c2178d41d118153e` | 1380 |  | A, C1, M | none |
| `robot/I_EHR_SERVICE/get_ehr/I_EHR_SERVICE.get_ehr-get_ehr_by_invalid_ehr_id.robot` |  | `8fcef40bcb561155d7f001aa42b7fbb0c77d69d4` | 1234 |  | A, C1, M | none |
| `robot/I_EHR_SERVICE/get_ehr/I_EHR_SERVICE.get_ehr-get_ehr_by_invalid_subject_id.robot` |  | `db49e4139ce576dc2defb81dbf02e7c66a36f998` | 1270 |  | A, C1, M | none |
| `robot/I_EHR_SERVICE/get_ehr/__init__.robot` |  | `5c8b464f926dbc07d0e8cf728f3adf112a45b791` | 1002 |  | A, C1 | none |
| `robot/I_EHR_SERVICE/has_ehr/I_EHR_SERVICE.has_ehr-existing_ehr_id.robot` |  | `54210325c1b1f261ef9ad80e3602911488f5c1b8` | 1803 |  | A, C1, M | none |
| `robot/I_EHR_SERVICE/has_ehr/I_EHR_SERVICE.has_ehr-existing_subject_id.robot` |  | `eccb0ebc50b82ae1ca47b1615f4254e86072d030` | 1213 |  | A, C1, M | none |
| `robot/I_EHR_SERVICE/has_ehr/I_EHR_SERVICE.has_ehr-non_existing_ehr_id.robot` |  | `a63680c5e9399a898b828c478c95ef03b1df0d54` | 1213 |  | A, C1, M | none |
| `robot/I_EHR_SERVICE/has_ehr/I_EHR_SERVICE.has_ehr-non_existing_subject_id.robot` |  | `a254e95bf31b26c5b53f6c74a313658c96662e52` | 1225 |  | A, C1, M | none |
| `robot/I_EHR_SERVICE/has_ehr/__init__.robot` |  | `e7ad8a37f8e7740e68568a56c9f14457e66dadb1` | 1002 |  | A, C1 | none |
| `robot/I_EHR_STATUS/__init__.robot` |  | `ba7d9cea41a2b3670d4fe5051a836e2ac62ef94d` | 1107 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/clear_ehr_modifiable/I_EHR_STATUS.clear_ehr_modifiable-bad_ehr.robot` |  | `b0a3c84721a2017c6b7ef165c488478034779fdb` | 1302 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/clear_ehr_modifiable/I_EHR_STATUS.clear_ehr_modifiable-existing_ehr.robot` |  | `dc78c4b25f442ad6bcb7e0480e724b33f14c818e` | 1333 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/clear_ehr_modifiable/__init__.robot` |  | `895bd76455f99c4621223ea7918367d0a0671be9` | 1162 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/clear_ehr_queryable/I_EHR_STATUS.clear_ehr_queryable-bad_ehr.robot` |  | `5136a0a935071553d9b7fe05bc861774057560e3` | 1301 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/clear_ehr_queryable/I_EHR_STATUS.clear_ehr_queryable-existing_ehr.robot` |  | `6f78a3ca83eedb408df31843735cc1877aea0cc0` | 1332 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/clear_ehr_queryable/__init__.robot` |  | `61578bf308257341d78efe91e802e572ccd10e50` | 1160 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/get_ehr_status/I_EHR_STATUS.get_ehr_status-bad_ehr.robot` |  | `712b3de9c2823e5cd9b6bc96624807ca846aa211` | 1776 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/get_ehr_status/I_EHR_STATUS.get_ehr_status-get_by_ehr_id.robot` |  | `44f58a5f32a97c52c37c13f3b7572df14e47ab16` | 2781 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/get_ehr_status/__init__.robot` |  | `9f5b2cf45210b2d2e96932c3e5885d020ec2c082` | 1123 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/get_versioned_ehr_status/C.6__A)_Get_Versioned_EHR_STATUS.robot` |  | `75bd921f61aef9a15b7a9fbc469820dbc31ef62c` | 2646 |  | A, C3, M | none |
| `robot/I_EHR_STATUS/get_versioned_ehr_status/C.6__B)_Get_Versioned_EHR_STATUS_Revision_History.robot` |  | `fe602b967ea094acd7a22d0a9cdc4ad5ab35fd98` | 4956 |  | A, C3, M | none |
| `robot/I_EHR_STATUS/get_versioned_ehr_status/C.6__C)_Get_Versioned_EHR_STATUS_By_Time.robot` |  | `516b9fa0efc9349bb3183fa45003df220189388b` | 9811 |  | A, C3, M | none |
| `robot/I_EHR_STATUS/get_versioned_ehr_status/C.6__D)_Get_Versioned_EHR_STATUS_By_Version.robot` |  | `82aadb35acc4c1456076e9fa02e844a98c806513` | 6032 |  | A, C3, M | none |
| `robot/I_EHR_STATUS/get_versioned_ehr_status/__init__.robot` |  | `297ea2946052d6c9fcf3cc6656a23bad436316dd` | 1212 |  | A, C3, M | none |
| `robot/I_EHR_STATUS/set_ehr_modifiable/I_EHR_STATUS.set_ehr_modifiable-bad_ehr.robot` |  | `282731cebf4723e7a44899299732351d4a7bb391` | 1684 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/set_ehr_modifiable/I_EHR_STATUS.set_ehr_modifiable-existing_ehr.robot` |  | `55566b69e90c0e0b8d5b9dfa4788a743d6b48820` | 1818 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/set_ehr_modifiable/__init__.robot` |  | `4b9f9f4a0b207e66c4c72f0103c9ddf85ad41b05` | 1156 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/set_ehr_queryable/I_EHR_STATUS.set_ehr_queryable-bad_ehr.robot` |  | `10cb633f822bd9467fcb026d7f0f5a47c4608984` | 1680 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/set_ehr_queryable/I_EHR_STATUS.set_ehr_queryable-existing_ehr.robot` |  | `c437f9fc05008fa953bbe8a8fdf5444f2d1220b2` | 1799 |  | A, C1, M | none |
| `robot/I_EHR_STATUS/set_ehr_queryable/__init__.robot` |  | `c367ddc8b20b4b9c7c6e3597e5676b976925ec63` | 1154 |  | A, C1, M | none |
| `robot/_resources/README.txt` |  | `329a050281277aeef54fb56d4d7581401942cf69` | 42 | x | none | none |
| `robot/_resources/keywords/admin_keywords.robot` |  | `96f748fe946924fe3d83db17a8809f0c19ce6df3` | 6717 | x | A, C4 | none |
| `robot/_resources/keywords/aql_query_keywords.robot` |  | `73925a123feb145bd6c244ee754b9a7ded67f8ee` | 109813 | x | A, C1 | none |
| `robot/_resources/keywords/composition_keywords.robot` |  | `c13f36dd3298c8ccb86d47ef5d3bcf4b393fb3d2` | 55819 | x | A, C1 | none |
| `robot/_resources/keywords/contribution_keywords.robot` |  | `938798bd5c6d3c2f4ce53b1a5d7c47eb37ea1396` | 20366 |  | A, C1 | none |
| `robot/_resources/keywords/db_keywords.robot` |  | `2d332f226439979ab25ed447c41768529cf8011b` | 8712 | x | A, C1 | none |
| `robot/_resources/keywords/directory_keywords.robot` |  | `4e28aaeb8dd9073f987160c9a1e0c070fff71abe` | 49896 |  | none | none |
| `robot/_resources/keywords/ehr_keywords.robot` |  | `14d87a9be56e117a343b10eef5fd574d39cf64bc` | 40984 | x | A, C1 | none |
| `robot/_resources/keywords/generic_keywords.robot` |  | `7f9b52ecb0a31959c805f97bba6e0a29049e9e9c` | 33078 | x | A, C1 | none |
| `robot/_resources/keywords/template_opt1.4_keywords.robot` |  | `f4d1d2448e300e086c4da585d2d86d4b439bcb3f` | 13802 | x | A, C1 | none |
| `robot/_resources/keywords/template_opt2.0_keywords.robot` |  | `4da32c0d8e0ce4dd1a5f51a3f053d7482556bb1b` | 829 |  | A, C1 | none |
| `robot/_resources/libraries/composition_validation_lib.py` |  | `544753d899f7364d46d75ba120b1c987115d5950` | 3234 |  | none | none |
| `robot/_resources/libraries/dockerlib.py` |  | `7ca52d125e42e3d4154caea15d493a433365b0f5` | 1984 |  | A, C1 | none |
| `robot/_resources/libraries/jsonlib.py` |  | `488cbe1fa5c11e06de93d8049d2cb0ba67df6bf0` | 12730 |  | A, C5 | none |
| `robot/_resources/libraries/jsonlib_test.py` |  | `43dc7d99408c13011719110b17e466bd0fd14bf1` | 9422 |  | none | none |
| `robot/_resources/libraries/jsonlib_test.robot` |  | `be183373c781fc8d901c35a703926df479f9a4bb` | 6531 |  | A, C5 | none |
| `robot/_resources/libraries/token_decoder.py` |  | `22f1abe26114a9f79dae3d849603aec5682af9be` | 844 |  | A, C6 | none |
| `robot/_resources/logo.jpg` |  | `17565646cf9ad9ca60a7bf6ba029a2762652fe54` | 7096 |  | none | none |
| `robot/_resources/slack-message.json` |  | `44dd9be6b95a0d1441ee9f560c9b54130f3ae3b6` | 2910 |  | none | none |
| `robot/_resources/suite_settings.robot` |  | `a726bc702efe95eec717dd3aa7a753535dd01574` | 5813 | x | A, C1 | none |
| `robot/_resources/test_data_sets/compositions/CANONICAL_XML/nested.en.v1__full.xml` |  | `44c190b9da448208c137b0cdc6fdc7e9952fe53d` | 7990 | x | none | none |
| `robot/_resources/test_data_sets/compositions/CANONICAL_XML/nested.en.v1__full_without_links.xml` |  | `12ae15ec515fd518d696e81da73fc62705bf235f` | 7800 | x | none | none |
| `robot/_resources/test_data_sets/compositions/CANONICAL_XML/nested.en.v1__invalid_opt_doesnt_exist.xml` |  | `a0fe47706fe986c4d5fd6b8424bded065f5bdf21` | 10978 |  | none | none |
| `robot/_resources/test_data_sets/compositions/CANONICAL_XML/nested.en.v1__invalid_wrong_structure.xml` |  | `54c44699c047ce57b5aae7f31d3a0c1cb65d6443` | 10980 |  | none | none |
| `robot/_resources/test_data_sets/compositions/CANONICAL_XML/persistent_minimal.en.v1__full.xml` |  | `845c57464e9ee69911527b3b8a2618d524be4f60` | 3494 | x | none | none |
| `robot/_resources/test_data_sets/compositions/CANONICAL_XML/persistent_minimal.en.v1__full_without_links.xml` |  | `261f7cc44bf40dcb6ed4072c2bc022943cd18733` | 3304 | x | none | none |
| `robot/_resources/test_data_sets/compositions/CANONICAL_XML/persistent_minimal.en.v1__invalid_wrong_structure.xml` |  | `e7b3522640aeff868137da353b7ea2e7dd00aa18` | 7753 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/RIPPLE_-_Conformance_Test_template_20211019014737_000001_1.xml.flat.json` |  | `ac3e671cc28dfc1cdae698d70a47a474c9330f72` | 21684 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/Test_all_types_v2_20211020054038_000001_1.xml.flat.json` |  | `622e7ed341245c70dd1b3c08ec03f1a9730ac963` | 9076 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/alternative_types.en.v1_20211018102043_000001_1.xml.flat.json` |  | `810811dc56b46f5494d18f310762cb932b9020e3` | 1131 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/ehrn_vital_signs.v2__.json` |  | `f425e535ed1e940719aebb70acc6dae37fe317cf` | 1347 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/minimal_action.en.v1_20211018102623_000001_1.xml.flat.json` |  | `584394a98f0f64b27e31c50e627d3af10567d094` | 1045 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/minimal_action_2_20211018102553_000001_1.xml.flat.json` |  | `ea36557b98a52cc418073edad75eb8af6138aced` | 941 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/minimal_admin.en.v1_20211018102636_000001_1.xml.flat.json` |  | `e9d5f8faade8e0671e06731b60276915e4d10a3d` | 803 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/minimal_evaluation.en.v1_20211018102718_000001_1.xml.flat.json` |  | `1e41ba0b87ac6ac8ceef6d3f5746bd237a321ff3` | 760 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/minimal_observation.en.v1_20211018102756_000001_1.xml.flat.json` |  | `8c649fb3f8f481d9f6a77bfa46da97ab4712928f` | 1014 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/nested.en.v1_20211018103338_000001_1.xml.flat.json` |  | `8b1e18ff413e2918de7e351ef25e014610c22796` | 1973 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/nested.en.v1__full.json` |  | `8cddd1ef2533ebbdf0ebff6d60192eac083fdf7d` | 4080 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/nested.en.v1__full.xml.flat.json` |  | `ae50ab3731a7abb7dd85cd80d2ec9ec7cb2c4f75` | 2150 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/nested.en.v1__full_without_links.xml.flat.json` |  | `55707631d170dbb5fb8244e64819ded5b7bd61c0` | 1980 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/nested.en.v1__invalid_wrong_structure.json` |  | `9058985124839f1a7631499b49f61397a37f09a2` | 4079 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/obs_act.en.v1_20211018103027_000001_1.xml.flat.json` |  | `9ea05ac20fe6f62cbda93bc552ba306a35802baa` | 1619 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/obs_admin.en.v1_20211018103037_000001_1.xml.flat.json` |  | `ae05d5ef510004d2be088a8092f9bf9141bc287a` | 1380 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/obs_eva.en.v1_20211018103104_000001_1.xml.flat.json` |  | `9685a4134475ef5c229e5fb2cad36cb7ba5a437f` | 1330 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/obs_inst.en.v1_20211018103116_000001_1.xml.flat.json` |  | `cbca0ed3318b3ad53e5ffa9c64ad64f40ede4e74` | 1713 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/persistent_minimal.en.v1_20211018103314_000001_1.xml.flat.json` |  | `757dadb5404564dd109db06dd63cbddf94d28bd5` | 1194 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/persistent_minimal.en.v1__full.json` |  | `85bfbf55e8848d63ad3be87fe9d4d4ff5d27ca49` | 3745 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/persistent_minimal.en.v1__full.xml.flat.json` |  | `7b63197472f877e8f094835e2c5a5f863f843364` | 1416 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/persistent_minimal.en.v1__full_without_links.xml.flat.json` |  | `3323d1b0f8cbf87f5d8078a4cfdad24a882b7c7d` | 1202 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/persistent_minimal.en.v1__invalid_wrong_structure.json` |  | `c46a6140c9ba6c675eb2750a9726912d0ba8efe4` | 3744 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/persistent_minimal_2.en.v1_20211018103229_000001_1.xml.flat.json` |  | `03bf4c09404dd5c8d67fa7f16e7e84a46491e7fe` | 1196 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/persistent_minimal_all_entries.en.v1_20211018103243_000001_1.xml.flat.json` |  | `f31a4c5d96eca66b7eb091c479842f4b448a2581` | 3524 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/test_all_types.en.v1_20211018101804_000001_1.xml.flat.json` |  | `0fbfb57da50eeaa20a1bb3f0f49da3c24b12be1f` | 9093 |  | none | none |
| `robot/_resources/test_data_sets/compositions/FLAT/time_series.en.v1_20211018103435_000001_1.xml.flat.json` |  | `54b84ced56e67235a27092bf9d633aa149d030f9` | 972 |  | none | none |
| `robot/_resources/test_data_sets/compositions/STRUCTURED/nested.en.v1__full.json` |  | `816df45801c6da4df1f24e2a1f7332a05c1e9e9e` | 4200 |  | none | none |
| `robot/_resources/test_data_sets/compositions/STRUCTURED/nested.en.v1__invalid_wrong_structure.json` |  | `f08a6e65bdeaafb57bec38d1389ae4ff21f4c649` | 4199 |  | none | none |
| `robot/_resources/test_data_sets/compositions/STRUCTURED/persistent_minimal.en.v1__full.json` |  | `421ebc9a2e498b6be924b35d91ae94d3a193016f` | 2907 |  | none | none |
| `robot/_resources/test_data_sets/compositions/STRUCTURED/persistent_minimal.en.v1__invalid_wrong_structure.json` |  | `af85eb322707a9726d98704bb88ac13c6819fa8e` | 2906 |  | none | none |
| `robot/_resources/test_data_sets/compositions/TDD/nested.en.v1__empty` |  | `e69de29bb2d1d6434b8b29ae775ad8c2e48c5391` | 0 |  | none | none |
| `robot/_resources/test_data_sets/compositions/TDD/nested.en.v1__full.xml` |  | `397e01b1e3408171ef49d932039af4755fe019a0` | 8789 |  | none | none |
| `robot/_resources/test_data_sets/compositions/TDD/nested.en.v1__invalid_not_boolean_value.xml` |  | `a50ccdecf345bf14ab2cc37b50e147e20b039207` | 8724 |  | none | none |
| `robot/_resources/test_data_sets/compositions/TDD/nested.en.v1__invalid_opt_doesnt_exist.xml` |  | `596a4cfadcda762e0e5456ba9ad0d1997da71e46` | 8786 |  | none | none |
| `robot/_resources/test_data_sets/compositions/TDD/nested.en.v1__invalid_wrong_structure.xml` |  | `9e1a9ecce9f3d92ca66dfcd517b331f66b8d5bb0` | 8788 |  | none | none |
| `robot/_resources/test_data_sets/compositions/TDD/persistent_minimal.en.v1__full.xml` |  | `b9ffd7672f6d068811682b5859814a03bd6ef782` | 7124 |  | none | none |
| `robot/_resources/test_data_sets/compositions/TDD/persistent_minimal.en.v1__invalid_wrong_structure.xml` |  | `c773154b926dc35bf6b708008838858974d833cb` | 7123 |  | none | none |
| `robot/_resources/test_data_sets/compositions/valid/minimal_evaluation.en.v1.instance_xml_input_1.xml` |  | `4fbb884702f5b0d5582dc4af33294bb1f25a94e6` | 3625 | x | none | none |
| `robot/_resources/test_data_sets/compositions/valid/old_minimal_evaluation.composition.participations.xml` |  | `6c65a41397cdb55dd7b8284d8991d310da8e4988` | 3500 |  | none | none |
| `robot/_resources/test_data_sets/compositions/valid/old_minimal_evaluation.en.v1.instance_xml_input_1.xml` |  | `3d8aed5cb46e794cd0e503f05e84349d4d379b50` | 5409 |  | none | none |
| `robot/_resources/test_data_sets/contributions/invalid/minimal/minimal_admin.contribution.modification.json` |  | `89a537e4d2a6962ec32857e280b3d6d80e60a625` | 6363 |  | none | none |
| `robot/_resources/test_data_sets/contributions/invalid/minimal_persistent/minimal_persistent.contribution.modification.json` |  | `9bb2e21f9306a9c6352b355e01de0afad0c602bc` | 5752 |  | none | none |
| `robot/_resources/test_data_sets/contributions/invalid/multiple_valid_and_invalid_compos.json` |  | `4db900f26b7dc8bf8efe8ccbfa428799f15ad6af` | 13424 |  | none | none |
| `robot/_resources/test_data_sets/contributions/invalid/no_versions.json` |  | `6dbd661f24543cbd169b27fa0e1e695014c64075` | 726 |  | none | none |
| `robot/_resources/test_data_sets/contributions/invalid/ref_to_non_existent_OPT.json` |  | `d281f69680c9459ed52680cd4c32fcdd982baae9` | 13420 |  | none | none |
| `robot/_resources/test_data_sets/directory/empty_directory.json` |  | `8a9f90cf55b16cc0914337a5d00254603122ce93` | 141 |  | none | none |
| `robot/_resources/test_data_sets/directory/empty_directory_items.json` |  | `32bdc1650bbea5ac0a3fe247cd33a4084e381829` | 342 |  | none | none |
| `robot/_resources/test_data_sets/directory/empty_directory_with_details.json` |  | `fa56939730115dca7035032c0ac561907f424527` | 16458 |  | none | none |
| `robot/_resources/test_data_sets/directory/empty_directory_with_details_items.json` |  | `0d2dd10f0c9fd0e4f2da6edb4f592d44c6242a21` | 16659 |  | none | none |
| `robot/_resources/test_data_sets/directory/subfolders_in_directory.json` |  | `c12f62cddbc366aae635f0a9dde6be34fe3ecdb0` | 1981 |  | none | none |
| `robot/_resources/test_data_sets/directory/subfolders_in_directory_items.json` |  | `e1ec18752d7e3f2dddc1d2d22bb1f0fcec2097f7` | 725 |  | none | none |
| `robot/_resources/test_data_sets/directory/subfolders_in_directory_with_details.json` |  | `fec9a39a3bc226d5deb572621916474527945663` | 49649 |  | none | none |
| `robot/_resources/test_data_sets/directory/subfolders_in_directory_with_details_items.json` |  | `fec0b31af56cce8f1cd3852f7caf813a4cb3a5b1` | 50332 |  | none | none |
| `robot/_resources/test_data_sets/directory/update/1_create_empty_directory.json` |  | `8a9f90cf55b16cc0914337a5d00254603122ce93` | 141 |  | none | none |
| `robot/_resources/test_data_sets/directory/update/2_add_subfolders.json` |  | `6be164218df3ed8b3cda441c2e6596f26e06d873` | 572 |  | none | none |
| `robot/_resources/test_data_sets/directory/update/3_add_items.json` |  | `e105eff4b5aabb38afb3cd210d5b7faa20b9f79d` | 854 |  | none | none |
| `robot/_resources/test_data_sets/ehr/invalid/000_ehr_status_type_missing.json` |  | `ccccbb2db9fea1c5f961b12a16991b219c886844` | 387 |  | none | none |
| `robot/_resources/test_data_sets/ehr/invalid/001_ehr_status_subject_empty.json` |  | `36ebb913d8f27c7ebc41ca2c523181250e50a53a` | 197 |  | none | none |
| `robot/_resources/test_data_sets/ehr/invalid/001_ehr_status_subject_missing.json` |  | `233de4dfbbe88e5d8a6835740548d123dbc97049` | 180 |  | none | none |
| `robot/_resources/test_data_sets/ehr/invalid/002_ehr_status_subject_and_archetype_and_name_missing.json` |  | `b8daa50dfba616f8d4b14d5c85b3ee67cedb1942` | 77 |  | none | none |
| `robot/_resources/test_data_sets/ehr/invalid/003_ehr_status_subject_id_empty.json` |  | `0e59a31e0a9c720e96f224890d58854b691aa346` | 298 |  | none | none |
| `robot/_resources/test_data_sets/ehr/invalid/004_ehr_status_subject_id_missing.json` |  | `2b30010caba47f5b44618a4ec76feafec69601bc` | 282 |  | none | none |
| `robot/_resources/test_data_sets/ehr/invalid/005_ehr_status_subject_namespace_missing.json` |  | `0dcc949b47b571911227b2a113d59d57e23e5dfb` | 381 |  | none | none |
| `robot/_resources/test_data_sets/ehr/invalid/006_ehr_status_subject_namespace_empty.json` |  | `4ffd484cff371a709a65e55481806038e6aedb02` | 404 |  | none | none |
| `robot/_resources/test_data_sets/ehr/invalid/007_ehr_status_is_modifiable_missing.json` |  | `e6cad2ee7998236f6d9b155c908496c58cf6084c` | 387 |  | none | none |
| `robot/_resources/test_data_sets/ehr/invalid/008_ehr_status_is_queryable_missing.json` |  | `c96279239b7fe97cc1c93646d04acaf859218085` | 388 |  | none | none |
| `robot/_resources/test_data_sets/ehr/invalid/009_ehr_status_is_mod_and_is_quer_missing.json` |  | `a33980f847ac410b88cf064b23d4f3020da9341d` | 363 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/minimal_action.en.v1.instance_flat_input_1.json` |  | `753d0ae89f16a904ace9ee56d28b5cea2b224e8c` | 1003 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/minimal_action.en.v1.instance_flat_input_2.json` |  | `45f8e7fd676eaa083d75c20a4217975615b7a21c` | 1005 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/minimal_action.en.v1.instance_structured_input_1.json` |  | `db0be034b0e31e6219ccf995914e499203f47df2` | 1138 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/minimal_admin.en.v1.instance_flat_input_1.json` |  | `30cc504b3f8ae926346b30e57a29d939b3af3398` | 701 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/minimal_admin.en.v1.instance_flat_input_2.json` |  | `9fc0da851f953e310cfb33423509a5472b4ebad2` | 701 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/minimal_evaluation.en.v1.instance_flat_input_1.json` |  | `0cc8fe99def05a5c4898d60ab3e08dbb8c5fec02` | 656 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/minimal_evaluation.en.v1.instance_flat_input_2.json` |  | `3362dbc997f092ef209a7b85570d80676c06a47d` | 656 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/minimal_instruction.en.v1.instance_flat_input_1.json` |  | `f193c45219738565e1ed3409b8aa9acd3147d369` | 915 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/minimal_instruction.en.v1.instance_flat_input_2.json` |  | `ca01bc06e9ba97c79b31f60626c8ef8cca419626` | 915 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/minimal_observation.en.v1.instance_flat_input_1.json` |  | `34ce37780dc007328b72e624445120399286f13d` | 607 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/minimal_observation.en.v1.instance_flat_input_2.json` |  | `07ee917ce138bc43a5bccf0a8cec23b99822cd28` | 603 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/minimal_observation.en.v1.instance_flat_output_1.json` |  | `e6f31c2c8fa8ba3865cfe5bac1650d7b15b7142b` | 1293 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/minimal_observation.en.v1.instance_flat_output_2.json` |  | `ce52ba43183ba456ac21beb61af3f65b7cd9d53b` | 1293 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/test_all_types.en.v1.instance_flat_output_1.json` |  | `83a3142ad695e043fa1c1f7ee5adfb56250b5d0d` | 4823 |  | none | none |
| `robot/_resources/test_data_sets/flat_compositions/test_all_types.en.v1.instance_flat_output_2.json` |  | `ec9565c3d157bb7c4bd1de637ec6a8aa5289c8b1` | 4826 |  | none | none |
| `robot/_resources/test_data_sets/query/aql_queries_valid/get_time_from_ehr.json` |  | `97f35be2252e041c914b85276d1fec9e775b7af0` | 282 |  | none | none |
| `robot/_resources/test_data_sets/query/expected_results/loaded_db/get_time_from_ehr_Berlin_time_zone.json` |  | `73e1b51fae153b277e778756d99a911630bfce3a` | 724 |  | none | none |
| `robot/_resources/test_data_sets/query/expected_results/loaded_db/get_time_from_ehr_no_time_zone.json` |  | `c98c1efaafce144cad7d51ae6719877fb040966a` | 706 |  | none | none |
| `robot/_resources/test_data_sets/query/expected_results/loaded_db/get_time_from_ehr_utc_time_zone.json` |  | `717aa5189e06cef6a34d14df8ab61ceb83c7c66e` | 709 |  | none | none |
| `robot/_resources/test_data_sets/validation/openEHR-EHR-ACTION.proportion.v1.adl` |  | `7cbcaf0191bf0cf2c3c5b7fc48b715f520598e7d` | 2816 |  | none | none |
| `robot/_resources/test_data_sets/validation/openEHR-EHR-COMPOSITION.data_validation.v1.adl` |  | `956c019876b04a4746808a9d412e86b13c20c242` | 1347 |  | none | none |
| `robot/_resources/test_data_sets/validation/openEHR-EHR-EVALUATION.text_and_coded_constraints.v1.adl` |  | `d4c80e666d8c57a38d0ddf51e5640006f86569ea` | 3116 |  | none | none |
| `robot/_resources/test_data_sets/validation/openEHR-EHR-INSTRUCTION.quantity.v1.adl` |  | `2a8c7183290345bb150b4c1ed43680d2586d6cfc` | 2948 |  | none | none |
| `robot/_resources/test_data_sets/validation/proportion.oet` |  | `236e4e5383a94d5b74e6d3bdaea5097fbf222a47` | 1698 |  | none | none |
| `robot/_resources/test_data_sets/validation/proportion.opt` |  | `05e6fc758ee1ff7a451f6d51dca122ad5ca473ca` | 29746 |  | none | none |
| `robot/_resources/test_data_sets/validation/text and coded.oet` |  | `0bb42ca6fc00c6b6ba12f6bcdc413a3875b67ff0` | 1733 |  | none | none |
| `robot/_resources/test_data_sets/validation/text and coded.opt` |  | `eaf25c172b0f94e55d4b9de45471e87ae4ac1bcd` | 22411 |  | none | none |
| `robot/_resources/test_data_sets/xml_compositions/minimal_action.en.v1.instance_xml_input_1.xml` |  | `074117b63d582877cdb351bf97d2c6856ab30e75` | 108972 | x | none | none |
| `robot/_resources/test_data_sets/xml_compositions/minimal_action.en.v1.instance_xml_input_2.xml` |  | `074117b63d582877cdb351bf97d2c6856ab30e75` | 108972 | x | none | none |
| `robot/_resources/test_data_sets/xml_compositions/minimal_admin.en.v1.instance_xml_input_1.xml` |  | `0fc5230eaaf0f45bf8ad42319f372fe9eb11658b` | 3851 | x | none | none |
| `robot/_resources/test_data_sets/xml_compositions/minimal_admin.en.v1.instance_xml_input_2.xml` |  | `cdecc715096cebcbcf4f261f377feda2984aed79` | 3851 | x | none | none |
| `robot/_resources/test_data_sets/xml_compositions/minimal_evaluation.en.v1.instance_xml_input_1.xml` |  | `4fbb884702f5b0d5582dc4af33294bb1f25a94e6` | 3625 | x | none | none |
| `robot/_resources/test_data_sets/xml_compositions/minimal_evaluation.en.v1.instance_xml_input_2.xml` |  | `cacbf69e1c35e968edeec7583fa767d2c979a2e6` | 3625 | x | none | none |
| `robot/_resources/test_data_sets/xml_compositions/minimal_instruction.en.v1.instance_xml_input_1.xml` |  | `b015cb95c125375d0b06d842b0cfa1800ae1bb05` | 4061 | x | none | none |
| `robot/_resources/test_data_sets/xml_compositions/minimal_instruction.en.v1.instance_xml_input_2.xml` |  | `3fa60456d1b3dbaf3fd73426ba7371eb95d65c15` | 4060 | x | none | none |
| `robot/_resources/test_data_sets/xml_compositions/minimal_observation.en.v1.instance_xml_input_1.xml` |  | `69e072ba65d90d8e5eb86009783d892ad38521af` | 4092 | x | none | none |
| `robot/_resources/test_data_sets/xml_compositions/minimal_observation.en.v1.instance_xml_input_2.xml` |  | `118b95775a0da58bfe60f65b61bba744cb264d9c` | 4088 | x | none | none |
| `robot/_resources/tools/helpers/AQLQUERY_TEST_SUITE_LAYOUT.yaml` |  | `ebb3572981879fa2aeffe084f33890cecea0c2ee` | 2529 |  | A, C1 | none |
| `robot/_resources/tools/helpers/CONTRIBUTION_TEST_SUITE_LAYOUT.md` |  | `d0a9eadf818dd7ca0be6ee5f323531db101fd371` | 2076 |  | A, C1 | none |
| `robot/_resources/tools/helpers/CONTRIBUTION_TEST_SUITE_LAYOUT.yaml` |  | `12897ed1e0ef3eb85ea5fc7f639f96f3d1eb015d` | 2722 |  | A, C1 | none |
| `robot/_resources/tools/helpers/DIRECTORY_TEST_SUITE_LAYOUT.yaml` |  | `99ded1624be2066e847049d90c851aaf4fb24f86` | 2913 |  | none | none |
| `robot/_resources/tools/helpers/EHR_SERVICE_TEST_SUITE_LAYOUT.yaml` |  | `224162c417e087e4501bf6b8cb926241e17b00d5` | 1650 |  | A, C1 | none |
| `robot/_resources/tools/helpers/EHR_STATUS_TEST_SUITE_LAYOUT.yaml` |  | `16c0406008d9fb1478f454369e43f32afeae7c0a` | 1642 |  | A, C1 | none |
| `robot/_resources/tools/helpers/generate_test_suite.py` |  | `6dc534c28b607b30ab42ea125de9c0fe013a4b90` | 2458 |  | A, C1 | none |
| `robot/_resources/tools/license_adder/add_license.sh` |  | `801f379588bc8b692813004c19393f9b5dab9c7a` | 1316 |  | none | none |
| `robot/_resources/tools/license_adder/license_template` |  | `9b00f5768704f08077023b0d22c9076d450b8e5e` | 654 |  | A, C1 | none |
| `robot/_resources/variables/sut_config.py` |  | `6dc4d3e4d0daf64fd1df8060bddba0bb6785da24` | 10763 |  | A, C6 | none |

### Repository-local files

These three files are tracked in this folder but are not upstream files, so they have no upstream path or blob id.

| File | Provenance | Notes |
|---|---|---|
| `.gitattributes` | local, not upstream | Sets `* -text` so Git stores the vendored bytes unchanged. Same content as `vendor/openehr-cnf-compositions/.gitattributes`. |
| `LICENSE-Apache-2.0.txt` | local, not upstream | Full Apache License 2.0 text from https://www.apache.org/licenses/LICENSE-2.0.txt; SHA-256 `cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30`, 11358 bytes. Copied byte-for-byte from the sibling vendor folders. |
| `SOURCE.md` | local, not upstream | This file. |
