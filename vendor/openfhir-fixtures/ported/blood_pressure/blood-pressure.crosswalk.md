# Blood pressure: FLAT to canonical crosswalk

`blood-pressure.composition.json` is a canonical openEHR JSON COMPOSITION written by Ignixa openEHR from the vendored openFHIR FLAT file `../../blood_pressure/blood-pressure_flat.json` (143 keys) and the vendored OPT `../../blood_pressure/Blood Pressure.opt` (template id `Blood Pressure`). It is a derivative; see `../../SOURCE.md` for its licence (Apache-2.0 for the FLAT-derived values and structure, CC BY-SA for the OPT-derived archetype ids and term texts it copies from the embedded CKM archetype).

Every one of the 143 FLAT keys is carried exactly once (first table). Values that the canonical form needs but the FLAT omits are listed in the second table with their OPT source; nothing clinical was invented. Four RM-mandatory values with no source at all were added as clearly synthetic example values (third table); they are not taken from the FLAT.

Path notation: openEHR-style paths from the COMPOSITION root. `[at....]` is the archetype node id, `#n` is the 1-based position among siblings that share that node id, `[n]` is the 1-based position in a list. FLAT `any_event:i` is `events[at0006]#(i+1)`; `a24_hour_average` is `events[at1042]#1`. Paths are written in full.

## FLAT key to canonical path

