# EHRbase 2.39.0 differential oracle

This folder records what one real CDR, EHRbase 2.39.0, did with the vendored openEHR CNF fixtures and an original AQL corpus. Use it to compare ignixa-openehr behaviour against a reference implementation.

**It is evidence, not specification.** EHRbase behaviour is not the openEHR specification. Where EHRbase refuses or deviates, the captures show what EHRbase does, not what a conformant server must do. Conformance decisions still rest on the openEHR specifications and the CNF suite.

The oracle is **dev-only**. Nothing in the build, the tests, CI or the runtime starts EHRbase or reads these files implicitly. Regenerating the captures needs Docker; see `SOURCE.md` for the pinned images, the exact commands, the normalization rules and the licensing. `SOURCE.md` also covers the generator's local-only HTTP client: it talks only to `127.0.0.1`, ignores proxies and never follows redirects. It also explains that the pinned images remain in the local image store after `down -v`.

Every number below comes from `captures/` and can be recomputed from it.

## Layout

| Path | Content |
|---|---|
| `tools/generate_oracle.py` | Generator: `run`, `compare`, `down`. Standard-library Python 3.12; drives `docker compose` |
| `tools/compose.oracle.yml` | Private compose project `oehr-oracle` (EHRbase + PostgreSQL), loopback ports `18380`/`15432` only |
| `tools/aql_corpus.json` | 203 original AQL queries, each with feature tags, an `ordered` flag and, where used, `query_parameters` |
| `tools/.env.example` | Secret keys with empty values. The real `tools/.env` is generated locally and git-ignored |
| `captures/manifest.json` | sha256, size, stage, request and source of every captured file, plus the input hashes |
| `captures/inventory.json` | Every file of both CNF vendor folders, with its use by the oracle or its exclusion reason |
| `captures/server/status.json` | `GET /rest/status` (versions of EHRbase, SDK, Archie, JVM, PostgreSQL) |
| `captures/templates/uploads.json` | Per-OPT upload outcome, duplicate-id handling, OPT readback hashes |
| `captures/templates/web-templates/<folder>/<opt>.webtemplate.json` | Web template of every accepted OPT, including the duplicate-id variants |
| `captures/compositions/<case>/stages.json` | Every request and status for one CNF composition fixture, with its full CNF `source` path |
| `captures/compositions/<case>/{canonical.json,canonical.xml,flat.json,structured.json}` | Readbacks of a stored composition |
| `captures/compositions/<case>/{reingest-flat,reingest-structured,reingest-flat-ctx}.json` | Canonical readback of an exact or ctx-adapted re-ingest. These are written only when EHRbase accepts the stage, which it never did |
| `captures/compositions/summary.json` | One row per fixture (`case`, `source`) with the status of each stage |
| `captures/variants/uploads.json` | Stack C: each duplicate-id variant OPT POSTed as the only holder of its template id |
| `captures/variants/compositions/<case>/…`, `captures/variants/compositions/summary.json` | Stack C: the same stages for every fixture of a variant-held template id |
| `captures/diagnostics/{compositions,variants}/<case>/flat-lossy-{input,readback,stage}.json` | **Diagnostics only, never expectations.** The LOSSY FLAT payload, its canonical readback, and its stage log (dropped keys with reasons, `canonical_roundtrip_diff`) |
| `captures/diagnostics/{compositions,variants}/emitter-fields.json` | **Diagnostic only.** Per canonical field, the values absent from the FLAT/STRUCTURED output and the lossy re-ingest outcome. See "Emitter omissions versus parser losses" |
| `captures/aql/seed.json` | The data the AQL corpus ran over |
| `captures/aql/results/<id>.json`, `captures/aql/summary.json` | One file per corpus query: query text, HTTP status, outcome and normalized result set |

**Case ids and path budget.** `<case>` is the fixture's file name, cut to 40 characters, followed by `-` and the first 8 hex digits of the sha256 of its full source path. An example is `minimal_observation.composition.particip-5e44544f`. The hash is needed because CNF repeats file names across directories. The full path, for example `openehr-cnf-compositions/compositions/CANONICAL_JSON/…`, is stored next to the case id in `stages.json`, `summary.json`, every `flat-lossy-stage.json` and `inventory.json`. `manifest.json` gives each file's `source`. The generator refuses any capture path longer than 109 characters, so no repository-relative path under `vendor/ehrbase-oracle/captures/` exceeds 140 characters. The longest is 130.

### Reading `stages.json`

Each composition fixture goes through the same stages on stack A (and, for variant-held template ids, on stack C), against a fresh EHR:

