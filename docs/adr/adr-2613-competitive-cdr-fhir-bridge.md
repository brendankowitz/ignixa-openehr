# ADR 2613: From v0.1 to a competitive openEHR CDR with a comprehensive FHIR bridge

**Status**: Accepted (revision 1)
**Date**: 2026-12-17
**Deciders**: @brendankowitz (objective); coordinator (engineering decisions within it)
**Extends**: [ADR 2612](adr-2612-ignixa-openehr-architecture.md) (v0.1). ADR 2612's decisions stand unless this ADR revises them.

## Intent

The human set a new baseline objective on 2026-12-17: Ignixa openEHR must become a *competitive*
openEHR server with a *comprehensive* FHIR bridge.

- **Competitive** means a buyer comparing it with EHRbase (open source) or Better Platform
  (commercial) finds no table-stakes gap for building clinical apps on it.
- **Comprehensive** means it goes beyond blood pressure and lab, and beyond one-way polling from
  one server type. It covers a recognised clinical data set in both directions, works with any
  conformant FHIR R4 server, and can answer FHIR queries over openEHR data.

**Who it is for.** Two audiences:

- Teams building openEHR clinical apps and forms. They use web templates and FLAT/STRUCTURED, and
  they lean heavily on AQL.
- Integration teams who must keep FHIR and openEHR consistent without hand-written glue.

**Why now.** v0.1 (main `efc4633d`) proved the architecture. The ADR 2612 Appendix B criteria
pass, CNF CORE shows 0 failures, and the live compose E2E passes. Its deferred list is now the
gap list.

## Where v0.1 stands

v0.1 already provides the following.

**openEHR**
- ITS-REST CORE endpoints, canonical JSON only:
  - definition: ADL 1.4 upload and get;
  - EHR, EHR_STATUS, COMPOSITION, CONTRIBUTION;
  - versioned objects.
- An AQL subset on SQL Server:
  - parameters, multi-level CONTAINS, ORDER BY and LIMIT;
  - unsupported constructs answer 400.
- Multi-tenancy.
- The InMemory and SQL Server stores, with SQL schema v4.

**FHIR integration**
- FHIR Connect v1.0.0 in both directions, through `$toopenehr`, `$tofhir` and `$commit`.
- Patient→EHR subject linkage.
- A hosted one-way polling sync from an Ignixa FHIR server, for blood pressure and lab only.
  - It has fail-closed receipts and a failed-receipts admin endpoint.

**Gaps**

The CNF CORE run has 125 of its 265 tests under 19 distinct named exceptions (137 pass, 3 are
skipped, 0 fail; see the [conformance report](../conformance-report.md)). The registry's 21 entries
also include NE-011, which is harness configuration with no tests, and NE-012, which records the 3
skips. The server-side ones are:
- canonical XML and the non-canonical formats (NE-003, NE-014, NE-015);
- template re-upload (NE-010, NE-013);
- DIRECTORY (NE-023);
- the ehr_id status code on versioned EHR_STATUS reads (NE-008): a malformed `ehr_id` answers 400
  where the test expects 404.

NE-011 is harness configuration (the runner enables a compatibility setting so the CNF
`create new EHR` keyword works). It is not a server-side exception, and no test is under it.

The rest are upstream placeholders, EHRbase-specific assertions and fixture defects.

## Competitive baseline (research 2026-12-17; sources are listed at the end of this ADR)

- **openEHR ITS-REST 1.1.0** was released on 2026-07-19. Better CDR 5.0 claims to follow it,
  including item tags, the Admin API and the simplified formats. EHRbase documents 1.0.2.
- **EHRbase** (open source, PostgreSQL) has:
  - canonical JSON, FLAT/STRUCTURED and web templates. A third-party report says its FLAT
    behaviour and its docs disagree, so being spec-exact is a differentiator;
  - DIRECTORY, stored queries, experimental tags, an Admin API and the `OPTIONS` conformance
    statement;
  - AQL with DISTINCT, aggregates, functions, OR in CONTAINS, and AND/OR/NOT, LIKE and MATCHES in
    WHERE. It has **no NOT in CONTAINS**;
  - ATNA audit, multi-tenancy (Keycloak-bound) and ABAC as enterprise plugins;
  - no FHIR bridge: it was archived in 2024.
- **Better Platform** splits an openEHR CDR from a FHIR operational repository. It adds Studio
  (form and AQL builders), ABAC, hybrid semantic search and an MCP server.
- **openFHIR** is a stateless FHIR Connect engine, not a data repository.
  - It supports FHIR STU3, R4, R4B and R5.
  - It translates FHIR search to AQL and serves FHIR only through a HAPI or Firely plugin.
  - It ships an IPS/EHDS demo.
  - Kafka queue integration, terminology, mapping insights and RBAC are enterprise-only.
- **IPS v2.0.1 (R4):**
  - Required sections: problems, allergies, medication summary.
  - Recommended sections: immunizations, results, procedures.
  - Supporting resources: Organization, Practitioner, PractitionerRole, DocumentReference.

**Where Ignixa can win:**
- One product with the CDR, the FHIR facade, the mappings and two-way sync, with no plugin
  servers and no enterprise gating.
