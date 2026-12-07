# openEHR CNF canonical JSON fixtures

Canonical JSON compositions, EHR_STATUS documents and contribution payloads from the openEHR Conformance test suite, vendored as golden fixtures for `Ignixa.OpenEhr.Serialization` (ADR 2612 decision 2, acceptance criterion 2).

| | |
|---|---|
| Upstream repository | https://github.com/openEHR/specifications-CNF |
| Pinned commit | `239dfb4ed2c634ca713aee95df074604a6f5ab56` (upstream HEAD on 2026-10-10, merge of upstream openEHR/specifications-CNF PR #7; the same commit is pinned by the CNF template fixtures, `vendor/openehr-cnf-templates`, added to `main` in brendankowitz/ignixa-openehr#7) |
| Upstream paths | under `tests/platform/robot/_resources/test_data_sets/`: `compositions/CANONICAL_JSON/**`, `compositions/valid/**`, `data_load/compositions/**`, `query/data_load/compositions/**`, `query/data_load/ehrs/**`, `ehr/valid/**`, `contributions/valid/**` (`*.json` only) |
| Local layout | the upstream path with the `tests/platform/robot/_resources/test_data_sets/` prefix removed |
| License | Apache-2.0. `LICENSE` is a verbatim copy of upstream `tests/LICENSE` (blob `ce9b5755c9740e27a269d162fb89e356e25c4a69`): the upstream copyright line "Copyright (c) 2019 Vitasystems GmbH and Hannover Medical School." and the Apache-2.0 boilerplate notice. `LICENSE-Apache-2.0.txt` is the full Apache License 2.0 text from https://www.apache.org/licenses/LICENSE-2.0.txt (SHA-256 `cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30`), not an upstream file. The upstream root `LICENSE` (CC BY-SA 3.0) covers the specification documents, not the `tests/` tree. |
| Embedded notices | none: no vendored fixture contains a copyright, license or Creative Commons notice (searched for `copyright`, `(c)`, `licence`/`license`, `creative commons`, `cc-by`/`cc by`) |
| Modifications | none |
| Files | 68 fixtures + `LICENSE` + `LICENSE-Apache-2.0.txt` + `SOURCE.md` + `.gitattributes` |
| Size | 706,073 bytes of fixtures |

## Notes on the fixtures

- `compositions/CANONICAL_JSON/*__invalid_wrong_structure.json` are deliberately not valid JSON upstream; they are kept as negative fixtures.
- `contributions/valid/**` are openEHR REST contribution payloads: their `versions` hold `ORIGINAL_VERSION` objects rather than the `OBJECT_REF`s of the RM `CONTRIBUTION` class.
- `contributions/valid/minimal/minimal_admin.contribution.creation_modification.json` is not a valid RM payload despite its folder: each `versions[i].data` is a whole contribution payload (`_type` `CONTRIBUTION` whose `versions` hold `ORIGINAL_VERSION` objects, where the RM requires `OBJECT_REF`). It is kept unmodified and used as a negative fixture.
- `contributions/valid/minimal_persistent/minimal_persistent.contribution.modification.json` contains a `{{...}}`-style placeholder that the upstream Robot suite substitutes at run time.

## Verification

Each file was downloaded from `raw.githubusercontent.com` at the pinned commit and its git blob id (SHA-1 of `blob <size>\0<bytes>`) and size were checked against the upstream tree listing at that commit before writing. This repository uses SHA-256 object ids, so `git hash-object` here will not reproduce the SHA-1 ids below; recompute SHA-1 over `blob <size>\0<bytes>` instead. `.gitattributes` here sets `-text` so the bytes are stored unchanged.

## Files

| File | Upstream blob (SHA-1) | Size |
|---|---|---|
| `LICENSE` | `ce9b5755c9740e27a269d162fb89e356e25c4a69` | 586 |
| `compositions/CANONICAL_JSON/cardinality_of_section__full.json` | `10bcd311c4c2f7404b79eab2eaa08678cca50623` | 9319 |
| `compositions/CANONICAL_JSON/clinical_content_validation__full.json` | `beac3213e484e3a64dc377601a360cbde57b7808` | 37861 |
| `compositions/CANONICAL_JSON/composition_evaluation_test__full.json` | `698a63272132209d618a7bcd91d22dfd98f467f0` | 64866 |
| `compositions/CANONICAL_JSON/nested.en.v1__full.json` | `7ccb3491fcb919976b93fb35c2203c42267131e5` | 14045 |
| `compositions/CANONICAL_JSON/nested.en.v1__full_without_links.json` | `dfde07483a8d98932c5fb5ac0b4896005b4ad032` | 13392 |
| `compositions/CANONICAL_JSON/nested.en.v1__invalid_opt_doesnt_exist.json` | `933632f3599a8851a2113f105f63ebb4b6b38d29` | 14013 |
| `compositions/CANONICAL_JSON/nested.en.v1__invalid_wrong_structure.json` | `e3f2a5e70218478939ff4a08a1a69a132cdc1861` | 14015 |
| `compositions/CANONICAL_JSON/persistent_minimal.en.v1__full.json` | `3b17ab53660598fbcd1f2a643346b3a30cda5979` | 3707 |
| `compositions/CANONICAL_JSON/persistent_minimal.en.v1__full_without_links.json` | `6e5c15a6cceb96cc6bb5516135c5f9f340402caf` | 4503 |
| `compositions/CANONICAL_JSON/persistent_minimal.en.v1__invalid_wrong_structure.json` | `91e9e6ec041b15759d0fc119d33176a6523c8ae0` | 8911 |
| `compositions/valid/minimal_evaluation_1.composition.json` | `9edc4d1d0bfb303d7e36cb19d6138357847bea11` | 4352 |
| `contributions/valid/minimal/folder.contribution.creation.json` | `ba92a659074a017b74f52871f8b326344477ed29` | 2150 |
| `contributions/valid/minimal/folder.contribution.modification.json` | `ed6e7c0efa0834f27acdde9c39a22e67e22b19dd` | 2270 |
| `contributions/valid/minimal/minimal_admin.contribution.amendment.complete.json` | `70742582bde9ce353bea12018b5060612e1249bd` | 5223 |
| `contributions/valid/minimal/minimal_admin.contribution.amendment.incomplete.json` | `e2c61ec38ebcb7b302748f0d6219a7f5e5864909` | 5225 |
| `contributions/valid/minimal/minimal_admin.contribution.creation_amendment.json` | `4b498969d2210554e373c0b7d97830c3f2005206` | 9564 |
| `contributions/valid/minimal/minimal_admin.contribution.creation_deleted.json` | `2e4508c9011b928561f59dcf37ae7f231105e8a8` | 9561 |
| `contributions/valid/minimal/minimal_admin.contribution.creation_modification.json` | `432f8b0137aea005be682776d025a92388b60d83` | 23703 |
| `contributions/valid/minimal/minimal_admin.contribution.deleted.deleted.json` | `71dcbb18122498c124ba23d83a845ceef50071ca` | 5195 |
| `contributions/valid/minimal/minimal_admin.contribution.json` | `75ef5d146d1c242f71c907f7e36ae8a8a528f0d6` | 5594 |
| `contributions/valid/minimal/minimal_admin.contribution.modification.complete.json` | `61f0ba0f8085947228c72da75c5978be126e7add` | 5229 |
| `contributions/valid/minimal/minimal_admin.contribution.modification.incomplete.json` | `9a970c04da60ce39dc733b318199a513a2fc71a7` | 5231 |
| `contributions/valid/minimal/minimal_evaluation.contribution.json` | `a2668f207fcad1ba191e97ace08710c4a7764826` | 4694 |
| `contributions/valid/minimal/minimal_instruction.contribution.json` | `3fc19d8cda3629a18e1f074c2714346693a4b75b` | 5697 |
| `contributions/valid/minimal/minimal_observation.contribution.json` | `cead6c12633c15548800f4b9af56558f2e8e2fb0` | 5660 |
| `contributions/valid/minimal/status.contribution.modification.json` | `124dff45a73fe11add69c5f5a0f117b0f94febd6` | 2426 |
| `contributions/valid/minimal_persistent/minimal_persistent.contribution.json` | `e9b15c913ceb3b39666cbf5c81bcfe4713b19f4a` | 6540 |
| `contributions/valid/minimal_persistent/minimal_persistent.contribution.modification.json` | `8a01d8e73d8e3362b5ab564ced2827ce677a2f56` | 6662 |
| `data_load/compositions/minimal_action2_1.composition.json` | `4a0170da9a6e4a4ddbab7df979845bb24db7d84b` | 4920 |
| `data_load/compositions/minimal_action2_2.composition.json` | `bca5ab633666f0a02ab398f570e44d7e18466e56` | 4920 |
| `data_load/compositions/minimal_action2_3.composition.json` | `b376b08abaf7f03c78a26b2ff07ea96c1f8c3c51` | 4921 |
| `ehr/valid/000_ehr_status.json` | `1d7fa7f30df9b821ed3533b10f50e4cb70aa37bd` | 411 |
| `ehr/valid/000_ehr_status_with_other_details.json` | `7ecbdf17daa656d32ff7ae3a87679e43706d37ea` | 976 |
| `ehr/valid/002_ehr_status_with_other_details_item_tree.json` | `e5918a0f114533619da43f2ffd01542cb35d3ffb` | 1324 |
| `ehr/valid/003_ehr_status_with_other_details_item_list.json` | `781c39b897a62a6931cdb656c6e66291f68aecfd` | 989 |
| `ehr/valid/004_ehr_status_with_other_details_item_single.json` | `c826d8dfb48c6ebfb3037bfc8283bf94039f50c4` | 988 |
| `ehr/valid/005_ehr_status_with_other_details_item_table.json` | `6f0fc18cdbeeff2d1e2ab07c4338ac8618c3cbcb` | 1193 |
| `ehr/valid/ehr_can_not_be_modifyable.json` | `643a78a7556087f4fe14bb876a9859f373aae672` | 412 |
| `query/data_load/compositions/all_types.composition.json` | `e499da8f3982cb6768b1de3985bd2bda8e9e5a11` | 145768 |
| `query/data_load/compositions/all_types_v2.composition.json` | `71a9360ea4255687d388f43cc144d677fe2de9a0` | 145716 |
| `query/data_load/compositions/minimal_action2_1.composition.json` | `f2f25c260a8dd926746c16773f7dbea250085d24` | 4922 |
| `query/data_load/compositions/minimal_action2_2.composition.json` | `7b4c04eb866ffb7a7c6cc504cc12e15f70e538e7` | 4922 |
| `query/data_load/compositions/minimal_action2_3.composition.json` | `b376b08abaf7f03c78a26b2ff07ea96c1f8c3c51` | 4921 |
| `query/data_load/compositions/minimal_admin_1.composition.json` | `d0a7db027f082c0b22d1d85d59a0af1f96644cd1` | 4718 |
| `query/data_load/compositions/minimal_admin_2.composition.json` | `66cd36d1a0c1a7fe90441891c674f2db1453a152` | 4719 |
| `query/data_load/compositions/minimal_admin_3.composition.json` | `69c43863eaa5c7f56c268751b44d8df63473d407` | 4717 |
| `query/data_load/compositions/minimal_evaluation_1.composition.json` | `d2d789b0beb4c15af6caf89220d5be9a393ed65c` | 4324 |
| `query/data_load/compositions/minimal_evaluation_2.composition.json` | `09a0353a5bf0af35ca81b2e88ee107a7874f207d` | 4324 |
| `query/data_load/compositions/minimal_evaluation_3.composition.json` | `3ccc37d47d789d9d23cad54b0c5f1fcf27ad4af2` | 4322 |
| `query/data_load/compositions/minimal_evaluation_4.composition.json` | `f0e5c861aede4127f9ba47df90a7b9eb57328a39` | 4322 |
| `query/data_load/compositions/minimal_instruction_1.composition.json` | `1641ae8812055b7d16b2bc0c05fb1f90717e9835` | 5332 |
| `query/data_load/compositions/minimal_instruction_2.composition.json` | `cea9dd80143fd7497cb7c18068a257ff31146341` | 5332 |
| `query/data_load/compositions/minimal_instruction_3.composition.json` | `7171158bfcc6d5c6ac1945e63a1f384acde9d9b4` | 5330 |
| `query/data_load/compositions/minimal_instruction_4.composition.json` | `fc8c1eae8da2780a633f79edbe4d883ed717eaf0` | 5330 |
| `query/data_load/compositions/minimal_observation_1.composition.json` | `2a7276b0469fda5a7b5b4dfab48e61335a41373c` | 5481 |
| `query/data_load/compositions/minimal_observation_2.composition.json` | `9151d2882499a72571e5ae83913998a86c37c37d` | 5482 |
| `query/data_load/compositions/minimal_observation_3.composition.json` | `d1d99abbd3114f98091f9890abe8287169aae28b` | 5479 |
| `query/data_load/compositions/minimal_observation_4.composition.json` | `80b72b86553ad1f051df4b22e922d8d0f8da1135` | 5480 |
| `query/data_load/ehrs/ehr_status_01.json` | `bc3ab3b21b21fbc8d1ef817a2422e1bf53f16df9` | 447 |
| `query/data_load/ehrs/ehr_status_02.json` | `9ac0dfd350d3151ba68ad01e0c36246e30324bdb` | 447 |
| `query/data_load/ehrs/ehr_status_03.json` | `02049a3a9d1f584f42deb39796194df8ee4ff5fc` | 447 |
| `query/data_load/ehrs/ehr_status_04.json` | `6f6b3c00872af61e36beb111f423bd2b4f4b3af2` | 447 |
| `query/data_load/ehrs/ehr_status_05.json` | `0dfdb3208739cb2e1516d2a82b050631d404e266` | 447 |
| `query/data_load/ehrs/ehr_status_06.json` | `a99c21b58549e0478f3e0fc747539de3c47a9c23` | 447 |
| `query/data_load/ehrs/ehr_status_07.json` | `3cc763563cba94d75a3330ec3dda665e3ca51bc7` | 447 |
| `query/data_load/ehrs/ehr_status_08.json` | `afbc387de90f11d4ed203a7c678937b32e2b88bd` | 447 |
| `query/data_load/ehrs/ehr_status_09.json` | `945186df529416fb1effee8d27fe3f98db257615` | 447 |
| `query/data_load/ehrs/ehr_status_10.json` | `24773b60a526304d737e46741d166bc07342abe7` | 447 |