1. `create`: POST the CNF source unchanged (JSON or XML, as vendored) to `ehr/{ehr_id}/composition`.
2. `read:JSON` (and `read:XML` for XML sources), `read:FLAT`, `read:STRUCTURED`: GET the stored version in each format.
3. `reingest:FLAT`, `reingest:STRUCTURED` (**exact**): POST the FLAT/STRUCTURED readback back with `format=…&templateId=…`. The only edit is removing the composition's own `_uid`, recorded under `input_removed`, because EHRbase honours a client uid and would answer 409 for a duplicate.
4. `reingest:FLAT:ctx-adapted` (**adapted, value-preserving**): the FLAT payload of step 3 with every emitted context key renamed to the openEHR SDK `ctx/` default-value key that carries the same data (`key_map`). `setting|value`/`setting|terminology` are dropped only for the `openehr` terminology, because the SDK derives both from the code (`implied_dropped`). Keys with no `ctx/` form are kept unchanged (`unmapped_kept`), so the server's answer to them is measured.
5. `reingest:FLAT:lossy-diagnostic` (**LOSSY, never an expectation**): the step-4 payload minus every key that step 4 showed to be refused or unrepresentable. `stages.json` holds only its status and a `diagnostic_log` link. The payload (`flat-lossy-input.json`), the readback (`flat-lossy-readback.json`) and the stage log (`flat-lossy-stage.json`, with each removed key and its reason under `dropped`) are under `captures/diagnostics/` only. The stage exists only to show what EHRbase does with the remaining content.

A successful re-ingest has `readback_file` (its canonical JSON) and `canonical_roundtrip_diff` (every difference from the stored original except the new `/uid/value`). For the lossy stage, both fields appear only in its diagnostic stage log. A stage that EHRbase rejects carries `status` and the server's `rejection` body. Later stages that depend on it are not attempted. Placeholders such as `{{COMPOSITION:canonical}}` and `{{SYSTEM_ID}}` are explained in `SOURCE.md`.

**Nothing under `captures/diagnostics/` is an expectation.** Those files record a deliberately lossy experiment and a measurement derived from it. Do not use them as round-trip, FLAT-parsing or canonical-output expectations for ignixa-openehr.

## Inputs and exclusions

`captures/inventory.json` lists all 266 files of `vendor/openehr-cnf-templates` and `vendor/openehr-cnf-compositions`. Nothing is dropped silently.

| Use | Files |
|---|---|
| OPT upload + web template | 32 (every OPT under `valid_templates`) |
| Composition format capture | 72 (33 canonical JSON, 38 canonical XML, 1 legacy `@type` JSON). 20 of them (`query/data_load/compositions`) also seed the AQL corpus, and `compositions/valid/minimal_evaluation_1.composition.json` supplies the version updates |
| EHR_STATUS for the AQL seed | 10 |

| Excluded | Files | Reason (as recorded per file) |
|---|---|---|
| CONTRIBUTION documents | 42 | contribution API is outside m1-12a |
| ADL 1.4 archetypes | 28 | EHRbase ingests the flattened OPT |
| `invalid_templates` | 21 | CNF negative tests; the oracle captures accepted templates |
| ORIGINAL_VERSION XML | 20 | VERSION wrappers for versioning/contribution conformance |
| OET sources | 19 | template design source; the OPT is the uploadable artifact |
| Vendoring metadata | 9 | provenance/licensing files |
| EHR_STATUS fixtures | 7 | EHR creation is exercised only to seed the AQL corpus |
| Compositions named invalid by CNF | 5 | negative tests |
| `nested.composition.extdatetimes.optdoesntexist.xml` | 1 | references a template id that is absent by design |

Composition fixtures are uploaded against the **primary** OPT for their template id on stack A: the first file, in sorted path order, that declares that id. Stack C replays every fixture of a duplicated id against the variant OPT instead (see below), so neither choice is a hidden assumption.

## Templates (32 OPTs)

- **26** were accepted as primaries (`POST` 201).
- **4** declare an id that a primary already holds and were answered **409**:
  - `cache/case2.opt` (`Case`)
  - `minimal/cache_updated.opt` (`cache_test.v1`)
  - `minimal/minimal_action_2_with_proportion_is_integral.opt` (`minimal_action_2`)
  - `minimal/minimal_admin_updated.opt` (`minimal_admin.en.v1`)

  Each was then installed with the admin `PUT`, which answered 200 (stack C also POSTs each one on a fresh stack; see "Stack C" below). Its web template and OPT readback were captured as an independent snapshot. The primary was then restored, and the restore was verified byte-identical before continuing. `uploads.json` records `identical_to_primary` for each variant's web template. It is `true` for three of the four; only `cache_updated.opt` changes the web template. For `case2.opt` the only semantic difference from `case.opt` is the description of `at0033`, a term definition that no node uses, so an identical web template is expected.
- **2** were rejected with 400:
  - `removed_optional_elements/minimal_action_removed_language.opt`: "Supplied template has nil or empty language". It shares the id `minimal_action.en.v1` with an accepted primary.
  - `validation/clinical_content_validation.opt`: "The supplied template is not supported (unsupported types: ITEM_TABLE)". This is an EHRbase limitation; ITEM_TABLE is valid RM.

## Compositions (72 fixtures)

### Create

**46 created (204)**. **26 rejected (24 × 422, 2 × 400)**, each with EHRbase's own message in `stages.json`:

