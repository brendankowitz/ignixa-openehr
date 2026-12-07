# FHIR Connect feature matrix

This guide lists what the FHIR Connect loader (`Ignixa.OpenEhr.FhirConnect`, contract C-FC@1) accepts in v0.1. It covers loading only; the engine (`$toopenehr`, `$tofhir`) is not covered here.

## Scope and pinned versions

| Item | Value |
| --- | --- |
| Grammar | `FHIRConnect/v1.0.0` only |
| Schemas | FHIRconnect-spec `5046a6dd9ee34f5a1de152301778f302c55e3b7b` (`vendor/fhirconnect-spec/schemas`, draft-07) |
| Mapping library | FHIRconnect-mapping-lib `2ba7cf5dc9c37d135e06571ae0a8e58b702b3471` (`vendor/fhirconnect-mapping-lib`) |
| FHIR version | R4 |

## How loading works

`FhirConnectRepository.Load(sources)` and `FhirConnectRepository.LoadDirectory(path)` return the repository and every issue. One load reads its files sequentially; loads on several threads serialize schema evaluation.

1. **Limits.** A file's size is checked before it is parsed (at most `MaxFileBytes`, 1 MiB). Nesting (`MaxDepth`, 64, capped at 1000) and node count (`MaxNodes`, 100,000) are checked while it is parsed, before its tree is built. `LoadDirectory` checks the size on disk before opening a file, stops reading a file once it passes the limit, and loads at most `MaxFiles` (10,000) `*.yml`/`*.yaml` files. Links (see below) and child directories that cannot be listed are counted separately, also up to `MaxFiles`, so neither takes a file's place. Over a limit, the file (or the whole directory) is rejected with `yaml-limit`.
2. **Links.** The directory given to `LoadDirectory` may itself be a link; it is resolved once. Below it, no link is followed: every symbolic link, junction or other reparse point (file or directory, whatever its name) is reported as a fatal `unsupported-path` issue with its relative path. A file is also rejected if its full path is outside the directory, or if it became a link after listing. This is a configuration-hygiene check, not a security boundary: it does not protect against the folder being changed while it is loaded. The mapping folder must be writable only by the operator.
3. **YAML.** Exactly one document per file; an empty file is rejected. Anchors, aliases, tags other than the core tags (`!!str`, `!!int`, `!!float`, `!!bool`, `!!null`, `!!map`, `!!seq`), duplicate keys and non-string keys are rejected (`yaml-unsupported`).
   - **Typing.** Untagged plain scalars are typed with the YAML 1.2 core schema (YAML 1.1 forms such as `yes` or `1_000` stay strings). Untagged quoted and block scalars stay strings. An explicit core tag wins over quoting, as YAML specifies: `!!int "7"` is the number 7, and `!!str 7` the string `"7"`. A scalar that is not a valid value of its tag is `invalid-value`.
   - **Numbers.** Every number must be exactly representable as `System.Decimal`: at most 28 decimal places, and its digits without the decimal point (the unscaled value) at most 2^96 - 1 = 79,228,162,514,264,337,593,543,950,335, which is also the largest magnitude. `0x` and `0o` integers have the same bound. Any other number, including `.inf` and `.nan`, is a fatal `invalid-value`; nothing is rounded.
4. **Schema.** The document is validated against the pinned model or context schema.
5. **Feature scan.** Every use of a construct rejected in v0.1 is reported with its feature id.
6. **Typed model.** The loader also checks what the schema leaves open: manual items, `with.type`, conditions, directions, extension shape and key allowlists.
7. **Resolution.** Accepted documents are registered by `metadata.name`. Each context is resolved: references, extension merge and slot rules.

Rejection is per file. A file with any fatal issue is not registered. Diagnostics are reported with file, line and column, as follows:

- A YAML problem (syntax, limit, unsupported construct, invalid scalar) stops reading the file; it is reported alone. So does a root that is not a mapping, or a `type` that is missing or not `model`, `extension` or `context` (an unsupported grammar is reported with it).
- Otherwise every schema problem and every rejected-feature use is reported.
- The typed checks run only once the schema passes (and the grammar is supported), so a file with schema errors gets no typed-check issues until those are fixed.

A context that depends on a rejected, missing or duplicated file is rejected too. Unrelated contexts still load. Nothing is skipped silently.

Every issue is `Fatal` (the file or context is rejected) or `Warning` (accepted; something was tolerated).

