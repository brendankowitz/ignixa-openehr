# ADR 2612: Ignixa openEHR, a FHIR-openEHR bridge built on Ignixa

**Status**: Accepted
**Date**: 2026-12-03
**Deciders**: @brendankowitz

## Context

The Ignixa FHIR server ([brendankowitz/ignixa-fhir](https://github.com/brendankowitz/ignixa-fhir)) has no openEHR support. An earlier proposal (`docs/features/openehr-interop/readme.md` in ignixa-fhir) compared five options:

- **A.** FML maps.
- **B.** FHIR Connect support.
- **C.** openEHR APIs over the Ignixa database.
- **D.** A native openEHR server.
- **E.** A reference deployment with no new code.

We build **E and B now, layered so that D remains possible later**. The pieces E and B need are a strict prefix of what D needs:

- the openEHR Reference Model (RM);
- canonical JSON;
- Operational Template (OPT) parsing;
- archetype paths;
- data-type mapping;
- FHIR Connect.

D adds storage, versioning, the Archetype Query Language (AQL), and an openEHR REST server on top. We decide on D after E and B ship.

Facts this design relies on, as of December 2026:

- **openEHR specifications.**
  - The openEHR REST API (ITS-REST) 1.1.0 was released in July 2026.
  - RM 1.1.0 is the latest released Reference Model.
  - The computable RM and BASE definitions are published as BMM JSON in `openEHR/specifications-ITS-BMM` (Apache-2.0).
  - The official conformance (CNF) Robot Framework suite and its test data are in `openEHR/specifications-CNF/tests` (Apache-2.0): 54 OPTs, plus compositions in canonical JSON, FLAT and STRUCTURED formats.
- **FHIR Connect.**
  - FHIR Connect is a YAML mapping language, grammar `FHIRConnect/v1.0.0`, Apache-2.0. Its spec is `SevKohler/FHIRconnect-spec` and its mapping library is `SevKohler/FHIRconnect-mapping-lib`. The library has 61 model mapping files.
  - The FHIR Connect RESTful IG 0.1.0 (draft, R4) defines the `$toopenehr` and `$tofhir` operations.
- **Data-type mapping.** The HL7 IG `hl7.fhir.uv.openehr-data-type-mapping` is a draft, CC0, written against R5. Its mappings are prose only. Its TypeScript reference implementation, `openehr-fhir/data-type-mapping-ri`, ships 87 CC0 FHIR/openEHR fixture pairs. Each conversion returns `{value, fidelity, issues[]}`.
- **openFHIR** is the reference FHIR Connect engine: Java, Apache-2.0, not for production use. It converts through FLAT JSON and web templates.
- **EHRbase** is an Apache-2.0 openEHR server built on PostgreSQL. It accepts canonical JSON compositions.
- **Existing .NET work.** `GinoCanessa/dotnet-openehr-sdk` and `GinoCanessa/dotnet-fhirconnect` are MIT but beta or pre-alpha, single-maintainer, and not on NuGet. We use them as design references only; we do not depend on them.
- **Ignixa packages.** Ignixa 0.6.108 publishes `Ignixa.Abstractions`, `Ignixa.FhirPath`, `Ignixa.Serialization`, `Ignixa.Specification` and other packages to NuGet. `Ignixa.Api`, `Application`, `Domain` and `DataLayer` are not published.
- **Ignixa has no Subscriptions engine.** `Ignixa.Sidecar.Contracts` covers only audit, RBAC, metrics and logging.

## Decision

### Shape

```mermaid
flowchart LR
  client[FHIR client] --> ignixa[Ignixa FHIR server]
  subgraph bridge[Ignixa.OpenEhr.Bridge service]
    api["$toopenehr / $tofhir"] --> engine[FHIR Connect engine]
    sync[Ignixa _history sync worker] --> engine
    engine --> cdrport[ICdrGateway port]
  end
  ignixa -- "FHIR REST (_history, read)" --> sync
  cdrport -- "openEHR REST 1.1" --> ehrbase[(EHRbase: openEHR system of record)]
  bridge --- db[(SQL Server: subject links, id map, checkpoints)]
```

- **EHRbase is the system of record for openEHR data.** Ignixa stays the FHIR system of record.
- **The bridge is a standalone .NET service.** It calls Ignixa over FHIR REST and EHRbase over openEHR REST. We make no changes in ignixa-fhir.
- **The bridge reaches the CDR through a port, `ICdrGateway`.** In this milestone the port is implemented by the openEHR REST client. If we later build D, a local CDR implements the same port.

### Repository layout

The layout mirrors ignixa-fhir.

```text
src/Core/            reusable libraries (NuGet-packable, Ignixa.OpenEhr.*)
  Ignixa.OpenEhr.Rm                 RM 1.1.0 and BASE 1.1.0 classes, generated from BMM, plus RM metadata registry
  Ignixa.OpenEhr.Serialization      canonical JSON (System.Text.Json)
  Ignixa.OpenEhr.Templates          OPT 1.4 XML parser and template model
  Ignixa.OpenEhr.Paths              archetype path parser, reader, and template-driven writer
  Ignixa.OpenEhr.Fhir.DataTypes     DV_* <-> FHIR data-type converters (HL7 data-type mapping IG)
  Ignixa.OpenEhr.FhirConnect        FHIR Connect v1.0.0 model, loader, validator, engine (both directions)
  Ignixa.OpenEhr.Client             typed openEHR REST 1.1 client
src/Application/     bridge service (API -> Application -> Domain <- DataLayer)
  Ignixa.OpenEhr.Bridge.Domain
  Ignixa.OpenEhr.Bridge.Application (Medino CQRS)
  Ignixa.OpenEhr.Bridge.Api         Minimal API endpoints
  Ignixa.OpenEhr.Bridge.Web         host
src/DataLayer/
  Ignixa.OpenEhr.Bridge.DataLayer.InMemory
  Ignixa.OpenEhr.Bridge.DataLayer.SqlServer (EF Core)
codegen/Ignixa.OpenEhr.Rm.Generator
test/Ignixa.OpenEhr.<Project>.Tests, test/Ignixa.OpenEhr.E2ETests
vendor/<source>/     third-party specs, schemas and fixtures; each folder has LICENSE + SOURCE.md (repo, commit, path)
deploy/              docker compose reference deployments
docs/adr, docs/guides
```

- **Build conventions** are copied from ignixa-fhir:
  - .NET 10 with `global.json` rolling forward on the latest feature band;
  - `Directory.Build.props`, with warnings as errors, analyzers at `latest-All` and reproducible builds;
  - central package management in `Directory.Packages.props`;
  - GitVersion;
  - xUnit, Shouldly and NSubstitute, with tests named `GivenContext_WhenAction_ThenResult`;
  - file-scoped namespaces, one type per file, and `_camelCase` private fields;
  - Minimal APIs, Medino CQRS and Autofac.
- **Ignixa NuGet dependencies:**
  - `Ignixa.FhirPath`, `Ignixa.Serialization`, `Ignixa.Specification` and `Ignixa.Abstractions` at 0.6.108;
  - `Medino` and `Medino.Extensions.DependencyInjection` at 3.0.9.
- **Build entry point.** `All.slnx` lists every project, so CI and contributors build and test with `dotnet build All.slnx` and `dotnet test All.slnx`.

### Key technical decisions

1. **The RM is generated from BMM.**
   - A generator reads the vendored `openehr_rm_1.1.0.bmm.json` and `openehr_base_1.1.0.bmm.json` and emits C# classes into `Generated/`, which is committed. It covers every non-demographic RM package, including the generic types `HISTORY<T>`, `EVENT<T>`, `ORIGINAL_VERSION<T>` and `DV_INTERVAL<T>`.
   - **Naming:** class names are PascalCase of the RM name (`DvQuantity`, `ObjectVersionId`), and properties are PascalCase of the snake_case attribute.
   - **Objects:** RM objects are mutable classes with `{ get; set; }`, because the path writer builds trees incrementally. List-valued attributes are `List<T>?` and are null when absent.
   - **Temporal values** (`DV_DATE_TIME`, `DV_DATE`, `DV_TIME`, `DV_DURATION`) keep the original lexical ISO 8601 string. Typed accessors parse on demand, so partial precision is never lost.
   - **Metadata registry:** the generator also emits an AOT-friendly, reflection-free registry. For each RM type name it records the CLR type and its attributes: RM name, declared type, multiplicity, whether it is mandatory, and getter and setter delegates. Serialization and paths use this registry.
2. **Canonical JSON.**
   - **Writing:** always emit `_type`, omit null attributes and empty lists, and order attributes as the RM defines them.
   - **Reading:** accept `_type` wherever it is present. A missing `_type` means the static type, and is an error when the static type is abstract.
   - Temporal strings round-trip byte for byte.
   - The CNF canonical JSON compositions are the golden round-trip fixtures.
3. **Operational templates.**
   - The parser reads OPT 1.4 XML in both the `http://schemas.openehr.org/v1` and `v2` namespaces.
   - It produces a constraint tree (C_COMPLEX_OBJECT, C_ATTRIBUTE, C_ARCHETYPE_ROOT, ARCHETYPE_SLOT and the primitive and domain constraints) with term definitions, and supports lookup by archetype path.
   - Composition validation against the template is out of scope for this milestone; EHRbase validates on commit.
   - Web templates and FLAT/STRUCTURED formats are deferred to D.
4. **Archetype paths and composition construction.**
   - **Path parser.** It handles predicates: archetype id, at-code, `name/value`, and position. It also handles relative paths and `..`.
   - **Reader.** It returns scoped selections over the typed RM. A selection keeps its node, RM type and parent chain, so `followedBy` children evaluate relative to it.
   - **Composition builder.** Construction is separate from path assignment. Because the builder works over the typed RM directly, FHIR Connect needs no FLAT format. It has four parts:
     - *Construction context.* Explicit inputs: composer, subject, language, territory, category, context start time and setting, and the template id. The builder never invents clinical values.
     - *Skeleton creation.* Intermediate nodes take their RM type, `archetype_node_id`, `name` (from term text) and `archetype_details` from the OPT. When an OPT branch allows more than one concrete type, the caller must supply a type hint; otherwise the builder raises an actionable error.
     - *Occurrence bindings.* Writers obtain occurrence handles. All mappings that bind the same handle write into the same repeated node, such as one event or one cluster instance, rather than overwriting or duplicating it.
     - *Finalization.* A finalization step completes mandatory RM attributes from the construction context. It then checks mandatory attributes and essential RM invariants. A missing mandatory value that has no source is an error listing the paths.
   - **Mutability.** RM objects are mutable only inside the builder. Callers receive finalized objects.
5. **Data types.**
   - **Contract.** Converters implement the IG's field tables and return `ConversionResult<T>(Value, Fidelity, Issues)`. `Fidelity` is `lossless`, `lossy` or `unmapped`. Each issue carries a path and an IG ledger row id. A converter never throws for a mapping-level problem; it returns issues.
   - **FHIR-side values** use `FhirValue`, which holds:
     - the FHIR type name;
     - the `FhirVersion`;
     - the value as a `JsonNode`: a `JsonValue` for primitives, a `JsonObject` for complex types;
     - an optional `PrimitiveElement` (`JsonObject`) carrying the `id` and `extension` of the `_x` sibling.

     `FhirValue` is the only FHIR-side currency between the data-type converters, the FHIR Connect engine and the bridge.
   - **Scope.** R4 is the primary target. R5 is supported only where the converter output differs, since the IG and its fixtures are written against R5.
   - **Policy options.** Choices the IG leaves open are configurable options. These include the `system|version` join for `terminology_id`, absent-`system` handling, and the null-flavour assignments.
   - **Pinning.** The pinned IG and RI commits are recorded in `vendor/`.
6. **FHIR Connect.**
   - **Loading.** Load model, extension and context YAML (YamlDotNet). Validate against the vendored v1.0.0 JSON Schemas, then merge extensions into effective mappings (add, append, overwrite).
   - **Feature matrix.** A supported-feature matrix is published in `docs/`. Executable constructs the engine does not support (for example `mappingCode`, `conceptmap`, `link`, `reference` before it is implemented) are rejected at load time with an issue. They are never silently skipped at run time.
   - **openEHR to FHIR.**
     - Walk the typed RM with the path reader and evaluate `openehrCondition`.
     - Build FHIR output with a schema-aware **FHIR target writer**. It supports dotted paths, `ofType(T)`/`as(T)` choice naming (`value[x]` becomes `valueQuantity`), and `where(<path>='<literal>')` as a discriminator that both selects and creates. Repetition binding comes from `followedBy` iteration, and data-type conversion goes through `FhirValue`.
     - Any other FHIRPath construct on a write side is a load-time error.
   - **FHIR to openEHR.**
     - Evaluate FHIRPath with `Ignixa.FhirPath` over `ResourceJsonNode.ToElement(schema)`, using the `Ignixa.Specification` R4 schemas. This is a read and evaluation boundary only.
     - Evaluate `fhirCondition`.
     - Build the composition with the composition builder (decision 4).
   - **Results.** Both directions return a result plus issues. An issue is either `fatal` (no result) or `warning` (partial result), so partial mappings are reported, never silently dropped.
   - **Pinning.** The grammar version (`FHIRConnect/v1.0.0`) and the mapping-lib commit are pinned.
   - **Scope.** This milestone ships one R4 vertical slice end to end: blood pressure `Observation` to and from `OBSERVATION.blood_pressure.v2`. It adds one repetition/slot case from the mapping lib (a lab result). It does not claim parity with every mapping in the library.
7. **Bridge service.**
   - **Endpoints.**
     - `POST /$toopenehr` and `POST /$tofhir`, as defined by the FHIR Connect RESTful IG 0.1.0 (R4 `Parameters` and `Bundle`). These are pure transforms and never write.
     - A separate commit command (`POST /commit`) for FHIR to openEHR runs the commit orchestration below.
     - Template and mapping bootstrap from a configured folder, plus admin endpoints to reload.
     - Health checks.
   - **Direction.** Synchronization is one way, Ignixa to EHRbase. openEHR to FHIR is on demand only, through `$tofhir`. No reverse sync is in scope.
   - **Identity model.**
     - *Source logical identity:* `(SourceEndpoint, Tenant, ResourceType, LogicalId)`.
     - *Source version receipt:* `(SourceIdentity, VersionId)`, with state `Pending`, `Committed`, `Uncertain` or `Failed`, an attempt count and the last error.
     - *Composition association:* `SourceIdentity` maps to the composition `VersionedObjectUid` (stable) and `CurrentVersionUid`.
     - *Exported FHIR ids* are deterministic hashes of the composition `VersionedObjectUid` (not the version uid), the mapping name, and an occurrence key built from archetype ids and at-codes plus the occurrence ordinal. The ADR records that reordering repeated entries can change those ids.
   - **Commit protocol.** The CDR call is never inside a local transaction.
     1. Persist a `Pending` receipt with a pre-assigned versioned-object UUID.
     2. Stamp the composition with `FEEDER_AUDIT.originating_system_item_ids`, carrying the source logical identity and version.
     3. Call the CDR. A create uses the pre-assigned uid if the CDR honours it, verified against EHRbase in pE1/p10. An update uses `PUT` with `If-Match: <current version uid>`.
     4. On success, atomically mark the receipt `Committed`, update the association and, for the sync worker, advance the checkpoint, all in one SQL transaction.
     5. On a timeout or crash, mark the receipt `Uncertain`. Reconcile it by reading the pre-assigned uid or by an AQL lookup on the feeder-audit id before any retry.
   - **Subject linkage.**
     - Patient identity is `(namespace, id)`. The namespace is the configured source base URL plus the tenant; the id is the logical Patient id.
     - It is stored in `EHR_STATUS.subject.external_ref` and in a `SubjectLink` table with a unique `(namespace, id)`.
     - The bridge resolves EHRs with `GET /ehr?subject_id&subject_namespace`. On a get-or-create race (a 409 from the CDR), it re-resolves the existing EHR.
     - A Bundle must have a single subject; `fullUrl` references are resolved within the Bundle.
     - Caller-supplied `context.patient` that conflicts with the resource subject is rejected.
   - **Sync worker.**
     - *Model:* the "latest aggregate" model. Each source logical resource maps to one composition, updated in place. Historical source versions are not replayed as separate compositions.
     - *Polling:* a bounded window `[checkpoint - overlap, now - skew)` with system `_history?_since&_until&_count`. All `next` pages in the window are consumed before the checkpoint advances. Results are deduplicated by version receipt.
     - *Deletes:* deleted entries delete the associated composition. This is configurable, and `ignore` is also allowed.
     - *References:* referenced resources such as `Patient` are hydrated by read.
     - *Poison messages:* after N attempts a receipt is marked `Failed`, surfaced through metrics and an admin endpoint, and skipped.
     - *Verification:* the p14 author verifies Ignixa's `_since`/`_until` support before relying on it.
   - **Storage.** SQL Server via EF Core for receipts, associations, subject links and checkpoints, plus an in-memory implementation for tests.
   - **Auth.**
     - Inbound: JWT bearer is required except in an explicit `LocalDemo` profile. The reload and admin endpoints are never anonymous outside `LocalDemo`.
     - Outbound: client-credentials or basic auth to Ignixa and EHRbase, from configuration or a secret store, never logged.
8. **Reference deployments (option E).**
   - **`deploy/openfhir`** runs Ignixa, openFHIR (with its MongoDB) and EHRbase (with PostgreSQL), with a scripted blood-pressure flow.
     - It is an early compatibility gate: image digests are pinned, the supported grammar is documented, and legacy (v0.x) fixtures are kept separate from v1 conformance.
     - openFHIR output is supplementary evidence. Expectations derived from the specifications are authoritative.
     - pE1 also verifies whether EHRbase accepts a pre-assigned composition uid.
   - **`deploy/bridge`** replaces openFHIR with the Ignixa bridge. The E2E tests run against `deploy/bridge`.

### Licensing

- The repository is MIT.
- **Vendored material is inventoried per artifact.** Each `vendor/<source>/` holds:
  - the upstream `LICENSE` and any `NOTICE`;
  - `SOURCE.md`, listing every vendored file with its upstream repository, commit, path and license, and any modification;
  - for files that carry their own notices (CKM-derived OPTs are CC BY-SA, and FHIR packages bundled in the mapping lib have their own terms), the notice and the license that applies to derivatives.
- **Licenses by source:**
  - openEHR BMM, JSON schemas, XSDs, CNF tests and data: Apache-2.0;
  - FHIR Connect spec schemas and mapping-lib `model/` files: Apache-2.0;
  - openFHIR test fixtures: Apache-2.0, Better Ltd;
  - HL7 RI fixtures: CC0.
- **Not vendored:**
  - mapping-lib `projects/**/resources`;
  - sources with no license, such as `ppazos/openehr-conformance-verification`;
  - the CC BY-SA AQL grammar.
- **Generated code.** C# generated from the BMM consists of facts, so it is MIT. It sits under `Generated/`, kept distinct from original code.

## Consequences

- **The joint community work is reused.** We get FHIR Connect mappings, the IG fixtures and the CNF data, and the first .NET FHIR Connect engine built on a production FHIRPath engine.
- **Operators now run more components.** EHRbase (Java and PostgreSQL) is required. openFHIR (Java and MongoDB) is used only for the baseline deployment.
- **The specs are drafts.** The data-type IG and FHIR Connect may change, so policies are configurable and every source is pinned.
- **Mappings are lossy.** Every conversion reports fidelity and issues.
- **D stays open.** If we build D, it replaces the `ICdrGateway` adapter with a local CDR and reuses `Rm`, `Serialization`, `Templates` and `Paths`. It adds storage, versioning, AQL, web templates and FLAT.

## Appendix A: Cross-owner contracts (revision 1)

The owning author may refine names and add members. A semantic change needs a new contract revision from the coordinator.

- **C-REPO@1 (repository conventions).**
  - Namespaces are `Ignixa.OpenEhr.*` and the target framework is `net10.0`.
  - `Directory.Packages.props` pre-declares every planned package version. New versions are added only by the scaffold owner, on request.
  - `All.slnx` is owned by the scaffold owner, and each new project is added through a change request.
  - Every library has `test/Ignixa.OpenEhr.<Lib>.Tests`.
  - Vendored files live under `vendor/<source>/` with `SOURCE.md`.
  - Tests use xUnit, Shouldly and NSubstitute, with names in the form `GivenContext_WhenAction_ThenResult`.
- **C-RM@1 (`Ignixa.OpenEhr.Rm`).**
  - *Types.* One CLR type per RM class, with PascalCase names and properties. Generics are closed by CLR generics (`History<TItemStructure>`, `Event<T>`, `OriginalVersion<T>`, `DvInterval<T>`). Lists are `List<T>?`. Temporal types expose `string Value` plus openEHR-aware partial-precision parsing.
  - *Registry.* `RmTypeRegistry` resolves an RM type name, including generic forms such as `DV_INTERVAL<DV_QUANTITY>` and `HISTORY<ITEM_TREE>`, to an `RmTypeInfo`. Each `RmTypeInfo` provides:
    - the RM name and the CLR type;
    - whether the type is abstract;
    - its ancestors;
    - `Create()`;
    - its attributes, including inherited ones. Each attribute records the RM name, declared RM type, whether it is a container, whether it is mandatory, and `Get(object)` and `Set(object, object?)`.
  - *Identifiers.* `ObjectVersionId` parses and formats `uid::system::version`.
  - *Validation.* `RmValidator.CheckMandatory(object)` returns the paths that violate mandatory-attribute rules.
- **C-JSON@1 (`Ignixa.OpenEhr.Serialization`).**
  - `OpenEhrJson.Serialize(object)` and `Deserialize<T>(string|Utf8 bytes)`, plus `JsonSerializerOptions` for embedding.
  - The rules are those of decision 2.
  - A deserialization error reports the JSON path.
- **C-OPT@1 (`Ignixa.OpenEhr.Templates`).**
  - `OperationalTemplateParser.Parse(Stream)` returns an `OperationalTemplate` with `TemplateId`, `Concept`, `Language` and a `Definition` (`CArchetypeRoot`).
  - Node types: `CComplexObject`, `CAttribute` (single or multiple, with existence and cardinality), `CArchetypeRoot`, `ArchetypeSlot`, `CPrimitiveObject`, `CCodePhrase`, `CDvQuantity` and `CDvOrdinal`.
  - Each node exposes `RmTypeName`, `NodeId`, `Occurrences` and `Children`.
  - `TermText(archetypeRoot, atCode, language)` returns the term text.
  - `FindByPath(string archetypePath)` returns the constraint nodes on that path, including alternatives.
- **C-PATH@1 (`Ignixa.OpenEhr.Paths`).**
  - `ArchetypePath.Parse(string)` produces an immutable AST of segments, each with an attribute and predicates (archetype id, node id, `name/value`, position), and relative-path markers.
  - `PathReader.Select(object root, ArchetypePath)` returns `IReadOnlyList<RmSelection>`. Each selection holds its node, RM type, parent and the path it was reached by.
  - `CompositionBuilder(OperationalTemplate, ConstructionContext)` provides:
    - `Bind(ArchetypePath, OccurrenceKey?)`, which returns an `OccurrenceHandle`;
    - `SetValue(OccurrenceHandle, relative path, object value, string? rmTypeHint)`;
    - `Finalize()`, which returns `BuildResult(Composition?, Issues)`.
- **C-DT@1 (`Ignixa.OpenEhr.Fhir.DataTypes`).**
  - `FhirValue(string FhirType, FhirVersion Version, JsonNode Value, JsonObject? PrimitiveElement)`.
  - `ConversionResult<T>(T? Value, Fidelity Fidelity, IReadOnlyList<ConversionIssue> Issues)`. Each `ConversionIssue` has a path, a severity (`fatal` or `warning`), a ledger row and a message.
  - `IDataTypeConverter` exposes `ToFhir(object dv, string targetFhirType, ConversionOptions)` and `ToOpenEhr(FhirValue, string targetRmType, ConversionOptions)`.
- **C-FC@1 (`Ignixa.OpenEhr.FhirConnect`).**
  - `FhirConnectRepository.Load(directory or streams)` returns load issues.
  - `FhirConnectEngine` provides:
    - `ToFhir(Composition, string templateId, ToFhirContext)`, which returns `FhirConnectResult<JsonObject bundle>`;
    - `ToOpenEhr(ResourceJsonNode resourceOrBundle, string templateId, ConstructionContext)`, which returns `FhirConnectResult<Composition>`.
  - `FhirConnectResult` carries `Issues` and a `fatal` flag.
- **C-CDR@1 (`ICdrGateway`, in `Ignixa.OpenEhr.Bridge.Domain`; adapter over `Ignixa.OpenEhr.Client`).**
  - EHR operations: `GetEhrBySubject`, `CreateEhr(subject)` (409 is surfaced as `Conflict`).
  - Composition operations:
    - `CreateComposition(ehrId, composition, preassignedUid?)`;
    - `UpdateComposition(ehrId, versionedObjectUid, precedingVersionUid, composition)`;
    - `GetComposition(ehrId, uid)`;
    - `DeleteComposition(ehrId, precedingVersionUid)`.
  - Lookup and templates: `FindCompositionByFeederId(ehrId, system, id)` (AQL) and `UploadTemplate(opt)`.
  - Every operation returns `CdrResult<T>`, whose outcome is `Ok`, `NotFound`, `Conflict`, `PreconditionFailed`, `Invalid`, `Uncertain` (timeout or transport error) or `Failed`.
- **C-STORE@1 (bridge persistence ports).**
  - Ports: `ISubjectLinkStore`, `IReceiptStore` (receipts and associations), `ISyncCheckpointStore`.
  - `IBridgeUnitOfWork.CommitAsync` atomically applies receipt, association and checkpoint changes.

## Appendix B: Milestone acceptance (E+B)

1. CI on `main` builds and runs the unit tests, with warnings as errors, following ignixa-fhir conventions.
2. Every CNF canonical JSON composition in the vendored set round-trips with semantic JSON equality. Temporal strings are byte-equal.
3. Every CNF `valid_templates` OPT parses. `FindByPath` resolves every `aqlPath`-style path in the blood-pressure and lab OPTs.
4. Every vendored HL7 RI fixture pair for an implemented type passes. Unmapped types report `unmapped`.
5. FHIR Connect:
   - Every mapping-lib v1.0.0 `model/` file at the pinned commit either loads or is rejected with a documented feature-matrix reason.
   - Blood pressure round-trips: an R4 `Observation` produces a composition that EHRbase accepts, and that composition produces an `Observation` semantically equal to the input on mapped fields.
   - One lab-result case covers repetition and slots.
6. Bridge:
   - `$toopenehr` and `$tofhir` conform to the RESTful IG 0.1.0 shapes.
   - Subject linkage and the commit protocol pass tests on SQL Server (LocalDB or a container), including `Uncertain` reconciliation.
   - The sync worker is idempotent across a crash between the CDR commit and the local commit.
7. Reference deployments:
   - `deploy/openfhir` runs its blood-pressure flow with a script.
   - `deploy/bridge` passes E2E: a blood-pressure `Observation` POSTed to Ignixa appears in EHRbase (found by AQL) through the sync worker, and `$tofhir` returns the `Observation`.
8. Docs: this ADR, a getting-started guide for both deployments, and the FHIR Connect feature matrix.

## Alternatives considered

- **D first:** years of work before any FHIR interoperability ships. Deferred.
- **Depending on `dotnet-openehr-sdk` and `dotnet-fhirconnect`:** both are unpublished and single-maintainer, and they would bypass Ignixa FHIRPath. They are used as references only.
- **Porting openFHIR's FLAT pipeline:** this would need a web-template generator before any mapping works. The typed-RM path writer avoids that.
- **Sidecar or Subscriptions hooks in Ignixa:** these don't exist. Polling `_history` needs no changes to Ignixa.