- SQL Server and .NET.
- Tenancy without Keycloak.
- Published, reproducible SQL Server benchmarks with the workload, hardware and data sizes
  documented. EHRbase already publishes [load-test results](https://ehrbase.github.io/ehrbase-load-test/).
- Spec-exact ITS-REST 1.1.0 formats.

## Goals

The objective is divided into four milestones. Each milestone is a set of product PRs to `main`,
and each closes with integrated acceptance at the main head.

### M1 (v0.2): developer adoption, so apps and forms can be built on it

1. **Simplified Data Templates (SDT).**
   - Web template generation from an OPT: `GET /definition/template/adl1.4/{id}` with
     `Accept: application/openehr.wt+json`.
   - The FLAT and STRUCTURED composition formats, for both reading and writing, on the composition
     and contribution endpoints. They follow the openEHR SDT specification and ITS-REST media
     types and header-only negotiation, as clarified in the C-API@2 erratum below.
2. **Canonical XML** for every RM type the API accepts or returns. The XSDs come from the openEHR
   ITS-XML release. RAW_XML and TDD are not part of M1.
3. **Template lifecycle.**
   - Re-upload behaviour as CNF expects.
   - An admin path to replace or delete a template that no data references.
   - ADL 1.4 template listing with metadata.

   **Erratum (2026-12-28), agreed by the project owner on 2026-12-30.** "Re-upload behaviour as CNF expects" cannot be met as written:
   - ITS-REST 1.1.0 requires `409 Conflict` when a template with the same `template_id` already exists,
     identical content included (`definition_template_adl1.4_upload` in the
     [published Definition OpenAPI](https://specifications.openehr.org/releases/ITS-REST/Release-1.1.0/computable/OAS/definition-validation.openapi.yaml)).
   - CNF contradicts itself: the `upload_opt-valid_opt_twice_conflict` suite expects that 409, while
     `Removed Optional Elements` expects 201 for a different, unreferenced OPT under an existing id
     (NE-010), and some preconditions expect 201 for an identical re-upload (NE-013).

   The default is therefore 409. The erratum retains NE-010 and NE-013 as cited upstream CNF defects.
4. **ITS-REST 1.1.0 completeness.**
   - DIRECTORY (FOLDER) as a versioned object, with `If-Match` and RM validation.
   - Stored queries, under `definition/query`: store, list, get, and execute by qualified name and
     version.
   - Item tags (ITEM_TAG, new in EHR API 1.1.0).
   - The Admin API, including physical delete of an EHR and its history or of a composition, for
     GDPR. Physical delete is distinct from logical deletion and is always audited.
   - The System API `OPTIONS` conformance statement.
   - Template `/example` data generation.
   - AQL guardrails: a default and a maximum `LIMIT`/fetch, applied to both ad-hoc and stored
     queries.
5. **AQL breadth**, to AQL 1.1 as far as is practical:
   - CONTAINS with AND and OR. NOT is optional, because EHRbase lacks it too;
   - NULL and literals in SELECT;
   - WHERE with AND, OR, NOT, EXISTS, LIKE and MATCHES;
   - aggregates (COUNT, MIN, MAX, AVG and SUM) and DISTINCT;
   - string, temporal and arithmetic functions;
   - TOP/LIMIT/OFFSET;
   - VERSION and VERSIONED_OBJECT queries, including all versions;
   - EHR and composition metadata paths;
   - canonical RM object projection, as defined in the
     [addendum of 2026-12-28](#addendum-2026-12-28-aql-object-projection-in-m1).

   This runs on SQL Server with indexes good enough for population queries (see M3 for numbers).
   Unsupported constructs keep answering 400 with a named reason.
6. **Conformance.** CNF server-side named exceptions go to zero, except those kept with a
   primary-spec citation, and the CNF suites beyond CORE
   that cover what M1 adds are added (STANDARD profile: AQL, DIRECTORY, simplified formats) where
   upstream provides them. For tests that upstream marks as unfinished, see the erratum of 2026-12-30
   under [M1 acceptance](#m1) item 4.

### M2 (v0.3): a comprehensive FHIR bridge

1. **Generic FHIR source and target.** Sync works with any FHIR R4 server that supports
   `_history`, such as Ignixa, HAPI FHIR and Azure Health Data Services. It is not limited to
   Ignixa. The E2E suite runs against at least Ignixa and HAPI.
2. **Reverse sync (openEHR → FHIR).**
   - Committed compositions in a configured template set are mapped with `$tofhir` semantics and
     written to the configured FHIR server.
   - The write goes through a transactional outbox: the outbox row is written in the commit
     transaction, so nothing is lost. Delivery is at-least-once, not exactly-once. Target writes
     are idempotent (conditional create or update keyed by stable ids, version-aware), so a
     redelivery produces no duplicate resources.
   - Updates and deletes propagate. *Proposed change:* a delete normally retires the FHIR resource
     instead of deleting it; see question O1 in the [addendum](#addendum-2026-12-30-m2-design-after-the-target-and-ips-probes).
   - It is loop-safe with forward sync: FEEDER_AUDIT and FHIR `meta.source` provenance stop an
     echo.
3. **Event-driven forward sync** where the source supports R4B/R5 topic-based Subscriptions (via
   the R4 backport IG), with `_history` polling as the fallback. Ignixa has no Subscriptions
   (ADR 2612), so for Ignixa polling stays the mechanism.
   - Both directions get a queue abstraction with a dead-letter area and bounded retries, which
     generalises v0.1's receipts.
   - The first transport is in-process plus SQL. A broker adapter (Azure Service Bus or Kafka) is
     a follow-up.
   - Operations return partial-success OperationOutcome responses, as openFHIR does.
4. **Clinical coverage: the International Patient Summary (IPS) set** of FHIR Connect mappings
   and OPTs, in both directions:
   - AllergyIntolerance, Condition, MedicationStatement and MedicationRequest, Immunization,
     Procedure, Observation (the vital-signs panel, labs, social history), DiagnosticReport,
     Encounter;
   - the Patient demographics needed for linkage.

   Archetypes come from CKM. The licence obligations are below.
5. **FHIR Connect parity.**
   - The constructs v0.1 rejects are implemented where the spec defines them.
   - Every mapping in the vendored mapping-lib corpus loads, or is rejected for a reason the
     specification gives.
6. **A FHIR read and search facade over openEHR data.**
   - `GET /fhir/{Type}/{id}` and a defined search-parameter subset for the IPS resource types.
   - Each request is answered by translating to AQL and mapping the results with `$tofhir`, with
     no copy of the data.
   - Results are read-only and paged.
   - It also serves IPS `Patient/$summary`.
   - FHIR R4 is required. R4B and R5 are M4.
7. **Terminology.** A terminology port (C-TERM) that the mappings use for code translation and
   validation. It is a small interface in Core that FhirConnect depends on. Application or
   infrastructure code implements it.
   - It is backed by a configured FHIR terminology server (`$translate`, `$validate-code`,
     ConceptMap).
   - A local ConceptMap file is the offline fallback.
8. **Bulk.**
   - FHIR `$export` (bulk NDJSON) of openEHR data mapped to FHIR.
   - A bulk import of FHIR NDJSON into openEHR, through the same receipts and fail-closed rules as
     sync.

### M3 (v0.4): production readiness

1. **Authorization.**
   - OAuth2/OIDC with SMART on FHIR v2 scopes, mapped onto the openEHR resources
     (`patient/`, `user/`, `system/`).
   - A policy hook for attribute-based access control: tenant, EHR, template and composer.
   - Consent checks for the FHIR facade and export.
2. **Audit.**
   - Every read, write, query and admin action records an audit event as FHIR AuditEvent,
     following IHE BALP.
   - Audit events can be queried by administrators.
   - Audit records never contain clinical payloads or secrets.
3. **Performance.**
   - A repeatable benchmark harness in the repo.
   - Published numbers for commit throughput, AQL p50/p95 on representative population queries,
     and FHIR facade latency, at 1M and 10M compositions on SQL Server.
   - Fixes for the hot spots it finds.
4. **Operations.**
   - A Helm chart.
   - Documented high availability: a stateless web tier, SQL Server HA, and the single sync runner
     per tenant enforced by a SQL lease, which replaces F171's operator rule.
   - Backup and restore.
   - Zero-downtime schema migrations.
5. **Security.**
   - Close the v0.1 hardening follow-ups that the follow-up list marks M3 (F231 build context and
     F189 among them).
   - A `deep` threat audit, which needs the human's yes.
   - An external penetration test. Only the human can commission it, so it is recorded as a human
     action.

### M4 (v1.0): breadth

1. ADL2/OPT2 templates, through the Templates library and the API.
2. Demographics. The decision recorded here: FHIR Patient/Person/Practitioner is the demographic
   master, with an openEHR demographic API facade over it, so there are not two demographic
   stores. This gets its own design addendum before work starts.
3. A PostgreSQL storage provider, alongside SQL Server, behind the same store contract.
4. FHIR R5 for the bridge and the facade. R6 follows when it is published.
5. Tooling differentiators:
   - an AQL console and a mapping tester in the docs site or an admin UI;
   - mapping-state export/import with versioning;
   - an MCP server over the CDR and the facade, gated by the M3 authorization.

   Each gets an addendum.

## Non-goals and anti-goals

**Non-goals**
- Deployment to any hosted environment.
- Changes to the ignixa-fhir repository. A Subscriptions engine for Ignixa would be a separate
  proposal there.
- An archetype or template authoring tool, or a form builder.
- HL7 v2 or CDA ingestion.

**Anti-goals.** Any of these would make the work a failure even if every feature exists:
- dropping or altering clinical data silently, in any direction (AGENTS.md);
- a competitive number reached by weakening a v0.1 guarantee: fail-closed receipts, subject-link
  identity, tenant isolation, or redaction;
- a runtime dependency on EHRbase, openFHIR or Better.

## Constraints

- .NET 11, the Ignixa NuGet packages, SQL Server first, and the existing project layout and
  ownership areas.
- **Licences.**
  - CKM archetypes are CC-BY-SA 3.0. Vendored OPTs and archetypes keep their attribution and
    licence file, and templates we derive from them are shared alike.
  - The AQL ANTLR grammar stays out of the codebase (ADR 2612).
  - No GPL code.
- **Test oracle (new decision).** EHRbase (Apache-2.0) may be run locally, in docker, as a
  *differential oracle* for web templates, FLAT/STRUCTURED and AQL results.
  - Its outputs are committed as fixtures with their provenance.
  - It is never a runtime or CI dependency.

## Approaches considered

1. **Milestone waves in adoption order: M1 formats and REST first, then the bridge, then
   production.** *Chosen.*
   - Formats and AQL are what decide whether a developer adopts an openEHR server at all.
   - They also unblock the largest CNF gap.
   - The bridge work then builds on a complete server.
2. **Bridge first.** This leads with the differentiator. It was rejected because without
   web templates, FLAT and AQL breadth, nobody builds apps on the CDR, and the bridge has nothing
   to bridge. Bridge workstreams that don't depend on M1, such as the generic FHIR source and the
   IPS mapping authoring, may start in M1's later waves when capacity allows.
3. **Clinical vertical slices,** delivering each IPS area end to end across formats, AQL and the
   bridge. Rejected: it spreads every owner across every slice, and serialises the shared
   foundations (SDT, AQL engine, outbox) behind the first slice.

## Architecture additions

- **`src/Core/Ignixa.OpenEhr.Sdt`** (new project). Web template generation from
  `OperationalTemplate`, and FLAT/STRUCTURED (de)serialization to and from typed RM, which
  reuses the composition builder in `Paths`. It is pure, depends on no Domain code, and has the
  same budgeted parsing discipline as Templates.
- **`Serialization`** gains canonical XML (`RmXml`) beside `RmJson`, with the same
  semantic-equality and byte-exact temporal rules.
- **`Aql`** gains the grammar and AST for the M1 features. The **SQL compiler and executor** in
  `DataLayer.SqlServer` gain the matching translation, the indexes, and query-plan budgets.
- **Domain/Application** gain ports and handlers for:
  - folders (DIRECTORY), stored queries, template lifecycle and physical delete (M1);
  - the outbox, the reverse-sync job and the FHIR facade (M2);
  - the authorization policy and audit sink (M3).

  InMemory implements every port. SQL Server implements them through migrations 0005 onward.
- **Api/Web** gain:
  - the media types and header-only negotiation;
  - the definition/query, directory and admin routes;
  - the FHIR facade routes under `/tenant/{id}/fhir/`;
  - SMART/OIDC authentication and the audit middleware.
- **FhirConnect** gains the remaining constructs, the IPS mapping set, and terminology calls
  through the C-TERM port. The interface lives in Core; Application or infrastructure code
  implements it.
- **Client SDK** gains the new endpoints and formats.
- **deploy/** gains HAPI FHIR as a second source in compose and, in M3, a Helm chart.

## Contracts

Named now. The owning author refines member names, and a semantic change needs a new revision from
the coordinator.

**C-SDT@1**
- `WebTemplate WebTemplateGenerator.Generate(OperationalTemplate, WebTemplateOptions)`.
- `IFlatFormat` / `IStructuredFormat`, each with:
  - `Read(JsonElement, WebTemplate, …) → Composition` plus issues;
  - `Write(Composition, WebTemplate, …) → JSON`.
- Issues use the Templates diagnostic shape: a path, a code and a fixed message.
- Unknown keys are refused, never dropped.

**C-XML@1**
- `RmXml.Read`/`Write` for the RM types `RmJson` covers.
- Canonical namespaces and xsi:type, budgeted parsing (`DepthLimitedXmlReader`), and no DTDs or
  external entities.

**C-AQL@2**
- AST additions for the M1 features.
- An `AqlFeature` enumeration that the compiler declares support against, so the parser and the
  compiler can ship independently and unsupported features still answer 400.

**C-DOMAIN@3** (additive to @2)
- `IFolderStore` (versioned DIRECTORY), `IStoredQueryStore`, and `ITemplateLifecycle`
  (replace/delete only when the template is unreferenced).
- `IPhysicalDelete`: audited, tenant-scoped, and refused while a subject-link association is
  pending.
- Each store declares its capability with a marker, as `IEnforces*` does in v0.1, so an
  unimplemented store answers 501 and never a partial behaviour.

**C-API@2**
- Media types: `application/openehr.wt+json`, `application/openehr.wt.flat+json` and
  `application/openehr.wt.structured+json`, plus `application/xml` for canonical XML. The exact
  strings come from ITS-REST and are verified at implementation.
- **Erratum (2026-12-19, M1-F30).** ITS-REST 1.1.0 negotiates formats by header only:
  `Content-Type` selects the request format (unsupported: `415 Unsupported Media Type`),
  and `Accept` selects the response format (unfulfillable: `406 Not Acceptable`).
  There is no `format` query parameter or query precedence on the ITS-REST routes.
  See [ITS-REST 1.1.0, Simplified Formats](https://specifications.openehr.org/releases/ITS-REST/Release-1.1.0/overview.html#tag/Resources/Data-representation/Simplified-Formats)
  and [Create COMPOSITION](https://specifications.openehr.org/releases/ITS-REST/Release-1.1.0/ehr.html#tag/COMPOSITION/operation/composition_create).
  The CNF `format=FLAT` requests target the EHRbase ECIS URL (NE-015), not ITS-REST.
  We do not expose that compatibility route or accept an ECIS `templateId` query parameter
  for composition writes.
- For a simplified COMPOSITION write whose payload cannot carry the template ID,
  [ITS-REST 1.1.0 specifies `openehr-template-id`](https://specifications.openehr.org/releases/ITS-REST/Release-1.1.0/overview.html#tag/Requests_and_responses/HTTP-headers/openehr-template-id)
  as the canonical request header. Accept `openEHR-TEMPLATE_ID` as the deprecated alias.
  **Ignixa admission policy:** require exactly one value across both names. Missing or
  duplicate values (including supplying both names) return a fixed `400 Bad Request`.

**M2 and M3 contracts** (C-BRIDGE@1 for the outbox and reverse sync, C-FACADE@1, C-TERM@1,
C-AUTHZ@1, C-AUDIT@1) are designed in a short addendum before their wave, once M1's shapes have
settled. C-TERM is a Core interface that FhirConnect depends on; Application or infrastructure
supplies its implementations.

## Acceptance

Every check is observed at the integrated main head of its milestone.

### M1
1. **Web templates.** Every CNF `valid_templates` OPT produces a web template. Generator output
   matches the EHRbase-oracle fixtures for a committed sample of at least 10 templates, using
   semantic JSON equality on the specified fields. Differences are documented per field.
2. **FLAT and STRUCTURED.**
   - Every CNF valid canonical composition converts canonical → FLAT → canonical and
     canonical → STRUCTURED → canonical with semantic equality.
   - The oracle FLAT/STRUCTURED fixtures parse to the same canonical composition.
   - FLAT/STRUCTURED POST, GET and PUT work end to end through the ITS-REST API using
     `Content-Type` and `Accept` as applicable. Unsupported request media types return `415`;
     unfulfillable response media types return `406`. When a template ID header is required,
     a single canonical header or deprecated alias works; under the C-API@2 Ignixa admission
     policy above, missing or duplicate values return a fixed `400`. No ECIS query parameter
     is needed.

   **Erratum (2026-12-30), recommended wording adopted on the project owner's instruction of
   2026-12-30.** A CNF composition is valid here if it is valid against its own template.
   `clinical_content_validation__full.json` is not: its INSTRUCTION, ACTION and OBSERVATION entries
   have archetype ids that its OPT does not contain, and one ELEMENT has another node id, among
   other mismatches. It is refused, and the refusal is pinned by a test. The first reason reported
   for it is not a fixture defect but our own limit: FLAT and STRUCTURED cannot keep root content
   whose order differs from the template order. That limit stays open as F257 and is refused, never
   reordered silently.

3. **Canonical XML.**
   - Every CNF XML fixture parses and validates against the ITS-XML XSDs.
   - JSON ↔ XML round-trips are semantically equal.
   - XML is accepted and returned on every endpoint that serves RM.

   **Erratum (2026-12-30), recommended wording adopted on the project owner's instruction of
   2026-12-30.** The samples in scope are the canonical XML in the CNF Robot test data (20 files) and
   beside the CNF templates (63 files); TDD is out of M1 scope. Each valid sample must validate
   against the ITS-XML XSDs once its v1 namespace URI is mapped to the v2 URI of those XSDs and its
   elements are in schema order. A sample that breaks the schema for any other reason is not valid.
   63 files are valid (18 and 45). Two Robot files are deliberately malformed. The other 18, all
   beside the templates, are named in a test list with the reason and the pinned result: 5 are
   refused by the reader, and 13 are read and written back with their defect unchanged. 54 files, not
   one, write `archetype_details` before `name`; the reader accepts that order and the server always
   writes schema order. The server accepts the mixed form with a basic offset
   (`2019-04-16T21:08:14,127+0000`) on commit and keeps it unchanged, although BASE 1.2.0 defines no
   such form; XML output with such a value does not validate. This is kept for compatibility and
   tracked as F258.

4. **CNF.**
   - Resolve NE-003, NE-008, NE-010, NE-013, NE-014 and NE-023, plus the FLAT, STRUCTURED and
     canonical XML parts of NE-015. NE-015's RAW_XML, TDD and EHRbase ECIS cases remain cited
     exceptions; RAW_XML and TDD are out of M1 scope. Any other exception may be kept only with a
     primary-spec citation and is then recorded as an upstream CNF issue. NE-011 is tracked
     separately as harness configuration. The API author (m1-10a) owns NE-008.

     **Erratum (2026-12-28), agreed by the project owner on 2026-12-30:** keep NE-010 and
     NE-013 as cited upstream CNF defects, not server exceptions (see the erratum under M1 goal 3).
     Under this classification, NE-010 covers the different, unreferenced OPT and its two precondition
     tests move to NE-013.

     **Erratum (2026-12-30), recommended wording adopted on the project owner's instruction of
     2026-12-30.** Tests that upstream itself marks as unfinished (tagged `not-ready`, `future` or
     `TODO`) or that are placeholders are not finished conformance checks. Their exceptions may cite
     the CNF source at the pinned commit instead of a primary specification, and are listed in the
     category `upstream-not-ready`. In CORE the exceptions that use this rule are NE-001, NE-002,
     NE-012 and NE-017 (20 tests). An exception for any other CORE test still needs a primary-spec
     citation. The STANDARD rule below is unchanged. If such a test does make an assertion, its
     exception also states what the server does in that case. Under the STANDARD rule, the
     placeholders in NS-001 and the database dump in NS-003, which asserts nothing about the server,
     count as upstream defects.

   - The re-run shows 0 failures, with pass counts going up by the resolved tests.
   - STANDARD-profile suites that cover M1 features are added and pass, or carry named exceptions
     that are upstream or fixture defects only.
5. **AQL.**
   - The M1 feature list passes on SQL Server.
   - A differential AQL corpus (at least 100 queries over the CNF data) matches the EHRbase-oracle
     result sets.
   - The AQL README lists the remaining unsupported constructs.
6. **REST completeness.**
   - Implemented, with Api, Client SDK, InMemory and SQL tests:
     - stored queries;
     - DIRECTORY;
     - item tags;
     - the Admin API;
     - the `OPTIONS` conformance statement;
     - template `/example`;
     - template lifecycle;
     - AQL guardrails.
   - Physical delete is shown to remove the data and to write an audit record.
7. **Docs.** The site and getting-started guide cover web templates, FLAT and AQL. There are no
   agent names in published pages (the F211 guard, extended to the new names).
8. **Ignixa alignment**, added by [Amendment 1](#amendment-1-ignixa-alignment). Alignment items A1
   to A4 are merged, each with the existing test suites passing unchanged.

### M2
1. Forward and reverse sync E2E against both Ignixa and HAPI, in compose:
   - create, update and delete propagate both ways (*proposed change:* outbound, a delete arrives as
     the retired state chosen in O1 of the addendum);
   - there are no echo loops;
   - a re-run is idempotent;
   - an outbox crash test shows no loss, and redelivery after the crash leaves no duplicate target
     resources, because target writes are idempotent. Delivery is at-least-once, and the test does
     not claim exactly-once.
2. The IPS mapping set round-trips each resource type on committed fixtures, in both directions.
   Fidelity and issues are reported, with no silent drops.
3. FHIR Connect: every mapping in the vendored corpus loads, or is rejected with a reason the
   specification gives.
4. The FHIR facade serves read, the documented search subset for the IPS types, and
   `Patient/$summary` producing a valid IPS Bundle. This is covered by E2E tests and paging.
   *Proposed change (addendum of 2026-12-30):* the Bundle passes our own IPS rules and, in CI, the
   official HL7 validator. This replaces "the Bundle validates with the Ignixa validator against the
   IPS profiles", because that validator misses required IPS rules and rejects valid documents.
5. Terminology translation is exercised by at least one mapping E2E with a configured terminology
   server, plus the offline ConceptMap fallback.
6. Bulk `$export` and bulk import run E2E.

### M3
1. SMART on FHIR v2 scopes and ABAC policy: per-scope tests, cross-tenant and cross-patient
   denial tests, and consent tests on the facade and export.
2. AuditEvent records for every action class, queryable, with no clinical payload or secret in
   them (tested).
3. The benchmark harness runs in the repo, and the published numbers sit in the docs with their
   hardware and data shape.
4. The Helm chart installs on kind in CI or E2E. The SQL-lease single runner is tested.
5. The threat audit (standard, or deep if the human says yes) has 0 confirmed findings open. The
   external penetration test is listed as a human action.

### M4
Each item gets its acceptance criteria in its design addendum.

## Decisions on open questions (coordinator calls, revision 1; the human may overrule)

1. **One writer per record in two-way sync.**
   - Data is owned where it originated:
     - A FHIR-originated composition is never published back to FHIR.
     - An openEHR-originated composition is published to FHIR. A FHIR-side edit to such a
       resource is not ingested; it becomes a visible conflict receipt. It is never merged
       silently.
   - F179 becomes enforced: an openEHR API edit to a FHIR-synced composition answers 409, unless
     the tenant sets an explicit override that records provenance.
   - Topology: by default one FHIR endpoint per tenant serves as both source and target. Distinct
     endpoints are allowed. FHIR-originated data is never relayed on to a different target.
2. **Platform and performance targets.**
   - Supported databases: SQL Server 2022 and Azure SQL at compatibility level 160. The level-130
     floor is lifted in M1. SQL Server 2025 native JSON indexes are an optional optimisation.
   - Initial targets, on a documented 8-core dev box:
     - commit of one composition: p95 < 200 ms;
     - EHR-scoped AQL: p95 < 200 ms;
     - a population AQL query with one archetype-path predicate over 1M compositions:
       p95 < 2 s.
   - The 10M run is best-effort on the same box, published with its hardware.
   - M1's SQL Server AQL work runs a 1M benchmark and builds the path-index side table only if
     JSON_VALUE misses the target.
3. **GDPR physical delete.**
   - It removes every version of the EHR or composition, its contributions' references, its
     associations, and any receipt data derived from it.
   - It leaves a tombstone holding only the tenant, the deleted id, the time, the actor and a
     reason code. The tombstone has no clinical content and no raw source identifiers. It also
     holds HMAC'd source keys, so a later sync re-ingest is refused visibly instead of
     resurrecting the data.
   - "Pending" in C-DOMAIN@3 means a receipt in the Pending state for that EHR. The delete is
     refused until that receipt settles.
   - In M2, physical delete propagates through the outbox only to FHIR resources that originated
     in openEHR. FHIR-originated data on the FHIR server stays the source's responsibility, and
     this is documented.
4. **EHRs without a FHIR Patient subject.**
   - Reverse sync skips them, with a visible "no FHIR subject" receipt.
   - The facade serves only EHRs linked to a FHIR Patient.
   - Creating the Patient on the target is a follow-up option.
5. **IPS profile conformance.**
   - The output targets IPS 2.0.1 (R4) profiles and is validated with the Ignixa validator.
     *Proposed change:* see acceptance M2.4.
   - Must-support coverage is tracked per resource type, with documented gaps.
6. **Scopes and consent** (settled in the M3 addendum).
   - Scopes:
     - openEHR endpoints use the SMART on openEHR scope syntax where the spec defines it;
     - the FHIR facade uses SMART v2.
   - Consent comes from FHIR Consent resources on the linked FHIR server, read through the policy
     hook. A local override store is optional.
7. **The v0.1 follow-up list** is committed with this ADR as
   [`docs/roadmap/v0.1-follow-ups.md`](../roadmap/v0.1-follow-ups.md). M3's security scope is that
   list's hardening items marked M3 plus the audit results.

## Amendment 1: Ignixa alignment

Decided by @brendankowitz on 2026-12-17. The accepted revision above stays in force, and its
revision-1 baseline decisions are retained except as amended here. This amendment adds standing
rules for parsers and visitors, four swaps (A1 to A4) that M1 must finish, and M1 acceptance
criterion 8.

> our Ignixa Fhirpath was also efficient because of our Immutable Context and Visitor pattern exeuction design too. Yes I think you should reuse the existing Ignixa libraries where the functionality existed there, and move these libraries towards these stable patterns

### Context

[ADR 2612](adr-2612-ignixa-openehr-architecture.md) weighed the official AQL ANTLR grammar
(CC BY-SA) against hand-written parsing. It did not weigh
[Superpower](https://github.com/datalust/superpower), the Apache-2.0 tokenizer and parser-combinator
library that Ignixa.FhirPath uses. Superpower lets us write new grammars from the specification
prose, so the ANTLR grammar stays out of the codebase.

The survey below reads the main snapshot `4b91d1ac`. Sizes are approximate and are not acceptance
thresholds.

### Standing rules

- **Reuse published Ignixa capabilities.** Whenever Ignixa already provides a capability, reuse it
  from the published NuGet packages (0.6.108 was the latest when this was decided), and do not
  rebuild it. Make no change to ignixa-fhir; if something needs a change there, wait for an
  upstream release.
- **Superpower for parsers we own.** Write tokenizer and combinator grammars from the
  specification prose, not from any upstream grammar or source.
- **Immutable ASTs and a public visitor.** Each parser's AST is immutable. Each AST has a public
  `I<X>ExpressionVisitor<TContext,TOutput>` and a default base visitor, for scanning, evaluation and
  compilation or lowering. They follow `IFhirPathExpressionVisitor` and
  `DefaultFhirPathExpressionVisitor` in Ignixa.FhirPath.
- **Immutable per-operation context.** A context record is threaded through the visitor. Its
  `With...` methods return a new context, as `EvaluationContext` does. A visitor keeps no mutable
  fields for per-operation state.
- **Guarantees for untrusted-input parsers.**
  - Parse time is linear: no unbounded backtracking, and `Try` only with bounded lookahead.
  - An explicit guard on recursion and nesting depth.
  - The current length and size budgets stay in force.
  - Error messages are fixed and never echo the input.
  - A swap preserves behaviour: the existing test suites pass unchanged.
- **Not duplicates.** The Templates library (the openEHR constraint model) and Serialization
  (openEHR RM canonical JSON and XML) do not repeat the FHIR-specific Ignixa.Serialization,
  Validation and Specification packages. They stay.
- **`CultureNeutral.cs` stays** until the published Ignixa parses invariantly.

### Swaps

All four swaps are M1 work, each behind its frozen contract, so work in flight is not disrupted.
The ADL2 and ODIN grammars in M4 follow these rules from the start.

| Item | Today (about) | Change | When |
|---|---|---|---|
| A1: AQL parser | [`AqlLexer`](https://github.com/brendankowitz/ignixa-openehr/blob/4b91d1ac/src/Core/Ignixa.OpenEhr.Aql/Parsing/AqlLexer.cs) 260 lines, LL(1) [`AqlQueryParser`](https://github.com/brendankowitz/ignixa-openehr/blob/4b91d1ac/src/Core/Ignixa.OpenEhr.Aql/Parsing/AqlQueryParser.cs) 1,100, [`AqlFeatureScanner`](https://github.com/brendankowitz/ignixa-openehr/blob/4b91d1ac/src/Core/Ignixa.OpenEhr.Aql/Ast/AqlFeatureScanner.cs) 320 | Superpower behind the frozen AST. C-AQL@3 is additive to C-AQL@2: the public `IAqlExpressionVisitor<TContext,TOutput>` and a default base visitor ship with A1, over the frozen AST. `AqlFeatureScanner` is reimplemented as a visitor. | After the in-flight AQL grammar and AST work (q6b) |
| A2: SQL Server AQL compiler | [`AqlSqlCompiler`](https://github.com/brendankowitz/ignixa-openehr/blob/4b91d1ac/src/DataLayer/Ignixa.OpenEhr.DataLayer.SqlServer/AqlSqlCompiler.cs), over 1,200 lines with its partial files, with a mutable `_variables` | A visitor over the AST and an immutable compilation context. | After the SQL compiler and guardrails baseline (m1-07) |
| A3: FhirConnect write-side path parser | [`Writing/FhirPathParser.cs`](https://github.com/brendankowitz/ignixa-openehr/blob/4b91d1ac/src/Core/Ignixa.OpenEhr.FhirConnect/Writing/FhirPathParser.cs) 330 lines | Reuse the public Ignixa.FhirPath parser and AST. A visitor validates the subset the write side supports. The read side already uses Ignixa.FhirPath. | When staffed |
| A4: archetype path parser | [`ArchetypePathParser`](https://github.com/brendankowitz/ignixa-openehr/blob/4b91d1ac/src/Core/Ignixa.OpenEhr.Paths/ArchetypePathParser.cs) 480 lines | Superpower. | When staffed |

### Consequences

- The parsers share one approach, so there is less to maintain.
- The solution gains one new dependency, Superpower, managed centrally. Its version matches the
  Superpower dependency declared by the published Ignixa.FhirPath 0.6.108. The implementing author
  verifies that version from the published package's nuspec, not from the shared cache, which holds
  a local build.
- Combinators can hide backtracking or recursion costs. The guarantees above are the mitigation.

## Addendum (2026-12-28): AQL object projection in M1

Decided by the coordinator on 2026-12-28: the STANDARD-profile CNF suites show that ordinary clients depend
on object projection, so it is part of M1's AQL breadth (goal 5).

> M1 SQL Server AQL includes canonical RM object projection for bound COMPOSITION, contained LOCATABLEs, EHR_STATUS
> and FOLDER, supported object-valued paths, and EHR identifier and creation-time objects. Abstract LOCATABLE
> containment expands to concrete stored descendants from the RM model. Projection uses the data of the selected
> version and preserves tenant, queryability and deletion semantics. Whole EHR and version wrappers, and DISTINCT,
> ordering, comparison and value aggregates over object cells, are not required; COUNT of bound objects is supported.
> Object results are subject to the existing streaming materialization-size and row limits and are refused rather
> than truncated.

The EHR attributes `e/ehr_id`, `e/system_id` and `e/ehr_status` follow the whole-object rules.
`e/ehr_status` is the current EHR_STATUS document, not the status reference in the REST EHR response.
`e/time_created` is a selectable structured value that can be ordered chronologically.

M3 retains implicit grouping, class predicates, AVG coercion, date-only comparison and DV_DURATION ordering.

## M2 contracts (coordinator-approved draft)

These contracts do not change the accepted milestone gates. M2 implementation waits for M1 acceptance.
The [addendum of 2026-12-30](#addendum-2026-12-30-m2-design-after-the-target-and-ips-probes) proposes changes to them.
The first durable transport is SQL plus in-process dispatch. A missing capability marker disables
the feature with an explicit unsupported outcome. Enabling it with an unsupported store fails readiness.

### C-BRIDGE@1: durable delivery and record ownership

- **C-DOMAIN@4 (additive to @3):** `IEnforcesBridgeOutbox` covers `IOpenEhrUnitOfWork.CommitAsync`
  for every version kind and `IPhysicalDelete.PurgeAsync`. Other writes, including `IItemTagStore`,
  do not enqueue bridge work.
- Every inbound commit records that it is FHIR-derived in the commit transaction, together with the
  trusted source identity when available. Missing identity does not invalidate an inbound request.
- The store derives events from trusted policy and origin inputs in the commit or purge transaction.
  It assigns a tenant/EHR sequence in contribution order. Work points to the exact committed version,
  without copying clinical payload or pinning a mapping at admission.
- `IBridgeQueue` claims, retries and settles work. `IBridgeDeliveryStore` stores ownership, emission
  keys, target identities and versions, and per-resource outcomes. `IFhirTargetWriter` performs
  guarded writes and reconciliation. Delivery is at-least-once with idempotent writes, not exactly-once.
- Work moves from `Pending` to `Leased`, then to `Applied`, `Skipped`, `Conflict`, `RetryWait` or
  `DeadLetter`. Reclaim expired leases; fence local settlement. Bound retries with backoff and jitter.
  Report per-item outcomes and fidelity; partial delivery is not `Applied`.
- Allow one in-flight delivery per EHR. Take the earliest **eligible** event. A dead letter or refusal
  holds only later events for the same object. A later version may supersede a failure proven never
  handed to the HTTP client; anything else requires reconciliation before that object's next send.
- Use stored contribution ordinal within the eligible set. A contribution's deletes wait for all its
  creates and updates to be `Applied` or `Skipped`, then run in ordinal order. A dead letter holds
  dependent deletes visibly, not unrelated creates or updates. Report partial delivery; both old
  and replacement resources can be visible until the delete settles.
- An operator can replay a dead letter to `Pending` or discard it as `Skipped`, releasing any
  contribution deletes it held. Before confirming discard, name those deletes and warn that
  both the old and new resource may then be absent from the target. Audit both dispositions.
- Physical purge, Patient relink and target rebinding are EHR-wide barriers. Stop admission to
  dispatch across the barrier; reconcile in-flight work and supersede stale work before resuming.
  A local lease cannot cancel an HTTP write already sent. No linked Patient means a visible skip.
- An object stays quarantined across relink or rebinding but does not block resumption for other
  objects. Local purge never waits for quarantine to clear; treat its target identities as possibly written.
- Record immutable origin and enforce the audited override at the write boundary. Never republish
  FHIR-derived compositions, even when their source identity is unknown. Identify publisher in `meta.source` as
  `<configured-publication-base>/tenant/<positive-decimal-tenant-id>`; inbound uses the same format.
  Confirm echoes against the ledger, not the marker alone. Unexpected edits are conflicts.
- Start outbound sync with objects first committed after enablement. Later versions and deletes
  of older objects produce a visible skip unless an operator explicitly opts in to publishing
  older objects. Before opt-in, warn that pre-M2 ID-less inbound data can be indistinguishable
  from native data and could be published back to FHIR.
- Bind the active mapping at first attempt and record its hash in the manifest. Before sending,
  persist the intended identity, expected target version and a random attempt ID. Carry the attempt
  ID in `meta.tag` or another field proven at binding to survive unchanged. Hashes describe the mapping
  and intent; they do not prove the target accepted the write.
- Bind only endpoints proven to support update-as-create, `If-Match` updates that enforce and advance
  the version token, and complete ordered history or equivalent enumeration. `vread` alone is insufficient.
  Quarantine incomplete history or ambiguous ownership rather than guessing.
- Reconcile the versions after the expected version: our attempt alone is `Applied`; our attempt with
  a foreign change is `Conflict`; a foreign change without our attempt is also `Conflict`. With
  neither, the result is `NotObserved` at the observation time. After a mapping reload, reconcile
  before mapping with the active revision; old mappings need not be retained.
- For an update not observed, a retry or successor may use the same expected `If-Match`. Only one
  can land with that precondition; a late old update cannot overwrite the newer one.
- For create, require GET `404`, or `410` only for our recorded deletion; then PUT with the attempt
  marker. Verify the attempt is the first version or preceded only by our own attempts or our
  recorded deletion; otherwise record `Conflict`. A foreign create between GET and PUT may be
  overwritten before detection.
  Use a create precondition when binding proves it; R4 does not define one for this PUT.
- Before retrying an unobserved create, wait for the response or lease expiry plus the writer's hard
  HTTP timeout. Recheck history after the successor settles. Without a proven create precondition,
  an older create can land late and be visible until reconciliation delivers the current version again.
  Recheck within a configured finite horizon after the successor settles. At the end, record
  “verified at” the time of the final successful check, or quarantine if verification fails.
  The timestamp does not guarantee that another late write cannot land.
- Use the shared facade/outbound ID for composition-derived resources. Require stable semantic
  emission keys, not positions. Refuse collisions, ambiguous identity and targets that cannot safely
  create at that ID or guard mutations; do not fall back to a server-assigned logical ID.
- After a complete conversion, delete an owned target whose emission key disappeared. Never infer
  deletion from partial conversion. Check ownership and expected version first; use a delete
  precondition only if binding proves it. R4 does not define `If-Match` for DELETE. Without an
  enforced precondition, the check and delete are not atomic and an intervening foreign edit can be lost.
- References may resolve only within the emitting object or to the linked Patient. Omit other
  optional references with a fidelity issue; refuse an output that needs a required one.
- Purge erases local clinical work and stages minimal remote delete instructions for confirmed or
  possibly written openEHR-owned targets, separate from the tombstone. **Coordinator default:** local
  purge completes independently; remote deletion has its own visible status.
- Before a remote purge delete, wait for an earlier write's response or its lease expiry plus the
  writer's hard HTTP timeout. Check history after deleting; if an owned attempt lands later, repeat
  the guarded deletion. A server may act after timeout: report “verified at” a time, never that the
  resource cannot reappear or was remotely erased. Local purged UIDs stay reserved under
  [`IPhysicalDelete` (Reserved ids)](https://github.com/brendankowitz/ignixa-openehr/blob/2158c0be74a5712af95dd7a1842f43b8224ae3d70a1c6330293937d7cf84df68/src/Application/Ignixa.OpenEhr.Domain/IPhysicalDelete.cs#L88-L93).
- Scope storage and credentials by tenant, endpoint and direction as applicable. Authenticate
  notifications and durably admit work before acknowledging them. Use inbound receipts and checkpoint
  CAS; reconcile notification gaps with bounded `_history`. Restrict inspection, replay and
  disposition to authorized operators. See [R4 REST](https://hl7.org/fhir/R4/http.html) and
  [Subscriptions Backport error handling](https://hl7.org/fhir/uv/subscriptions-backport/STU1.1/errors.html).

Candidate invariants:

| If | Then | Verify |
|---|---|---|
| An eligible commit rolls back or succeeds | It produces respectively no work or one durable ordered admission per affected object mutation | SQL rollback/purge cases and a contract check classifying every write port |
| An object is blocked or a lease is superseded | Unrelated objects can progress outside EHR-wide barriers; the affected object cannot overtake an ambiguous send, and a stale worker cannot settle local state | Same-EHR multi-object, relink, and two-worker lease tests |
| An eligible unrelated event stays unblocked and the target and worker remain healthy | It progresses within the configured dispatch deadline under the supported load, even if another object is dead-lettered | Bounded same-EHR liveness test |
| A target applied a write before its response was lost | Redelivery reconciles the same identity and exposes foreign changes and unguarded create/delete races | Ignixa/HAPI fault-injection E2E |
| A mapping reload removes a key | Reconcile uncertain prior writes first; only a complete conversion can retire the old owned output | Mapping reload, partial and ambiguous delivery tests |
| A commit was inbound-derived or a target edit copied the outbound marker | No echo is enqueued for the former; the latter records a conflict without ingestion | Loop tests for shared and separate endpoints |
| An otherwise valid inbound commit has no logical ID | It succeeds, records FHIR-derived origin, and never enters outbound delivery | ID-less `$commit` and outbox integration case |
| An object was first committed before outbound enablement | Later versions and deletes visibly skip unless an operator explicitly opts in after seeing the legacy echo warning | Enablement, backfill, and an update and a delete of a pre-enablement object |
| An operator discards a dead letter holding contribution deletes | It becomes `Skipped` and releases those deletes only after the operator sees them and confirms the audited disposition | Replay and discard cases with held deletes |
| Purge overlaps pending or ambiguous writes | Only owned delete addresses survive as work; remote verification reports what was observed and when | SQL race, delayed response and foreign-target tests |

`link` remains in M2: the pinned prose defines it despite the schema omission. It can produce several
objects from one source and requires cross-composition references; refuse it until C-BRIDGE@2 defines
those association and reference rules. `mappingCode` may call only built-in functions on an
operator-configured allowlist, not external code; refuse unregistered identifiers. See the pinned
[FHIR Connect linked and programmed mapping prose](https://github.com/SevKohler/FHIRconnect-spec/blob/5046a6dd9ee34f5a1de152301778f302c55e3b7b/modules/ROOT/pages/types-of-mappings/concept-type/concept-mappings.adoc#L46-L80).

### C-FACADE@1: read and search over bounded AQL

- `IFhirFacadeQuery` accepts a supported type and search subset, authorized subject scope and cursor.
  `IFhirFacadeProjectionStore` provides tenant-scoped UID lookup and keyset reads without copying
  clinical resources. `ISupportsBoundedFhirFacadeQueries` declares these guarantees.
- Use allowlisted AQL shapes and bound values. Enforce current queryability, deletion and Patient
  access before projection. Map through `$tofhir` with a fixed revision for the request.
- **Coordinator default:** `is_queryable=false` excludes an EHR from the facade, but neither
  withdraws its published resources nor holds outbound corrections. The owner may overrule.
- Use one logical ID for both publication and facade: canonical lowercase D-form composition object
  UUID, a dot, and 26 lowercase base32 characters derived from the stable emission key (63 total).
  Decode the UUID for a tenant-scoped lookup, then verify resource type and the recomputed ID against
  the authorized composition. No extra locator is needed. The linked Patient uses its existing identity.
- Requests move from `Admitted` to `Executing`, then `ReturningPage`, `Exhausted` or `Refused`.
  Bound query time and work, rows, mapped outputs and bytes across each request. A cap cannot
  masquerade as exhaustion; refuse if there is no safe continuation.
- Traverse multi-patient scope EHR by EHR with `ehr_id` first in the keyset. Sort only on statically
  typed composition-level keys, with a unique tie-breaker and continuation within a composition.
- Opaque expiring cursors bind query, tenant, scope and revision. Reauthorize each page; an ID or
  cursor grants no access. A mapping reload terminates open cursors with a typed refusal.
  Pages are live, with no snapshot or exact total promise. A retry is a new bounded read.
- **Coordinator default:** off by default. Before M3, enable only for explicit service identities
  with enforced patient scopes. Tenant authentication alone is insufficient.
- Return FHIR R4 outcomes, `searchset` next links and no-store for clinical responses. Advertise only
  supported operations. `Patient/$summary` must produce a bounded, validated IPS document or refuse
  (*proposed change:* it may answer with a visible "partially validated" notice, see the addendum).
  See [FHIR R4 search](https://hl7.org/fhir/R4/search.html) and
  [IPS 2.0.1 $summary](https://hl7.org/fhir/uv/ips/OperationDefinition-summary.html).
- Mark a derived projection as such using the trusted source's absolute resource URL in `meta.source`;
  deduplicate `$summary` by that URL. For older data, look up `SourceAssociation`, then the
  endpoint/type/id in migration 0008's
  [`ContributionSource`](https://github.com/brendankowitz/ignixa-openehr/blob/2158c0be74a5712af95dd7a1842f43b8224ae3d70a1c6330293937d7cf84df68/src/DataLayer/Ignixa.OpenEhr.DataLayer.SqlServer/Migrations/0008_PhysicalDelete.sql#L71-L89).
- A recorded FHIR-derived origin without a resolvable identity is “inbound, origin unknown”:
  refuse facade projection visibly and never publish it. A FHIR indication in FEEDER_AUDIT alone
  has the same outcome. Client-supplied audit can tighten the rule but never supplies a trusted URL.
- Without FHIR evidence, treat the object as native. Before M2, ID-less `$commit` produced a
  composition without a source record or server-generated FEEDER_AUDIT, leaving the legacy
  backfill risk above.

Candidate invariants:

| If | Then | Verify |
|---|---|---|
| A request, ID or continuation crosses tenant/subject scope | No clinical result is queried outside the authorized scope or disclosed | Cross-tenant/subject and revoked-access E2E |
| A composition-derived resource appears via both surfaces | They return the same logical ID; resolving it revalidates the current projection | Shared-ID, collision and authorization tests |
| Many rows tie in order or one composition emits more than one page | An unchanged dataset resumes without omissions or repeats | Cursor integration tests across ties and within one composition |
| A mapping reload occurs between pages | The old cursor is refused explicitly | Reload while paging integration test |
| A trusted source identifies a derived resource | The facade preserves origin and the IPS summary does not repeat it | Versionless, legacy and duplicate-source cases |
| FHIR-derived origin is known but its identity is not | The facade refuses with a visible unknown-origin reason | ID-less and FEEDER_AUDIT-only cases |
| A work cap is reached or mapping emits a failed required result | The response has a valid resumable boundary or a typed refusal, never false completion | Sparse, wide, timeout and invalid IPS fixture tests |

### C-TERM@1: terminology as explicit mapping input

- Core `ITerminologyLookup` reads an immutable evaluation view without network, clock or filesystem
  access. Application's `ITerminologyResolver` resolves missing facts in bounded batches and resumes
  evaluation with a new immutable view.
- Requests include system, code, version, map or value-set canonical and version, direction and
  required qualifiers. State is
  `Required → Resolved | NoMatch/Invalid | Ambiguous | Unsupported | Unavailable`.
- `ISupportsTerminology` declares which operations are configured. A pinned local ConceptMap can
  translate; offline validation requires release-matched authoritative code or value-set data.
- Retry transient unavailability within budget. Fall back only to compatible configured coverage,
  never over a definitive negative. Do not choose an ambiguous match. Report fidelity and failures.
- Cache by tenant, authority and full versioned request. Pin terminology inputs for an evaluation;
  include the release binding in attempted delivery evidence. Send minimum code/context, no Patient
  or composition payload.
- **Coordinator default:** use openly licensed synthetic acceptance fixtures. Operators supply the
  production terminology service, credentials and releases. See
  [R4 ConceptMap $translate](https://hl7.org/fhir/R4/conceptmap-operation-translate.html) and
  [R4 ValueSet $validate-code](https://hl7.org/fhir/R4/valueset-operation-validate-code.html).

Candidate invariants:

| If | Then | Verify |
|---|---|---|
| Mapping, clinical input and terminology view are unchanged | The engine returns the same terminology decisions and issues without I/O | Pure deterministic unit test |
| No match, multiple acceptable matches or missing versioned coverage is returned | Required mapping does not choose an arbitrary code or silently drop a value | Adapter contract and mapping tests |
| The remote service is unavailable | The operation retries within budget or uses only a compatible configured offline authority, with visible outcome | Remote/outage/local E2E and tenant cache separation |

## Addendum (2026-12-30): M2 design after the target and IPS probes

**Status: proposed.** Only the points under "Decisions already taken" are decided. M2 implementation still waits for M1
acceptance. Where this addendum and the M2 contracts above differ, this text is the proposed replacement.

The facts below come from the M2 probe (`probe/m2`, [#169](https://github.com/brendankowitz/ignixa-openehr/pull/169)): the
pinned Ignixa FHIR image and HAPI 9.0.0 with the `Basic` resource, and `Ignixa.Validation` 0.6.108 with IPS 2.0.0. Its six CI
runs with the race check are the source of the counts.

### Decisions already taken

Decided by the coordinator; the project owner may overrule them.

- **Assigned uids.** For templates enabled for publishing (opt-in per template), the server assigns a `uid` at commit to
  repeatable nodes without one and returns it to the client.
- **`link`** is implemented in M2 (C-BRIDGE@2). It is no longer refused.
- **F180** (source version ids that are not 64-bit integers) moves into M2, before a second source server is supported.
- **Encounter** is mapped as plain FHIR R4, because IPS has no Encounter profile.
- **No vendoring** of mapping-lib `projects/**/resources`. Templates have to come from another source, normally CKM.

### Keys and prerequisites (proposed)

- The emission key of a repeated item uses its node `uid`, or a business identifier configured for the template and path. An item
  with neither, or with a key that is not unique, is refused visibly. `$tofhir` ids change with this, which needs a release note.
- A client that drops the assigned uids on an update causes a retire and a create for every such item, on every update. The guide
  must say so.
- Before anything is published to a FHIR server: F179, F178, stable ids, F153 with F155, F136 to F138, F217 and F218.

### Write guards (changes C-BRIDGE@1)

What the servers offer:

| Write | Ignixa FHIR | HAPI 9.0.0 |
|---|---|---|
| PUT with a stale `If-Match`, alone or in a transaction | Refused, 412 | Refused, 409 |
| 20 parallel PUTs with the same `If-Match` | One lands | One lands |
| PUT with `If-None-Match: *` on an existing id | Ignored, overwrites | Ignored, overwrites |
| DELETE with a stale `If-Match` | Ignored, deletes | Ignored, deletes |
| PUT with `If-Match` on an id that never existed | Refused, 412 | Creates, 201 |

`If-Match` on PUT is the only guard both servers enforce. The rules follow from that.

**Base version:** the newest version proven to be ours under rule 2, if no foreign version follows our last base; or, after
`ResolveConflict` with overwrite, the version that the operator has seen. Never a version that is merely current.

1. **Update:** PUT with `If-Match` on the base version. If an earlier attempt turns out to have landed, it becomes the base and
   the newest content is sent on it. 409 and 412 both mean a failed precondition: reconcile. A 201 is a `Conflict`, because the resource should have existed.
2. **What counts as ours.** Every send gets a new attempt ID, in `meta.extension` (HAPI keeps old values in `meta.tag`). A client
   that edits our resource copies the attempt ID and `meta.source` along. So only the first version that carries an attempt ID
   can be ours, and only if its content is what we sent. A later version with the same ID is foreign.
3. **Conflict.** A foreign version is never adopted automatically. The conflict holds all later writes and the retirement of
   that object until an operator uses `ResolveConflict`, which is audited and has two choices: keep the foreign version and
   stop publishing the object, or overwrite the version that the operator has seen, which becomes the base version.
4. **Retire instead of delete.** When an output disappears, read the base version from the target, change only the status
   fields of the table below and the attempt ID, and PUT it with `If-Match` on the base version. If the item returns, update the
   retired resource; do not create it.
5. **First create:** GET must answer 404, or 410 for a deletion that we recorded. Then PUT. It is `Applied` if our attempt is the
   first version, or follows only our recorded deletion or our own earlier attempts. Anything else is a `Conflict`; a 200
   needs that history check. A 409 or 412 is a lost race: reconcile.
6. **A 5xx, timeout or lost connection is `NotObserved`**, never a failure or a success. Read the history, then settle or retry.
   In four of the six runs Ignixa answered a racing PUT with 500 after a database deadlock.
7. **Skip an unchanged write** only if the last settled state is `Applied`, no attempt is open or in `Conflict`, and the content
   without the attempt ID equals the last applied content. A retirement counts as applied content. Without the skip, Ignixa
   makes a new version each time. If source and target are separate endpoints, a foreign edit stays unnoticed for as long as
   the openEHR object does not change.
8. **The bridge enforces reference order.** Check that the linked Patient exists, write referenced resources first, and retire a
   resource only after our outputs that refer to it. Ignixa checks none of this. A reference that would close a cycle,
   including one to the resource itself, is left out and reported as a fidelity issue. Otherwise retire and purge would wait
   for each other.
9. **Binding tests effects** on the real endpoint: a stale `If-Match` is refused, `meta.source` and the attempt ID are stored
   unchanged, a write without them does not keep them, content comes back comparable, and history is complete. Statuses and the
   CapabilityStatement are no proof: both servers accept headers that they ignore. HAPI keeps `meta.source` only when
   configured to. These tests leave resources and history on the server, so the operator has to agree to them.

**Sole-writer rule.** The operator declares that only the bridge writes resources with our ids on that endpoint. The bridge
cannot verify it. It is required to publish a type without a retired state, and for a physical DELETE other than a purge.

**Purge is a separate, physical step**, because a retired resource still holds clinical data. Our outputs are deleted in reverse
reference order, by `_id` and `_lastUpdated` of the base version, and then the resource and its history are read. There
is no unguarded DELETE by default. These cases become a visible item "remote purge not finished" that an operator must settle:

| Case | What is on the target | How it is settled |
|---|---|---|
| Binding did not prove that both criteria are honoured, so nothing is sent | Our data | Audited forced delete |
| A foreign change is found before the DELETE, so nothing is sent | The foreign version, with our data | Audited forced delete |
| A foreign edit wins during the DELETE | The foreign version, with our data | Audited forced delete |
| The history shows afterwards that a foreign edit was deleted | Nothing current; the lost edit is in the history | Audited acknowledgement |
| The server refuses because another resource refers to ours (HAPI, 409) | Our data | The owner of that resource removes the reference, or the target's operator deletes ours. A forced delete does not help |

The waiting and rechecking of C-BRIDGE@1 also apply to a forced delete, so the attempt IDs outlive the local purge. On both servers the history still shows the deleted content, so a finished purge
reports "deleted, history remains on the target", never "erased". Erasing history is the target operator's task.

#### Retired state per type

Codes checked against the R4 definitions in `Ignixa.Specification` 0.6.108.

| Type | Retired state | A reader has to know |
|---|---|---|
| MedicationStatement, MedicationRequest, Immunization, Procedure, Observation, DiagnosticReport, Encounter | `status` = `entered-in-error` | The field is always present |
| AllergyIntolerance, Condition | `verificationStatus` = `entered-in-error`, and `clinicalStatus` removed (R4 rules ait-2, con-5) | The field is optional, so some readers do not check it |
| Medication, Device, Specimen, Substance | `status` = `entered-in-error` | The field is optional |
| Organization, Practitioner, PractitionerRole | `active` = `false` | Means "not in use", not "wrong" |
| Basic, Bundle | None | Published only under the sole-writer rule |
| Patient | Never retired by the bridge | The linked Patient is not ours |

A type not listed is refused for publishing until its state is added here. A retired resource is still returned by a read, and by a
search that does not filter on status. The facade reads openEHR data, so it and `$summary` do not show retired items.

#### Loss windows that remain

| Window | Ignixa FHIR | HAPI 9.0.0 |
|---|---|---|
| Update or retire | None observed | None observed. After the target's operator expunged the resource, a late PUT may create it again (inferred from the 201 above) |
| First create: another client creates our id between our GET and PUT | Open. Overwritten; its version stays in the history | The same |
| DELETE of a resource that another client edits at the same moment | Not proven closed: 0 of 57 accepted edits lost in five runs | Open: 14 of 109 accepted edits lost in six runs |
| A create that timed out lands later | Open. The recheck in C-BRIDGE@1 narrows it but never closes it | The same |

A late create carries no precondition. It can overwrite a newer version, a foreign edit or a retired state, and after a purge it
can bring patient data back.

Our ids are derived from a random UUID, so an accidental clash is unlikely. They are not secret: the facade shows them.

### `$summary` (changes acceptance M2.4 and decision 5)

`Ignixa.Validation` cannot decide alone whether a document is a valid IPS:

- It does not apply the profiles that the Bundle profile names for its entries. Of 12 defects made in a published example, it
  missed 8 as published. With the profiles declared on the entries it caught 6, reported 5 as not checked, and 1 could not be
  decided.
- It rejects an exact copy of the profile's own `Composition.type` pattern, so every IPS Composition that declares its profile is
  expected to fail. A local test with a 2.0.1 build shows the same for `Observation.code` in the tobacco use, alcohol use and
  pregnancy status profiles.

Therefore:

1. **Own rules**, checked before a response is sent. If one fails, `$summary` refuses:
   - exactly one section each for problems, allergies and medications, and no other IPS section twice;
   - each section refers only to the resource types that IPS allows there;
   - exactly one Patient entry, which is the subject of the Composition;
   - `Composition.type`, and `Observation.code` in the three profiles above, hold the code that the profile requires.
2. **`Ignixa.Validation` as a second check.** Any error refuses the response, except a `pattern-mismatch` at the elements whose code
   our own rule has just checked. This can refuse a valid document: the validator also rejects the language `fr-LU` in a published
   example, and which side is right is not established.
   - `slicing-deferred` and the other codes for a skipped rule mean "not validated", never "valid". Treating them so is
     necessary, not sufficient, because the validator does not report every gap.
   - If the own rules pass and the only findings are skipped rules, the document is returned with the response header
     `Ignixa-Validation: partial` and the skipped codes. The document itself is not changed. This changes C-FACADE@1. Until the
     validator enforces slicing, every IPS document is expected to carry this header.
3. **The official HL7 validator in CI is the acceptance check**, with a pinned version and IPS package.

### Other contracts (proposed)

**C-BRIDGE@2, `link`**
- One LINK per resolved FHIR reference, with a `DV_EHR_URI` that names the versioned object in the same EHR. The referenced
  resource keeps its own source record and composition; it is never copied into the linking one.
- A target that is not there yet does not block the commit. The missing link is reported, and added when the target arrives.
- A reference to another patient, EHR or tenant refuses the whole source object. Depth and count are bounded; a cycle ends.
- Outbound, a LINK becomes a reference only if its target is delivered and it closes no cycle. A purge is never blocked by a link.

**C-BULK@1**
- `$export` for the tenant and for all Patients follows FHIR Bulk Data Access, with `_type` and `_since` only. The content is
  what the facade would return to the same caller. Items that fail go to the error file, without clinical content.
- Export files are encrypted, readable only by the caller who started the job, and deleted at expiry, on cancel, and when a
  purge touches an EHR in the job. The purge does not finish before that.
- Import is our own operator operation, because R4 defines none. Each NDJSON line passes the same checks as sync, under one
  configured source identity. Repeating an import changes nothing.

**C-FACADE@1, search parameters.** `patient` is required except for Patient and for a read by id.

| Type | Parameters besides `_id` and `patient` |
|---|---|
| Patient | `identifier` |
| AllergyIntolerance | `code`, `clinical-status`, `date` |
| Condition | `code`, `category`, `clinical-status`, `onset-date` |
| MedicationStatement | `code`, `status`, `effective` |
| MedicationRequest | `code`, `status`, `intent`, `authoredon` |
| Immunization | `vaccine-code`, `status`, `date` |
| Procedure | `code`, `status`, `date` |
| Observation, DiagnosticReport | `code`, `category`, `status`, `date` |
| Encounter | `class`, `status`, `date` |

A parameter is advertised only if the active mapping can be inverted for it. Any other parameter answers 400 and is never
ignored. `_count` (capped) and `_format` are also accepted. The first version has no `_sort`, chaining, includes or modifiers.

**`mappingCode` allowlist.** Allow `generateNarrative`, because every IPS section needs text. Refuse
`ehrStatusAddExternalREF`, because it changes the EHR status. Others are added one by one, each with a test.

### Open for the project owner

None of these is decided.

**O1. How should the FHIR server show an entry that was removed from an openEHR composition, or whose composition was deleted?**
Such an entry may have been correct; it was just taken out.

| Option | Consequence |
|---|---|
| a. Mark it `entered-in-error` **(recommended)** | Safe against overwriting others' edits. The resource stays on the server, and a search that does not filter on status still returns it, so a removed allergy can look active to some readers. Others read it as a mistake, which is not always true |
| b. Delete it on the FHIR server | Clean for readers. Needs the sole-writer declaration, because an edit made by someone else at the same moment can be lost. HAPI refuses it while another resource refers to the entry |
| c. Use a softer state per type, such as "stopped" or "resolved" | States a clinical fact that nobody recorded |
| d. Leave it unchanged | Readers see an entry that the openEHR record no longer has |

**O2. Are the remaining loss windows acceptable?** They touch the anti-goal of altering clinical data silently.

| Option | Consequence |
|---|---|
| a. Accept them: retire by default, detect and report conflicts, delete only for a purge or under the sole-writer rule **(recommended)** | Rarely, another client's edit can be overwritten or deleted. It is reported if a later check finds it, not prevented. A create that arrives very late can also undo a newer version, a retirement or a purge |
| b. Refuse targets that lose edits on DELETE | Excludes HAPI, which acceptance M2.1 requires. Ignixa showed no loss, but that is not proven |
| c. Refuse targets without a create-only write and a guarded DELETE | Excludes both tested servers, so there is no reverse sync |

**O3. Who confirms that the mappings are clinically correct?** Tests show that data survives the round trip, not that it means
the same. For example, an upstream medication section contains the fixed text "Hot flushes", which would appear in every
patient's summary, and a round-trip test would not object.

| Option | Consequence |
|---|---|
| a. A named clinician signs off each mapping and template; until then it is marked as not reviewed and publishing it is off **(recommended)** | Someone has to be found, and the M2 schedule depends on them |
| b. Ship without review, clearly marked | Faster. Each operator carries the clinical risk |
| c. Ship only mappings that the upstream project has reviewed | We have not checked whether such reviews exist, so this could mean few or no mappings |

**O4. Three defaults that affect patients' data.** The contracts above contain them as coordinator defaults.

| Question | Default, and recommendation | Alternative | Consequence of the default |
|---|---|---|---|
| Does `is_queryable=false` withdraw what was already published? | No. It only hides the EHR from the facade | Retire all its published resources | Published data stays visible on the FHIR server, and corrections still reach it |
| Does a purge wait for the FHIR server? | No. Local data goes first, the remote delete has its own status | Finish only after the remote delete | An unreachable server cannot block a purge, but the data can remain there, possibly permanently, until an operator acts |
| May the facade run before M3 adds user-level access control? | Only if switched on, for named service identities limited to given patients | Wait for M3 | Earlier use by integrations. Each service identity has to be trusted and configured |

### Acceptance criteria

These add to the M2 list above. The tests do not exist yet; the names are the plan. "Both" means Ignixa FHIR and HAPI.

| Criterion | Test |
|---|---|
| A foreign edit before an update or retire is kept on both servers and reported as a conflict | `ReverseSyncE2ETests.GivenForeignEdit_WhenUpdatedOrRetired_ThenEditKeptAndConflictReported` |
| Removing an item retires its resource as the owner decides in O1, and adding it back updates the same resource | `ReverseSyncE2ETests.GivenRemovedItem_WhenDelivered_ThenResourceRetiredAndReusedOnReturn` |
| A foreign edit that copied our attempt ID is a conflict, not our own write | `FhirTargetWriterTests.GivenForeignEditWithCopiedMarker_WhenReconciled_ThenConflict` |
| A conflict holds later writes and the retirement until an operator resolves it | `FhirTargetWriterTests.GivenConflict_WhenNextVersionDelivered_ThenHeldUntilResolved` |
| Content that returns to its old value after an unsettled write is sent, not skipped | `FhirTargetWriterTests.GivenOpenAttempt_WhenContentReverts_ThenSent` |
| A foreign create between GET and PUT is reported as a conflict | `FhirTargetWriterTests.GivenForeignCreateAfterRead_WhenCreated_ThenConflict` |
| A 5xx or a lost response is reconciled from history, with no duplicate and no false success | `FhirTargetWriterTests.GivenServerErrorAfterOrBeforeWrite_WhenReconciled_ThenOutcomeMatchesTarget` |
| Unchanged content is not sent again | `FhirTargetWriterTests.GivenUnchangedContent_WhenDelivered_ThenNoRequest` |
| A target that ignores `If-Match` or drops our markers is refused at binding | `FhirTargetBindingTests.GivenTargetWithoutProvenEffect_WhenBound_ThenRefused` |
| A type without a retired state is refused unless the sole-writer rule is declared | `FhirTargetBindingTests.GivenTypeWithoutRetiredState_WhenPublished_ThenRefusedWithoutSoleWriter` |
| A purge deletes the resource on both servers, and its status says that history remains | `PurgeReverseSyncE2ETests.GivenPublishedEhr_WhenPurged_ThenResourcesGoneAndHistoryReported` |
| A client that drops assigned uids gets retire plus create, never a write over another item | `EmissionKeyTests.GivenDroppedUids_WhenUpdated_ThenNoOtherItemOverwritten` |
| An attempt found to have landed becomes the base, and the next content is delivered on it | `FhirTargetWriterTests.GivenLateLandedAttempt_WhenNextVersionDelivered_ThenAppliedOnIt` |
| Overwriting after `ResolveConflict`, then retiring, does not conflict again | `FhirTargetWriterTests.GivenResolvedConflict_WhenRetired_ThenApplied` |
| Resources that refer to each other can be published, retired and purged | `LinkMappingTests.GivenReferenceCycle_WhenPublished_ThenClosingReferenceReported` and a purge case |
| A create that lands after a forced delete is found and deleted again | `PurgeReverseSyncE2ETests.GivenLateCreate_WhenForceDeleted_ThenFoundAndDeleted` |
| The HTTP client never resends a create by itself, because a second version with the same attempt ID counts as foreign | `FhirTargetWriterTests.GivenDroppedConnection_WhenCreating_ThenOneRequest` |
| Each case in the purge table leaves a visible open item, and nothing is deleted without a guard | `PurgeReverseSyncE2ETests`, one case per row |
| Each broken own rule makes `$summary` refuse | `PatientSummaryRuleTests`, one case per rule |
| A skipped validator rule is reported to the caller as partial validation | `PatientSummaryValidationTests.GivenSkippedRule_WhenValidated_ThenPartialReported` |
| `$summary` documents pass the official HL7 validator | A CI job that validates documents written by `PatientSummaryE2ETests` |
| Linked resources end with the same links in any order of arrival | `LinkMappingTests.GivenAnyArrivalOrder_WhenCommitted_ThenSameLinks` |
| No export file with a purged patient's data is readable after the purge reports success | `BulkExportE2ETests.GivenRunningExport_WhenEhrPurged_ThenFilesGone` |
| An unknown or unsupported search parameter answers 400 | `FhirFacadeSearchTests.GivenUnsupportedParameter_WhenSearched_ThenBadRequest` |

### Not verified

- What a purge compares once the local content hash is gone. Proposal: the kept version, its time and the attempt IDs only.
- That a server returns our content unchanged enough to compare it with what we sent. Binding has to test it.
- The servers' behaviour with types other than `Basic`, HAPI on a production database, and Azure Health Data Services, which
  goal 1 names but no acceptance criterion covers.
- IPS 2.0.1 as published. The probe used 2.0.0; a 2.0.1 build was only tested locally and gave the same results.
- The official HL7 validator with our documents, and how much it can check without a terminology server.
- Whether a `DV_EHR_URI` may name a versioned object without a version. Check the RM specification before C-BRIDGE@2 is frozen.
- Whether CKM offers a suitable template, under a suitable licence, for every resource type.
- The search parameter names exist in HAPI's R4 CapabilityStatement. They were not compared with the R4 specification itself.

## What is left to the builder

- Internal algorithms, member names and test design.
- How each format maps edge cases, provided the result is fail-closed and refused cases are
  named.
- Which STANDARD CNF suites exist upstream, and which apply.
- Exact ITS-REST media-type strings and status codes, verified against the spec at the pinned
  release.

## Risks

- **Specification ambiguity.** The SDT, FLAT and web-template details are partly defined by
  EHRbase and Better behaviour. The oracle fixtures reduce this risk, and each divergence is
  documented.
- **AQL performance on SQL Server's JSON storage.** M3 measures it. If generic JSON indexing is
  not enough, the fix is a path-index side table, designed in M1's AQL work.
- **Scope size.** Milestones are gated: M2 starts its dependent waves only after M1's acceptance
  passes, and the same applies to M3 after M2.

## Sources

The competitive baseline above rests on these pages, as read on 2026-12-17.

**openEHR specifications**
- [ITS-REST Release 1.1.0](https://specifications.openehr.org/releases/ITS-REST/Release-1.1.0)
- [EHR API](https://specifications.openehr.org/releases/ITS-REST/Release-1.1.0/ehr.html)
- [Definition API](https://specifications.openehr.org/releases/ITS-REST/Release-1.1.0/definition.html)
- [Query API](https://specifications.openehr.org/releases/ITS-REST/Release-1.1.0/query.html)
- [Admin API](https://specifications.openehr.org/releases/ITS-REST/Release-1.1.0/admin.html)
- [System API](https://specifications.openehr.org/releases/ITS-REST/Release-1.1.0/system.html)
- [Simplified formats](https://specifications.openehr.org/releases/ITS-REST/Release-1.1.0/simplified_formats.html)
- [AQL](https://specifications.openehr.org/releases/QUERY/latest/AQL.html)
- [CNF](https://specifications.openehr.org/releases/CNF/development)

**EHRbase**
- [README](https://raw.githubusercontent.com/ehrbase/ehrbase/develop/README.md)
- [CHANGELOG](https://raw.githubusercontent.com/ehrbase/ehrbase/develop/CHANGELOG.md)
- [Releases](https://github.com/ehrbase/ehrbase/releases)
- [openEHR REST](https://docs.ehrbase.org/docs/EHRbase/Explore/openEHR-REST)
- [Simplified data template](https://docs.ehrbase.org/docs/EHRbase/Explore/Simplified-data-template/WebTemplate)
- [Admin REST](https://docs.ehrbase.org/docs/EHRbase/Explore/Admin-REST)
- AQL: [configuration](https://docs.ehrbase.org/docs/EHRbase/Explore/AQL/Configuration),
  [SELECT](https://docs.ehrbase.org/docs/EHRbase/Explore/AQL/Select),
  [CONTAINS](https://docs.ehrbase.org/docs/EHRbase/Explore/AQL/Contains),
  [WHERE](https://docs.ehrbase.org/docs/EHRbase/Explore/AQL/Where)
- Enterprise features: [ATNA](https://docs.ehrbase.org/docs/EHRbase/Enterprise-Features/ATNA),
  [multi-tenancy](https://docs.ehrbase.org/docs/EHRbase/Enterprise-Features/Multi-Tenancy)
- [ABAC plugin, in the project documentation](https://ehrbase.readthedocs.io/_/downloads/en/latest/pdf/)
- [Archived FHIR Bridge](https://github.com/ehrbase/fhir-bridge)
- [Third-party report on FLAT format documentation](https://github.com/platzhersh/oehrpy/blob/main/docs/ehrbase-issues/001-flat-format-documentation-gap.md)

**Better**
- [Better Platform CDR, ODR and MCP preview](https://www.better.care/blog-en/better-platform-cdr-odr-mcp-preview/)
- [Better Platform](https://www.better.care/better-platform/)
- Studio: [AQL builder](https://docs.better.care/studio/connect-in-studio/aql-builder-overview/),
  [understanding data](https://docs.better.care/studio/connect-in-studio/understanding-data/)

**openFHIR**
- [Repository](https://github.com/openFHIR/openfhir)
- [Enterprise and open source editions](https://open-fhir.com/documentation/latest/enterprise.html)
- [AQL](https://open-fhir.com/documentation/latest/aql.html)
- [Messaging](https://open-fhir.com/documentation/latest/messaging.html)
- [Releases](https://open-fhir.com/documentation/latest/releases.html)
- [IPS and EHDS demo](https://open-fhir.com/ehds)
- [FHIR Connect mapping library](https://github.com/SevKohler/FHIRconnect-mapping-lib)

**International Patient Summary**
- [IPS 2.0.1](https://hl7.org/fhir/uv/ips/)
- [Structure of the IPS](https://build.fhir.org/ig/HL7/fhir-ips/en/Structure-of-the-International-Patient-Summary.html)