| FLAT key | Canonical path | Value | Note |
| --- | --- | --- | --- |
| `blood_pressure/_uid` | `/uid/value` | `"40199372-4084-4c31-a169-b513b34e1ccc::local.ehrbase.org::1"` | OBJECT_VERSION_ID (value contains the `::` system and version parts) |
| `blood_pressure/language\|terminology` | `/language/terminology_id/value` | `"ISO_639-1"` |  |
| `blood_pressure/language\|code` | `/language/code_string` | `"en"` |  |
| `blood_pressure/territory\|terminology` | `/territory/terminology_id/value` | `"ISO_3166-1"` |  |
| `blood_pressure/territory\|code` | `/territory/code_string` | `"DE"` |  |
| `blood_pressure/category\|value` | `/category/value` | `"event"` |  |
| `blood_pressure/category\|code` | `/category/defining_code/code_string` | `"433"` |  |
| `blood_pressure/category\|terminology` | `/category/defining_code/terminology_id/value` | `"openehr"` | OPT constrains the category to openehr::433 |
| `blood_pressure/composer\|name` | `/composer/name` | `"Max Mustermann"` | PARTY_IDENTIFIED |
| `blood_pressure/context/start_time` | `/context/start_time/value` | `"2022-02-03T04:05:06"` | FLAT value has no time-zone designator; kept as is |
| `blood_pressure/context/_end_time` | `/context/end_time/value` | `"2022-02-03T04:05:06"` |  |
| `blood_pressure/context/setting\|value` | `/context/setting/value` | `"home"` |  |
| `blood_pressure/context/setting\|code` | `/context/setting/defining_code/code_string` | `"225"` |  |
| `blood_pressure/context/setting\|terminology` | `/context/setting/defining_code/terminology_id/value` | `"openehr"` |  |
| `blood_pressure/context/_health_care_facility\|name` | `/context/health_care_facility/name` | `"DOE, John"` | PARTY_IDENTIFIED |
| `blood_pressure/blood_pressure/language\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/language/terminology_id/value` | `"ISO_639-1"` |  |
| `blood_pressure/blood_pressure/language\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/language/code_string` | `"en"` |  |
| `blood_pressure/blood_pressure/encoding\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/encoding/terminology_id/value` | `"IANA_character-sets"` |  |
| `blood_pressure/blood_pressure/encoding\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/encoding/code_string` | `"UTF-8"` |  |
| `blood_pressure/blood_pressure/_work_flow_id\|namespace` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/workflow_id/namespace` | `"unknown"` |  |
| `blood_pressure/blood_pressure/_work_flow_id\|type` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/workflow_id/type` | `"ANY"` |  |
| `blood_pressure/blood_pressure/_work_flow_id\|id` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/workflow_id/id/value` | `"4f50f151-287b-3add-970f-739a56814a38"` |  |
| `blood_pressure/blood_pressure/_work_flow_id\|id_scheme` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/workflow_id/id/scheme` | `"scheme"` |  |
| `blood_pressure/blood_pressure/_guideline_id\|namespace` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/guideline_id/namespace` | `"unknown"` |  |
| `blood_pressure/blood_pressure/_guideline_id\|type` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/guideline_id/type` | `"ANY"` |  |
| `blood_pressure/blood_pressure/_guideline_id\|id` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/guideline_id/id/value` | `"9aa54688-cfd4-3783-8cf4-f9467aafa263"` |  |
| `blood_pressure/blood_pressure/_guideline_id\|id_scheme` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/guideline_id/id/scheme` | `"scheme"` |  |
| `blood_pressure/blood_pressure/_other_participation:0\|function` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[1]/function/value` | `"val0"` |  |
| `blood_pressure/blood_pressure/_other_participation:0\|name` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[1]/performer/name` | `"name0"` | PARTY_IDENTIFIED |
| `blood_pressure/blood_pressure/_other_participation:0\|identifiers_assigner:0` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[1]/performer/identifiers[1]/assigner` | `"assigner0"` | the FLAT carries only the assigner of this DV_IDENTIFIER; its mandatory `id` is not in the FLAT (see synthesized fields) |
| `blood_pressure/blood_pressure/_other_participation:0\|id` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[1]/performer/external_ref/id/value` | `"value0"` | FLAT `\|id` is the id of the performer external_ref (EHRbase openEHR_SDK ParticipationConfig) |
| `blood_pressure/blood_pressure/_other_participation:0\|id_namespace` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[1]/performer/external_ref/namespace` | `"namespace0"` |  |
| `blood_pressure/blood_pressure/_other_participation:1\|function` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[2]/function/value` | `"val1"` |  |
| `blood_pressure/blood_pressure/_other_participation:1\|name` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[2]/performer/name` | `"name1"` | PARTY_IDENTIFIED |
| `blood_pressure/blood_pressure/_other_participation:1\|identifiers_assigner:0` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[2]/performer/identifiers[1]/assigner` | `"assigner1"` | the FLAT carries only the assigner of this DV_IDENTIFIER; its mandatory `id` is not in the FLAT (see synthesized fields) |
| `blood_pressure/blood_pressure/_other_participation:1\|id` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[2]/performer/external_ref/id/value` | `"value1"` | FLAT `\|id` is the id of the performer external_ref (EHRbase openEHR_SDK ParticipationConfig) |
| `blood_pressure/blood_pressure/_other_participation:1\|id_namespace` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[2]/performer/external_ref/namespace` | `"namespace1"` |  |
| `blood_pressure/blood_pressure/any_event:0/time` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/time/value` | `"2022-02-03T04:05:06"` |  |
| `blood_pressure/blood_pressure/any_event:0/systolic\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at0004]/value/magnitude` | `500.0` |  |
| `blood_pressure/blood_pressure/any_event:0/systolic\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at0004]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/any_event:0/diastolic\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at0005]/value/magnitude` | `501.0` |  |
| `blood_pressure/blood_pressure/any_event:0/diastolic\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at0005]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/any_event:0/mean_arterial_pressure\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at1006]/value/magnitude` | `500.0` |  |
| `blood_pressure/blood_pressure/any_event:0/mean_arterial_pressure\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at1006]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/any_event:0/pulse_pressure\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at1007]/value/magnitude` | `500.0` |  |
| `blood_pressure/blood_pressure/any_event:0/pulse_pressure\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at1007]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/any_event:0/clinical_interpretation` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at1059]/value/value` | `"This is interpreted as 0th clin interpretation"` | DV_TEXT |
| `blood_pressure/blood_pressure/any_event:0/comment` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at0033]/value/value` | `"First bp"` | DV_TEXT |
| `blood_pressure/blood_pressure/any_event:0/position\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at0008]/value/value` | `"Standing"` |  |
| `blood_pressure/blood_pressure/any_event:0/position\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at0008]/value/defining_code/code_string` | `"at1000"` |  |
| `blood_pressure/blood_pressure/any_event:0/position\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at0008]/value/defining_code/terminology_id/value` | `"local"` |  |
| `blood_pressure/blood_pressure/any_event:0/confounding_factors` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at1052]/value/value` | `"Lorem ipsum"` | DV_TEXT |
| `blood_pressure/blood_pressure/any_event:0/sleep_status\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at1043]/value/value` | `"Awake"` |  |
| `blood_pressure/blood_pressure/any_event:0/sleep_status\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at1043]/value/defining_code/code_string` | `"at1044"` |  |
| `blood_pressure/blood_pressure/any_event:0/sleep_status\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at1043]/value/defining_code/terminology_id/value` | `"local"` |  |
| `blood_pressure/blood_pressure/any_event:0/tilt\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at1005]/value/magnitude` | `0.0` |  |
| `blood_pressure/blood_pressure/any_event:0/tilt\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at1005]/value/units` | `"deg"` |  |
| `blood_pressure/blood_pressure/any_event:0/width` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/width/value` | `"PT42H"` | DV_DURATION |
| `blood_pressure/blood_pressure/any_event:0/math_function\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/math_function/value` | `"minimum"` |  |
| `blood_pressure/blood_pressure/any_event:0/math_function\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/math_function/defining_code/code_string` | `"145"` |  |
| `blood_pressure/blood_pressure/any_event:0/math_function\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/math_function/defining_code/terminology_id/value` | `"openehr"` |  |
| `blood_pressure/blood_pressure/any_event:1/time` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/time/value` | `"2022-02-03T04:05:06"` |  |
| `blood_pressure/blood_pressure/any_event:1/systolic\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/data[at0003]/items[at0004]/value/magnitude` | `600.0` |  |
| `blood_pressure/blood_pressure/any_event:1/systolic\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/data[at0003]/items[at0004]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/any_event:1/diastolic\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/data[at0003]/items[at0005]/value/magnitude` | `502.0` |  |
| `blood_pressure/blood_pressure/any_event:1/diastolic\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/data[at0003]/items[at0005]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/any_event:1/mean_arterial_pressure\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/data[at0003]/items[at1006]/value/magnitude` | `500.0` |  |
| `blood_pressure/blood_pressure/any_event:1/mean_arterial_pressure\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/data[at0003]/items[at1006]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/any_event:1/pulse_pressure\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/data[at0003]/items[at1007]/value/magnitude` | `500.0` |  |
| `blood_pressure/blood_pressure/any_event:1/pulse_pressure\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/data[at0003]/items[at1007]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/any_event:1/comment` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/data[at0003]/items[at0033]/value/value` | `"Second bp"` | DV_TEXT |
| `blood_pressure/blood_pressure/any_event:1/position\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/state[at0007]/items[at0008]/value/value` | `"Standing"` |  |
| `blood_pressure/blood_pressure/any_event:1/position\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/state[at0007]/items[at0008]/value/defining_code/code_string` | `"at1000"` |  |
| `blood_pressure/blood_pressure/any_event:1/position\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/state[at0007]/items[at0008]/value/defining_code/terminology_id/value` | `"local"` |  |
| `blood_pressure/blood_pressure/any_event:1/confounding_factors` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/state[at0007]/items[at1052]/value/value` | `"Lorem ipsum"` | DV_TEXT |
| `blood_pressure/blood_pressure/any_event:1/sleep_status\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/state[at0007]/items[at1043]/value/value` | `"Awake"` |  |
| `blood_pressure/blood_pressure/any_event:1/sleep_status\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/state[at0007]/items[at1043]/value/defining_code/code_string` | `"at1044"` |  |
| `blood_pressure/blood_pressure/any_event:1/sleep_status\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/state[at0007]/items[at1043]/value/defining_code/terminology_id/value` | `"local"` |  |
| `blood_pressure/blood_pressure/any_event:1/tilt\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/state[at0007]/items[at1005]/value/magnitude` | `0.0` |  |
| `blood_pressure/blood_pressure/any_event:1/tilt\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/state[at0007]/items[at1005]/value/units` | `"deg"` |  |
| `blood_pressure/blood_pressure/any_event:2/time` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/time/value` | `"2022-02-03T04:05:06"` |  |
| `blood_pressure/blood_pressure/any_event:2/systolic\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/data[at0003]/items[at0004]/value/magnitude` | `700.0` |  |
| `blood_pressure/blood_pressure/any_event:2/systolic\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/data[at0003]/items[at0004]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/any_event:2/diastolic\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/data[at0003]/items[at0005]/value/magnitude` | `503.0` |  |
| `blood_pressure/blood_pressure/any_event:2/diastolic\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/data[at0003]/items[at0005]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/any_event:2/mean_arterial_pressure\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/data[at0003]/items[at1006]/value/magnitude` | `500.0` |  |
| `blood_pressure/blood_pressure/any_event:2/mean_arterial_pressure\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/data[at0003]/items[at1006]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/any_event:2/pulse_pressure\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/data[at0003]/items[at1007]/value/magnitude` | `500.0` |  |
| `blood_pressure/blood_pressure/any_event:2/pulse_pressure\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/data[at0003]/items[at1007]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/any_event:2/clinical_interpretation` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/data[at0003]/items[at1059]/value/value` | `"This is interpreted as 2th clin interpretation"` | DV_TEXT |
| `blood_pressure/blood_pressure/any_event:2/comment` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/data[at0003]/items[at0033]/value/value` | `"Third bp"` | DV_TEXT |
| `blood_pressure/blood_pressure/any_event:2/position\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/state[at0007]/items[at0008]/value/value` | `"Standing"` |  |
| `blood_pressure/blood_pressure/any_event:2/position\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/state[at0007]/items[at0008]/value/defining_code/code_string` | `"at1000"` |  |
| `blood_pressure/blood_pressure/any_event:2/position\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/state[at0007]/items[at0008]/value/defining_code/terminology_id/value` | `"local"` |  |
| `blood_pressure/blood_pressure/any_event:2/confounding_factors` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/state[at0007]/items[at1052]/value/value` | `"Lorem ipsum"` | DV_TEXT |
| `blood_pressure/blood_pressure/any_event:2/sleep_status\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/state[at0007]/items[at1043]/value/value` | `"Awake"` |  |
| `blood_pressure/blood_pressure/any_event:2/sleep_status\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/state[at0007]/items[at1043]/value/defining_code/code_string` | `"at1044"` |  |
| `blood_pressure/blood_pressure/any_event:2/sleep_status\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/state[at0007]/items[at1043]/value/defining_code/terminology_id/value` | `"local"` |  |
| `blood_pressure/blood_pressure/any_event:2/tilt\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/state[at0007]/items[at1005]/value/magnitude` | `0.0` |  |
| `blood_pressure/blood_pressure/any_event:2/tilt\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/state[at0007]/items[at1005]/value/units` | `"deg"` |  |
| `blood_pressure/blood_pressure/any_event:2/width` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/width/value` | `"PT42H"` | DV_DURATION |
| `blood_pressure/blood_pressure/any_event:2/math_function\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/math_function/value` | `"minimum"` |  |
| `blood_pressure/blood_pressure/any_event:2/math_function\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/math_function/defining_code/code_string` | `"145"` |  |
| `blood_pressure/blood_pressure/any_event:2/math_function\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#3/math_function/defining_code/terminology_id/value` | `"openehr"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/time` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/time/value` | `"2022-02-03T04:05:06"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/systolic\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/data[at0003]/items[at0004]/value/magnitude` | `500.0` |  |
| `blood_pressure/blood_pressure/a24_hour_average/systolic\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/data[at0003]/items[at0004]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/diastolic\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/data[at0003]/items[at0005]/value/magnitude` | `500.0` |  |
| `blood_pressure/blood_pressure/a24_hour_average/diastolic\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/data[at0003]/items[at0005]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/mean_arterial_pressure\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/data[at0003]/items[at1006]/value/magnitude` | `500.0` |  |
| `blood_pressure/blood_pressure/a24_hour_average/mean_arterial_pressure\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/data[at0003]/items[at1006]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/pulse_pressure\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/data[at0003]/items[at1007]/value/magnitude` | `500.0` |  |
| `blood_pressure/blood_pressure/a24_hour_average/pulse_pressure\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/data[at0003]/items[at1007]/value/units` | `"mm[Hg]"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/clinical_interpretation` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/data[at0003]/items[at1059]/value/value` | `"Lorem ipsum"` | DV_TEXT |
| `blood_pressure/blood_pressure/a24_hour_average/comment` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/data[at0003]/items[at0033]/value/value` | `"Lorem ipsum"` | DV_TEXT |
| `blood_pressure/blood_pressure/a24_hour_average/position\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/state[at0007]/items[at0008]/value/value` | `"Standing"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/position\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/state[at0007]/items[at0008]/value/defining_code/code_string` | `"at1000"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/position\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/state[at0007]/items[at0008]/value/defining_code/terminology_id/value` | `"local"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/confounding_factors` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/state[at0007]/items[at1052]/value/value` | `"Lorem ipsum"` | DV_TEXT |
| `blood_pressure/blood_pressure/a24_hour_average/sleep_status\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/state[at0007]/items[at1043]/value/value` | `"Awake"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/sleep_status\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/state[at0007]/items[at1043]/value/defining_code/code_string` | `"at1044"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/sleep_status\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/state[at0007]/items[at1043]/value/defining_code/terminology_id/value` | `"local"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/tilt\|magnitude` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/state[at0007]/items[at1005]/value/magnitude` | `0.0` |  |
| `blood_pressure/blood_pressure/a24_hour_average/tilt\|unit` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/state[at0007]/items[at1005]/value/units` | `"deg"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/width` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/width/value` | `"PT24H"` | DV_DURATION |
| `blood_pressure/blood_pressure/a24_hour_average/math_function\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/math_function/value` | `"mean"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/math_function\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/math_function/defining_code/code_string` | `"146"` |  |
| `blood_pressure/blood_pressure/a24_hour_average/math_function\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/math_function/defining_code/terminology_id/value` | `"openehr"` |  |
| `blood_pressure/blood_pressure/cuff_size\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at0013]/value/value` | `"Adult Thigh"` |  |
| `blood_pressure/blood_pressure/cuff_size\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at0013]/value/defining_code/code_string` | `"at0015"` |  |
| `blood_pressure/blood_pressure/cuff_size\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at0013]/value/defining_code/terminology_id/value` | `"local"` |  |
| `blood_pressure/blood_pressure/location_of_measurement\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at0014]/value/value` | `"Right arm"` |  |
| `blood_pressure/blood_pressure/location_of_measurement\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at0014]/value/defining_code/code_string` | `"at0025"` |  |
| `blood_pressure/blood_pressure/location_of_measurement\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at0014]/value/defining_code/terminology_id/value` | `"local"` |  |
| `blood_pressure/blood_pressure/method\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1035]/value/value` | `"Auscultation"` |  |
| `blood_pressure/blood_pressure/method\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1035]/value/defining_code/code_string` | `"at1036"` |  |
| `blood_pressure/blood_pressure/method\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1035]/value/defining_code/terminology_id/value` | `"local"` |  |
| `blood_pressure/blood_pressure/mean_arterial_pressure_formula` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1038]/value/value` | `"Lorem ipsum"` | DV_TEXT |
| `blood_pressure/blood_pressure/systolic_pressure_formula` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1054]/value/value` | `"Lorem ipsum"` | DV_TEXT |
| `blood_pressure/blood_pressure/diastolic_pressure_formula` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1055]/value/value` | `"Lorem ipsum"` | DV_TEXT |
| `blood_pressure/blood_pressure/diastolic_endpoint\|value` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1010]/value/value` | `"Phase IV"` |  |
| `blood_pressure/blood_pressure/diastolic_endpoint\|code` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1010]/value/defining_code/code_string` | `"at1011"` |  |
| `blood_pressure/blood_pressure/diastolic_endpoint\|terminology` | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1010]/value/defining_code/terminology_id/value` | `"local"` |  |

