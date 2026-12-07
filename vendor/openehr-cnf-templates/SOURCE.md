# openEHR CNF template fixtures

OPT/OET/ADL templates and example data used by the openEHR Conformance test suite, vendored as parser and validator fixtures.

| | |
|---|---|
| Upstream repository | https://github.com/openEHR/specifications-CNF |
| Pinned commit | `239dfb4ed2c634ca713aee95df074604a6f5ab56` (upstream HEAD when vendored; merge of PR #7, 2026-10-10) |
| Upstream paths | `tests/platform/robot/_resources/test_data_sets/valid_templates/**` and `tests/platform/robot/_resources/test_data_sets/invalid_templates/**` |
| Local layout | the upstream path with the `tests/platform/robot/_resources/test_data_sets/` prefix removed, so `valid_templates/...` and `invalid_templates/...` under this folder |
| License | Apache-2.0 for the upstream `tests/` tree; the one retained file with its own attribution is X1 under "Embedded notices". The one upstream fixture with its own CC BY-SA 3.0 notice is not vendored, see "Excluded fixtures". `LICENSE` here is a verbatim copy of upstream `tests/LICENSE` (blob `ce9b5755c9740e27a269d162fb89e356e25c4a69`), which holds the upstream copyright line "Copyright (c) 2019 Vitasystems GmbH and Hannover Medical School" and the Apache-2.0 boilerplate notice. The full license text is in `LICENSE-Apache-2.0.txt` |
| Modifications | none to retained files; 1 upstream fixture is not vendored, see "Excluded fixtures" |
| Files | 189 fixtures (50 `.opt`) + `LICENSE` + `LICENSE-Apache-2.0.txt` + `SOURCE.md` + `.gitattributes` + `.gitignore` |
| Size | 3,699,871 bytes of fixtures |

## Redistribution terms

- The upstream repository has two licenses. The root `LICENSE` is Creative Commons Attribution-ShareAlike 3.0 and covers the specification documents. `tests/LICENSE` is the only license file in the `tests/` subtree, which contains every vendored path. It is not the full Apache-2.0 license: it is the upstream copyright line plus the short Apache-2.0 boilerplate notice that points to http://www.apache.org/licenses/LICENSE-2.0. It is kept here verbatim as `LICENSE`.
- `LICENSE-Apache-2.0.txt` is the canonical full Apache License, Version 2.0 text, downloaded unmodified from https://www.apache.org/licenses/LICENSE-2.0.txt (served with `Last-Modified: Sun, 28 Dec 2025 17:09:26 GMT`; 11,358 bytes; LF line endings; SHA-256 `cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30`). It comes from the Apache Software Foundation, not from upstream. Its appendix line `Copyright [yyyy] [name of copyright owner]` is the license's own unfilled template, not a copyright claim. The copyright holder for the upstream `tests/` tree is only the one named in `LICENSE`. No copyright statement has been added by this repository.
- The upstream `tests/` tree has no `NOTICE` file and no per-directory license files. No fixture in the two vendored directories carries its own license header, except the notices inventoried below.
- The Apache-2.0 terms allow redistribution, including inside this MIT repository, provided the license is kept; both license files are kept. The folder does not claim copyright over any fixture.
- One retained file carries a notice of its own (X1): an attribution (a copyright line with no license named). It does not change the Apache-2.0 terms upstream distributes it under. The other file with its own license, a CC BY-SA 3.0 ADL (X2), is not vendored; see "Excluded fixtures".
- Lineage: `openEHR/specifications-CNF` imported its test data from EHRbase. Checked against EHRbase commit `157a0607184143ea8e7ad301ad4f28aac57c4d45` ("update version to 0.20.0-SNAPSHOT"): `tests/robot/_resources/test_data_sets/valid_templates/all_types/ehrn_vital_signs.v2.opt` there is blob `906eac197d74195cb813adaa3c3d3536e7c2542f`, identical to the X1 file at the pinned CNF commit, and EHRbase `tests/LICENSE` there is blob `ce9b5755c9740e27a269d162fb89e356e25c4a69`, identical to the pinned CNF `tests/LICENSE`. The X1 attribution and the Apache terms are therefore the same in the source project and in upstream CNF for these two files. The import itself is as reported to this task; only the blob equality was checked here.
- One upstream fixture is excluded for licensing and need reasons (see "Excluded fixtures"). The retained X1 notice needs attention but does not prevent redistribution.

## Verification

All 190 upstream files were extracted with `git cat-file blob` from the pinned commit and their git blob ids (SHA-1 of `blob <size>\0<bytes>`) and sizes were checked against `git ls-tree` at that commit before writing; one was later removed (see "Excluded fixtures"), leaving 189. The table lists each retained upstream (SHA-1) blob id. This repository uses SHA-256 object ids, so `git hash-object` here will not reproduce them; recompute SHA-1 over `blob <size>\0<bytes>` instead, or compare against a checkout of the pinned upstream commit. The bytes are not modified: line endings are mixed (LF and CRLF), and `.gitattributes` here sets `-text` so Git on any platform stores them unchanged. The repository root `.gitignore` ignores `*.opt`; `.gitignore` here re-includes them. Five upstream files have mode `100755`, all in `valid_templates/minimal/`: `minimal_action_2.es.opt`, `minimal_action_2.instance.composition.xml`, `minimal_action_2.instance.version.xml`, `minimal_action_2.oet` and `openEHR-EHR-ACTION.minimal_2.v1.adl`; the executable bit is not preserved and is not meaningful for fixtures.

## Embedded notices

Each of the 190 upstream files was scanned for license, copyright, Creative Commons, share-alike, attribution, rights-reserved, CKM and publisher wording. The matches are the codes in the file table below, plus X2 for the excluded file. The retained 189 files were scanned again after the exclusion: none has Creative Commons, share-alike, SNOMED licensing or `ip_acknowledgements` text. Terminology names (SNOMED-CT, LOINC, HL7) appearing as terminology identifiers or in archetype text are data, not notices, and are not coded. The `<data>` base64 payloads in some version XML files contain no notice text.

| Code | Meaning | Files |
|---|---|---|
| E1 | `<other_details id="Copyright"></other_details>` (or `id="licence"` in `cache/case*.opt`): empty element, no notice text | 46 OPTs |
| E2 | `<key>Copyright</key>` followed by `<value />` in an OET: empty, no notice text | 19 OETs |
| E3 | `copyright = <"">` in an ADL description: empty, no notice text | 28 ADLs |
| X1 | Substantive third-party notice, described below | 1 OPT |
| X2 | Substantive CC BY-SA 3.0 notice; the file is excluded, described under "Excluded fixtures" | 0 retained (1 ADL excluded) |
| K1 | The OPT embeds archetype ids that are not the CNF test archetypes (`minimal`, `test_all_types`, `nested`, `validation_*` and similar), that is, ids of published archetypes. The OPT carries no license text for them. | 5 OPTs |

### X1: `valid_templates/all_types/ehrn_vital_signs.v2.opt`

- `<copyright>@HealtheLifeVentures LLP</copyright>` (line 41), with no license named.
- `<original_author id="organisation">Healthelife ventures LLP</original_author>` (line 13).
- An author email address is embedded in `<original_author id="email">` (line 14) and repeated in `<other_details id="Generated By">` (line 32). It is retained unchanged in the file and deliberately not repeated here.
- It is a template (EHR.Network "vital signs") that includes archetypes `openEHR-EHR-OBSERVATION.blood_pressure.v2`, `body_temperature.v2`, `pulse.v1`, `pulse_oximetry.v1`, `respiration.v1`, `EVALUATION.clinical_synopsis.v1`, `SECTION.vital_signs.v1`, `COMPOSITION.encounter.v1` and `CLUSTER.ehrn_metadata.v0`. It has no CKM or Creative Commons notice of its own.
- The copyright holder asserted is a third party. The file names no license, so the attribution is kept as is and does not override the Apache-2.0 terms upstream distributes it under (see Lineage above). The third party's own grant is not independently verified.

### Reader notes

- Of the 50 `.opt` files, 48 declare the default namespace `http://schemas.openehr.org/v1`; the other two (`invalid_templates/empty_file/empty_file.opt`, 0 bytes, and `empty_xml.opt`, 39 bytes) have none. No vendored OPT uses the v2 namespace, so a v2 parser path has no fixture here.
- Embedded `ehrn_vital_signs.v2.opt` / `cache/case*.opt` mentions of HL7 and LOINC are archetype description text, not notices.
- Upstream keeps some non-template data beside the templates (compositions, versions, contributions, ADL, OET). They are vendored with the directory as is; only the `.opt` files are parser inputs.

## Excluded fixtures

One upstream fixture in the two pinned directories is not vendored. It was copied first and then removed in a later commit (history is not rewritten, so earlier commits of this folder still contain it).

| | |
|---|---|
| Upstream path | `tests/platform/robot/_resources/test_data_sets/valid_templates/versioned/openEHR-EHR-OBSERVATION.blood_pressure.v2.adl` |
| Local path (not present) | `valid_templates/versioned/openEHR-EHR-OBSERVATION.blood_pressure.v2.adl` |
| Blob at pinned commit | `a6b396cbf5dd61b72f7442a8dfdb6d28e9af3681` (mode `100644`, 191,834 bytes) |
| License | CC BY-SA 3.0, stated in the file itself (notice code X2), not the upstream Apache-2.0 `tests/LICENSE` |
| Reason | Not needed by any component of this repository, and it is the only fixture that brings a ShareAlike license and a SNOMED CT notice into an MIT repository. No parser, test or build file references it; the tests read only `*.opt` files. Its archetype id still appears as an id inside retained OPTs, such as `ehrn_vital_signs.v2.opt`, which carry no license text for it. |

Evidence from the file at the pinned commit (X2):

- It is the CKM blood pressure archetype (Latin-1, with German translation text) and has `copyright = <"© openEHR Foundation">` in each language block (lines 139 to 343).
- Lines 349 to 360 (`other_details`) name the Creative Commons Attribution-ShareAlike 3.0 License (`["licence"]`), and `["custodian_organisation"]` and `["original_publisher"]` as the openEHR Foundation.
- Line 360 `["ip_acknowledgements"]` is a SNOMED CT notice: the content is copyright IHTSDO (now SNOMED International), and an implementation that uses it needs a SNOMED CT Affiliate license.
- It was the only embedded CC BY-SA notice in the 190 files. To get it back, vendor it again unmodified from the pinned commit with its notices.

## Invalid OPT classification

How the Ignixa OPT 1.4 parser at commit `a3c1930` treats each of the 18 OPTs under `invalid_templates/`. This is the parser's behaviour, recorded from `CorpusTests` (`test/Ignixa.OpenEhr.Templates.Tests/CorpusTests.cs`); it does not change the vendored files or say anything about upstream's intent. `GivenInvalidCnfTemplate_WhenParsing_ThenItIsRejectedOrAcceptedPerItsClassification` passes for all 18 (`dotnet test test/Ignixa.OpenEhr.Templates.Tests --filter FullyQualifiedName~CorpusTests`: 58 of 58 passed). Paths are relative to this folder. The valid OPTs are not listed: `CorpusTests` asserts that each one parses.

Rejected by the parser: 17 (2 malformed XML, 15 malformed OPT structure).

Malformed XML (2). The parser reports the XML reader's own error.

- `invalid_templates/empty_file/empty_file.opt`
- `invalid_templates/empty_file/empty_xml.opt`

Malformed OPT structure (15). The error reason contains the quoted text.

| Path | Reason contains |
|---|---|
| `invalid_templates/alien_tags/minimal_action.opt` | `unexpected element 'bullfrog'` |
| `invalid_templates/empty_file/empty_xml_template.opt` | `missing required element 'template_id'` |
| `invalid_templates/multiple_elements/minimal_action_concept_twice_1.opt` | `duplicate element 'concept'` |
| `invalid_templates/multiple_elements/minimal_action_concept_twice_2.opt` | `duplicate element 'concept'` |
| `invalid_templates/multiple_elements/minimal_action_definition_twice.opt` | `duplicate element 'concept'` |
| `invalid_templates/multiple_elements/minimal_action_template-id_twice_1.opt` | `duplicate element 'template_id'` |
| `invalid_templates/multiple_elements/minimal_action_template-id_twice_2.opt` | `duplicate element 'template_id'` |
| `invalid_templates/multiple_elements/minimal_action_template-id_twice_3.opt` | `duplicate element 'template_id'` |
| `invalid_templates/removed_mandatory_elements/minimal_action_removed_concept.opt` | `missing required element 'concept'` |
| `invalid_templates/removed_mandatory_elements/minimal_action_removed_definition.opt` | `missing required element 'definition'` |
| `invalid_templates/removed_mandatory_elements/minimal_action_removed_description_and_concept.opt` | `missing required element 'concept'` |
| `invalid_templates/removed_template_id/minimal_admin_invalid_1.opt` | `'template_id' value must not be empty` |
| `invalid_templates/removed_template_id/minimal_admin_invalid_2.opt` | `missing required element 'value'` |
| `invalid_templates/removed_template_id/minimal_admin_invalid_3.opt` | `unexpected text in element 'template_id'` |
| `invalid_templates/removed_template_id/minimal_admin_invalid_4.opt` | `missing required element 'template_id'` |

Parsed but semantically invalid (1). The parser accepts it with an empty `concept`, and the test `GivenEmptyConcept_WhenParsing_ThenTheEmptyConceptIsKeptForTemplateValidation` pins that. It stays invalid at template validation, which is later work, not parsing.

- `invalid_templates/removed_mandatory_elements/minimal_action_removed_concept_value.opt`

## Files

Paths are relative to this folder. Upstream path = `tests/platform/robot/_resources/test_data_sets/` + path. Blob = git blob id at the pinned commit. License = Apache-2.0 (`LICENSE` and `LICENSE-Apache-2.0.txt` here) for every row; the X1 row also carries its attribution. Modification = none for every row. Notice = codes above, or none. The one excluded upstream fixture is not a row; see "Excluded fixtures".

| Path | Blob | Notice |
|---|---|---|
| `invalid_templates/alien_tags/minimal_action.opt` | `7f3a6ef3890cff46da5f166f0f4881ca55c6d70a` | E1 |
| `invalid_templates/empty_file/empty_file.opt` | `e69de29bb2d1d6434b8b29ae775ad8c2e48c5391` | none |
| `invalid_templates/empty_file/empty_xml.opt` | `1e33fe81ce020803f8c0108589afba1bbe6b8218` | none |
| `invalid_templates/empty_file/empty_xml_template.opt` | `912aa70a287b3842957cc67c1d16954c55150846` | none |
| `invalid_templates/minimal_persistent/persistent_minimal.composition.extdatetime.invalid.xml` | `79ac2b2c1046a0448fe4cf6daf7392a045916d37` | none |
| `invalid_templates/multiple_elements/minimal_action_concept_twice_1.opt` | `cb149499dbfba02554d698a7c127ff8cb052bd6b` | E1 |
| `invalid_templates/multiple_elements/minimal_action_concept_twice_2.opt` | `f19efe51f3056cdb2e7a253402beca5d786c4327` | E1 |
| `invalid_templates/multiple_elements/minimal_action_definition_twice.opt` | `5b06e6c64ef026e6568a86e2053dd8a829e952fc` | E1 |
| `invalid_templates/multiple_elements/minimal_action_template-id_twice_1.opt` | `bf1886dc0378e3075acc589dbce70365fcfbfd77` | E1 |
| `invalid_templates/multiple_elements/minimal_action_template-id_twice_2.opt` | `7b4c955ae0adf60a0044c87a84db72ebef86a876` | E1 |
| `invalid_templates/multiple_elements/minimal_action_template-id_twice_3.opt` | `4d39565b70ea0b080a65693bff20dc25b1b7d267` | E1 |
| `invalid_templates/nested/nested.composition.extdatetimes.invalid.xml` | `4e28da38b16474d8862ada1c7960c008c86510b2` | none |
| `invalid_templates/removed_mandatory_elements/minimal_action_removed_concept.opt` | `633feaad25d4ecadfd2c03897ec9e0681e9c33ea` | E1 |
| `invalid_templates/removed_mandatory_elements/minimal_action_removed_concept_value.opt` | `ba99d6399a53e1a3cea59b4fafcaecccd1a2f9b2` | E1 |
| `invalid_templates/removed_mandatory_elements/minimal_action_removed_definition.opt` | `4c95db180dd5716d642086bccc60c551bb6a39ae` | E1 |
| `invalid_templates/removed_mandatory_elements/minimal_action_removed_description_and_concept.opt` | `874d985a35bfaa455ca2fcd2e1db9a954085ddff` | none |
| `invalid_templates/removed_template_id/invalid_readme.txt` | `18ad38df236cb7ececd4672a78e486c47fc8b810` | none |
| `invalid_templates/removed_template_id/minimal_admin_invalid_1.opt` | `de04fd3e9eddee8c008985e90dfca40d617050fa` | E1 |
| `invalid_templates/removed_template_id/minimal_admin_invalid_2.opt` | `f95d5d2da9331fe1c8e7daca269445ab759461cc` | E1 |
| `invalid_templates/removed_template_id/minimal_admin_invalid_3.opt` | `7e6fa78f5700d7359aa63ca36828b24ed0ad6f75` | E1 |
| `invalid_templates/removed_template_id/minimal_admin_invalid_4.opt` | `712e77020257f505602206698133435b0fb1f04f` | E1 |
| `valid_templates/all_types/Test_all_types.oet` | `090760fc72478bff1c4cc5024aea38cca707a399` | E2 |
| `valid_templates/all_types/Test_all_types.opt` | `5e7d59863b2c5c5aaf77222e4d7d4b811a04dcb2` | E1 |
| `valid_templates/all_types/Test_all_types_v2.oet` | `117e287c22dec5d309e14b1bf99725140a8f2f52` | E2 |
| `valid_templates/all_types/Test_all_types_v2.opt` | `4f6e7014901fffa3a675a3faca3a7a1846dfa245` | E1 |
| `valid_templates/all_types/all_types.contribution-no-multimedia.json` | `a45d98aa82e7824cd60dff3b436f48f0e1586104` | none |
| `valid_templates/all_types/ehrn_vital_signs.v2.opt` | `906eac197d74195cb813adaa3c3d3536e7c2542f` | E1, X1, K1 |
| `valid_templates/all_types/openEHR-EHR-ACTION.test_all_types.v1.adl` | `ab80712456020fd3443330b0f39ca1e333fd5677` | E3 |
| `valid_templates/all_types/openEHR-EHR-ADMIN_ENTRY.test_all_types.v1.adl` | `f11733b757382403a0e162bfcf6ed6a623bb680c` | E3 |
| `valid_templates/all_types/openEHR-EHR-CLUSTER.test_all_types.v1.adl` | `6aa0e841011d0ea19ddacb525888f2bc2573e26a` | E3 |
| `valid_templates/all_types/openEHR-EHR-COMPOSITION.test_all_types.v1.adl` | `fbb0ce4fe43afda30093711bcd14870d4920586c` | E3 |
| `valid_templates/all_types/openEHR-EHR-EVALUATION.test_all_types.v1.adl` | `29910675cb202a2aee31d1bef15c7f08ae572c12` | E3 |
| `valid_templates/all_types/openEHR-EHR-INSTRUCTION.test_all_types.v1.adl` | `450e21f427263a059548e4cd9487a5da3d3916db` | E3 |
| `valid_templates/all_types/openEHR-EHR-OBSERVATION.test_all_types.v1.adl` | `2cb7d532c7422f6c34dd8995f9dde1e5b13b83bb` | E3 |
| `valid_templates/all_types/openEHR-EHR-OBSERVATION.test_all_types.v2.adl` | `8687106ed906f0eb52c4f5577af832870bb59f59` | E3 |
| `valid_templates/all_types/openEHR-EHR-SECTION.test_all_types.v1.adl` | `be9453401da97fd174558959a6c6f081e11b0b89` | E3 |
| `valid_templates/alternative_types/alternative_types.composition.extdatetimes.xml` | `62d5c47204528ae56cee7f40bdaec7ce45bec5b2` | none |
| `valid_templates/alternative_types/alternative_types.composition.xml` | `48ca29549a61f851cc670fcb1911fc3c3e07f0ac` | none |
| `valid_templates/alternative_types/alternative_types.contribution.json` | `296e4a563bd2ded1622906980cad046febc6ba08` | none |
| `valid_templates/alternative_types/alternative_types.oet` | `1b723c059b820bb6a6969e01912caed8a4435321` | E2 |
| `valid_templates/alternative_types/alternative_types.opt` | `326cc50bd16665a5d65031c172b70cca6b0db73a` | E1 |
| `valid_templates/alternative_types/alternative_types.version.xml` | `d4fec97165fa51d24a1cd7270eb70aa2ed3610d8` | none |
| `valid_templates/alternative_types/openEHR-EHR-COMPOSITION.alternative_types.v1.adl` | `8d39f97cbce2afca9e6ccb208a4937fd23355d96` | E3 |
| `valid_templates/alternative_types/openEHR-EHR-OBSERVATION.alternative_types.v1.adl` | `34e6e3e76bbc32a4673050dc4a9b24f9a5532495` | E3 |
| `valid_templates/cache/case.opt` | `213f7b08e409678d044df71d4c5f21714e497846` | E1, K1 |
| `valid_templates/cache/case2.opt` | `7ac0c5ae7103b4543cb29f7eb66d1dd966cea2b8` | E1, K1 |
| `valid_templates/cache/case_composition.xml` | `fede125917ac36d261cbe2b12478dc7d0a676ca5` | none |
| `valid_templates/cache/case_composition_updated.xml` | `c5cdef913741b49113a2c904224e53632e1b091c` | none |
| `valid_templates/invalid_contributions/multiple_valid_and_invalid_compos.json` | `ff293727a88b055454cde5aab9e019b003b170f2` | none |
| `valid_templates/invalid_contributions/no_versions.json` | `6dbd661f24543cbd169b27fa0e1e695014c64075` | none |
| `valid_templates/invalid_contributions/ref_to_non_existent_OPT.json` | `70cb443dabe9c87b270dfa730765c220bfef69f3` | none |
| `valid_templates/minimal/Minimal action.oet` | `2f32dfe825c0cea93c2797d2701afcfed6c302db` | E2 |
| `valid_templates/minimal/Minimal admin.oet` | `5edb1f601e11a7e0c1507059f19a231869682991` | E2 |
| `valid_templates/minimal/Minimal evaluation.oet` | `fbd6e82f203aa402c1b0aeac32d5502d33890f6f` | E2 |
| `valid_templates/minimal/Minimal instruction.oet` | `d66f293fb410319e69e11dfe7e21fae199d37a6c` | E2 |
| `valid_templates/minimal/Minimal observation.oet` | `ad116743fb73cb61f646544bdb81e3336d9fc9cc` | E2 |
| `valid_templates/minimal/cache.opt` | `f322d54449f1e1fc0e9cfeef8cedf3f0d447e5f7` | E1 |
| `valid_templates/minimal/cache_composition.xml` | `bdbf448c35731062341f9fa22b85ce3b97f9d616` | none |
| `valid_templates/minimal/cache_composition_updated.xml` | `48207c7442bfa8f13cd24f19fc57ffc8bd0c7af2` | none |
| `valid_templates/minimal/cache_updated.opt` | `4820dbde4bfc0adfd68124743e1b3eb3e541e5aa` | E1 |
| `valid_templates/minimal/minimal_action.composition.extdatetimes.xml` | `436e377f85441b08f92d30fa42c45de63863114e` | none |
| `valid_templates/minimal/minimal_action.opt` | `4640dfffa0923abc1e41e897ea50ff256411ae82` | E1 |
| `valid_templates/minimal/minimal_action.version.xml` | `bd9f7cb8d17cd133ed3053339e1ef305c506bfef` | none |
| `valid_templates/minimal/minimal_action_2.es.opt` | `2bf51510c711479a3e25e028565aca9e44affe44` | E1 |
| `valid_templates/minimal/minimal_action_2.instance.composition.json` | `fdfebc4c19cb417d3f76588b3810d549cebd941b` | none |
| `valid_templates/minimal/minimal_action_2.instance.composition.xml` | `c012705ae9249ac3870cde88eeb099a5628b8ff7` | none |
| `valid_templates/minimal/minimal_action_2.instance.version.xml` | `a0677878b86959c454e73d0f8e37a1ef01e994a3` | none |
| `valid_templates/minimal/minimal_action_2.oet` | `60b82c3c5af119c50f329b3fc437f98b4d4c7713` | E2 |
| `valid_templates/minimal/minimal_action_2.opt` | `71ec233e285dd37b598020b64d23914f10b4a573` | E1 |
| `valid_templates/minimal/minimal_action_2_with_proportion_is_integral.opt` | `7742d949d72e5ee2406ad0462257b2d836297345` | E1 |
| `valid_templates/minimal/minimal_admin.composition.extdatetimes.xml` | `04d57d36b295df046adba3cfa00a08024d9cae7e` | none |
| `valid_templates/minimal/minimal_admin.contribution.amendment.complete.json` | `c3420eb32009468831b27fa88dfd1ae5ec1ac96b` | none |
| `valid_templates/minimal/minimal_admin.contribution.amendment.incomplete.json` | `1b25bf641369f93aafc827d67b2cb50dc346bf5d` | none |
| `valid_templates/minimal/minimal_admin.contribution.creation_amendment.json` | `dba04353e7e4c2abcdcd64cbc1d59494049d2857` | none |
| `valid_templates/minimal/minimal_admin.contribution.creation_deleted.json` | `1d54ead91532952b0ae3aba531699d39939fe7d8` | none |
| `valid_templates/minimal/minimal_admin.contribution.creation_modification.json` | `ddc574a9e9e2df263f8af55afb8345af539532cc` | none |
| `valid_templates/minimal/minimal_admin.contribution.deleted.deleted.json` | `71fcac2988270186c183e2bf5d60bbea4de89765` | none |
| `valid_templates/minimal/minimal_admin.contribution.json` | `6b25a575312e00058a5e8e09fd1c216d6633488f` | none |
| `valid_templates/minimal/minimal_admin.contribution.modification.complete.json` | `28d9af13e9be0c3ffa079d469435f59f4c1609e9` | none |
| `valid_templates/minimal/minimal_admin.contribution.modification.incomplete.json` | `d9255e32b6dc31830f38d7e438535d243ed51739` | none |
| `valid_templates/minimal/minimal_admin.opt` | `a63234824e7ceb9245610442debcdcd643529671` | E1 |
| `valid_templates/minimal/minimal_admin.version.xml` | `f0a60aaec393135a3286d42bef88588b8a8fda44` | none |
| `valid_templates/minimal/minimal_admin_updated.opt` | `d8f3085332bf3ef3f2a2d58a6ec775976e683b22` | E1 |
| `valid_templates/minimal/minimal_evaluation.composition.participations.extdatetimes.xml` | `babe63613f0d86907b4ad2402d208bc2e7f7c2e7` | none |
| `valid_templates/minimal/minimal_evaluation.composition.participations.xml` | `6c65a41397cdb55dd7b8284d8991d310da8e4988` | none |
| `valid_templates/minimal/minimal_evaluation.contribution.json` | `b79b54659e7dd2e029cef2e3d76e7df5f7486a56` | none |
| `valid_templates/minimal/minimal_evaluation.opt` | `b7a47593e7f8984968e9f86fcdb8fa9882ceecb2` | E1 |
| `valid_templates/minimal/minimal_evaluation.version.participations.xml` | `f64b2339849512b2a90dfcaa22271a937dbe6e8d` | none |
| `valid_templates/minimal/minimal_evaluation.version.xml` | `aaa311844a3565e986c29f681b78e341f5a47ffd` | none |
| `valid_templates/minimal/minimal_instruction.composition.participations.extdatetime.xml` | `7b3c7492fa7994d3471b3ba1b6734a6bdd9866c2` | none |
| `valid_templates/minimal/minimal_instruction.composition.participations.xml` | `61a33492a498c326517f5a545fad569a433a3274` | none |
| `valid_templates/minimal/minimal_instruction.contribution.json` | `177afb756fae3da0b81a4ef33caf1bcbc1d27339` | none |
| `valid_templates/minimal/minimal_instruction.opt` | `48bd00e2ee3222fb267ae435e9f1a8d468f4c835` | E1 |
| `valid_templates/minimal/minimal_instruction.version.participations.xml` | `c6280e0a8f54b84aac9bbd2cb8a07253d16d2c81` | none |
| `valid_templates/minimal/minimal_instruction.version.xml` | `f4a6d9c6a8dd15de5eaf35f24f8de43f2e75c854` | none |
| `valid_templates/minimal/minimal_observation.composition.participations.extdatetimes.ehrbase.json` | `87e5989889e93e7eb33670b5d915fce8ef02eb78` | none |
| `valid_templates/minimal/minimal_observation.composition.participations.extdatetimes.ehrscape.json` | `f849654e252e11b2896d10e5d3708eab63bf6e6a` | none |
| `valid_templates/minimal/minimal_observation.composition.participations.extdatetimes.v2.xml` | `28df4ebfe8c9ed840de9cfd1b02017941f48aabb` | none |
| `valid_templates/minimal/minimal_observation.composition.participations.extdatetimes.xml` | `059227d00da86411b46968112fe335476955558a` | none |
| `valid_templates/minimal/minimal_observation.composition.participations.extdatetimes_Berlin_time_zone.xml` | `e43959b0b21f44357555ec17e868bd3cdedd3700` | none |
| `valid_templates/minimal/minimal_observation.composition.participations.extdatetimes_FIXED_EXAMPLE.xml` | `45ab81d0dea97402d4adfe9a7be51dc0aef195fa` | none |
| `valid_templates/minimal/minimal_observation.composition.participations.extdatetimes_no_time_zone.xml` | `66e34cc83c201d2b1bba9b0fc038454152472c28` | none |
| `valid_templates/minimal/minimal_observation.composition.participations.extdatetimes_utc.xml` | `ba908f4e0c72ce5503366d1f4d2e34e16d934e47` | none |
| `valid_templates/minimal/minimal_observation.composition.participations.xml` | `0b0940afa79162aec9f5012c2f8aa7134a33d673` | none |
| `valid_templates/minimal/minimal_observation.contribution.json` | `6186ce13bb537dc40cfcca1da944553826c111b9` | none |
| `valid_templates/minimal/minimal_observation.opt` | `55a78de886fa11838a1b86531da8921e7bf6218d` | E1 |
| `valid_templates/minimal/minimal_observation.version.participations.xml` | `3bdaabfc331abdf134096ab8cfae56b2f066ffe4` | none |
| `valid_templates/minimal/minimal_observation.version.xml` | `b4244b9f8245f1cb5636074dad85cc031c1eba19` | none |
| `valid_templates/minimal/openEHR-EHR-ACTION.minimal.v1.adl` | `373eca02915f9dedb4f58335e0cac4372d222965` | E3 |
| `valid_templates/minimal/openEHR-EHR-ACTION.minimal_2.v1.adl` | `e4637e4bcf24414ef059964471750ecc2972f0d6` | E3 |
| `valid_templates/minimal/openEHR-EHR-ADMIN_ENTRY.minimal.v1.adl` | `8b0dbad585ce083ba67c0db9e72c275a71ab11f0` | E3 |
| `valid_templates/minimal/openEHR-EHR-COMPOSITION.minimal.v1.adl` | `0e1fc06c4fbf947ef4195c1e19baf9355209e9f7` | E3 |
| `valid_templates/minimal/openEHR-EHR-EVALUATION.minimal.v1.adl` | `bfa684847c61a7bad354c18ff5e0529aad508dd5` | E3 |
| `valid_templates/minimal/openEHR-EHR-INSTRUCTION.minimal.v1.adl` | `3a5657c39c5e50f31e736d5a95f24e4e3113c2e9` | E3 |
| `valid_templates/minimal/openEHR-EHR-OBSERVATION.minimal.v1.adl` | `ffbcac7d80b225212d801c87e47ae56954c7fa0c` | E3 |
| `valid_templates/minimal/test.xml` | `0777837f5f011abdfeaac8f0b3ce572409e1e2ea` | none |
| `valid_templates/minimal_entry_combination/obs_act.composition.xml` | `43d769a6878686b3c8911675438175a1eb265f42` | none |
| `valid_templates/minimal_entry_combination/obs_act.oet` | `b58065d922c274c5fac7b4770b02a86b6aa8ceb8` | E2 |
| `valid_templates/minimal_entry_combination/obs_act.opt` | `b630f471061a8d8326a42c557e961921d3744a19` | E1 |
| `valid_templates/minimal_entry_combination/obs_act.version.xml` | `a67f4b7b2f8f87b056a88393d895cda71d919ac8` | none |
| `valid_templates/minimal_entry_combination/obs_admin.composition.extdatetimes.xml` | `d7bdf3c43b5c23ce7cc2f76f0660e12d936e4ea6` | none |
| `valid_templates/minimal_entry_combination/obs_admin.composition.xml` | `a820f90d975c203a979d3c2fb2ee556d6204aab5` | none |
| `valid_templates/minimal_entry_combination/obs_admin.contribution.altdvcodedtext.json` | `1adcbba84a5e5f6fe87abaa2a56bffeb799386ee` | none |
| `valid_templates/minimal_entry_combination/obs_admin.contribution.json` | `2352e2e39d28787eeda167041f3aeddd363c473a` | none |
| `valid_templates/minimal_entry_combination/obs_admin.contribution.null_flavour.json` | `a878eea450c7174488c8abee54f509cdeeadbcef` | none |
| `valid_templates/minimal_entry_combination/obs_admin.oet` | `da16e8a6dcba20c2d2c08a61cd1a352cc0427e4d` | E2 |
| `valid_templates/minimal_entry_combination/obs_admin.opt` | `c4873d1e6d09dcbc232aeb55186dfe8e3b886f1c` | E1 |
| `valid_templates/minimal_entry_combination/obs_admin.version.xml` | `1a1b2f9f03395872ad9b6cf1eefeddc9f007f922` | none |
| `valid_templates/minimal_entry_combination/obs_eva.composition.extdatetimes.xml` | `0f5f88afcf48fadc6ee9e473adc24c16f0527579` | none |
| `valid_templates/minimal_entry_combination/obs_eva.composition.xml` | `5d8a4d7991afc22bb3818986d9e790502b655603` | none |
| `valid_templates/minimal_entry_combination/obs_eva.contribution.json` | `2480c8a508d116ba734116ae03d36e7c46a3af0f` | none |
| `valid_templates/minimal_entry_combination/obs_eva.oet` | `b709abf5cf99e1748a8b837a6053c6b5e1436ffa` | E2 |
| `valid_templates/minimal_entry_combination/obs_eva.opt` | `100a4321e35e37c3819bf0a268b1879eddcd8dad` | E1 |
| `valid_templates/minimal_entry_combination/obs_eva.version.xml` | `7be7a64271d22c239367529e595a0ed35e18ab12` | none |
| `valid_templates/minimal_entry_combination/obs_inst.composition.extdatetimes.xml` | `defb4888e8bad9f10dbcd7800b7ebd68fe3be26c` | none |
| `valid_templates/minimal_entry_combination/obs_inst.composition.xml` | `9b8ad3add00fd8d01b5f35552b60a900e4a61404` | none |
| `valid_templates/minimal_entry_combination/obs_inst.contribution.json` | `4e3d028380bfb3ae4cf6507067eacfc119f6c479` | none |
| `valid_templates/minimal_entry_combination/obs_inst.oet` | `a245cbbdc9bf81238a82d730f85a240a0dd21f52` | E2 |
| `valid_templates/minimal_entry_combination/obs_inst.opt` | `f0a540075d6c8783a73922299b876927c30b460b` | E1 |
| `valid_templates/minimal_entry_combination/obs_inst.version.xml` | `b1cb15a9653e90b5c81ddf65f28ab78a8b726f66` | none |
| `valid_templates/minimal_persistent/minimal_persistent.contribution.json` | `da6f1098ad7e536e43d148126154682286093888` | none |
| `valid_templates/minimal_persistent/openEHR-EHR-COMPOSITION.persistent_minimal.v1.adl` | `7e7709895ad5c7c6f207d296bc462e7a73fba0cf` | E3 |
| `valid_templates/minimal_persistent/persistent minimal all entries.oet` | `2b9f9dabbbb20f4d214c343bb9e72d1a80f9b670` | E2 |
| `valid_templates/minimal_persistent/persistent minimal.oet` | `7d2602456bab1f91b5198d0ad56e34321077502d` | E2 |
| `valid_templates/minimal_persistent/persistent_minimal.composition.extdatetime.invalid.xml` | `12b975f51e5553e2e56d3be28e9f12906ef61652` | none |
| `valid_templates/minimal_persistent/persistent_minimal.composition.extdatetime.v2.xml` | `76379ee81471d5d8eddafca2ab6456ad0fb6437c` | none |
| `valid_templates/minimal_persistent/persistent_minimal.composition.extdatetime.v2_2.xml` | `dbaf6c3efed1497f4cd2fe57341b7dd06e6483e9` | none |
| `valid_templates/minimal_persistent/persistent_minimal.composition.extdatetime.xml` | `2909be9572cb66cf66029c7746700c3671b8a253` | none |
| `valid_templates/minimal_persistent/persistent_minimal.composition.xml` | `590a068f735ba8788fab7c79610deea75b1c23f6` | none |
| `valid_templates/minimal_persistent/persistent_minimal.opt` | `142e28c44e983cea3baa651590f4c50334a1540d` | E1 |
| `valid_templates/minimal_persistent/persistent_minimal.version.xml` | `038cd0f2f3a7b11811f5af596a833d0dca0ecf97` | none |
| `valid_templates/minimal_persistent/persistent_minimal_2.opt` | `9984655650563adaa7fdc43e447cd09bfe92a830` | E1 |
| `valid_templates/minimal_persistent/persistent_minimal_all_entries.composition.extdatetimes.xml` | `2e1bcbf3be024d61302f2633edceb53374306804` | none |
| `valid_templates/minimal_persistent/persistent_minimal_all_entries.composition.xml` | `1c9aaa98965e30d28984a8c88abf5215e4c762a3` | none |
| `valid_templates/minimal_persistent/persistent_minimal_all_entries.opt` | `c2e716300f67d2642dceb7ad0905dfd4bfee200e` | E1 |
| `valid_templates/minimal_persistent/persistent_minimal_all_entries.version.xml` | `e5942994785904074ae181be323ea15c1dabd720` | none |
| `valid_templates/nested/nested.composition.extdatetimes.invalid.xml` | `4e28da38b16474d8862ada1c7960c008c86510b2` | none |
| `valid_templates/nested/nested.composition.extdatetimes.optdoesntexist.xml` | `978f1f7f0d7156d4e6d486f83cb92ee9163e900a` | none |
| `valid_templates/nested/nested.composition.extdatetimes.xml` | `714c68056426fd213202cc48d417f630f2e357ce` | none |
| `valid_templates/nested/nested.composition.xml` | `d4a398045b39fcfc8e580124a53cb5067a5d7570` | none |
| `valid_templates/nested/nested.contribution.json` | `b9a8671c7b05df7cf6b6dba438c6e1266f955a34` | none |
| `valid_templates/nested/nested.oet` | `7d71bc7a176c9e25775e226c1cc7aac6c79ddaf7` | E2 |
| `valid_templates/nested/nested.opt` | `1c59e26b1e1a762b6a69a11899f30e31fc3dfd01` | E1 |
| `valid_templates/nested/nested.version.xml` | `7e8e884b9a46ed6af6240ebd8645d4a2d340fa84` | none |
| `valid_templates/nested/openEHR-EHR-CLUSTER.nested.v1.adl` | `75bcf2dd88949c241a18c7ea1531dfd4f247415f` | E3 |
| `valid_templates/nested/openEHR-EHR-CLUSTER.nested2.v1.adl` | `385bbdbe5ab09aaa2346242be541ef2ce2a56eaf` | E3 |
| `valid_templates/nested/openEHR-EHR-COMPOSITION.nesting.v1.adl` | `0240e3f6996f551370316972541f7392574f222e` | E3 |
| `valid_templates/nested/openEHR-EHR-INSTRUCTION.nested.v1.adl` | `e7f39b57e78825dfbb3a09201130151c36ca8fe2` | E3 |
| `valid_templates/nested/openEHR-EHR-ITEM_TREE.nested.v1.adl` | `bdd7bd308c3625e7cde0c470c73da8e20b23bcbb` | E3 |
| `valid_templates/nested/openEHR-EHR-SECTION.nested.v1.adl` | `d68cf306980268431348bbc6c800fbc45e1f8198` | E3 |
| `valid_templates/removed_optional_elements/minimal_action_removed_language.opt` | `aa80b381fdd1982a684fc9fd78758ffbe472b035` | E1 |
| `valid_templates/time_series/openEHR-EHR-COMPOSITION.event_series.v1.adl` | `fa84fe5f2c3a22414cdc9e9668a93d46087b4679` | E3 |
| `valid_templates/time_series/openEHR-EHR-OBSERVATION.time_series.v1.adl` | `9a12b6b7b7913dd0f6aafa56db2603302142d918` | E3 |
| `valid_templates/time_series/time_series.composition.extdatetimes.xml` | `2b2ada65e7b16035bf0021c4058ab00cb216df11` | none |
| `valid_templates/time_series/time_series.composition.xml` | `9545868b1e31058b9b4f6994db325aee1a23f1fe` | none |
| `valid_templates/time_series/time_series.contribution.json` | `7ad57990dad539d8e95fc08c24823a37a515ae66` | none |
| `valid_templates/time_series/time_series.oet` | `c660f0841f82b25448a4115efd2f159e955115cd` | E2 |
| `valid_templates/time_series/time_series.opt` | `567100c4ef96714fa639ebc65ec5e91ebe4ce874` | E1 |
| `valid_templates/time_series/time_series.version.xml` | `44a348a0d17b25a54da3caeca4dc8c917ecc2d4d` | none |
| `valid_templates/validation/cardinality_of_section.opt` | `d57e0278111b4984251553b26b1836e393c23554` | E1 |
| `valid_templates/validation/clinical_content_validation.opt` | `27b0d8dec96b38e61d28d7fea8651cfc46797fd4` | E1 |
| `valid_templates/validation/composition_evaluation_test.opt` | `73ffbcb476aaf44ef8e0ae9eb820599002bdeddd` | E1 |
| `valid_templates/versioned/Test versioned v1 instance.xml` | `fd3cff0340816f7f074a5c70dcaa21e30f942efb` | none |
| `valid_templates/versioned/Test versioned v1.oet` | `af7a140b1dc7bd24cfe3ea651de98472cb649f85` | E2 |
| `valid_templates/versioned/Test versioned v1.opt` | `9a38d9f7c2f8953eb0b3e89f5f8de52d696bdd1d` | E1, K1 |
| `valid_templates/versioned/Test versioned v2 instance.xml` | `f5c1775fce70ac0d034dc7f7556ec50a619854f5` | none |
| `valid_templates/versioned/Test versioned v2.oet` | `76bd46ecbc6d15b32334cdc6c93d212b263020f3` | E2 |
| `valid_templates/versioned/Test versioned v2.opt` | `28a2a06fe9c80bcf7a45c968612c020dce87e3f7` | E1, K1 |
| `valid_templates/versioned/openEHR-EHR-COMPOSITION.test_versioned.v1.adl` | `80aeb59cfbaafab6a6578dfa6eb8160286cf19ff` | E3 |