| Code | Meaning |
| --- | --- |
| `yaml-syntax`, `yaml-limit`, `yaml-unsupported` | The YAML cannot be read safely. |
| `file-unreadable` | A file listed by `LoadDirectory` could not be read (removed, locked or inaccessible), or listing a child directory failed; the rest still loads. If listing fails part-way, the entries listed before the failure are kept and the directory is reported as partly listed. If the directory itself cannot be listed, `LoadDirectory` throws. |
| `unsupported-path` | `LoadDirectory` met a link below the directory, or a path outside it; it is not followed. |
| `schema`, `unknown-key`, `missing-key`, `invalid-value` | The document is malformed. |
| `unsupported-feature` | A construct rejected in v0.1; `FeatureId` names it. |
| `normalized` | Warning: a tolerated irregularity was rewritten (see below). |
| `extension-merge` | A malformed extension; an append/overwrite target that is missing or ambiguous; or a merge that would pass `MaxDepth` levels or `MaxNodes` mappings. |
| `duplicate-name` | Two accepted files share a name. Models and extensions share one namespace, contexts another. Neither file is used. (A name shared with a rejected file is not a duplicate: the accepted file is used.) |
| `unresolved-reference` | A context names a model, extension or context that no file declares, or names one of the wrong kind (an extension under `archetypes`, a model under `extensions`). |
| `context-rule` | A context breaks a context or sub-context rule. |
| `dependency-rejected` | A context depends on a rejected or duplicated file, or on a failed sub-context. |
| `ambiguous-template` | Returned by `TryGetRootContextByTemplateId` when several root contexts map one template. |

Tolerance: a `mappings:` key with no items reads as YAML null, which the schema rejects. mapping-lib writes it in models with nothing mapped yet (`lebensphase.v0`, `study_details.v1`). The loader reads it as an empty list and reports a `normalized` warning at the key.

## Constructs