| Reason (EHRbase message, abridged) | Fixtures |
|---|---|
| `DV_DATE_TIME` value does not match (`…/origin/value`) | 8: `minimal_observation…extdatetimes_FIXED_EXAMPLE.xml`, `obs_admin/obs_eva/obs_inst.composition.extdatetimes.xml`, `persistent_minimal.composition.extdatetime{,.v2,.v2_2}.xml`, `persistent_minimal_all_entries.composition.extdatetimes.xml` |
| Object not in template (`AdminEntry`/`Evaluation` … not in template) | 3: `cache/case_composition.xml`, `cache/case_composition_updated.xml`, `minimal/cache_composition_updated.xml` (validated against the primary OPT; see stack C for the variants) |
| "Provided Id …::ehrdb::1 is not a ObjectVersionId" (source uid typed `HIER_OBJECT_ID`) | 2: `cardinality_of_section__full.json`, `composition_evaluation_test__full.json` |
| Value/attribute constraint (`DV_COUNT` magnitude, `DV_DATE` in `all_types`) | 4: `alternative_types.composition{,.extdatetimes}.xml`, `query/…/all_types{,_v2}.composition.json` |
| Template does not exist | 2: `clinical_content_validation__full.json` (its OPT was rejected), `minimal/test.xml` (`AddictionAlcoholTemplate`, no OPT in CNF) |
| `Is_archetypeRoot` invariant failed on INSTRUCTION | 2: `nested.composition{,.extdatetimes}.xml` |
| Coded text value/code mismatch | 2: `obs_admin.composition.xml`, `persistent_minimal_all_entries.composition.xml` |
| `ism_transition` existence | 1: `minimal_action_2.instance.composition.xml` |
| 400: missing `_type` on `uid` | 1: `…participations.extdatetimes.ehrbase.json` |
| 400: comma decimal datetime `2019-01-28T21:22:19,501+0000` not parsed | 1: `…participations.extdatetimes.ehrscape.json` |

Several of these are fixtures CNF files under `valid`. A rejection here records EHRbase behaviour; it does not by itself make the fixture invalid.

### Readback

Every created composition was read back as canonical JSON, FLAT and STRUCTURED (200, 46 × 3). The 19 XML sources were also read back as canonical XML (`canonical.xml`). Source clinical values and timestamps appear exactly as EHRbase returned them.

### FLAT / STRUCTURED shape (measured over all 46 FLAT readbacks)

- **Prefix is the web template `tree.id`, not the template id.** Examples: `time_series.en.v1` → `event_series/…`; `minimal_action_2` → `minimal/…`; `persistent_minimal.en.v1` → `persistent_minimal/…`.
- **`:n` index rule.** A path segment carries `:n` exactly when the web-template node has `max ≠ 1`. It does so even when only one instance is present (`persistent_minimal/minimal:0/…`). Nodes with `max = 1` are bare. No other indexing variant occurs.
- **Event nodes follow the template.** An OPT `EVENT` constrained to `0..1` (the `minimal` observation archetype) has no node in the web template. Its element and its `time` sit directly under the observation (`minimal/minimal:0/text`, `minimal/minimal:0/time`). An unbounded `EVENT` is a web-template node `any_event` (`max = -1`) and is indexed (`event_series/time_series:0/any_event:1/quantity|magnitude`).
- **Context has no `context/` segment.** Context fields are emitted as `<tree>/start_time` and `<tree>/setting|…`.
- **Composition-level participations** are emitted as `<tree>/_participation:n|…`, and links as `<tree>/_link:n|…`.
- **Composer** is emitted as `composer|id`, `composer|id_namespace`, `composer|name`, without the `external_ref` id scheme.

### Re-ingest: no exact or lossless FLAT/STRUCTURED round trip

**Exact re-ingest (`reingest:FLAT`, `reingest:STRUCTURED`): 0 of 46 accepted** in either format.

- **43 fixtures: 400** "Could not consume Parts […]". The unconsumed parts are keys EHRbase itself emitted: the context keys `<tree>/start_time` and `<tree>/setting|…` in all 43, and `<tree>/_participation:0|…` in the 37 that carry participations. In STRUCTURED some element values are also left unconsumed, for example `minimal/minimal_2/proportion|value` and `minimal/minimal/ordinal|value|ordinal`.
- **3 fixtures (`persistent_minimal` templates, no context): 422** "/composer/external_ref/id/scheme: … does not match existence 1..1".

**There is no other request mode to try.** In EHRbase `v2.39.0` (`2aa979b7`), `rest-openehr/…/BaseController.extractCompositionRepresentation` hands the Content-Type and the `format` parameter to `CompositionRepresentation.selectFromMediaTypeWithFormat`. That method maps `application/openehr.wt.flat.schema+json` to `JSON_FLAT`, `application/openehr.wt.structured.schema+json` to `JSON_STRUCTURED`, and `application/json` plus `format=FLAT|STRUCTURED` to the same two representations. Both routes reach the same SDK parser. The captures use `format=`; the media-type route was tried during development, was refused identically, and is not captured. For STRUCTURED, the SDK's `StructuredJson.unmarshal` (openEHR_SDK `v2.36.0`, `0c0f6de7`, the SDK version the server reports) converts to FLAT with `StructuredHelper.convertStructuredToFlat` and then runs `FlatJsonUnmarshaller`. Every FLAT finding below therefore applies to STRUCTURED. No adapted STRUCTURED stage is captured.

**Adapted, value-preserving (`reingest:FLAT:ctx-adapted`): 0 of 46 accepted.** Renaming the emitted context keys to `ctx/time`, `ctx/setting` and `ctx/participation_{name,function,mode}:n` clears every context refusal. Two refusals remain, and each blocks the round trip:

