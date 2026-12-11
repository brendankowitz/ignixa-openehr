# FHIR Connect feature matrix

This guide lists what the FHIR Connect loader (`Ignixa.OpenEhr.FhirConnect`, contract C-FC@1) accepts in v0.1, and what the openEHR → FHIR engine (`FhirConnectEngine.ToFhir`, used by `$tofhir`) does with it: see [openEHR → FHIR engine (v0.1)](#openehr--fhir-engine-v01). The FHIR → openEHR direction (`$toopenehr`) is not covered here.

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
| `with.value` together with `reference`, `slotArchetype`, `slotContext` or `manual` | `with-value-combination` | Rejected at load | Those write the mapping's target themselves, so the constant would be discarded. Reported once, at `with/value`, naming each key. No vendored mapping-lib, BP or KDS file uses the combination. |
| `unidirectional` on a mapping or manual item | | Supported | |
| `manual` items | | Supported | `name`, `fhir`/`openehr` path-value entries, `fhirCondition`, `openehrCondition`, `value`, `unidirectional`. |
| `fhirCondition`, `openehrCondition` | | Supported | `targetRoot`, `targetAttribute` or `targetAttributes` (not both), `criteria` or `criterias` (not both), `identifying`. |
| Operator `one of` | | Supported | Needs at least one criterion (`criterias: []` is rejected). |
| Operator `not of` | | Supported | Needs at least one criterion. |
| Operator `empty` | | Supported | Takes no criteria; given criteria are ignored with a warning. |
| Operator `not empty` | | Supported | Takes no criteria; given criteria are ignored with a warning. |
| Operator `type` | | Supported | Needs at least one criterion; criteria are type names. |
| `followedBy` | | Supported | |
| `reference` (`resourceType`, `mappings`) | | Supported | Both forms are typed: an inline Bundle entry resource and a FHIR `Reference`. Slots inside `reference.mappings` are resolved. In a forward mapping, `resourceType` must be a concrete R4 resource type spelled exactly (`Observation`): a datatype, abstract, unknown or differently cased name (`Quantity`, `DomainResource`, `observation`) is a fatal `invalid-value` load error at `reference/resourceType`, for a Bundle start's entries and for contained resources alike. Reverse-only mappings are exempt. The engine resolves references inside the input Bundle only; it never fetches over the network. |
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
| `preprocessor.hierarchy.with.fhir` other than `$resource` (or omitted) in a forward model | | Rejected at load (`fhir-path`) | The engine splits resources only at the resource root, so any other spelling or a path below the root (`$resource.dosage`, `$fhirRoot`, `$RESOURCE`) would be reported and not applied on every run. Reported at `with/fhir`. Reverse-only (`fhir->openehr`) models are exempt. The mapping-lib medication models that use `$resource.dosage` are already rejected for `link`; the BP and KDS hierarchies use `$resource`. |
| `preprocessor.hierarchy.with.value` in a forward model | `with-value-combination` | Rejected at load | The engine never writes a hierarchy constant. Reported at `with/value`. Reverse-only models are exempt. No vendored mapping-lib, BP or KDS file uses it. |
| `preprocessor.hierarchy.split.fhir.path` in a forward model | | Rejected at load (`fhir-path`) | The engine creates one resource per occurrence at the resource root and does not apply a split that names a FHIR path, so two matching events would give one resource. Reported at `split/fhir/path`, in a start or a slotted model. Reverse-only models are exempt. No vendored forward hierarchy has one. |
| A forward `preprocessor.hierarchy.split.fhir` without `create: resource` (any letter case), or an `openehr->fhir` hierarchy without `split.fhir` | | Rejected at load (`invalid-value` at `split/fhir/create`; `missing-key` at `split/fhir`, or at `split` or `hierarchy` when `split.fhir` is absent) | The engine splits only with `create: resource`; any other split (`create: event`, `split.fhir: {}`) is reported and not applied, so two matching events would give one resource. A bidirectional model with only `split.openehr` declares no forward split and loads; reverse-only models are exempt. Every vendored forward hierarchy declares `create: resource`. |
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
- the sub-context `start` archetype matches the archetype in the slot's `openehr` path (the openEHR → FHIR engine checks this on the data: a slot node of another archetype skips the slotted model with a `mapping-skipped` warning);
- openEHR paths exist in the template, and FHIR paths exist in the resource (the openEHR → FHIR engine reports an RM attribute no node it reaches has as `unresolved-path`, and the FHIR target writer reports unknown FHIR elements);
- a `reference` target is missing, ambiguous or of the wrong type in the input Bundle.

## v0.1 vertical slices

| Slice | Load set | Notes |
| --- | --- | --- |
| Blood pressure | `vendor/openfhir-fixtures/ported/blood_pressure` | openFHIR fixture ported to `FHIRConnect/v1.0.0`. The `feederAudit` mappings (`mappingCode`) are removed from both models. Template `Blood Pressure`; start `openEHR-EHR-COMPOSITION.blood_pressure.v0`, which reaches `OBSERVATION.blood_pressure.v2` through a `reference` slot. |
| Lab result | `vendor/fhirconnect-mapping-lib/ported/kds-laborbericht` | KDS Laborbericht, template `KDS_Laborbericht`. The port removes only the mappings that use `link`. |
| Lab result (engine acceptance) | `vendor/openfhir-fixtures/ported/kds-laborbericht` | openFHIR's own copy of the KDS Laborbericht mappings at the pinned commit, with only the `link` items removed, so mappings, compositions and goldens come from one source. The openEHR → FHIR parity test runs on it. |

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

## openEHR → FHIR engine (v0.1)

`FhirConnectEngine(FhirConnectRepository repository, IDataTypeConverter? converter = null).ToFhir(Composition composition, string templateId, ToFhirContext context)` returns `FhirConnectResult<JsonObject>`: a FHIR R4 collection Bundle (JSON), its fidelity and every issue. The converter defaults to the C-DT@1 `DataTypeConverter`. The engine keeps no state between calls.

### Result

**Decision R5 (2026-12-09): a failed value does not fail the Bundle.** If C-DT returns `Unmapped` with a per-value `Fatal` issue, or the writer refuses a converted value or primitive constant (`SetValue` or `SetPrimitive` returns false), that value is omitted. The engine reports a positioned warning without the clinical value, sets result fidelity to `Unmapped`, and continues. It returns the Bundle with the successful writes, even if it is empty. The converter's `Fatal` severity is preserved on the nested `DataTypeIssue`; it is not an engine-level fatal.

**Write depth.** `FhirJson.ToJson` opens at most 64 nested JSON objects and arrays. The writer counts containers as they appear in the published Bundle: a top-level resource starts inside 3 (Bundle object, `entry` array, entry object), a contained one inside 5. The resolver charges the parent object and any repeating element's array before selecting or creating an occurrence. Each `where()` branch starts with the budget left at its selected occurrence and must fit before its literal is evaluated. Resolving a path at once or step by step therefore gives the same decision. A value's objects and arrays are charged before import; a Reference link charges its Reference object before staging the link.

A write past the budget produces a positioned, value-free `fhir-depth-limit` warning and `Unmapped` fidelity, even if resolution stopped before the value was written. Other entries are still published; at a security label the owner is withheld as for any failed label write. The KDS and blood pressure mappings stay far below the budget. Every written string-valued primitive, including primitive metadata and `where()` literals, must also be well-formed UTF-16: a lone surrogate is refused as an invalid value, since it would serialize as U+FFFD and so stand for a different value.

- **Value** is null only for an engine-level `Fatal` issue: conversion options request a version other than R4 (`unsupported-fhir-version`, before any mapping or id-provider call), the template id has no root context (`template-not-found`) or several (`ambiguous-template`), the start model has no `fhirConfig.structureDefinition`, or a resource type is not an R4 resource.
- **Fidelity** is the worst contribution. A failed value or an engine-level fatal makes the result `Unmapped`. Other warnings, such as a skipped mapping or a conversion that writes a value but drops its terminology, contribute `Lossy`. With no issues the result is `Lossless`.
- **Issues** of the engine and of the writers carry the mapping name, file, line and column of the mapping, the openEHR path (the absolute archetype path of the occurrence, or the mapping's `with.openehr` when nothing was selected) and the FHIR path. Writer issues added while a mapping runs are stamped with it, and the issues raised when a resource or the Bundle is built (an unreferenced contained resource, a duplicate fullUrl, an invalid id) keep the mapping name and openEHR path of the write or entry they concern (a top-level resource: the start model's name and the occurrence key). A `data-type` issue holds the converter's `ConversionIssue` in `DataTypeIssue` with its path, severity and ledger row; its fatal severity is kept there and does not make the result fatal. Messages hold paths and categories, never clinical values: the converter's own message, which can quote the source value (a malformed date-time, a URI), is replaced by a fixed category ("The value was not converted ..." or "Information at this field was not carried ..."). `template-not-found` has no file: its `File` is empty and its line and column are 0.
- **Cancellation**: `ToFhirContext.CancellationToken` is checked before each top-level resource; cancelling throws `OperationCanceledException`.

Value-free does not mean the diagnostic path strips mapping text. Mapping-authored literals, such as a `where()` discriminator or a constant embedded in a manual entry's path, may appear in `FhirPath` because they come from the mapping, not the patient. Converted clinical values never appear in diagnostics.

New issue codes: `unsupported-fhir-version` and `template-not-found` (fatal), `unresolved-path`, `unsupported-construct`, `data-type`, `ambiguous-type`, `null-flavour`, `mapping-skipped`.

A `fhir->openehr` mapping, manual item or slotted model is skipped silently in this direction. A `fhir->openehr` **start model** is different: no resources can be produced, so the engine returns an empty collection Bundle with an `unsupported-construct` warning.

An absent optional element is not an issue. An openEHR path (of a mapping or a condition) that does not parse is `unresolved-path`, and so is one naming an RM attribute that no RM type the path can reach has: checked on the data where it exists and, from where the data ends, statically against the RM type registry (each attribute's declared type and the types conforming to it; an ELEMENT also through its value), so a misspelt attribute (`valu`, `defining_code/code`) is reported even when the composition has no data there. A `..` step returns to the types of the level above (one the static check went through, or the RM parent of the last occurrence found); where no parent is known (above the root) the rest of the path cannot be validated, which is also `unresolved-path`, and a condition with such a path does not hold. At-codes cannot be checked without the template and are not.

### Start, packaging and ids

- The template id selects the root context (`TryGetRootContextByTemplateId`). The walk starts at the context's `start` model.
- `$archetype` of the start model is the composition when its archetype is the composition's; otherwise each content item (through sections, in document order) whose `archetype_node_id` is the model's `openEhrConfig.archetype`. Each such item is mapped on its own. Start discovery uses the load's `MaxDepth` before mapping begins: direct content is depth 1, each `section.items` descent adds one. A match at the limit is included; deeper contents are skipped with one `mapping-skipped` warning at the first truncated section. In-budget siblings are still mapped.
- The resource type is the last segment of the start model's `fhirConfig.structureDefinition`. With `preprocessor.hierarchy` (`with.fhir: $resource`, `split.fhir.create: resource`), each occurrence its `with.openehr` selects below `$archetype` becomes one top-level resource (KDS: one DiagnosticReport per event); without one, or when it selects nothing, the archetype gives one resource.
- A start model whose structure definition is `Bundle` (blood pressure) writes no resource of its own: `$resource` is the result Bundle, and its `reference` mappings at `Bundle.entry.resource` add the entries (one per openEHR match). Any other write into the Bundle is `unsupported-construct`, except a metadata write on the Bundle or an `entry.resource` placeholder, which is rejected at load (see Canonical metadata writes).
- Every top-level resource is an entry of the collection Bundle, in creation order. Referenced resources below it are `contained` (see below).
- Ids: the engine never invents ids. `ToFhirContext.ResourceIdProvider` receives one `ResourceIdRequest` per top-level resource. For a revision-stable exported FHIR logical id, hash **VersionedObjectUid + MappingName + OccurrenceKey** (ADR 2612 decision 10):
  - `VersionedObjectUid` is `ObjectVersionId.ObjectIdPart`, the part that stays the same across revisions. `CompositionUid` remains available as the full source `uid`; do not hash it. For example, `1.2.840::example.org::1` and `1.2.840::example.org::2` both contribute `1.2.840`. If the UID is missing or does not parse as an `OBJECT_VERSION_ID`, `VersionedObjectUid` is null; a provider requiring that identity can return null rather than invent one.
  - `MappingName` is `context/effective-model/dotted-mapping-path`. The path is empty for a resource created by the start model itself. A reference entry includes its mapping ancestry, for example `T/COMPOSITION.p/group.followedBy.entry` or `T/COMPOSITION.p/group.reference.entry`. A slot starts a new path in its effective model and context. Each name is URI-escaped; a literal dot in a mapping name is `%2E`. Identically named siblings after the first have a one-based suffix (`entry[2]`).
  - `OccurrenceKey` is the indexed absolute source path followed by `#` and a one-based invocation ordinal for that **qualified mapping and source path**. The first call is `#1`, even when it is the only one. Counters start fresh for each conversion. Issue diagnostics still use the original mapping name and source path without an ordinal.

  `ResourceIdentity(LogicalId, FullUrl)` sets the resource `id` (it wins over an id a mapping writes) and the entry `fullUrl`; when `FullUrl` is null and the id is a UUID the entry gets `urn:uuid:{id}`, otherwise no fullUrl. An absent provider or a null result explicitly means no top-level id and no fullUrl. In both resource-start and Bundle-start mappings the engine omits a mapped root `id` and its `_id` metadata before Bundle identity indexing and reference collection, reporting the omission at the write. Contained numbering is unchanged. For standalone `FhirBundleBuilder` callers, omitting an override preserves the supplied or written id. An invalid non-null override instead produces an `invalid-value` warning and removes both `id` and `_id` before reference checking. Neither the rejected override nor the old id becomes an entry identity; an independently valid non-REST fullUrl is unaffected.

  For a `file:` fullUrl, the builder uses the [RFC 8089 §2 file-URI grammar](https://www.rfc-editor.org/rfc/rfc8089#section-2): an optional host and a required absolute path, with **no query or fragment**. A raw `?` or `#` causes the fullUrl to be omitted with an `invalid-value` warning; the Bundle entry stays. `%3F` and `%23` in the path are accepted and preserved as written, and so are `%5C` and `%2F`: an encoded backslash or slash is path data, never a separator. A literal backslash is not URI text and causes the fullUrl to be omitted. This restriction does not apply to HTTP(S) queries or fragments.

  In any fullUrl with an authority, a bracketed host must be a plain IPv6 address, for example `https://[2001:db8::1]/fhir/Patient/p`. A prefix length (`[::1/64]`), a zone id (`[fe80::1%25eth0]`) or an IPvFuture literal causes the fullUrl to be omitted with an `invalid-value` warning, because the parsed host would not be the authority the published spelling names.

### Variables

| Variable | Meaning |
| --- | --- |
| `$composition` | The composition root. |
| `$archetype` | The root node of the current model's archetype: the start content item, or the slot node inside a slot. |
| `$openehrRoot`, `$openEHRRoot` (any case) | The preceding openEHR occurrence: the parent mapping's match, or `$archetype` at a model's top level. Inside a manual item (its entries and its `openehrCondition`) it is the mapping's own match. |
| relative path, or a path with a leading `/` | Relative to `$openehrRoot`. A leading `/` (as in `/data[at0003]/items`) does not mean the composition root: FHIR Connect paths are relative to the occurrence they run at, and `$composition` names the root. |
| absent `with.openehr` | The preceding occurrence (the mapping runs once per parent occurrence). |
| `$reference` | A reference hop: selects the preceding occurrence. |
| `$resource` | The root of the resource being written: the top-level resource, also inside `reference.mappings`, as in openFHIR (core ToFhirMappingEngine.java:484-490 at 554a83b5: the children of a mapping get its new root as `generatingFhirRoot` and keep the parent's `generatingFhirResource`). Inside a model entered through a slot it is the slot mapping's target (core ToFhirInstantiator.java:64-69 with HelpersCreator.java:192: a mapping created for a slotted model resolves a resource-rooted path from its generating root), so a slot entered from `reference.mappings` with `$fhirRoot` writes `$resource` into the referenced resource (KDS analytes and specimens, blood pressure entries). Not replicated: openFHIR's slot flag also stays set for the nested `followedBy` children of a slotted model's mappings (reset only below the slot mapping itself, ToFhirMappingEngine.java:485-487), so there `$resource` is the parent mapping's target; here it stays the slot target. A Bundle start model's `$resource` is the Bundle. |
| `$fhirRoot`, relative FHIR path | The preceding FHIR occurrence: the parent mapping's target, a slot mapping's target at the top of the slotted model, or the new resource's root inside `reference.mappings`. Inside a manual item it is the mapping's own target. |

openEHR paths are archetype paths (`ArchetypePath`, read with `PathReader`). A step naming an attribute that an ELEMENT does not have but its value has reads the value (`items[at0005]/defining_code/code_string`), as conditions spell value attributes. That implicit `value` is a parent level even when validating a path through absent data: `defining_code/..` returns to the coded text; `defining_code/../..` returns to the ELEMENT.

**Forward FHIR target allowlist.** The loader and writer share a parser. A forward target must parse in full; invalid syntax is a fatal, positioned `fhir-path` load error at the offending field. This covers mapping and manual targets and hierarchy destinations, including their effective bindings through children, extensions and slots. A syntactically valid element or type can still be refused by the R4 schema at write time.

- **Anchors and steps:** `$resource` and `$fhirRoot` are ASCII case-insensitive. A relative path uses the current `$fhirRoot`; an omitted target binds the current occurrence. An anchor may stand alone. Otherwise steps are dot-separated, unquoted ASCII identifiers matching `[A-Za-z][A-Za-z0-9_]*`. An explicitly empty path, an empty step, an indexer or a quoted step such as `$resource.'meta'` is not valid.
- **Functions:** Only `as(T)`, `ofType(T)` and `where(path = literal)` are allowed, with those exact function names. A cast accepts an ASCII type identifier, optionally prefixed by `FHIR.`; at most one cast applies to an occurrence. `where` follows an element, and its left side is a dotted path of plain identifiers. Its right side is either a single-quoted string (Unicode and supported escapes allowed) or a number matching `-?[0-9]+(\.[0-9]+)?`. A literal is never an element step. For example, `code.coding.where(display='meta').code` is syntactically valid; `code.'meta'.code` is not.
- **Root casts:** Where the loader knows that a root is a resource, a cast at that root must name a concrete R4 resource type (`$resource.as(Observation)`, `$fhirRoot.ofType(FHIR.Patient)`), matched as the writer matches casts: in any letter case and with an optional trailing `Type`, so `as(observation)` and `as(ObservationType)` load and run. The known resource roots are `$resource` of a root context's start model whose `fhirConfig.structureDefinition` names an R4 resource (for a Bundle start: the result Bundle and its `entry.resource`), `$fhirRoot` of `reference.mappings`, and a slotted model bound at one of those. A datatype or abstract cast there (`$resource.as(Quantity)`, `$resource.ofType(Meta).security`, `$resource.as(DomainResource)`) addresses nothing the writer can write, so it is a fatal, positioned `fhir-path` load error at the target's field. A file read on its own and a sub-context start have no known root type; their root casts are checked when a context binds them. Datatype casts below a root (`value.as(Quantity)`, `parent.as(Reference)`) are unaffected.
- **Scope:** Reverse-only (`fhir->openehr`) models, mapping subtrees and manual items read FHIR and are exempt. No forward syntax exceptions are required by the vendored corpus or load sets. In particular, the vendored `resolve()` calls are reverse-only.

### Mappings

- **Order.** Mappings run in model order (extension mappings where the merge put them); openEHR matches in document order.
- **followedBy.** For each match of the parent's openEHR path, the parent's FHIR target is resolved and the children run with `$openehrRoot` and `$fhirRoot` bound to that match and target.
- **Occurrences.** Every repeating element step of a FHIR path gets a new occurrence per openEHR match (each analyte its own `result`, each event its own `component`); singleton steps are shared, so sibling mappings write into one element (`identifier.type` and `identifier.value`). This is openFHIR's behaviour (new list entries, reused single values).
- **Binding.** A hierarchy split, `followedBy` parent, slot or condition match binds one current occurrence per repeating RM attribute of a given parent, including non-Locatable repetitions such as `DV_TEXT.mappings`. A nested match replaces the current occurrence for its reads; returning restores the caller's bindings. Unqualified descent (`events/...`), or descent naming the current node id, reads only that occurrence, even from `$composition`. A different explicit node id selects the named sibling normally. `..` follows the selected node's actual parent without filtering it again. The blood pressure slot therefore reaches only the event its Bundle entry was created for: three Observations, not nine.
- **Values.** A mapping without `manual`, `reference` or slot, and with a type other than `NONE`, converts the value of each match: an ELEMENT's value, a data value or CODE_PHRASE itself, an integer attribute, or (only for a mapping without `followedBy`) a POINT_EVENT's `time`. With `followedBy`, an event or any other structure (ITEM_TREE, CLUSTER, ...) is not a value; a leaf mapping on structure is `unsupported-construct` ("not a data value"), for example the PARTY_IDENTIFIED of `health_care_facility` or `composer`. An ELEMENT with a value and `followedBy` still converts its value, as openFHIR does.
- **type NONE.** No conversion; the children run.
- **unidirectional.** Reverse-only mappings, manual items and slotted models are silent skips. A reverse-only start model skips the entire conversion and emits a warning (see Result).
- **manual.** The `fhir` entries are written as constants (converted to the target primitive), when the item's `openehrCondition` holds at the match. The entries of one item share the occurrences they create (`coding.system` and `coding.code` land in one Coding); each item and each match gets its own. A manual replaces value conversion for its mapping. Entries with no `fhir` side (openEHR constants) do nothing here.
- **with.value.** A constant written as the target primitive, following openFHIR's ToFhirMappingEngine (at 554a83b5):
  1. For an event path whose FHIR target does not contain `effective`, each matching event gets the constant and its `followedBy` mappings. Zero matching events means zero writes. openFHIR identifies events from the web template (lines 343–376, 382–397); without an OPT the engine walks the RM attribute declarations and checks whether a terminal type conforms to `EVENT`.
  2. With no `with.openehr`, the target is instantiated once at the preceding occurrence, the constant is written and the `followedBy` run (lines 365–387).
  3. Otherwise the hardcoded branch writes once at the first match whose `openehrCondition` holds, without running ordinary `followedBy` mappings (lines 243–246, 412–415). Security-path children still run so an applicable label is not skipped. If the explicit path finds no data, an ordinary leaf can still write once at the preceding occurrence; a protected write or a mapping with `followedBy` writes nothing. A protected constant (one evaluated while a security label is pending) skipped this way is reported as a positioned, value-free `mapping-skipped` warning; absent data requires no label, so it does not withhold the owner.

  An invalid path is reported and writes nothing. Combining `with.value` with a `reference`, slot or `manual` is rejected at load (`with-value-combination`).
- **slotArchetype / slotContext.** The slotted model (or the sub-context's start model, with the sub-context's models) runs with `$archetype` and `$openehrRoot` at the slot node and `$fhirRoot` at the slot mapping's target. A slot node of another archetype skips the model (`mapping-skipped`). A hierarchy split of a slotted model creates no resource: one selected occurrence is bound; several are reported (`unsupported-construct`) and the split is not applied. The KDS `compositionMapping` extension (`$resource` from `$composition`, slot `COMPOSITION.report_result.v1.DiagnosticReport`) is an ordinary slot: the composition model writes into the same DiagnosticReport.
- **Recursion.** A slot may enter a model again at a nested occurrence (a cluster inside a cluster of the same archetype); each level is mapped. A slot that re-enters a model, in the same context, at the occurrence that model is already mapping (the start model at its own archetype occurrence included, for resource and Bundle start models) would never end: it is `mapping-skipped` at the slot mapping and not applied. As a backstop, mapping frames (a mapping inside a `followedBy`, a `reference` or a slotted model counts one deeper than its parent) nest at most `FhirConnectLoadOptions.MaxDepth` (default 64) deep; the first frame past it is `mapping-skipped`, positioned at its parent's occurrence, and nothing deeper is mapped.
- **reference.** At `Bundle.entry.resource` of a Bundle start model it adds a Bundle entry; anywhere else it creates a resource `contained` in the top-level resource (contained resources never nest) and points the target Reference at it. The reference replaces what the Reference already held, with a `fhir-conflict` warning when that discards content: an identifier-only Reference written by an earlier mapping is superseded by the resolved one, as openFHIR does (core FhirInstanceCreator.java:275-301 at 554a83b5; KDS `fallIdentifikationIdentifier` then `fallIdentifikationReference`). `reference.mappings` run with `$fhirRoot` at the new resource (`$resource` stays the top-level resource, see Variables). The target may be spelled with a trailing `.reference`, as in the spec's examples (`$resource.specimen.reference`): on a Reference element that step names the element itself.
- **Contained ids.** Local IDs increase monotonically per top-level resource, in first populated-reference traversal order. Numbering normally happens at build; a resolvable literal `#n` or an impending replacement pins the order while the original edges still exist. A failed replacement does not retire the old target. Unlike openFHIR (`ToFhirPrePostProcessor.java:224–247` at `554a83b5`), numbering restarts at `1` for each owner. Two links to the same surviving target keep the same ID. A retired ID is never assigned again, so emitted IDs can have gaps.

Contained resources omit `meta.versionId` and `meta.lastUpdated` (R4 dom-4). Instead of dropping a surviving contained resource's `meta.security` label, the writer moves it to the top-level owner's `meta.security` (dom-5), creating `meta` if needed. Existing owner labels stay first and unchanged. New Codings follow in contained-resource creation order, then in label order within each resource. A lifted Coding entirely equal to one already present (system, version, code, display, userSelected, id, extensions and primitive metadata) is not repeated; equality is confirmed element by element, never inferred from serialized text. One that shares only its `(system, code)` is kept whole as a Coding of its own, never truncated to the first. Labels without a code, and Codings holding a link to a contained resource, are always kept separately.

The writer first checks whether the owner has content after empty or withheld references are removed, **without counting lifted labels**. If it does, labels from nested and even empty pruned children protect the owner. If lifted labels would be its only content, `Build()` returns null and there is no Bundle entry, even with a caller-supplied identity. Each label produces a positioned `fhir-schema` warning saying whether it moved or there was no owner to protect. Omitted version fields are also reported; no message includes label values.

**Canonical metadata writes.** After resolving anchors and composing parent and child targets, a forward metadata write must have the form `<anchor>.meta.<element>[.<subelement>]`, where `<anchor>` is a resource the engine writes through a writer (a resource start model, or `$fhirRoot` of `reference.mappings`, the resource a reference creates), and `<element>` is an element of R4 `Meta` other than `extension` (for example `versionId`, `lastUpdated`, `source`, `profile`, `security` or `tag`); a name R4 does not define there, such as `meta.securityLabel` or `meta.foo`, is rejected rather than dropped at write time. `<subelement>` must likewise be an element of that member's R4 type (`security.code`, `tag.display`), also when a `followedBy` child, a manual entry or a slotted model names it relative to the member; `meta.security.notACodingField` or `meta.profile.code` is rejected. The result Bundle of a Bundle start model and its `entry.resource` are placeholders: the engine fills an entry through the `reference` at `entry.resource` (the blood pressure route `entry`, then `resource` with a `reference`), and that reference's `$fhirRoot` writer owns the entry's metadata. A metadata target on the placeholders (`$resource.meta…` of a Bundle start, also from inside an entry's `reference.mappings`, or any `entry.resource.meta…`, direct, relative under `followedBy`, structural or as a manual entry) is rejected at load instead of withholding the entry or the Bundle at run time. Inside a writer-backed Bundle (an inline entry or contained resource created by a `reference` with `resourceType: Bundle`), `entry.resource.meta` is rejected too, because the writer refuses whole resources at `Bundle.entry.resource`. Only plain element steps are allowed: no functions, predicates, indexers, casts, extension or value tails. A bare `meta` can bind a structural parent for canonical manual or `followedBy` children; it does not convert or write a whole Meta. For example, the unchanged KDS `metaURL` mapping binds `$resource.meta` and writes the relative manual path `profile`. Violations are fatal, positioned `fhir-path` load errors, including those introduced by an extension merge or slot binding. Reverse-only (`fhir->openehr`) paths are reads, not writes, and skip this check.

The canonical metadata rule is applied to parsed steps, not to words found in the raw text. Neither quoted ASCII `'meta'` nor a quoted Unicode lookalike is a valid step, and no function is allowed under `meta`.

Before walking the input, the engine marks precisely the composed `meta.security` paths (the Coding or its subelement) and traces their dependencies through `followedBy`, references, slots and manual parents. Other metadata such as `meta.profile` does not arm a label guard. The writer still checks actual security-bearing payloads and the final emitted labels.

Any issue while evaluating a security path before its applicable writes finish—including an unresolved source or condition, a refused slot or reference, or even a converter warning with a usable value—withholds the owner. A null value or empty converted label is not a successful write. By contrast, a valid path selecting no data, a false condition, or just binding `meta` for a conditional manual item does not require a label. If an issue prevents the engine from determining which label applies, it withholds conservatively. For example, the guard of a manual item also covers the labels of the mapping's later items, before their conditions are evaluated: a refused earlier item withholds the owner even when the later label would not have applied. This over-withholding is by design and is reported as `resource-withheld` at the refused write, never silently.

**A failed label anywhere in an owner's tree withholds the entire top-level resource or inline Bundle entry.** A contained or reference frame can write the same source into both the child and its owner; removing only the child would leave that copy unlabelled. The first failure reports a positioned, value-free `resource-withheld` warning at the failed write and fidelity is `Unmapped`. Later writes cannot reinstate the owner. `FhirTargetWriter.Build()` returns null, and same-Bundle References to the omitted entry are removed as described below. Unrelated entries still map. A Bundle start model cannot write the collection's own labels, and such a target is rejected at load; the run-time fallback (within an inline entry the failure withholds that entry; with no narrower owner it leaves the collection empty) remains as defence in depth.

The writer also checks refused writes to the actual resource metadata and whole-resource payloads. A value cannot carry resources, so a whole-resource payload with `contained` resources is refused; if one of them carries or may carry `meta.security` (a label, a malformed `meta`, contained nesting past 8 levels, or more than 256 contained slots to inspect, each slot counted whatever it holds), the refusal withholds the owner, because that label would have been lifted to it. An embedded resource's label, such as in `Parameters.parameter.resource`, protects only that resource, which is not written either. A `Meta` used elsewhere, such as `Extension.valueMeta`, is not the resource's metadata. A rejected extension value is rolled back and reported without withholding the owner, even if that value contains a `security` member. An empty complex value (for example `{}` or `{"extension":[{}]}`) is elsewhere accepted as a no-op; written at a label, below one, or through a `meta.where(security…)` selector (including another handle sharing that `meta`, a handle whose label an earlier write already wrote, and a selector resolved after the label, which finds the populated `meta` and keeps its intent on the handle), it is refused with a positioned `fhir-schema` warning and withholds the owner. Merely resolving such a target creates no obligation. A handle resolved through a `meta.where(security…)` selector, and every handle resolved from it, keeps that label intent even when the selector found a `meta` that was already populated: any refused write or refused path through it (an invalid `versionId`, a conflicting value, an unknown element) withholds the owner, exactly as when the selector itself creates the `meta`. A plain `meta` handle is unaffected. A public `Resolve` that is refused because the path stops parsing right after the resource's own `meta` (for example `meta[0].security.code`, `meta.first().security`, or even `meta[0].tag`) withholds the owner: whether the rest named a label is unknown, and neither spelling is admitted into the grammar.

**Local Reference integrity.** Each `Reference.reference` of the form `#id` must identify a single emitted contained resource of that same owner. Displacing a target retires its identity and every alias, including the previous link at a replaced slot. Each dropped Reference is omitted **as a whole**, including its display, identifier and extensions, with a positioned, value-free `unresolved-reference` warning and `Unmapped` fidelity. This applies to writer links, literal mapping values, imported values and primitive metadata. Neither a retired ordinal nor a conflicting written ID can redirect a literal to a replacement. The bare `#` in a contained resource refers to its container. While writing, a link to a contained resource is an identity, not text: a whole value merged into content that holds a link never matches it, even when its literal spells the link's placeholder or eventual `#id`, and is refused with a `fhir-conflict` warning (at a label, the owner is withheld). Only the final label check compares assigned ids.

An Extension's URL and id do not count as its value (R4 ext-1). If an imported Extension has only those fields after normalization, the writer refuses the whole value with `fhir-schema` before committing the leaf. An empty `_valueString` does not count; one with an id or a real extension does. A field-by-field mapping may write the URL first. If it never writes a value or child extension, build omits the Extension and reports `incomplete-extension` with `Unmapped` fidelity. At a security label, either failure withholds the owner. A directly supplied Bundle entry with an incomplete Extension is refused at admission.

If dropping a Reference removes an Extension's last value or child extension, the empty Extension is pruned too. This works recursively for `extension` and `modifierExtension`; siblings with content and primitive values represented by `_value[x]` are retained.

**Final label check.** Each successful label write records its complete Coding on the top-level owner in the same transaction, including incremental field writes and whole-resource or Meta imports. A later rollback, reference replacement or child retirement does not erase an earlier commitment. After all pruning, the writer checks the ledger against the owner's emitted `meta.security`. A displaced child's label is not lifted, so the owner is withheld rather than releasing content copied from that child's frame. Any missing, emptied or changed commitment produces a positioned, value-free `resource-withheld` warning and `Unmapped` fidelity. Supplied Bundle entries are checked against their pre-pruning labels as well.

**Same-Bundle references.** A relative `ResourceType/id` uses the REST base of the referring entry's published `fullUrl`, or, if absent, the single REST base published by surviving entries. A URL rejected because it disagrees with the final resource id or duplicates an earlier URL (or an equivalent spelling of it) and version supplies no base. The same rule applies inside a supplied nested Bundle. A withheld entry retains both its resource id and any different id named by its REST `fullUrl` for cleanup in the claimed service. For example, a withheld `Patient/p` claiming `https://a.example/fhir/Patient/wrong` also retires `Patient/wrong` at that base, not at another service. The omitted claim does not supply a base for inference. A `fullUrl` with a query or fragment, even an empty `?` or `#`, has no REST identity and supplies no base, so a live `https://a.example/fhir/Patient/p?x=1` does not keep a Reference to a withheld `https://a.example/fhir/Patient/p` (or to `Patient/p` from that base) alive. A withheld one still retires the identity its path names, and admission still refuses one whose path names another resource.

A Reference is removed only if no target for its resolved identity survives. For example, omission of `https://a.example/fhir/Patient/p` does not remove a `Patient/p` relationship from `https://b.example/fhir/Observation/o`. A `fullUrl` claim spelled exactly like the Reference decides first, even when it is withheld and another entry claims a differently spelled URL with the same normalized form. Admission is canonical: the first admitted spelling of a normalized identity and `meta.versionId` wins. A later entry whose `fullUrl` differs only in normalized form (described below; for example `URN:UUID:` for `urn:uuid:`, host case, a default port or `file:/p` for `file:///p`) and has the same version keeps its resource but loses its `fullUrl`, with a positioned, value-free `fhir-conflict` warning. An entry withheld at admission never becomes a member, so it does not take the identity from a later live one, and different versions may still be spelled differently. Only without an exact claim is the normalized form consulted. It applies RFC 3986 syntax-based equivalence to every scheme: the scheme, a URN namespace (`urn:oid:`, `urn:ietf:` …) and a host are compared in lower case, a plain IPv6 literal in its RFC 5952 form (a literal with a zone id or prefix length, which is never admitted, is lower-cased whole, as one unit in which a `/`, `?` or `#` does not end the authority, so it never stands for the plain address), escapes of unreserved characters are decoded and other escapes compared in upper case (in HTTP(S) identities and REST service bases too, so `a%2fb` and `a%2Fb` are one path), dot segments are removed, `file:/path` and `file://localhost/path` mean `file:///path`, an HTTP(S) default port is dropped and a `urn:uuid` is compared in lower case. The path, a URN's specific string (such as the dotted OID) and user information otherwise keep their case, and `%2F` or `%5C` never becomes a separator. If two different claims normalize to it, the match is ambiguous and the Reference is removed when either claimant is withheld. URN targets without a REST base can still be matched by type and id. Without an identifiable base, an unqualified reference is not pruned while a target with that identity survives. Embedded resources use the enclosing entry's namespace. A nested Bundle resolves references in its own namespace first; only unresolved absolute references (any text that starts with a URI scheme, including `file:/path`) are checked against the outer Bundle, retaining the referring service base. This holds wherever the nested Bundle sits, including `response.outcome` of an entry without `resource`.

Each removal drops the entire Reference, reports a positioned, value-free `unresolved-reference` and contributes `Unmapped`. After pruning, every surviving source must still preserve its committed labels, including labels on contained resources and on embedded resources such as `response.outcome` in an entry without `resource`. If a recheck withholds a source, its incoming references are pruned and the survivors checked again before publication. Unrelated external references are not fetched or changed.

A version-specific Reference such as `Observation/a/_history/2` uses `Observation/a` for this check. Removing the terminal history suffix does not discard the service base, and the original Reference text is preserved if its target is not withheld. The exact-claim rule applies to the versionless spelling before normalization: `https://a.example/fhir/Patient/p/_history/2` follows a live claim `https://a.example/fhir/Patient/p` even when a withheld `HTTPS://A.EXAMPLE/fhir/Patient/p` normalizes alike, while `HTTPS://A.EXAMPLE/fhir/Patient/p/_history/2` follows the withheld claim and is removed. This normalization applies to lookups, not publication: outer and nested entry `fullUrl` values must be valid, version-independent identities. bdl-8 applies literally, as R4 validators check it: a `fullUrl` containing `/_history/` anywhere, query and fragment included, is not admitted, and neither is one that spells it with an escaped unreserved character. So `Patient/_history/../p`, `Patient/%5Fhistory/../p`, `Patient/p/_%68istory/2` and `Patient/p?at=/_history/2` are all omitted. An encoded separator such as `%2F` is not a `/`, so `?at=%2F_history%2F2` is admitted. An invalid `fullUrl` is omitted with an `invalid-value` warning and cannot count as a surviving target.

**Member admission.** Outer and nested Bundle entries pass the same check before they can preserve a reference. A missing resource `id`, `meta.versionId` or `meta.lastUpdated` is permitted. A present value must be a valid R4 `id`, `id` or `instant`, respectively; explicit null is not absence. Malformed `meta` or malformed primitive metadata (`_id`, `_versionId`, `_lastUpdated`, or a wrapper's `_fullUrl`) also disqualifies the member. Its claims remain available to remove references, never to preserve them. These checks cover publication identity, not general validation of supplied FHIR JSON.

A type that is not a concrete R4 resource, whether a supplied `resourceType` or a type passed to `CreateResource`, `CreateContained` or `AddInlineEntry`, is caller text: no issue repeats it. Such issues are positioned at `Resource.resourceType`, at `Resource.id` for a logical id rejected beside it, or at the owner's `contained`.

The same gate applies to a contained resource and to an embedded resource such as `Parameters.parameter.resource`. Neither has a Bundle `fullUrl` of its own. If such a child is ineligible, the enclosing resource cannot serve as a surviving target. A Bundle reached by either route still checks its individual entries in their own namespace. **Dom-4 exception:** on the contained resource itself, `versionId` and `lastUpdated` and their primitive metadata are removed *before* testing admission, with a positioned, value-free issue for each field. They are then absent, not malformed. This does not excuse a malformed `meta` container or a malformed version on an entry *inside* a contained Bundle.

`MemberAdmissionTests` uses the same candidate and a withheld target in all four assembly routes. It checks both the member list and the surviving Reference, so keeping a resource is not confused with publishing its rejected URL.

| Route | `fullUrl` | Resource `id` / `_id` | `meta.versionId` / `_versionId` | `meta.lastUpdated` / `_lastUpdated` |
|---|---|---|---|---|
| Outer entry, nested Bundle entry, entry in a contained Bundle, entry in an embedded Bundle | Absent, valid, malformed and version-specific. A rejected URL cannot preserve an exact match; a valid resource id may still preserve a relative match. | Absent and valid accepted; malformed, null, duplicate or invalid primitive metadata rejected. | Absent, valid and valid metadata-only accepted; non-string, null, invalid lexical form, duplicate or malformed metadata rejected, including when there is no URL. | Valid R4 instant accepted; null, missing offset, impossible date or malformed metadata rejected. |
| Direct embedded resource | No entry wrapper | Same identity checks | Same version checks | Same instant checks |
| Direct contained resource | No entry wrapper | Same identity checks | Omitted under dom-4, including metadata | Omitted under dom-4, including metadata |

An ambiguous member is omitted; its aliases are used only for cleanup. If more than 64 candidate identity combinations are needed for one member, the builder returns an empty Bundle and reports a positioned `resource-withheld` `Error` at `Bundle.entry` rather than expanding the combinations or releasing entries after incomplete cleanup; like any withholding, it makes an engine result's fidelity `Unmapped`. This limit applies to outer and nested entries.

**Supplied JSON keys.** Before admission, the builder copies only properties defined at that position in FHIR R4. It drops an unknown property's entire value, even if it looks like a Reference or resource, and warns at the nearest known FHIR path without echoing the property name or contents. The same rule applies in nested resources, Bundle wrappers, complex fields and primitive metadata. For example, `contained` is not allowed on Bundle or Parameters, and `extension` is not allowed on Bundle. Stripping does not withhold the owner; its known content still passes through the usual admission, label and reference checks. The caller's JSON is unchanged.

Removing unknown content does not resolve a duplicate **known** property: admission still sees both occurrences, even if stripping leaves one or both empty.

### Conditions (input-side)

- `openehrCondition` filters the openEHR matches. Its `targetRoot` is correlated with each match by source occurrence: only the occurrences on the match's line (an ancestor, the match or a descendant) are considered, so a condition on one event never qualifies another. A `targetRoot` that finds occurrences, none of them on the match's line (a sibling field), is not aligned with the mapping's path (FHIR Connect spec, Conditions, "targetRoot"): `mapping-skipped` for that match, which is not mapped. A `targetRoot` that finds nothing is absent data (no issue): `empty` and `not of` hold, `not empty`, `one of` and `type` do not. Its `targetAttribute` is still checked against the RM as the continuation of the `targetRoot` path, so a misspelt attribute is `unresolved-path` and the condition does not hold. Each `targetAttribute` is read below the aligned occurrences (several combine with OR), with the match's own line bound: a path from an aligned ancestor through a repeating occurrence (`targetRoot` the history, `targetAttribute` through `events[...]`) reads only the match's event. `one of` / `not of` compare text (a string or number, a coded text's code, a text's value); `empty` / `not empty` test presence; `type` tests the RM type of the node (an ELEMENT's value), generic names included (`DV_INTERVAL`). A `targetRoot` or `targetAttribute` that does not parse or names an RM attribute the nodes do not have is `unresolved-path`, and the condition does not hold whatever the operator (`empty` and `not of` included).
- openFHIR compatibility for `links`: openFHIR evaluates `links` of an ELEMENT whose value its FLAT format writes with pipe attributes (DV_IDENTIFIER, DV_CODED_TEXT, DV_QUANTITY, DV_PROPORTION, DV_ORDINAL) against the element's own key, so such links always count as present (core OpenEhrConditionEvaluator.java:218-240 with OpenFhirStringUtils.java:49 and 315, IdentifierParser.java:34, QuantityParser.java:63-65 and 108-112, FhirValueReaders.java:34, at 554a83b5). The engine applies the same rule, to `links` only. This is why the KDS goldens hold a contained Specimen with only an identifier for each analyte although the compositions have no links: `laboratory_test_analyte.v1.yml` maps the Probe ID (a DV_IDENTIFIER) through `identifierInReference` under links `not empty`, not the direct identifier under links `empty`.
- `fhirCondition` neither creates nor filters FHIR content in this direction (a `one of` on `code.coding.code` does not write a coding; the blood pressure LOINC codes come from manual items). The only exception mirrors openFHIR's type guard (core BidirectionalMappingEngine.java:74-82 and 99-128): a mapping without non-manual children whose `fhirCondition` has operator `type` is skipped (`mapping-skipped`) when the first populated occurrence at the condition's `targetRoot`, in the output written so far (FHIRPath `targetRoot[0].type().name`; `$resource` alone is the resource type), has a type that is not among the criteria. A `targetRoot` that reaches nothing passes. A `targetRoot` the writer's path grammar cannot read (for example a function such as `first()`, which the FHIRPath read of the FHIR → openEHR direction may legitimately use, so it is not rejected at load) cannot be evaluated: the mapping is not applied and an `unsupported-construct` warning is reported, which under a pending security label withholds the owner. A `$fhirRoot` that is still empty reaches nothing, even when its path's `ofType`/`as` (for example under a `NONE` mapping) already selected a choice type; a resource root always reaches its resource type. The `targetRoot` is read, never created, and may differ from the mapping's own path. The skip is a proven exclusion: it is reported in the same way while a security label is pending, and a label behind the guard then needs no write, so it does not withhold the owner.
- `preprocessor.openehrCondition` filters the model's archetype occurrences; `preprocessor.fhirCondition` is not used in this direction.

### Values and the RM → FHIR preference table

The FHIR type a value is converted to is, in order: the one type the target allows (fixed by the schema, or by an explicit `ofType`/`as` in the path; a profiled type is passed by its profile name, such as `SimpleQuantity`); the mapping's `type` hint (`QUANTITY` Quantity, `DATETIME` dateTime, `CODEABLECONCEPT` CodeableConcept, `CODING` Coding, `STRING` string, `ID` id, `IDENTIFIER` Identifier, `PROPORTION` Ratio); else the first type of this table that the choice allows. When none is allowed the value is not written (`ambiguous-type`).

A leaf mapping (no `followedBy`, `reference`, slot or `manual`) and each manual entry resolve their path and write as one change. When nothing is written, because the value does not convert, converts to an empty value, or the writer refuses it, the occurrences and choice type that path's `ofType`/`as` selected are not kept. A later mapping can therefore still write another type of the same choice. Writes that already succeeded are kept. The writer decides after validation that a converted value is empty (it imports nothing) and refuses it as `fhir-schema`, which makes the fidelity `Unmapped`. The payload's own security checks still run first, so an empty supplied label or a refused label write withholds the owner as before. A mapping whose target is the `$fhirRoot` of its children keeps the target it resolved.

| RM type | Preferred FHIR types, in order |
| --- | --- |
| DV_QUANTITY | Quantity |
| DV_CODED_TEXT | CodeableConcept, Coding, code |
| DV_TEXT | string, markdown |
| DV_DATE_TIME | dateTime, instant |
| DV_DATE | date, dateTime |
| DV_TIME | time |
| DV_BOOLEAN | boolean |
| DV_COUNT | Count, integer |
| DV_PROPORTION | Ratio |
| DV_DURATION | Duration |
| DV_IDENTIFIER | Identifier |
| DV_URI | uri, url, canonical |
| DV_EHR_URI | uri |
| DV_MULTIMEDIA | Attachment |
| DV_PARSABLE | string |
| DV_ORDINAL, DV_SCALE | CodeableConcept, Coding |
| DV_INTERVAL&lt;DV_QUANTITY&gt;, DV_INTERVAL&lt;DV_COUNT&gt; | Range |
| DV_INTERVAL&lt;DV_DATE_TIME&gt;, DV_INTERVAL&lt;DV_DATE&gt; | Period |
| CODE_PHRASE | Coding, code |
| Integer (an RM integer attribute) | integer, unsignedInt, positiveInt |

Every value goes through the converter. Its issues become `data-type` warnings with the converter issue attached; an unmapped value is not written and makes the result `Unmapped`. The engine builds no FHIR value itself. When the schema fixes the target as `Identifier`, C-DT maps DV_CODED_TEXT to `Identifier.system` from the terminology system and `Identifier.value` from the code string. Plain DV_TEXT supplies only `Identifier.value`; the missing system is reported. Neither pair requires a type hint or display fallback.

For DV_CODED_TEXT or CODE_PHRASE → FHIR `code`, the converter writes the actual `code_string`, not the display text or the ELEMENT's at-code. A bare code cannot retain the terminology, a preferred term, or the DV_CODED_TEXT value text; each loss is reported separately. A populated coded text therefore contributes `Lossy` fidelity even when the code matches the golden exactly. `TemplateTerminologyId` and `PrimitiveCodeText` are not needed in this direction: they supply missing information when reading a FHIR `code` back into openEHR.

An ELEMENT with a null flavour instead of a value is written as a data-absent reason (through the converter's NullFlavour mapping) only where the destination's role is one: an element named `dataAbsentReason` of type CodeableConcept (such as `Observation.dataAbsentReason`), or an `extension`/`modifierExtension` (the data-absent-reason extension). The role is the element, not its resolved type, so `value.ofType(CodeableConcept)` does not qualify: at a value or a choice it would turn absence into a value, so it is reported (`null-flavour`) and nothing is written. This matches the KDS goldens, which hold no value for an analyte with a null flavour.

### Acceptance

- **Blood pressure.** The canonical derivative `vendor/openfhir-fixtures/ported/blood_pressure/blood-pressure.composition.json` (validated against `Blood Pressure.opt` with no issue) mapped with template `Blood Pressure` satisfies every assertion of openFHIR's `BloodPressureToFhirTest` (3 Observations, body site, component counts and LOINC codes, quantities, interpretations, performer), with one approved representation difference: openFHIR asserts the six quantity values with `BigDecimal.toPlainString()` as "501.0" etc. (core BloodPressureToFhirTest.java:105-141 at 554a83b5), and the engine writes 501. The ".0" comes from Java printing a double, not from the source: the derivative declares no DV_QUANTITY.precision, and the values are asserted exactly equal. When DV_QUANTITY.precision is absent the engine places no requirement on the decimal scale of `Quantity.value`; a test fails if a precision is ever added to the fixture. No assertion is excluded for the removed `feederAudit` mappings: none depends on them. The Bundle serializes through Ignixa (`FhirJson.ToJson`).
- **KDS Laborbericht parity.** The 11 pairs of openFHIR's `LaborberichtToFHIRTest` are mapped with `vendor/openfhir-fixtures/ported/kds-laborbericht` and compared strictly with the goldens: lines whose first token is `//` are removed, key order is ignored, arrays are ordered, numbers compare by exact value, and every missing or extra member is a difference with its JSON pointer.

**Decision R3: openFHIR-compatible output is a configuration choice.** Only the KDS acceptance context opts into the two fallbacks through `ToFhirContext.ConversionOptions`. It also keeps `TerminologyIdVersionFormat.Parenthetical` because the fixtures use `system (version)`. The engine defaults remain the IG defaults.

| Option | IG default | KDS acceptance |
| --- | --- | --- |
| `CodingDisplay` | `PreferredTermOnly`: without a preferred term, the defining coding of a CodeableConcept has no `display`. | `FallbackToValue`: if the preferred term is absent or empty, use non-empty `DV_CODED_TEXT.value` as the display. The value also remains in `CodeableConcept.text`. Other codings are unchanged. |
| `QuantityUnit` | `DisplayNameOnly`: without `units_display_name`, a Quantity has no `unit`. | `FallbackToUnits`: if the display name is absent or blank, also write the coded `units` as `unit`. `Quantity.code` and `system` are unchanged. This applies to Quantity, SimpleQuantity and Range bounds. |

The Encounter case identifier matches without either fallback: `Encounter.identifier` is already an `Identifier` target, so the engine selects the coded-text conversion from the schema. There are **zero pending pins**.

**Decision R4 (2026-12-09):** the only approved differences are `/entry/0/resource/contained/1/receivedTime` and `/entry/0/resource/contained/2/issued` in `KDS_Laborbericht_bundle.json`. The golden is invalid FHIR R4: dateTime/instant with time requires an offset. Both fields are omitted; no offset is invented. The approval test checks the exact two entries, the offset guard covers both types, and the stale-entry test requires both differences to occur.

`DiagnosticReport.status` matches in all 11 pairs with **zero status exceptions**: `final` in patients 1–10 and `registered` in the bundle fixture. Each conversion reports the dropped `DV_CODED_TEXT.defining_code.terminology_id` and `DV_CODED_TEXT.value`. The ten patient results are `Lossy` despite matching the FHIR goldens; the aggregate result is `Unmapped` because its two timestamps cannot be written.

Differences per pair with the KDS options: patients 1–10 **0 each**; `KDS_Laborbericht_bundle.json` **2**, both approved.

### Not supported in v0.1

- FLAT and STRUCTURED inputs; the FHIR → openEHR direction is a separate engine.
- `split.fhir.unique` (reported; one resource per occurrence), a split whose `fhir` is not `$resource`, whose `create` is not `resource` or that has a `path` (reported; not split), and a split with several occurrences inside a slot (reported; not applied).
- An INTERVAL_EVENT as a value (only a POINT_EVENT's `time` is mapped), and a party (PARTY_IDENTIFIED, PARTY_SELF, PARTICIPATION) as a value: reported as not a data value.
- Writes into a Bundle start model other than `Bundle.entry.resource` through a `reference`.
- `as(ResourceType)` on a Reference element (`performer.as(Organization)`), a cast to the referenced resource's type: it is not treated as a reference-target cast. The writer refuses the step (`fhir-schema`, the issue's FHIR path ends at the cast) and the engine surfaces that issue; nothing below it is written. Use `as(Reference)` or `reference` with `resourceType`.
- Everything the loader rejects (`link`, `mappingCode`, `conceptmap`, operational mappings, `DOSAGE`, `with.value` with a reference, slot or manual).
- Known limitation: a DV_QUANTITY that carries `precision` does not set the decimal scale of `Quantity.value` (the converter writes the RM double, so 501 with precision 1 is still 501; it records the precision in an extension). Honouring precision in `Quantity.value` is the data-type converter's job (C-DT, Merlin), not the engine's.