| Construct | Feature id | v0.1 status | Notes |
| --- | --- | --- | --- |
| `type: model` | | Supported | |
| `type: extension` | | Supported | Needs `spec.extends`. Cannot carry a `preprocessor`, `spec.unidirectional`, `spec.openEhrConfig` or `spec.fhirConfig`. Every top-level mapping declares `extension`. |
| `type: context` | | Supported | |
| `grammar: FHIRConnect/v1.0.0` | | Supported | |
| Any other grammar (for example `v0.0.1`) | `grammar` | Rejected at load | |
| `metadata.name`, `metadata.version` | | Supported | The name is how other files refer to this one. |
| `spec.system: FHIR`, `spec.version: R4` | | Supported | |
| `spec.extends` | | Supported | Extensions only: the model it extends. In a model or context it is rejected (`invalid-value`). |
| `spec.unidirectional` | | Supported | Models only: `fhir->openehr` or `openehr->fhir`, any case, for the whole file. |
| `spec.unidirectional` on a context | | Rejected at load (`invalid-value`) | A context has no mappings of its own, so the key would have no effect. Put `unidirectional` on the model or its mappings. |
| `spec.unidirectional` on an extension | | Rejected at load (`invalid-value`) | Not supported on extensions in v0.1: the merge applies an extension's mappings, not its header. Put `unidirectional` on the mappings. |
| `spec.openEhrConfig.archetype`, `.revision` | | Supported | On a model. The revision is recorded, not checked. |
| `spec.fhirConfig.structureDefinition` | | Supported | On a model. |
| `spec.openEhrConfig` or `spec.fhirConfig` on an extension | | Rejected at load (`invalid-value`) | Not supported on extensions in v0.1: the spec defines no meaning for them, and the extended model's spec applies. |
| `spec.openEhrConfig` or `spec.fhirConfig` on a context | | Rejected at load (`invalid-value`) | Not supported on contexts: a context binds its template and profile through `context`; archetypes and structure definitions belong on the models it lists. |
| `spec.conceptmap` | `conceptmap` | Rejected at load | |
| `context.profile` (`url`, `version`), `context.template` (`id`, `sem_ver`) | | Supported | Root contexts are found by `template.id`. |
| `context.archetypes`, `context.extensions`, `context.start` | | Supported | `start` must be in `archetypes`. Each extension must extend a listed model. No entry may repeat. |
| `context.contexts`, `context.scope` (`root`, `sub`) | | Supported | See sub-context rules below. |
| `context.operational` | `operational` | Rejected at load | |
| `type: model` without `spec.openEhrConfig` (an operational model, such as Provenance) | `operational` | Rejected at load | The spec marks an operational model by the missing archetype. Reported at `spec`. |
| Mapping `name` | | Supported | Names may contain dots. |
| Mapping `type` and `with.type` | | Supported | `NONE`, `QUANTITY`, `DATETIME`, `CODEABLECONCEPT`, `CODING`, `STRING`, `ID`, `IDENTIFIER`, `PROPORTION`. The mapping `type` must be upper case (schema); `with.type` is read in any case. When both are given they must agree. |
| Type `DOSAGE` | `type-dosage` | Rejected at load | No data-type IG equivalent. |
| `with.fhir`, `with.openehr`, `with.value` | | Supported | |
| `unidirectional` on a mapping or manual item | | Supported | |
| `manual` items | | Supported | `name`, `fhir`/`openehr` path-value entries, `fhirCondition`, `openehrCondition`, `value`, `unidirectional`. |
| `fhirCondition`, `openehrCondition` | | Supported | `targetRoot`, `targetAttribute` or `targetAttributes` (not both), `criteria` or `criterias` (not both), `identifying`. |
| Operator `one of` | | Supported | Needs at least one criterion (`criterias: []` is rejected). |
| Operator `not of` | | Supported | Needs at least one criterion. |
| Operator `empty` | | Supported | Takes no criteria; given criteria are ignored with a warning. |
| Operator `not empty` | | Supported | Takes no criteria; given criteria are ignored with a warning. |
| Operator `type` | | Supported | Needs at least one criterion; criteria are type names. |
| `followedBy` | | Supported | |
| `reference` (`resourceType`, `mappings`) | | Supported | Both forms are typed: an inline Bundle entry resource and a FHIR `Reference`. Slots inside `reference.mappings` are resolved. The engine resolves references inside the input Bundle only; it never fetches over the network. |
| `slotArchetype` | | Supported | Must name a model listed in the context's `archetypes`. |
| `slotContext` | | Supported | Must name a context listed in the context's `contexts`. Exclusive with `slotArchetype`. |
| `extension: add` | | Supported | In an extension file: appended to the end of the top-level mappings. |
| `extension: append` with `appendTo` | | Supported | The extension mapping's `followedBy.mappings` (non-empty) are appended to the target's `followedBy`. Only `name`, `extension`, `appendTo` and `followedBy` are allowed. |
| `extension: overwrite` | | Supported | The target, named by the mapping's `name`, is replaced in place. The replacement keeps the target's name. |
| `append` or `overwrite` outside a top-level mapping of an extension file | | Rejected at load (`invalid-value`) | Methods act on top-level extension mappings only. |
| `appendTo` outside a top-level mapping of an extension file | | Rejected at load (`invalid-value`) | No append can run there. In an extension, `appendTo` also needs `extension: append` (`extension-merge`). |
| Legacy `extension: add` marker outside a top-level extension mapping | | Tolerated | mapping-lib files carry it. On a top-level model mapping it is kept and has no effect. On a nested mapping, in any file, it is dropped with a warning. |
| `preprocessor.fhirCondition`, `preprocessor.openehrCondition` | | Supported | |
| `preprocessor.hierarchy` (`with`, `split.fhir`/`split.openehr` with `create`, `path`, `unique`) | | Supported | |
| `link` (mapping or manual item) | `link` | Rejected at load | |
| `mappingCode` | `mappingCode` | Rejected at load | |
| `conceptmap` (mapping) | `conceptmap` | Rejected at load | |
| `$context` variable in a path or expression | `operational` | Rejected at load | Any value starting with `$context` in `with`, a condition, a manual item or entry, or a hierarchy path. Other fields (such as `metadata.name`) are not expressions. |
| Any other key | | Rejected at load (`unknown-key`) | Unknown keys are errors, not features. |

### Extension merge

A context applies its extensions, in the order it lists them, to the model each one extends. Within an extension, mappings apply in file order. Each change sees the result of the earlier ones. The merge is local to the context: two contexts can extend one model differently. The model file is never changed, and a model with no extension in the context is shared as-is. Each merged mapping keeps the location of the file that contributed it.

The merged tree stays within the limits its files were read under: at most `MaxDepth` levels of mappings (a top-level mapping is level 1) and at most `MaxNodes` mappings per model. A change that would pass either limit is fatal (`extension-merge`) at that extension mapping, and nothing more is merged into the model.

An `appendTo` or `overwrite` name selects its target in two steps:

1. **Exact name.** The name is matched against mapping names. Names may contain dots, so `eventParent.code` first matches a mapping named exactly that. If exactly one top-level mapping has the name, it is the target. Otherwise the name must match exactly one mapping anywhere in the tree. This top-level preference (a coordinator ruling) amends the original rule that a bare name must match exactly one mapping anywhere in the tree.
2. **Dotted path.** If nothing matched and the name has a dot, it is read as a path of names. The path starts at a top-level mapping and descends through `followedBy` and `reference.mappings`. Each step matches a whole mapping name, so `a.b.c` also works when a name contains a dot.

