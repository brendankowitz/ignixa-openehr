---
title: FHIR integration overview
description: How Ignixa openEHR relates FHIR and openEHR data, and what of the FHIR Connect integration is implemented.
---

Two FHIR integration libraries exist: the data-type converters (`Ignixa.OpenEhr.Fhir.DataTypes`), which convert single
values and report the fidelity and issues of every conversion, and `Ignixa.OpenEhr.FhirConnect`, which loads and
validates FHIR Connect mapping files and runs them in both directions. The server uses the engine for its FHIR Connect
[operations](/ignixa-openehr/fhir-integration/operations/), `$toopenehr`, `$commit` and `$tofhir`; the sync job is
planned.

:::note[Planned]
ADR 2612 builds FHIR integration into the openEHR server rather than running a separate bridge. Ignixa FHIR stays the
FHIR system of record and the openEHR server is the openEHR system of record. Automatic sync, planned, will run one way,
from Ignixa FHIR to openEHR; openEHR to FHIR runs on demand through `$tofhir`. Mappings are lossy, so every conversion
reports its fidelity and issues.
:::

| Piece | What it does | Status |
| --- | --- | --- |
| [Data-type converters](/ignixa-openehr/fhir-integration/data-types/) | Single values: `DV_*` ↔ FHIR data types, per the HL7 data-type mapping IG. | Implemented (`Ignixa.OpenEhr.Fhir.DataTypes`) |
| FHIR Connect loader | Reads, validates and resolves FHIR Connect mapping files. | Implemented (`Ignixa.OpenEhr.FhirConnect`) |
| [FHIR Connect engine](#the-engine), openEHR → FHIR | Maps a composition to a FHIR R4 collection Bundle. | Implemented (`FhirConnectEngine.ToFhir`) |
| [FHIR Connect engine](#the-engine), FHIR → openEHR | Maps a FHIR R4 resource or Bundle to a composition of a given template. | Implemented (`FhirConnectEngine.ToOpenEhr`) |
| [Operations](/ignixa-openehr/fhir-integration/operations/) | `$toopenehr`, `$commit`, `$tofhir`; subject linkage, receipts and replay; per-tenant bootstrap and reload. | Implemented |
| [Sync job](/ignixa-openehr/fhir-integration/operations/#sync-job) | Polls Ignixa FHIR and ingests new data as compositions. | Planned |

## FHIR Connect

FHIR Connect is a YAML mapping language (grammar `FHIRConnect/v1.0.0`, Apache-2.0) that maps FHIR resources to openEHR
archetypes and templates. A mapping set has three kinds of file:

- **model** files map one archetype to FHIR;
- **extension** files add to, append to or overwrite a model's mappings;
- **context** files bind a template and FHIR profile to a start model, the models and extensions they use, and any
  sub-contexts.

The [FHIR Connect feature matrix](/ignixa-openehr/guides/fhir-connect-feature-matrix/) lists every construct and whether
v0.1 supports it.

## The loader

`Ignixa.OpenEhr.FhirConnect` loads mapping files, validates them and resolves contexts. Contract: C-FC@1.

```csharp
FhirConnectLoadResult result = FhirConnectRepository.LoadDirectory("mappings");
foreach (FhirConnectIssue issue in result.Issues)
{
    Console.WriteLine($"{issue.Severity} {issue.Code} {issue.File}:{issue.Line}:{issue.Column} {issue.Pointer} {issue.Message}");
}

if (result.Repository.TryGetRootContextByTemplateId(templateId, out ResolvedContext? context, out FhirConnectIssue? ambiguity))
{
    EffectiveModel start = context.Start;   // the start model, with the context's extensions merged
}
```

- **Entry points.** `FhirConnectRepository.Load(sources, options)` loads `FhirConnectSource` values (a path and YAML
  text) from memory. `FhirConnectRepository.LoadDirectory(path, options)` loads every `*.yml` and `*.yaml` file under a
  directory, recursively, in ordinal path order. The root itself may be a link, which is resolved once; below the root
  no link is followed, and each link is reported as a fatal `unsupported-path` issue. A missing root throws
  `DirectoryNotFoundException`, and a failure to list the root propagates unchanged (for example
  `UnauthorizedAccessException` when access is denied); a child directory that cannot be listed is reported as a fatal
  `file-unreadable` issue instead.
- **Result.** `FhirConnectLoadResult` holds the `Repository` (accepted models, extensions and fully resolved contexts)
  and every `Issues` entry. `HasFatal` tells whether any file or context was rejected.
- **Lookups.** `TryGetContext(name)`, `FindRootContextsByTemplateId(templateId)` and
  `TryGetRootContextByTemplateId(templateId, ...)`, which chooses none and reports `ambiguous-template` when several root
  contexts map one template. A `ResolvedContext` exposes its `Models` (each an `EffectiveModel` with extensions merged),
  `Start` and `SubContexts`.
- **Validation.** Each file is read as safe YAML (one document; no anchors, aliases or custom tags), validated against
  the pinned FHIR Connect JSON Schemas, scanned for constructs v0.1 rejects, and checked against a typed model. Contexts
  are then resolved: references, extension merge (`add`, `append`, `overwrite`) and slot rules.
- **Limits.** `FhirConnectLoadOptions` caps each file (`MaxFileBytes` 1 MiB, `MaxDepth` 64, `MaxNodes` 100,000).
  `MaxFiles` (10,000) bounds two separate counts in `LoadDirectory`: the mapping files, and the links plus child
  directories that cannot be listed. Passing either bound loads nothing: the result has an empty repository and one
  fatal `yaml-limit` issue whose file is the directory path.

### Issues

Every `FhirConnectIssue` has a `Severity`, a `Code` (one of `FhirConnectIssueCodes`), a `Message`, the `File`, a 1-based
`Line` and `Column`, a JSON `Pointer` to the offending node and, for `unsupported-feature`, a `FeatureId`.

| `FhirConnectIssueSeverity` | Effect |
| --- | --- |
| `Fatal` | The file (or context) is rejected: it is not registered and yields no document. A context that depends on a rejected file is rejected too. |
| `Warning` | The file is accepted; something was tolerated or ignored. |

Apart from the `LoadDirectory` bounds above, which reject the whole load, rejection is per file, and nothing is skipped
silently. Constructs rejected at load in v0.1 (`FhirConnectFeatures`):
`link`, `mappingCode`, `conceptmap`, operational mappings and `$context`, the `DOSAGE` type, and any grammar other than
`FHIRConnect/v1.0.0`.

## The engine

`FhirConnectEngine` runs loaded mappings in both directions (contract C-FC@1).

### openEHR → FHIR

```csharp
var engine = new FhirConnectEngine(result.Repository);   // the converter defaults to DataTypeConverter
FhirConnectResult<JsonObject> bundle = engine.ToFhir(composition, templateId, new ToFhirContext
{
    ResourceIdProvider = request => null,   // the engine never invents ids; the caller supplies them
});
// bundle.Value: a FHIR R4 collection Bundle, or null on an engine-level fatal; bundle.Fidelity; bundle.Issues
```

- **Selection and writing.** The [path reader](/ignixa-openehr/core-sdk/paths/) and `openehrCondition` select the
  source data; a schema-aware FHIR target writer (`FhirTargetWriter`) produces the output, and `followedBy` binds
  repetitions. Every value goes through the data-type converters.
- **Result.** `Value` is null only for an engine-level fatal issue, such as conversion options for a FHIR version other
  than R4, or a template id with no root context (`template-not-found`) or several (`ambiguous-template`). A value that
  fails to convert does not fail the Bundle: it is omitted with a warning, and the result's fidelity is `Unmapped`.
  Diagnostics never carry clinical values.
- **Context.** `ToFhirContext` holds the `ConversionOptions` (R4 only), the `ResourceIdProvider` that gives each
  top-level resource its id and `fullUrl`, and the `CancellationToken`. The engine keeps no state between calls, so
  conversions may run concurrently.

The [feature matrix](/ignixa-openehr/guides/fhir-connect-feature-matrix/#openehr--fhir-engine-v01) specifies the
engine's semantics: variables, mappings, conditions, value preferences, packaging and ids.

### FHIR → openEHR

- **Entry point.** `ToOpenEhr(ResourceJsonNode source, string templateId, ConstructionContext context)` returns a
  `FhirConnectResult<Composition>`: one composition of the operational template, its fidelity and every issue.
  Overloads take a `CancellationToken`, and the raw ingress takes `ReadOnlyMemory<byte>` or a `JsonElement` with the
  asserted `FhirVersion?` and bounds the source's size, depth and value count before it builds a DOM. A host serving
  untrusted requests, such as `$toopenehr`, uses the raw ingress.
- **Templates and settings.** The constructor `FhirConnectEngine(repository, converter, templates, settings)` takes the
  operational templates, which the caller loads, and `ToOpenEhrSettings`: the `ConversionOptions` and the
  `CarriedSecurityLabels` allow-list. The list is empty by default, so the engine fails closed: a resource is converted
  only when every security label it has is carried.
- **Result.** `Value` is null exactly when an issue is fatal, and a composition that fails template validation is never
  returned. A value that cannot be mapped is omitted with a positioned, value-free issue. The result also reports
  `SourceAdmitted`, `SourceRoot` and `Subject`, from which `$commit` takes its receipt and its Patient.

The [feature matrix](/ignixa-openehr/guides/fhir-connect-feature-matrix/#fhir--openehr-engine-v01) specifies this
direction: source reading, targets and construction, limits and known gaps.

**v0.1 coverage.** One R4 vertical slice, blood pressure, in both directions: a blood-pressure composition
(`COMPOSITION.blood_pressure.v0` with an `OBSERVATION.blood_pressure.v2` entry) to FHIR R4 `Observation`s, and a coded
R4 blood pressure `Observation`, bare or in a one-entry Bundle, to a composition and back. A second case, a lab result
(KDS Laborbericht), covers repetition and slots. The ported mapping sets for both slices are vendored; the feature
matrix lists them, and parity tests run on openFHIR's own KDS Laborbericht mappings in both directions.
