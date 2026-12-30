# ADR 2612: Ignixa openEHR, an openEHR server built on Ignixa with FHIR integration

**Status**: Accepted (revision 2; supersedes revision 1, which described a bridge to EHRbase)
Extended by [ADR 2613](adr-2613-competitive-cdr-fhir-bridge.md) (2026-12-17)
**Date**: 2026-12-03
**Deciders**: @brendankowitz

## Context

The Ignixa FHIR server ([brendankowitz/ignixa-fhir](https://github.com/brendankowitz/ignixa-fhir)) has no openEHR support. An earlier proposal compared five options. Its file is `docs/features/openehr-interop/readme.md` in ignixa-fhir.

| Option | What it means |
|---|---|
| A | FML maps |
| B | FHIR Connect support |
| C | openEHR APIs over the Ignixa database |
| D | A native openEHR server |
| E | A reference deployment |

We build **D with B inside it**. The deliverable is a native openEHR Clinical Data Repository (CDR) built on Ignixa libraries and conventions. It follows the HL7/openEHR integration points as first-class features:

- the HL7 openEHR data-type mapping IG;
- FHIR Connect mappings and the `$toopenehr`/`$tofhir` operations;
- linking an openEHR subject to a FHIR Patient;
- a sync job that ingests FHIR data from an Ignixa FHIR server.

The server uses its own SQL Server store and needs no EHRbase or openFHIR deployment. The design is layered: the reusable libraries come first, and the server builds on them.

The design relies on these facts, as of December 2026.

**openEHR specifications**
- **REST API.** The openEHR REST API (ITS-REST) 1.1.0 was released in July 2026. Its EHR, Query and Definition parts are `STABLE`.
- **Reference model and query language.** RM 1.1.0 and AQL 1.1.0 are the latest releases.
- **Computable definitions.** The RM and BASE classes are published as BMM JSON in `openEHR/specifications-ITS-BMM` (Apache-2.0).
- **Conformance.** The official conformance (CNF) suite defines CORE and STANDARD profiles. A runnable Robot Framework suite and its data are in `openEHR/specifications-CNF/tests` (Apache-2.0). At `openEHR/specifications-CNF` commit `239dfb4e`, there are 54 OPTs across `tests/`, including 32 in `valid_templates` and 18 in `invalid_templates` (both under `tests/platform/robot/_resources/test_data_sets/`), plus canonical JSON compositions.
- **REST behaviour rules:**
  - Every direct `POST`/`PUT`/`DELETE` on a versioned resource runs internally as a CONTRIBUTION.
  - ETags are weak and carry the version uid.
  - `If-Match` carries the preceding version uid.
  - `Prefer` accepts `return=minimal`, `representation` or `identifier`.
  - Lower-case `openehr-version` and `openehr-audit-details` headers are used. The legacy names are also accepted.
- **AQL grammar licence.** The official AQL ANTLR grammar is CC BY-SA 3.0, which is not MIT-compatible without care.

**FHIR integration points**
- **FHIR Connect** is a YAML mapping language, grammar `FHIRConnect/v1.0.0`, Apache-2.0. The FHIR Connect RESTful IG 0.1.0 (draft, R4) defines `$toopenehr` and `$tofhir`.
- **Data-type mapping IG.** The HL7 IG `hl7.fhir.uv.openehr-data-type-mapping` is a CC0 draft against R5. Its TypeScript reference implementation ships 87 CC0 fixture pairs.

**Ignixa**
- **Published packages.** Ignixa 0.6.108 publishes `Ignixa.Abstractions`, `Ignixa.FhirPath`, `Ignixa.Serialization` and `Ignixa.Specification` to NuGet.
- **Unpublished packages.** `Ignixa.Api`, `Application`, `Domain` and `DataLayer` are not published, so their patterns are re-created here.
- **No push mechanism.** Ignixa has no Subscriptions engine.

**Existing .NET work.** `GinoCanessa/dotnet-openehr-sdk` and `GinoCanessa/dotnet-fhirconnect` are MIT, beta or pre-alpha, and not on NuGet. We use them as design references only.

## Decision

### Shape

```mermaid
flowchart LR
  oc[openEHR client] -- "openEHR REST 1.1 /tenant/{id}/openehr/v1" --> api
  fc[FHIR client] -- "$toopenehr / $tofhir" --> api
  subgraph server[Ignixa openEHR server]
    api[Ignixa.OpenEhr.Api] --> app[Ignixa.OpenEhr.Application, Medino CQRS]
    app --> dom[Ignixa.OpenEhr.Domain]
    job[Ignixa FHIR sync job] --> app
    dl[DataLayer.SqlServer: versions, node index, AQL to SQL] -.implements.-> dom
  end
  job -- "FHIR REST _history" --> ignixa[Ignixa FHIR server]
  dl --- sql[(SQL Server)]
```

- **Architecture.** The server mirrors Ignixa's clean architecture: API, then Application, then Domain, with the DataLayer implementing Domain interfaces.
- **System of record.** The server is the system of record for openEHR data, and Ignixa FHIR remains the FHIR system of record.
- **Direction of automatic flow.** Automatic sync is one way, from Ignixa FHIR to openEHR. openEHR to FHIR runs on demand through `$tofhir`. No changes are made in ignixa-fhir.

### Repository layout

```text
src/Core/                         reusable libraries (NuGet-packable)
  Ignixa.OpenEhr.Rm               RM 1.1.0 and BASE 1.2.0, generated from BMM, plus the RM metadata registry and validator
  Ignixa.OpenEhr.Serialization    canonical JSON
  Ignixa.OpenEhr.Templates        OPT 1.4 parser, template model, composition-vs-template validator
  Ignixa.OpenEhr.Paths            archetype path parser and reader, composition builder
  Ignixa.OpenEhr.Aql              AQL 1.1 parser and AST (hand-written from the spec text)
  Ignixa.OpenEhr.Fhir.DataTypes   DV_* <-> FHIR data-type converters (HL7 IG)
  Ignixa.OpenEhr.FhirConnect      FHIR Connect v1.0.0 model, loader, validator, engine (both directions)
  Ignixa.OpenEhr.Client           typed openEHR REST 1.1 client (SDK; used by E2E tests)
src/Application/
  Ignixa.OpenEhr.Domain           EHR, versioned objects, contributions, audit, storage ports
  Ignixa.OpenEhr.Application      Medino handlers, template provisioning, AQL execution, FHIR integration, sync job
  Ignixa.OpenEhr.Api              Minimal API endpoints (openEHR REST and FHIR Connect operations)
  Ignixa.OpenEhr.Web              host
src/DataLayer/
  Ignixa.OpenEhr.DataLayer.InMemory    development and test store (no AQL)
  Ignixa.OpenEhr.DataLayer.SqlServer   schema, repositories, node index, AQL-to-SQL compiler
codegen/Ignixa.OpenEhr.Rm.Generator
test/Ignixa.OpenEhr.<Project>.Tests, test/Ignixa.OpenEhr.E2ETests, test/conformance (CNF Robot runner)
vendor/<source>/                  third-party specs, schemas, fixtures; each has LICENSE and SOURCE.md
deploy/                           docker compose: Ignixa FHIR, SQL Server, Ignixa openEHR server
docs/adr, docs/guides
```

**Build conventions copied from ignixa-fhir**
- **SDK and build settings.** .NET 11 (.NET 10 until 2026-12-30), with `global.json` rolling forward on the latest feature band. `Directory.Build.props` treats warnings as errors, sets analyzers to `latest-All`, and enables reproducible builds.
- **Packages.** Central package management through `Directory.Packages.props`.
- **Tests.** xUnit, Shouldly and NSubstitute. Test names follow `GivenContext_WhenAction_ThenResult`.
- **Code style.** File-scoped namespaces, one type per file, and `_camelCase` private fields.
- **Composition.** Minimal APIs, Medino CQRS and Autofac.
- **Entry point.** `All.slnx` is the build entry point.

**Dependencies:** Ignixa NuGet packages 0.6.108 and Medino 3.0.9.

### Key technical decisions

**1. RM generated from BMM.**
- **Generator.** A generator reads the vendored `openehr_rm_1.1.0.bmm.json` and follows its declared include of `openehr_base_1.2.0.bmm.json` (see the [vendored BMM source notes](../../vendor/openehr-bmm/SOURCE.md)). It emits C# into the committed `Generated/` folder, covering every non-demographic RM package. Generic types map to C# generics: `HISTORY<T>`, `EVENT<T>`, `ORIGINAL_VERSION<T>` and `DV_INTERVAL<T>`.
- **Naming.** Classes and properties use PascalCase.
- **Mutability.** RM objects are mutable classes, but they are mutated only inside builders and deserializers. Callers receive finalized objects.
- **Collections.** Lists are `List<T>?` and are null when absent.
- **Temporal values.** These keep the original lexical ISO 8601 string. openEHR-aware parsing (partial precision, optional offset) happens on demand.
- **Registry.** The generator also emits a reflection-free `RmTypeRegistry`: type name to CLR type, attribute metadata, factories, and getter and setter delegates.
- **Validation.** `RmValidator` checks mandatory attributes and essential invariants.

**2. Canonical JSON.**
- **Writing.** Always emit `_type`. Omit nulls and empty lists. Order attributes as the RM defines them.
- **Reading.** Accept any present `_type`. A missing `_type` means the static type, and is an error for abstract types.
- **Temporal strings.** These round-trip byte for byte.
- **Golden fixtures.** The CNF canonical JSON compositions are the golden fixtures.

**3. Templates.**
- **Parsing.** Parse OPT 1.4 XML in both the `http://schemas.openehr.org/v1` and `v2` namespaces into a constraint tree with term definitions, and look nodes up by archetype path.
- **Validation.** The composition-vs-template validator checks:
  - the RM type, `archetype_node_id` and `archetype_details` against the OPT;
  - occurrences, existence and cardinality;
  - primitive constraints: strings, integers, reals, booleans and dates;
  - `C_CODE_PHRASE`, `C_DV_QUANTITY` and `C_DV_ORDINAL`.

  It returns issues by path. Commit fails with 422 when it finds errors.
- **Unsupported constraints (parent decision).** In v0.1, an `unsupported-constraint` issue from `TemplateValidator` must reject the composition commit with HTTP 422 and the validation issues.
- **Deferred.** Web templates and the FLAT and STRUCTURED formats are deferred.

**4. Archetype paths and composition construction.**
- **Parser.** Handles archetype-id, at-code, `name/value` and position predicates, relative paths and `..`.
- **Reader.** Returns scoped selections over the typed RM.
- **Composition builder.** Construction is separate from path assignment.
  - **Construction context.** The caller supplies the composer, subject, language, territory, category, start time, setting and template id. The builder never invents clinical values.
  - **Skeleton.** The OPT supplies each node's RM type, `archetype_node_id`, `name` and `archetype_details`. Where the OPT allows more than one type, the builder needs a type hint and raises an error without one.
  - **Occurrence handles.** These bind repeated nodes, so values for the same repetition land in one node.
  - **Finalization.** `Finalize()` completes mandatory attributes from the context and validates them. A missing source for a mandatory attribute is an error that names the path.
- **Commit validation (parent decision).** Success from `CompositionBuilder` does not establish template validity. Every composition commit must run `RmValidator` for RM checks and `TemplateValidator` against the applicable OPT before storing the composition.

**5. Versioning and the openEHR REST API.**
- **Path prefix.** Routes live under `/tenant/{tenantId}/openehr/v1`. In single-tenant mode, `/openehr/v1` is also accepted. Tenant 0 is reserved and never exposed.
- **CONTRIBUTIONs.** Every write is a CONTRIBUTION. A direct `POST`, `PUT` or `DELETE` creates a one-version contribution. The default `change_type` is 249 for `POST`, 251 for `PUT` and 523 for `DELETE`, and the default lifecycle state is 532.
- **Versioning.**
  - Uids are `OBJECT_VERSION_ID` values of the form `uuid::system_id::N` (trunk only).
  - `system_id` is configured per tenant.
  - `COMPOSITION.uid` copies the version uid.
- **Concurrency.** Optimistic, using `If-Match` against the latest version uid. A mismatch returns 412, and the `ETag` carries the latest version.
- **v0.1 endpoints (CORE profile):**
  - `OPTIONS /`.
  - Template provisioning: `POST`, list and get for `/definition/template/adl1.4`, with XML get.
  - EHR: `POST /ehr`, `PUT /ehr/{id}`, `GET /ehr/{id}`, and `GET /ehr?subject_id&subject_namespace`.
  - EHR_STATUS: get, get by version and `PUT`, plus `versioned_ehr_status`.
  - COMPOSITION: `POST`, `GET` (latest, by version, `version_at_time`), `PUT` and `DELETE`, plus `versioned_composition`, its `revision_history` and its versions.
  - CONTRIBUTION: `POST` and `GET`.
  - Ad-hoc queries: `GET` and `POST /query/aql`.
- **Headers and statuses.**
  - `Prefer`, weak `ETag`, `Location` (on a create, and on an EHR_STATUS or COMPOSITION update, whether the answer is 200 or 204; not on a delete), `Last-Modified`, and the `openehr-version` and `openehr-audit-details` headers (with legacy names accepted).
  - Status codes follow the spec: 400, 404, 406, 408 (a query stopped by its time limit), 409, 412, 415 and 422.
- **Error bodies.** `{message, code, errors[]}`.
- **Formats.** Canonical JSON only in v0.1. XML, FLAT, STRUCTURED, DIRECTORY, tags, stored queries and admin endpoints are deferred.

**6. Storage (SQL Server).**
- **Tables.** Every table carries `TenantId`, and a resolver allows per-tenant connection strings, as Ignixa does. The tables are:
  - `Ehr`;
  - `VersionedObject` (kind: composition or ehr_status);
  - `ObjectVersion`, holding the canonical JSON of the data, the audit fields, the lifecycle state and the `IsLatest` flag;
  - `Contribution`;
  - `Template`, holding the OPT XML and the parsed metadata;
  - `Node`, the node index described below.
- **Node index.** Each stored COMPOSITION version produces one row per LOCATABLE node. A row records the ordinal, the parent ordinal, the ancestor-path key, `archetype_node_id`, `rm_type`, the archetype path, and the node's own JSON fragment. The rows support AQL `CONTAINS` and path resolution.
- **Transactions.** A contribution is one SQL transaction covering versions, contribution rows and node rows.
- **Schema deployment.** Schema scripts are deployed by a versioned schema deployer that mirrors Ignixa's `SchemaDeployer`. Local tests use LocalDB, and CI uses a SQL Server service container.

**7. AQL subset (v0.1).**
- **Parser.** Hand-written from the AQL 1.1 specification text. The CC BY-SA grammar is used only as a reference while testing and is not vendored.
- **Supported language:**
  - `SELECT` of paths, with aliases and `DISTINCT`;
  - `FROM EHR [e] [ehr_id/value=...] CONTAINS COMPOSITION c [CONTAINS ...]`, with archetype predicates, `AND` and `OR` across containment;
  - `WHERE` with comparisons, `AND`, `OR`, `NOT`, `EXISTS`, `LIKE` and `matches {…}`;
  - parameters `$name` and the implicit `ehr_id`;
  - `ORDER BY`;
  - `LIMIT` and `OFFSET`;
  - `COUNT` and `MIN`/`MAX`.
- **Rejected input.** Anything outside the subset is rejected with a 400 that names the kind of construct, by one fixed sentence per kind and never the query text. The answer adds `unsupportedFeature` when the executor lets the feature be named.
- **Compilation.** The SQL Server compiler translates `CONTAINS` to node-index joins and paths to `JSON_VALUE` over node fragments. Query values are always bound as SQL parameters, never concatenated into the query text.
- **Results.** Results use the `RESULT_SET` JSON shape. The in-memory store returns 501 for AQL.

**8. Data types (C-DT).**
- **Contract.** Converters implement the IG's field tables and return `ConversionResult<T>(Value, Fidelity, Issues)`.
- **FHIR side.** Values use `FhirValue(FhirType, FhirVersion, JsonNode Value, JsonObject? PrimitiveElement)`.
- **Policy options.** Choices the IG leaves open are configurable options.
- **Fixtures.** The IG and RI commits are pinned, and the RI fixtures are golden tests.
- **Versions.** R4 is the primary target. R5 is supported only where the output differs.

**9. FHIR Connect.**
- **Loading.**
  - YamlDotNet reads the files, and the vendored v1.0.0 JSON Schemas validate them.
  - Effective mappings are built by merging the `add`, `append` and `overwrite` extension methods.
  - A published feature matrix lists what is supported. Unsupported executable constructs are rejected at load time.
- **openEHR → FHIR.**
  - The path reader and `openehrCondition` select the source data.
  - A schema-aware FHIR target writer produces the output. It supports dotted paths, `ofType`/`as` choice naming, and `where(path='literal')` as a discriminator that both selects and creates.
  - `followedBy` iteration binds repetitions.
- **FHIR → openEHR.** `Ignixa.FhirPath` reads the source over `ResourceJsonNode.ToElement(schema)` with the `Ignixa.Specification` R4 schemas. `fhirCondition` filters it, and the composition builder writes the composition.
- **Results.** Every result carries issues, each `fatal` or `warning`.
- **Pinning.** The grammar version and the mapping-lib commit are pinned.
- **v0.1 coverage.** v0.1 ships one R4 vertical slice: blood pressure, mapping `Observation` to `OBSERVATION.blood_pressure.v2`. It adds one lab-result case for repetition and slots.

**10. FHIR integration in the server.**
- **Operations.** Under `/tenant/{tenantId}/fhir-connect`:
  - `POST $toopenehr`, a pure transform;
  - `POST $tofhir` for a composition, or for a `uid` plus `ehr_id` that the server loads itself;
  - `POST $commit`, which transforms and stores locally.

  All three follow the RESTful IG 0.1.0 R4 `Parameters` and `Bundle` shapes.
- **Mappings and templates.** Loaded at startup from a configured bootstrap folder for each tenant, with an admin reload endpoint.
- **Subject linkage.**
  - A FHIR Patient becomes `EHR_STATUS.subject.external_ref`, with `namespace` set to the configured FHIR source base URL plus the tenant, and `id` set to the Patient's logical id.
  - `GET /ehr?subject_id&subject_namespace` resolves the EHR. When none exists, the transform creates one.
  - A unique constraint on `(tenant, namespace, id)` guards linkage, and a create race is resolved by re-reading.
  - A Bundle must have a single subject. A conflicting `context.patient` is rejected.
- **Identity.**
  - A source version receipt records `(SourceEndpoint, Tenant, ResourceType, LogicalId, VersionId)`, with state `Committed` or `Failed`.
  - An association maps the source logical identity to the composition's versioned-object uid.
  - Compositions carry `FEEDER_AUDIT.originating_system_item_ids` with the source identity.
  - Exported FHIR ids are deterministic hashes of the versioned-object uid, the mapping name and the occurrence key.
- **Commit.** `$commit` and the sync job store the composition version, contribution, node rows, receipt, association and checkpoint in **one SQL transaction**. This makes them exactly-once locally.
- **Sync job.** A background job polls a configured Ignixa FHIR source.
  - **Window.** Bounded window: `[checkpoint - overlap, now - skew)`, read with `_history?_since&_until&_count`. It consumes every `next` page before it advances the checkpoint.
  - **Deduplication.** Receipts deduplicate versions.
  - **Update model.** Latest-aggregate: each source logical resource maps to one composition, and changes become new versions with `PUT` semantics.
  - **Deletes.** Configurable: `delete` or `ignore`.
  - **References.** Referenced Patients are hydrated by read.
  - **Failures.** Poison receipts are marked `Failed` after N attempts and surfaced through metrics and an admin endpoint.
  - **Prerequisite.** Ignixa's `_since`/`_until` support is verified before relying on it.
- **Auth.**
  - `OPTIONS /`, the system information endpoint, is anonymous per the openEHR REST spec (`security: []`). Protected inbound endpoints, including admin and reload endpoints, require JWT bearer authentication unless `LocalDemo` is enabled. `LocalDemo` is Development-only and supplies a fixed `local-demo` principal.
  - In `MultiTenant` mode with JWT bearer authentication, an authenticated caller's token must name the route tenant in the claim configured by `OpenEhr:Authentication:TenantClaim` (default `tenant_id`). A missing claim or no exact match returns 403 before tenant existence is checked. `SingleTenant` and `LocalDemo` skip the tenant claim check; `SingleTenant` does not exempt protected endpoints from authentication.
  - Outbound credentials to Ignixa FHIR come from configuration and are never logged.

### Licensing

- **Repository licence.** MIT. Vendored material is inventoried artifact by artifact. Each `vendor/<source>/` folder has the upstream `LICENSE` or `NOTICE`, plus a `SOURCE.md` listing each file's upstream repository, commit, path, licence and any modifications.
- **Licences of vendored sources:**

  | Source | Licence |
  |---|---|
  | openEHR BMM, schemas, XSDs, CNF tests and data | Apache-2.0 |
  | FHIR Connect schemas and mapping-lib `model/` files | Apache-2.0 |
  | openFHIR test fixtures | Apache-2.0 (Better Ltd) |
  | HL7 RI fixtures | CC0 |

- **CC BY-SA content.** CKM-derived OPTs keep their CC BY-SA notice, and that notice applies to their derivatives.
- **Not vendored:**
  - mapping-lib `projects/**/resources`;
  - unlicensed sources such as `ppazos/openehr-conformance-verification`;
  - the AQL grammar.
- **Generated code.** C# generated from BMM is MIT. It sits under `Generated/`.

## Consequences

- **What .NET gains.** A pure .NET openEHR CDR on SQL Server, with FHIR integration built in: CORE conformance, plus an AQL subset.
- **Cost and risk.** This is much larger than a bridge. The main risks are the AQL-to-SQL compiler and the node index. Conformance is measured with the official CNF suite rather than claimed.
- **Draft specs.** The data-type IG and FHIR Connect are drafts. Policies are therefore configurable, and every upstream source is pinned.
- **Deferred to later milestones:**
  - FLAT and STRUCTURED formats and web templates;
  - canonical XML;
  - DIRECTORY, tags and stored queries;
  - the rest of AQL;
  - the demographic API;
  - ADL2;
  - reverse sync (openEHR to Ignixa FHIR).

## Appendix A: Cross-owner contracts (revision 2)

The owning author may refine names and add members. A semantic change needs a new contract revision from the coordinator.

**C-REPO@2 (repository conventions)**
- **Projects.** Namespaces are `Ignixa.OpenEhr.*` and the target framework is `net11.0` (`net10.0` until 2026-12-30).
- **Packages.** `Directory.Packages.props` pre-declares the planned packages. New versions are added by the scaffold owner on request.
- **Solution.** `All.slnx` belongs to the scaffold owner. New projects are added through a change request.
- **Tests.** Each library has `test/Ignixa.OpenEhr.<Lib>.Tests`. Tests use xUnit, Shouldly and NSubstitute, and follow the `GivenContext_WhenAction_ThenResult` naming.
- **Vendored files.** These go under `vendor/<source>/`, with a `SOURCE.md`.

**C-RM@1 (`Ignixa.OpenEhr.Rm`)**
- **Types.** One CLR type per RM class, with PascalCase names and properties.
- **Generics.** Closed CLR generics: `History<TItemStructure>`, `Event<T>`, `OriginalVersion<T>` and `DvInterval<T>`.
- **Collections.** `List<T>?`.
- **Temporal types.** These expose `string Value` plus parsing that is aware of partial precision.
- **Registry.** `RmTypeRegistry` resolves RM type names, including generic forms such as `DV_INTERVAL<DV_QUANTITY>` and `HISTORY<ITEM_TREE>`, to an `RmTypeInfo`. An `RmTypeInfo` carries:
  - the RM name;
  - the CLR type;
  - whether the type is abstract;
  - its ancestors;
  - `Create()`;
  - its attributes, inherited ones included. Each attribute has its RM name, declared RM type, a container flag, a mandatory flag, and `Get(object)` and `Set(object, object?)`.
- **Identifiers.** `ObjectVersionId` parses and formats.
- **Validation.** `RmValidator.CheckMandatory(object)` returns the paths that violate a rule.

**C-JSON@1 (`Ignixa.OpenEhr.Serialization`)**
- **API.** `OpenEhrJson.Serialize(object)` and `Deserialize<T>(string|Utf8)`, plus `JsonSerializerOptions` for embedding.
- **Rules.** Those in decision 2.
- **Errors.** Errors report the JSON path.

**C-OPT@1 (`Ignixa.OpenEhr.Templates`)**
- **Parsing.** `OperationalTemplateParser.Parse(Stream)` returns an `OperationalTemplate` with `TemplateId`, `Concept`, `Language` and `Definition` (a `CArchetypeRoot`).
- **Node types.** `CObject` constraints (`CComplexObject`, `CArchetypeRoot`, `ArchetypeSlot`, `CPrimitiveObject`, `CCodePhrase`, `CDvQuantity` and `CDvOrdinal`) have `RmTypeName`, `NodeId`, `Occurrences` and `Children` (the constrained attributes). `CAttribute` is a separate attribute constraint with `RmAttributeName`, `Existence`, `Cardinality` and its own `Children` (the allowed `CObject` constraints).
- **Lookups.**
  - `TermText(root, atCode, language)` returns a term's text.
  - `FindByPath(string)` returns all alternatives at that path.
- **Validation.** `TemplateValidator.Validate(Composition, OperationalTemplate)` returns issues, each with a path.

**C-PATH@1 (`Ignixa.OpenEhr.Paths`)**
- **Parsing.** `ArchetypePath.Parse` produces an immutable AST.
- **Reading.** `PathReader.Select(object root, ArchetypePath)` returns `RmSelection` values: the node, its RM type, its parent and the path that reached it.
- **Building.** `CompositionBuilder(OperationalTemplate, ConstructionContext)` provides:
  - `Bind(ArchetypePath, OccurrenceKey?)`, which returns an `OccurrenceHandle`;
  - `SetValue(handle, relativePath, value, rmTypeHint?)`;
  - `Finalize()`, which returns `BuildResult(Composition?, Issues)`.

**C-AQL@1 (`Ignixa.OpenEhr.Aql`)**
- **Parsing.** `AqlParser.Parse(string)` returns `AqlParseResult(AqlQuery?, Issues)`.
- **AST.** `AqlQuery` holds `Select` (columns, each with a path or aggregate, an alias and a `DISTINCT` flag), `From` (a containment tree of class expressions with variables and archetype predicates, joined by `AND` and `OR`), `Where` (a boolean expression tree), `OrderBy`, `Limit` and `Offset`.
- **Parameters.** These are AST nodes.
- **Unsupported constructs.** These produce issues that name the construct.

**C-DT@1 (`Ignixa.OpenEhr.Fhir.DataTypes`)**
- **Values.** `FhirValue` and `ConversionResult<T>(Value, Fidelity, Issues)`. An issue has a path, a severity (`fatal` or `warning`), a ledger row and a message.
- **Conversion.** `IDataTypeConverter` exposes `ToFhir(object dv, targetFhirType, options)` and `ToOpenEhr(FhirValue, targetRmType, options)`.

**C-FC@1 (`Ignixa.OpenEhr.FhirConnect`)**
- **Loading.** `FhirConnectRepository.Load(...)` returns any load issues.
- **Engine.** `FhirConnectEngine` provides:
  - `ToFhir(Composition, templateId, ToFhirContext)`, which returns `FhirConnectResult<JsonObject>` (a Bundle);
  - `ToOpenEhr(ResourceJsonNode, templateId, ConstructionContext)`, which returns `FhirConnectResult<Composition>`.

**C-DOMAIN@1 (`Ignixa.OpenEhr.Domain` storage ports, owned by the Application author and implemented by the DataLayer authors)**
- **Ports.** `IEhrStore`, `IVersionedObjectStore` (get latest, get by version, get at time, revision history), `IContributionStore`, `ITemplateStore`, `ISubjectLinkStore`, `IIngestionStore` (receipts, associations, checkpoints) and `IAqlExecutor`.
- **Transactions.** `IOpenEhrUnitOfWork.CommitAsync(ContributionWrite, IngestionWrite?)` applies a contribution atomically. The contribution is made up of versions, the contribution itself and node rows. An optional ingestion write can be included.
- **Precondition failures.** `VersionConflict` and `NotLatest` are typed results.
- **Tenancy.** Every port method takes a `TenantId`.

**C-API@1 (Application to Api)**
- **Handlers.** The Api calls Medino requests only, such as `CreateEhr`, `CommitComposition` and `ExecuteAql`.
- **Results.** Each handler returns a result union that the Api maps to HTTP status codes, headers and error bodies.

## Appendix B: Milestone acceptance (v0.1)

1. **CI.** CI on `main` builds with warnings as errors and runs the unit tests. SQL integration tests run against a SQL Server service container.
2. **Canonical JSON.** Every vendored CNF canonical JSON composition round-trips with semantic JSON equality, and temporal strings stay byte-equal.
3. **Templates.**
   - Every CNF `valid_templates` OPT parses.
   - The validator accepts the CNF valid compositions for their templates.
   - It rejects deliberately broken variants with issues that name the path.
4. **HL7 data types.** The vendored HL7 RI fixture pairs pass for the implemented types.
5. **FHIR Connect.**
   - Every mapping-lib v1.0.0 `model/` file at the pinned commit either loads or is rejected for a documented feature-matrix reason.
   - Blood pressure round-trips: an R4 `Observation` becomes a stored composition and comes back as a semantically equal `Observation` on the mapped fields.
   - The lab case covers repetition and slots.
6. **Server, CORE.** The official CNF Robot suites for template provisioning, EHR, EHR_STATUS, COMPOSITION and CONTRIBUTION pass against the server, or each failure is recorded as a named exception with a reason. Tenant 0 is unreachable.
7. **AQL.** The supported subset runs on SQL Server with tests, including a parameterized query, a multi-level `CONTAINS`, and `ORDER BY` with `LIMIT`. Unsupported constructs return 400.
8. **FHIR integration.**
   - `$toopenehr`, `$tofhir` and `$commit` work.
   - Subject linkage works.
   - The sync job ingests a blood-pressure `Observation` POSTed to an Ignixa FHIR server into a composition that an AQL query finds. A re-run creates no duplicates.
   - This is all exercised in `deploy/` with docker compose and E2E tests.
9. **Docs.** This ADR, a getting-started guide, a conformance report and the FHIR Connect feature matrix.

## Alternatives considered

- **A bridge to EHRbase (revision 1).** Rejected by the human in favour of a native Ignixa openEHR server.
- **openEHR APIs over the Ignixa FHIR database (C).** Rejected. Either data model would lose information.
- **Depending on `dotnet-openehr-sdk` or `dotnet-fhirconnect`.** Rejected. Both are unpublished and maintained by one person, and they would bypass Ignixa's FHIRPath.
- **Porting openFHIR's FLAT pipeline.** Rejected. It would need web templates first. The typed-RM builder avoids that.
- **Generating the AQL parser from the official grammar.** Rejected because of the CC BY-SA licence. The parser is hand-written instead.
- **PostgreSQL JSONB, as EHRbase uses.** Rejected. We chose SQL Server to match Ignixa's expertise.