## Synthesized fields (not in the FLAT)

Each row is a value the canonical form needs. `Count` is the number of places it is written (the same OPT term repeats in each event). Names are the OPT term text in the template language (`en`); node ids and archetype ids are the OPT ones.

| Count | Example canonical path | Value | Source or reason |
| --- | --- | --- | --- |
| 1 | `/name/value` | `"Blood Pressure"` | COMPOSITION name: FLAT has no name; OPT term at0000 text of openEHR-EHR-COMPOSITION.blood_pressure.v0 (OPT line 2516) |
| 1 | `/archetype_node_id` | `"openEHR-EHR-COMPOSITION.blood_pressure.v0"` | archetype_node_id of the template root: openEHR-EHR-COMPOSITION.blood_pressure.v0, the OPT root archetype_id (OPT line 2510) |
| 1 | `/archetype_details/archetype_id/value` | `"openEHR-EHR-COMPOSITION.blood_pressure.v0"` | OPT root archetype_id (OPT line 2510) |
| 1 | `/archetype_details/template_id/value` | `"Blood Pressure"` | OPT <template_id> and <concept> (OPT lines 33 and 36) |
| 1 | `/archetype_details/rm_version` | `"1.0.4"` | mandatory ARCHETYPED.rm_version; not in the FLAT or the OPT. 1.0.4 is the RM release the vendored KDS canonical compositions (kds/laborbericht/toOpenEHR/output) carry. Not a clinical value |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/name/value` | `"Blood pressure"` | OBSERVATION name: FLAT has no name; OPT term at0000 text of openEHR-EHR-OBSERVATION.blood_pressure.v2 (OPT line 2450) |
| 2 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/archetype_node_id` | `"openEHR-EHR-OBSERVATION.blood_pressure.v2"` | OPT archetype_id (OPT line 2209) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/archetype_details/rm_version` | `"1.0.4"` | as for the COMPOSITION |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/subject` | `{"_type": "PARTY_SELF"}` | mandatory ENTRY.subject; not in the FLAT and not constrained by the OPT. PARTY_SELF (the record owner) is the RM default and the EHRbase flat default; no patient data is implied |
| 2 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[1]/performer/external_ref/type` | `"PARTY"` | mandatory OBJECT_REF.type; not in the FLAT. PARTY is the RM party-reference type and the value the vendored KDS canonical compositions carry in `external_ref.type`. Not a clinical value |
| 2 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[1]/performer/external_ref/id/scheme` | `"example"` | GENERIC_ID.scheme: synthetic value added by Ignixa openEHR (parent decision): RM-mandatory, not in the FLAT, no OPT source. Not taken from the FLAT; no clinical meaning |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[1]/performer/identifiers[1]/id` | `"example-0001"` | DV_IDENTIFIER.id: synthetic value added by Ignixa openEHR (parent decision): RM-mandatory, not in the FLAT, no OPT source. Not taken from the FLAT; no clinical meaning |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[2]/performer/identifiers[1]/id` | `"example-0002"` | DV_IDENTIFIER.id: synthetic value added by Ignixa openEHR (parent decision): RM-mandatory, not in the FLAT, no OPT source. Not taken from the FLAT; no clinical meaning |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/name/value` | `"History"` | HISTORY name: OPT term at0001 text (OPT line 2212) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/archetype_node_id` | `"at0001"` | OPT HISTORY node id (C_COMPLEX_OBJECT at0001) |
| 3 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/name/value` | `"Any event"` | event name: OPT term at0006 text (OPT line 2228) |
| 3 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/archetype_node_id` | `"at0006"` | OPT event node id |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/name/value` | `"blood pressure"` | ITEM_TREE name: OPT term at0003 text (OPT line 2216) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/archetype_node_id` | `"at0003"` | OPT ITEM_TREE node id |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at0004]/name/value` | `"Systolic"` | ELEMENT name: FLAT has no name; OPT term at0004 text (OPT line 2220) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at0004]/archetype_node_id` | `"at0004"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at0005]/name/value` | `"Diastolic"` | ELEMENT name: FLAT has no name; OPT term at0005 text (OPT line 2224) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at0005]/archetype_node_id` | `"at0005"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at1006]/name/value` | `"Mean arterial pressure"` | ELEMENT name: FLAT has no name; OPT term at1006 text (OPT line 2305) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at1006]/archetype_node_id` | `"at1006"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at1007]/name/value` | `"Pulse pressure"` | ELEMENT name: FLAT has no name; OPT term at1007 text (OPT line 2309) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at1007]/archetype_node_id` | `"at1007"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 3 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at1059]/name/value` | `"Clinical interpretation"` | ELEMENT name: FLAT has no name; OPT term at1059 text (OPT line 2442) |
| 3 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at1059]/archetype_node_id` | `"at1059"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at0033]/name/value` | `"Comment"` | ELEMENT name: FLAT has no name; OPT term at0033 text (OPT line 2281) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/data[at0003]/items[at0033]/archetype_node_id` | `"at0033"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/name/value` | `"state structure"` | ITEM_TREE name: OPT term at0007 text (OPT line 2232) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/archetype_node_id` | `"at0007"` | OPT ITEM_TREE node id |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at0008]/name/value` | `"Position"` | ELEMENT name: FLAT has no name; OPT term at0008 text (OPT line 2236) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at0008]/archetype_node_id` | `"at0008"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at1052]/name/value` | `"Confounding factors"` | ELEMENT name: FLAT has no name; OPT term at1052 text (OPT line 2417) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at1052]/archetype_node_id` | `"at1052"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at1043]/name/value` | `"Sleep status"` | ELEMENT name: FLAT has no name; OPT term at1043 text (OPT line 2401) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at1043]/archetype_node_id` | `"at1043"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at1005]/name/value` | `"Tilt"` | ELEMENT name: FLAT has no name; OPT term at1005 text (OPT line 2301) |
| 4 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/state[at0007]/items[at1005]/archetype_node_id` | `"at1005"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 2 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#1/_type` | `"INTERVAL_EVENT"` | FLAT carries width and math_function for this event, so it is an INTERVAL_EVENT; the OPT constrains the node only as the abstract EVENT (at0006) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]#2/_type` | `"POINT_EVENT"` | FLAT has neither width nor math_function for this event, so it is a POINT_EVENT; the OPT constrains the node only as the abstract EVENT (at0006) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/name/value` | `"24 hour average"` | event name: OPT term at1042 text (OPT line 2397) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042]#1/archetype_node_id` | `"at1042"` | OPT event node id |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/origin/value` | `"2022-02-03T04:05:06"` | mandatory HISTORY.origin; not in the FLAT. Set to the earliest event `time` of the FLAT (all four events carry the same time), so offsets stay zero. Not a clinical value |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/name/value` | `"Tree"` | ITEM_TREE name: OPT term at0011 text (OPT line 2240) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/archetype_node_id` | `"at0011"` | OPT ITEM_TREE node id |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at0013]/name/value` | `"Cuff size"` | ELEMENT name: FLAT has no name; OPT term at0013 text (OPT line 2244) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at0013]/archetype_node_id` | `"at0013"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at0014]/name/value` | `"Location of measurement"` | ELEMENT name: FLAT has no name; OPT term at0014 text (OPT line 2249) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at0014]/archetype_node_id` | `"at0014"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1035]/name/value` | `"Method"` | ELEMENT name: FLAT has no name; OPT term at1035 text (OPT line 2373) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1035]/archetype_node_id` | `"at1035"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1038]/name/value` | `"Mean arterial pressure formula"` | ELEMENT name: FLAT has no name; OPT term at1038 text (OPT line 2385) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1038]/archetype_node_id` | `"at1038"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1054]/name/value` | `"Systolic pressure formula"` | ELEMENT name: FLAT has no name; OPT term at1054 text (OPT line 2425) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1054]/archetype_node_id` | `"at1054"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1055]/name/value` | `"Diastolic pressure formula"` | ELEMENT name: FLAT has no name; OPT term at1055 text (OPT line 2429) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1055]/archetype_node_id` | `"at1055"` | OPT ELEMENT node id (the FLAT id maps to this node) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1010]/name/value` | `"Diastolic endpoint"` | ELEMENT name: FLAT has no name; OPT term at1010 text (OPT line 2321) |
| 1 | `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/protocol[at0011]/items[at1010]/archetype_node_id` | `"at1010"` | OPT ELEMENT node id (the FLAT id maps to this node) |