- **37 × 400: `<tree>/_participation:n/relationship|{code,value,terminology}`.** The source performers are `PARTY_RELATED`. EHRbase emits their `relationship`, but no `ctx/` key carries it, and the parser does not consume it under `<tree>/`. Every 400 in this stage names exactly these three keys.
- **9 × 422: composer `external_ref` scheme.** These are the 9 fixtures whose FLAT form has no `relationship` keys; with nothing left unconsumed, the composer is refused next. The stored composer reference is a `HIER_OBJECT_ID`, which has no scheme. FLAT emits only `composer|id` and `composer|id_namespace`. `PartyIdentifiedRMUnmarshaller` (SDK `v2.36.0`, lines 58–60) always builds `PARTY_REF(type "PARTY", GENERIC_ID)` from those keys, and `GENERIC_ID.scheme` is mandatory. Copying a scheme from the original canonical is impossible because it has none. Inventing one would fabricate data and would still change the reference's id type and party type. **No supported FLAT or STRUCTURED input reproduces this composer.**

**LOSSY diagnostic (`reingest:FLAT:lossy-diagnostic`): 46 of 46 accepted (204), never identical.** These files are diagnostics only and are never expectations. They are in `captures/diagnostics/compositions/<case>/`. The input drops the `relationship` keys and the composer `id`/`id_namespace`; each dropped key is recorded with its reason. Each readback differs from the original in 4 to 16 places. Over stack A:

| Difference in the canonical readback (`canonical_roundtrip_diff`) | Fixtures |
|---|---|
| `archetype_details/rm_version` `1.0.2` → `1.0.4` at the root and in archetyped content nodes | 46 |
| `archetype_details/template_id` removed from non-root archetyped nodes | 46 |
| `/composer/external_ref` removed (dropped input) | 46 |
| Context participation performer `PARTY_RELATED` → `PARTY_IDENTIFIED`, `relationship` removed (dropped input) | 37 |
| `other_participations` added to entries: `ctx/participation_*` also populates entries | 37 |
| `HISTORY.origin` replaced by the event `time`. Neither emitter carries the source origin (see below), so it is not recoverable from FLAT | 17 |
| `/context` added (start_time = re-ingest time, `{{TIME:flat-lossy-diagnostic-reingest:sdk_default_context_start_time}}`) to the three context-free `persistent_minimal` fixtures | 3 |
| Content `archetype_details/archetype_id` `openEHR-EHR-COMPOSITION.minimal.v1` → `openEHR-EHR-OBSERVATION.minimal.v1` (the source declared the composition archetype on an entry) | 4 |
| `DV_ORDINAL` symbol terminology `com.cabolabs.openehr.opt` → `local` | 2 |

**Conclusion.** With EHRbase 2.39.0, the stored original cannot be recovered from its FLAT or STRUCTURED form by any supported request mode without losing clinical content: composer reference, `PARTY_RELATED` relationship, and `HISTORY.origin`. Two structural differences, `rm_version` and per-node `template_id`, occur in every accepted re-ingest and correspond to no dropped key. These are measurements of this server on CNF templates, not of the formats' specifications.

### Emitter omissions versus parser losses (measured; diagnostics only)

`captures/diagnostics/compositions/emitter-fields.json` (stack A, 46 fixtures) and `captures/diagnostics/variants/emitter-fields.json` (stack C, 12) record what happens to each canonical leaf value. `emitter_field_report` in the generator defines the method. A value counts as **absent** from an emitter when no scalar anywhere in that fixture's `flat.json` (or `structured.json`) equals it. Absence is direct evidence that the emitter did not carry the value verbatim. Presence is weaker evidence, so the absence counts are lower bounds. A lossy-readback difference is attributed per differing subtree:

- **Diagnostic drop:** at least one of the subtree's values was emitted and then removed from the lossy input.
- **Parser:** every emitted value of the subtree was posted.

`_type` leaves and the version `uid` are not measured.

**Both emitters omit the same values.** Over all 46 fixtures, every field absent from FLAT is also absent from STRUCTURED, and no field is absent from only one of them. STRUCTURED has no accepted re-ingest, so its effect on a readback is not measured. The SDK converts STRUCTURED to FLAT before parsing (see above).