The name must select exactly one mapping. A missing or ambiguous target is fatal (`extension-merge`), and the message lists the dotted paths of all candidates.

A target selector (an `appendTo`, or the name of an `overwrite` mapping) is capped, so its lookup is bounded: at most 1024 characters and at most `MaxDepth` dot-separated segments. A longer selector is a fatal `invalid-value` at its key when the extension file is read; it is never looked up. Names of other mappings are not capped.

Examples:

- KDS overwrites `status`, which exists only under `eventParent`: the unique nested match is the target.
- The EEHRxF lab extension overwrites `eventTime`, which exists at the top level and under `eventParent`: the top-level mapping is the target. Write `eventParent.eventTime` for the nested one.
- A name used by two top-level mappings is ambiguous.

### Sub-contexts

| Rule | Issue |
| --- | --- |
| `slotContext` not listed under `contexts` | `context-rule` |
| `slotContext` whose `with.openehr` starts with `$reference` | `context-rule` |
| A cycle of `contexts` references | `context-rule` on every context on the cycle |
| A `scope: sub` context listed under no context's `contexts` | `context-rule` |
| A `scope: sub` context's start model is a COMPOSITION model, or reaches one through `slotArchetype` (in any `followedBy` or `reference` mapping) or through `slotContext` into a context it lists (whose models are walked the same way, with that context's extensions) | `context-rule`, naming the path of slots; each model is walked once per context, so cycles end. When the walk enters a root context, a mapping in that context's start model that slots a COMPOSITION model is its composition slot, which is skipped nested (sub-contexts.adoc): it and everything below it are not walked. A COMPOSITION reached any other way is still rejected. |
| A listed sub-context that fails | `dependency-rejected` |

A `scope: sub` context is never found by template id. A root context may also be listed under `contexts`.

## Checks left to the engine

Some rules need the operational template (OPT) or the input data, so loading does not check them:

- the sub-context `template.id` is the template embedded at the slot node of the parent template;
- the sub-context `start` archetype matches the archetype in the slot's `openehr` path;
- openEHR paths exist in the template, and FHIR paths exist in the resource;
- a `reference` target is missing, ambiguous or of the wrong type in the input Bundle.

## v0.1 vertical slices

| Slice | Load set | Notes |
| --- | --- | --- |
| Blood pressure | `vendor/openfhir-fixtures/ported/blood_pressure` | openFHIR fixture ported to `FHIRConnect/v1.0.0`. The `feederAudit` mappings (`mappingCode`) are removed from both models. Template `Blood Pressure`; start `openEHR-EHR-COMPOSITION.blood_pressure.v0`, which reaches `OBSERVATION.blood_pressure.v2` through a `reference` slot. |
| Lab result | `vendor/fhirconnect-mapping-lib/ported/kds-laborbericht` | KDS Laborbericht, template `KDS_Laborbericht`. The port removes only the mappings that use `link`. |

Why KDS Laborbericht and not "laboratory_test_result.v1 to Observation":

- mapping-lib maps `OBSERVATION.laboratory_test_result.v1` to `DiagnosticReport`. The analyte cluster `CLUSTER.laboratory_test_analyte.v1` maps to `Observation`, reached from `DiagnosticReport.result` through `reference` and `slotArchetype`. One cluster per result gives repetition and slots.
- The only lab OPT and fixtures under an allowed licence are openFHIR's `kds/laborbericht`.
- The unmodified KDS project does not load: its lab models use `link`, so the context is rejected with `dependency-rejected`.

## Expected rejections in the vendored mapping-lib model/ corpus

Every other file under `vendor/fhirconnect-mapping-lib/model/` loads with no fatal issue. Each file below is rejected only for the listed features. A test checks this table against the loader.

| File | Feature ids |
| --- | --- |
| `model/action/org.openehr/medication.v1.yml` | `link` |
| `model/admin_entry/org.highmed/person_data.v0.yml` | `link` |
| `model/cluster/org.openehr/dosage.v2.BackboneElement.yml` | `mappingCode` |
| `model/cluster/org.openehr/dosage.v2.yml` | `mappingCode` |
| `model/cluster/org.openehr/laboratory_test_analyte.v1.yml` | `link` |
| `model/cluster/org.openehr/specimen.v1.yml` | `link` |
| `model/cluster/org.openehr/timing_daily.v1.yml` | `mappingCode` |
| `model/cluster/org.openehr/timing_non_daily.yml` | `mappingCode` |
| `model/evaluation/org.openehr/vital_status.v1.yml` | `link` |
| `model/observation/org.openehr/laboratory_test_result.v1.yml` | `link` |
| `model/observation/org.openehr/medication_statement.v0.yml` | `link` |