## Added synthetic values (RM-mandatory, not from the FLAT)

The FLAT has no `|id_scheme` and no `|identifiers_id:0` for the two other participations and the OPT has no source for them, yet `GENERIC_ID.scheme` and `DV_IDENTIFIER.id` are mandatory in the RM. These four values were added as clearly synthetic examples so the fixture is RM-valid (parent decision). They are not taken from the FLAT and carry no meaning. `RmValidator.CheckMandatory` and `TemplateValidator.Validate` report no issue.

| Canonical path | Attribute | Added value |
| --- | --- | --- |
| `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[1]/performer/external_ref/id/scheme` | `GENERIC_ID.scheme` | `"example"` |
| `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[1]/performer/identifiers[1]/id` | `DV_IDENTIFIER.id` | `"example-0001"` |
| `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[2]/performer/external_ref/id/scheme` | `GENERIC_ID.scheme` | `"example"` |
| `/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/other_participations[2]/performer/identifiers[1]/id` | `DV_IDENTIFIER.id` | `"example-0002"` |

## Other conversion decisions

- Event kinds: `any_event:0` and `any_event:2` carry `width` and `math_function` in the FLAT and are written as `INTERVAL_EVENT`; `any_event:1` has neither and is a `POINT_EVENT`; `a24_hour_average` is the `INTERVAL_EVENT` `at1042` of the OPT.
- Items the FLAT does not set (for example `clinical_interpretation` of `any_event:1`) are absent, not empty.
- Event order in the JSON follows the OPT (the three `any_event` first, then the 24 hour average); the FLAT order has the 24 hour average first. FLAT indexes `:0`, `:1`, `:2` map to positions #1, #2, #3.
- `_end_time`, `_health_care_facility`, `_other_participation`, `_work_flow_id`, `_guideline_id` and `_uid` are the FLAT underscore keys for RM attributes that are not template nodes; they map to `context.end_time`, `context.health_care_facility`, `other_participations`, `workflow_id`, `guideline_id` and `uid`.
- Date-times are kept as the FLAT gives them (no time-zone designator).
- Magnitudes keep the FLAT numbers (for example `500.0`, `0.0`). No units were converted.