| Canonical field (stack A) | FLAT and STRUCTURED output | Lossy FLAT readback | Attribution (evidence) |
|---|---|---|---|
| `HISTORY.origin` (`…/data/origin/value`) | absent, 17 leaves in 17 fixtures | replaced by the event `time` (17) | **Emitter omission.** The origin value occurs nowhere in either document. The parser fills in the event time. Fixtures whose origin equals an emitted value, normally the event time, cannot be told apart and are not counted |
| `archetype_details/rm_version` (root and archetyped content) | absent, 103 leaves | `1.0.2` → `1.0.4` (103) | **Emitter omission;** the parser supplies `1.0.4` |
| `archetype_details/template_id` | absent, 103 leaves | root equal (46; it comes from the request's `templateId`). Non-root removed (57) | **Emitter omission;** the parser sets `template_id` only on the root |
| `archetype_details/archetype_id` | absent, 103 leaves | equal (99), changed (4) | **Emitter omission, re-derived from the template.** The 4 changed ones are the source's `COMPOSITION` archetype id declared on an entry; the template's id replaces it |
| `composer.external_ref.type` (`PERSON`) | absent, 46 | removed with `external_ref` (46) | **Emitter omission.** FLAT has no `composer|type`-like key |
| `composer.external_ref.id`, `.namespace` | **emitted** (`composer|id`, `composer|id_namespace`) | removed (46) | **Diagnostic drop, caused by the parser.** The parser builds `GENERIC_ID` and requires a scheme, so it refuses these keys with 422 `/composer/external_ref/id/scheme … existence 1..1`. This was observed in `reingest:FLAT:ctx-adapted` for the 9 fixtures with no performer relationship (the other 37 stop earlier, at the 400 below) and in 3 raw re-ingests |
| composer reference scheme | the canonical has none (`HIER_OBJECT_ID`) | — | **Parser requirement, not an omission.** There is nothing to emit; see the 422 above |
| performer `relationship` (value, code, terminology), `PARTY_RELATED` | **emitted** in both (`_participation:n/relationship|…`, 37) | removed; performer `_type` changes from `PARTY_RELATED` (37 in the canonicals) to `PARTY_IDENTIFIED` (37 in the readbacks) | **Parser refusal.** In `reingest:FLAT:ctx-adapted`, 37 of 37 fixtures get 400 `Could not consume Parts [… _participation:0/relationship|terminology …]` for keys the server emitted itself. The diagnostic then drops them. This is not an emitter omission |
| participation `mode` code (`193`) | absent; only the `|mode` text is emitted (37) | equal (37) | **Emitter omission, recovered.** The parser re-derives the code from the text |
| `DV_ORDINAL` symbol terminology | absent (7) | `local` equal (5); `com.cabolabs.openehr.opt` → `local` (2, both `nested.en.v1`) | **Emitter omission.** It is lossless only when the terminology is `local` |
| `DV_MULTIMEDIA` media-type terminology (`IANA_media-types`) | absent (2) | equal (2) | **Emitter omission, recovered** from the RM default |
| locatable `name/value`, `archetype_node_id` | absent (253 and 264) | equal | **Template-implied.** The values are re-derived from the web template |

The readback also gains content with no canonical counterpart, listed in `lossy_readback_added`:

- `other_participations` on entries (37). This comes from the ctx-adapted mapping: SDK `ctx/participation_*` defaults also populate entries.
- `/context` on the 3 context-free `persistent_minimal` fixtures. This is the parser's default EVENT_CONTEXT.

Stack C (12 fixtures) shows the same pattern. One difference: its ordinal terminologies are all `local`, so all 4 are restored.

### Stack C: duplicate-id variant OPTs as the sole template holder

On stack A a variant OPT is only installed over its primary through the admin `PUT`. Stack C is a fresh stack where each of the four variants is the **first and only** OPT POSTed for its id (all 201). Every format-capture fixture of those four ids (15) is then replayed through the stages above. The selection is by template id, not by outcome. `captures/variants/` holds the results, and each fixture's `template_opt` names the OPT that held its id.

- **Web templates:** byte-identical (after normalization) to the stack-A admin-PUT snapshots for all four variants, so installing by `PUT` over a primary and installing by `POST` produce the same web template.
- **Created: 12 of 15.** `minimal/cache_composition_updated.xml` (rejected against the primary on stack A) **is accepted by `minimal/cache_updated.opt`**. The 7 `minimal_action_2` and 4 `minimal_admin.en.v1` fixtures are accepted by the variants as well as by the primaries.
- **Rejected: 3, each against the variant as well as the primary:** `cache/case_composition.xml` and `cache/case_composition_updated.xml` by `cache/case2.opt` (`AdminEntry` / `Evaluation` "not in template"), and `minimal/cache_composition.xml` by `minimal/cache_updated.opt` (`AdminEntry` "not in template"). The two `case` compositions are therefore not accepted under either OPT that declares `Case`.
- **Re-ingest:** same result as stack A. Exact 12 × 400. Ctx-adapted 11 × 400 (`relationship`) and 1 × 422 (composer). Lossy 12 × 204 with 4–7 differences, in the categories above.

## AQL corpus (203 queries)

Stack B holds 10 EHRs, 45 compositions and three versions of one composition (see `aql/seed.json` and `SOURCE.md`).

**Outcomes:** 141 `result` (non-empty), 12 `empty`, 50 `refused` (HTTP 400), 0 server errors.

- The 52 queries tagged `boundary-probe` are deliberate probes of features EHRbase may not support. 50 of them were refused and 2 returned results. All 50 refusals are probes; no ordinary query was refused.
- Queries 173–203 add DV_QUANTITY magnitude aggregates, scalar ordering with `LIMIT`/`OFFSET`, `NOT … MATCHES`, `LIKE … AND NOT LIKE`, typed literals in SELECT and WHERE, EHR_STATUS scalar filters, `VERSION` over EHR_STATUS, and probes of `TOP … FORWARD/BACKWARD`, `ALL_VERSIONS` and `LIKE` on a template id.
- Results without `ORDER BY` are sorted canonically; ordered queries add tie-breaks so that row order is stable.
- The query text is stored with placeholders such as `{{EHR:EHR01}}`, which the generator resolves at run time.
- Each query is POSTed to `/query/aql` with a body of `{"q": …}`. If the corpus entry has `query_parameters`, the body also carries them under the ITS-REST key `query_parameters`, which `OpenehrQueryController` at `v2.39.0` reads. String placeholders in the values are resolved the same way as in `q`. The generator rejects an entry that binds a `$name` that `q` does not use. The result file records `query_parameters` in placeholder form.

### Coverage by feature (result / empty / refused)

| Feature | R | E | X | | Feature | R | E | X |
|---|---|---|---|---|---|---|---|---|
| contains | 15 | 3 | 2 | | count | 30 | | 5 |
| contains-and | 3 | 1 | | | min | 9 | | 1 |
| contains-or | 3 | | | | max | 10 | | 1 |
| contains-not | | | 2 | | avg | 4 | | |
| select-null | 3 | | | | sum | 6 | | |
| select-literal | 6 | | | | distinct | 18 | | 1 |
| object-select | 10 | | 1 | | grouping | 10 | | 1 |
| where-compare | 28 | 3 | 2 | | limit | 17 | 2 | |
| where-and | 12 | | 1 | | offset | 8 | 1 | 1 |
| where-or | 5 | | | | top | | | 4 |
| where-not | 8 | 1 | 2 | | order-by | 69 | | 6 |
| where-exists | | | 3 | | version | 10 | 1 | 10 |
| like | 12 | 1 | 2 | | versioned-object | | | 2 |
| matches | 10 | | 1 | | all-versions | | | 4 |
| temporal-compare | 9 | 1 | 2 | | ehr-metadata | 14 | 1 | |
| function-string | | | 6 | | ehr-status | 13 | 1 | 1 |
| function-temporal | | | 4 | | composition-metadata | 23 | 1 | 2 |
| function-arithmetic | | | 4 | | predicate | 3 | 1 | |
| operator-arithmetic | | | 2 | | parameter | 1 | | 1 |
| | | | | | terminology | | | 1 |

### Supported, with real results

- **CONTAINS.** Nested containment, plus `AND`/`OR` between CONTAINS operands.
- **SELECT.** `NULL`, numeric, string and boolean literals (`1.5E2` returns `150.0`). A date-time literal next to a path is returned verbatim, offset included (`select-typed-literals-with-path`). Whole RM objects. Aliases.
- **WHERE.** `=`, `!=`, `<`, `>` and their combinations with `AND`/`OR`/`NOT`; `LIKE` and `NOT … LIKE` on text values; `MATCHES {…}` value lists, including template ids, and `NOT … MATCHES`. Integer, real and same-offset date-time literals (`where-integer-ordinal-distinct`, `agg-magnitude-real-range`, `where-datetime-same-offset`).
- **Aggregates.** `COUNT` (including `COUNT(DISTINCT …)`), `MIN`, `MAX`, `AVG`, `SUM` and `DISTINCT`, including over DV_QUANTITY `magnitude` with a WHERE range (`agg-magnitude-*`). A non-aggregated column next to an aggregate groups implicitly (`agg-max-start-per-template`).
- **Paging.** `ORDER BY … LIMIT … OFFSET`, including a descending magnitude order paged in two windows (`order-magnitude-desc-limit`, `order-magnitude-desc-offset`).
- **VERSION.** `uid`, `commit_audit/change_type`, `commit_audit/time_committed`, `commit_audit/system_id` and `contribution`. The `LATEST_VERSION` predicate. `VERSION` over EHR_STATUS (`version-ehr-status-audit`, `version-latest-ehr-status-count`). The updated record is visible as its latest version only (`version-updated-record`, `comp-uid-old-version` empty).
- **Metadata.** EHR and EHR_STATUS (`ehr_id`, `time_created`, `subject`, `is_queryable`, `is_modifiable`). Composition metadata (`uid`, `name`, `archetype_details/template_id`, `context/start_time`, `composer`, `language`, `territory`, `category`).
- **Bound `$parameters`.** `where-parameter-bound` binds `$ehr_id` (EHR01) and `$template_id` through `query_parameters` and returns the one matching composition. The response's `meta._executed_aql` shows that EHRbase rewrote both WHERE comparisons into FROM predicates (`EHR e[ehr_id/value='…'] CONTAINS COMPOSITION c[archetype_details/template_id/value='…'] WHERE ()`).

### Refused by EHRbase 2.39.0 (HTTP 400, message in each result file)

| Area | Ids | EHRbase message |
|---|---|---|
| String, temporal and arithmetic functions in SELECT | `fn-abs`, `fn-ceil-floor`, `fn-concat`, `fn-contains`, `fn-current-date`, `fn-current-date-time`, `fn-current-time-timezone`, `fn-length`, `fn-position`, `fn-round`, `fn-substring` | "Not implemented: SelectExpression is not supported in SELECT" |
| Functions in WHERE | `fn-length-where`, `fn-mod-where`; `fn-current-date-time-where` | "Not implemented: Functions are not supported in WHERE"; "Only primitive operands are supported" |
| Arithmetic operators | `op-multiply`, `op-add-where` | parse error at `*` / `+` |
| `NOT CONTAINS`, `AND NOT CONTAINS` | `contains-not-probe`, `contains-and-not-probe` | "Not implemented: NOT CONTAINS" / parse error at `NOT` |
| `EXISTS`, `NOT EXISTS` | `where-exists-probe`, `where-exists-and-probe`, `where-not-exists-probe` | "WHERE: EXISTS operator is not supported" |
| `TOP`, `TOP … FORWARD`, `TOP … BACKWARD` | `top-probe`, `top-backward-probe`, `top-forward-desc-probe`, `top-backward-magnitude-probe` | "Deprecated keyword 'TOP' not implemented. Use 'LIMIT'." |
| `OFFSET` without `LIMIT` | `offset-without-limit-probe` | parse error |
| `VERSIONED_OBJECT` | `contains-versioned-object-probe`, `contains-ehr-versioned-object-probe` | "Type VERSIONED_OBJECT is not supported in FROM" |
| `ALL_VERSIONS`, including over EHR_STATUS and under `COUNT` | `version-all-versions-probe`, `version-all-versions-ehr-probe`, `version-all-versions-ehr-status-probe`, `version-all-versions-count-probe` | "Only VERSION queries without predicate or on LATEST_VERSION" |
| VERSION `lifecycle_state`, `committer`, `preceding_version_uid`, whole `v`, WHERE/ORDER BY on `time_committed` | `version-lifecycle-probe`, `version-committer-probe`, `version-preceding-probe`, `version-object`, `version-where-time`, `version-order-by-probe` | "Not implemented: …VERSION path…" / "selecting the full VERSION object" |
| `ORDER BY` an aggregate, or a path not in SELECT | `agg-order-by-aggregate-probe`, `ehr-order-by-unselected` | parse error / "ORDER BY: Path … is not present in SELECT statement" |
| `MAX`/`MIN` over `c/name/value` | `comp-name-max-probe` | "Aggregate function MAX is not supported for path c/name/value (COUNT only)" |
| Unbound `$parameter`: `q` uses `$name` but the request sends no `query_parameters` | `where-parameter-probe` | "Only primitive operands are supported". This refuses the missing binding, not parameters as such: the bound form (`where-parameter-bound`) succeeds |
| `TERMINOLOGY(…)` in WHERE | `where-terminology-probe` | "Only primitive operands are supported" |
| `MATCHES {/regex/}` | `matches-regex-probe` | parse error |
| `LIKE` / `NOT … LIKE` on `archetype_details/template_id/value` | `like-template-pattern-probe`, `like-not-template-count-probe` | "Conditions on 'archetype_details/template_id/value' only support =,!= and MATCHES" |
| `<>` | `where-angle-not-equal-probe` | parse error (`!=` works) |
| Unquoted temporal literal | `where-temporal-unquoted` | parse error |
| `ELEMENT[at…]` under an unpredicated parent | `contains-element-unarchetyped-probe` | "Parent CONTAINS expression … must have either an archetype predicate or node predicate" |
| `CONTAINS FOLDER` | `contains-folder-probe` | "CONTAINS FOLDER is an experimental feature and currently disabled" |

Function coverage is therefore **refusal-only**. The corpus contains real function queries, but EHRbase 2.39.0 evaluates none of them, so no function result exists to compare against.

### Measured behaviour that differs from the AQL specification

These are captured results, not refusals:

| Id | Observation |
|---|---|
| `select-literals-limit` | `SELECT NULL, 1, 'x', true, 2.5 FROM EHR e LIMIT 1` returns **10** rows (one per EHR); `LIMIT` is ignored for a literal-only SELECT |
| `where-temporal-utc-equivalent` | `start_time = '2021-10-16T13:16:16.166Z'` is **empty**, although a stored value is the same instant (`…10:16:16.166-03:00`). Equality is not instant-based |
| `where-duration-string-compare` | `> 'PT45M'` on DV_DURATION `/value/value` returns only `PT50M`, not the `PT1H` that EHRbase stores for the source `PT60M`. The comparison is of strings (see below) |
| `agg-avg-duration-probe` | `AVG` over durations returns `null`, not an error |
| `agg-min-text-probe` | `MIN` over an archetyped DV_TEXT element returns the lexically smallest string. The same aggregate over the composition's `c/name/value` is refused (`comp-name-max-probe`), so support depends on path kind |
| `like-*` | `LIKE` uses `*` and `?` wildcards (`like-single-char`, `like-multi-wildcard`). `%` is literal (`like-percent-literal` = 0), and matching is case-sensitive (`like-case` = 0) |

## Known Ignixa vs EHRbase result differences

The captures are evidence of what EHRbase 2.39.0 returned. They are not the specification. Where a capture disagrees with the specification, Ignixa follows the specification, and a differential comparison must expect the difference listed here instead of treating the EHRbase capture as the expected result. The primary sources are [AQL Release 1.1.0](https://specifications.openehr.org/releases/QUERY/Release-1.1.0/AQL.html) and [RM Release 1.1.0 data types](https://specifications.openehr.org/releases/RM/Release-1.1.0/data_types.html).

| Id | EHRbase 2.39.0 (captured) | Ignixa (expected) | Basis |
|---|---|---|---|
| `select-literals-limit` | 10 rows, one per EHR, despite `LIMIT 1` | 1 row | [AQL §LIMIT](https://specifications.openehr.org/releases/QUERY/Release-1.1.0/AQL.html#_limit) caps the row count and has no exception for a literal-only SELECT |
| `where-temporal-utc-equivalent` | No rows: `2021-10-16T13:16:16.166Z` does not match `2021-10-16T10:16:16.166-03:00` | The equivalent instants match | [AQL §Literals](https://specifications.openehr.org/releases/QUERY/Release-1.1.0/AQL.html#_literals) infers the temporal type from the path context, so the values compare as quantities rather than strings |
| `select-dv-duration-object` | The source `PT60M` is returned as `PT1H` | Preserves `PT60M` | [RM DV_DURATION](https://specifications.openehr.org/releases/RM/Release-1.1.0/data_types.html#_dv_duration_class) defines a duration string and a magnitude in seconds. Both strings encode 3,600 seconds; this is serialization normalization, not a different duration |
| `where-duration-string-compare` | Two `PT50M` rows | Two `PT50M` rows and two `PT60M` rows | The `/value/value` path ends at the string defined by [RM DV_DURATION](https://specifications.openehr.org/releases/RM/Release-1.1.0/data_types.html#_dv_duration_class). Lexically, `PT60M` is greater than `PT45M` but `PT1H` is not. The different spellings therefore change which rows match without changing either duration |

## E9: oehrpy issue 001 versus these measurements

[oehrpy `docs/ehrbase-issues/001-flat-format-documentation-gap.md`](https://github.com/platzhersh/oehrpy/blob/main/docs/ehrbase-issues/001-flat-format-documentation-gap.md) **reports** EHRbase **2.26.0** FLAT behaviour, observed on the `IDCR - Vital Signs Encounter.v1` template and the `/example` endpoint. The table separates its claims from what 2.39.0 produced here on CNF templates.

| E9 claim (2.26.0) | Measured here (2.39.0, CNF templates) | Status |
|---|---|---|
| Prefix is the web template `tree.id`, not the template id | Same. `tree.id` differs from the template id for, for example, `time_series.en.v1` (`event_series`) and `minimal_action_2` (`minimal`) | **Consistent** |
| No `:0` "for single observations" | More precise rule: `:n` is omitted exactly when the node's `max = 1`. Nodes with `max ≠ 1` keep `:0` even with a single instance | **Refined.** E9's wording describes the template, not a singleton rule |
| No `/any_event:0/` in paths | An `EVENT` limited to `0..1` in the OPT has no web-template node, so no path segment. An unbounded `EVENT` appears as `any_event:n` (`time_series`). The CNF `ehrn_vital_signs.v2` web template, close to E9's vital-signs case, has unbounded `any_event` nodes. Its FLAT form could not be measured because no CNF composition uses it | **Template-specific**, not a general format rule |
| Temperature unit must be `°C`, not `Cel` | Not measurable: no CNF composition carries a temperature quantity. The CNF `ehrn_vital_signs.v2` web template lists the UCUM units `Cel` and `[degF]` | **Unverified**; the template-level evidence points to UCUM `Cel` |
| Context emitted as `<tree>/context/start_time` | 2.39.0 emits `<tree>/start_time` and `<tree>/setting`, with no `context/` segment | **Differs** (version or template; not separable here) |
| FLAT accepted on POST (204 for a hand-built minimal document) | EHRbase's own full FLAT/STRUCTURED readbacks are never accepted back (400/422 above). After the context keys are moved to `ctx/` and the `relationship`/composer-reference keys are dropped, the remainder is accepted (lossy diagnostic). The losses this causes are listed under "Emitter omissions versus parser losses" | **Consistent in kind.** A FLAT subset is accepted; complete server output is not |

## Limitations

- One CDR, one version. Agreement with EHRbase is not conformance, and disagreement is not non-conformance.
- No exact or value-preserving FLAT/STRUCTURED re-ingest succeeded. The only FLAT→canonical readbacks are the LOSSY diagnostic ones under `captures/diagnostics/`, and they must not be used as round-trip expectations.
- The emitter-field measurement compares values, not structure. A value that also occurs elsewhere in the emitter output counts as present, so the absence counts are lower bounds. STRUCTURED omissions are measured from its output only, because no STRUCTURED re-ingest was accepted.
- STRUCTURED adapted inputs are not captured. The claim that the FLAT blockers apply to STRUCTURED rests on the SDK source (`StructuredJson.unmarshal` → `FlatJsonUnmarshaller`) plus the exact-stage refusals.
- Functions, `EXISTS`, `NOT CONTAINS`, `TOP`, `ALL_VERSIONS` and `VERSIONED_OBJECT` are refusal-only.
- `°C` versus `Cel` could not be tested with CNF data.
- Stack A validates fixtures against the primary OPT of a duplicated template id; stack C validates the same fixtures against the variant. Pairing a fixture with "its" OPT is left to the reader.
- Contributions, EHR_STATUS updates, folders, directory and demographic APIs are out of scope.
