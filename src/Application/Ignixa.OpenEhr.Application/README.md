# Ignixa.OpenEhr.Application

The server's application layer: Medino requests and their handlers over the Domain ports (see AGENTS.md and ADR 2612).
Every handler returns an `OpenEhrResult<T>`; `OpenEhrProblem` documents the HTTP status of each problem per endpoint.

## EHR_STATUS subject

The RM makes `EHR_STATUS.subject` mandatory (1..1). A supplied EHR_STATUS without a `subject` is `Invalid` (400) with the
fixed message `EHR_STATUS.subject is mandatory.` and nothing is committed: on `POST /ehr`, `PUT /ehr/{ehr_id}`,
`PUT /ehr/{ehr_id}/ehr_status` and an EHR_STATUS version of a contribution (prefixed `versions[i]: `). A missing subject
skips the RM content validation of that status, so its RM violations appear only once the subject is supplied; other
request checks (such as the supplied `uid`) still report alongside it. An absent body on
`POST /ehr` or `PUT /ehr/{ehr_id}` still gets the default status (`EhrStatusRules.CreateDefault()`, a PARTY_SELF subject
without an external reference). All EHR_STATUS writes share one validation path (`VersionPlan`), so the rule has one
implementation.

## AQL execution

`ExecuteAqlQuery` serves ITS-REST `GET /query/aql` and `POST /query/aql` (`q`, `query_parameters`, `offset`, `fetch`,
`ehr_id`). Its handler, in order:

1. refuses a negative `offset` or `fetch`;
2. parses `q` with the Core AQL parser (`Ignixa.OpenEhr.Aql`);
3. when `ehr_id` is given, requires a FROM that starts with an EHR naming no EHR id of its own (binding over an explicit
   one would replace the author's filter), requires that EHR to exist in the tenant, and binds it as an implicit
   `ehr_id/value` predicate;
4. runs the query on the store's `IAqlExecutor`, passing `offset` and `fetch` through unchanged;
5. maps the outcome:

| Outcome | Problem | HTTP | Text |
| --- | --- | --- | --- |
| Rows | (none: `AqlResultSet`) | 200 | RESULT_SET |
| Negative `offset` or `fetch` | `Invalid` | 400 | `offset and fetch must not be negative.` |
| `q` does not parse (any issue kind) | `Invalid` | 400 | `The AQL query is not valid (line L, column C).`, from the first issue; `The AQL query is not valid.` if it has no position |
| `ehr_id` with a FROM that is not an EHR, or names an EHR id | `Invalid` | 400 | `ehr_id applies only to a query whose FROM starts with an EHR that names no EHR id.` |
| `ehr_id` is not an EHR of the tenant | `EhrNotFound` | 404 | (the Api's) |
| Executor `NotSupported`, scope `Query` | `Invalid` | 400 | `The AQL query uses a construct, value or result size this server cannot execute.` |
| Executor `NotSupported`, scope `Store` (the in-memory store) | `NotSupported` | 501 | `This server's storage does not execute AQL queries.` |
| Executor `Busy` (admission refused) | `ServiceUnavailable` | 503 | `The server cannot run the query now; retry later.` |

Every text is fixed. None quotes the query, a parameter name or value, the parser's issue message, the executor's
`NotSupported` reason or the tenant: all of these can carry submitted values, so they are never surfaced.

**Deviation from ADR 2612 §7.** The ADR says input outside the subset "is rejected with a 400 that names the construct".
The handler answers a 400 with one fixed sentence instead, because the parser's messages and the executor's reasons can
quote identifiers, literals and parameter values from the query. Naming the construct safely needs typed reason codes
from the parser and the executor; F97 adds them, and the sentence can then name the construct from the code.

**Paging.** The query's own `LIMIT`/`OFFSET` select a window of rows; the REST `offset` and `fetch` slice that window
(`offset` rows of the window are skipped, then at most `fetch` are returned). The executor does the slicing; the handler
neither slices nor truncates. The SQL Server executor's row and byte limits are configurable
(`SqlServerAqlOptions.MaxRows`, default 1,000, the most rows one execution returns; and `SqlServerAqlOptions.MaxResultBytes`,
default 8 MiB, the most bytes of returned values it reads). The byte budget measures the materialised cell values (strings
as UTF-16 (2 bytes per char), numbers as 16 bytes, a COUNT as 8, a boolean as 1, an object or array as 16 bytes per char
of its JSON text), not the serialised RESULT_SET. It is a materialisation budget, not only the sum of the returned
cells: a `MIN` or `MAX` also charges its encoded comparison keys, at 2 bytes per character as they are read and before
they are decoded (the text key includes its terminator and escapes, the date-time key its timestamp prefix; a numeric
result adds its 16 bytes after them), so such a query can be refused although its returned cell fits the per-cell sizes above.
A result above either limit is answered as `NotSupported` (scope `Query`, so 400 here), never by truncating it.

**RESULT_SET.** `AqlResultSetJson.Write` writes `meta` (`_type` `RESULT_SET`, `_created` in UTC with milliseconds,
`_generator`, `fetch` and `offset` when the request gave them, and `resultsize`, the number of rows written), `q` (the
query as submitted), `columns` (`name`, and `path` unless the column is an aggregate) and
`rows`. Cells are written as JSON null, strings (temporal values are strings), booleans, exact numbers and JSON values;
any other CLR type is a programmer error and throws. The optional meta `_executed_aql` (the query after parameter
replacement) is omitted: the submitted text is not it, and parameter values are never expanded into the response. The meta `_href` and `_schema_version` are the Api's to add, since
it knows the request URL; a stored query's `name` is not written, since only ad-hoc queries are executed.

## FHIR integration

Configuration is `FhirIntegrationOptions` (`OpenEhr:FhirIntegration`), snapshotted and validated into
`FhirIntegrationSettings` when the container is built. Each served tenant gets at most one FHIR Connect engine, held by
the single `FhirConnectEngineRegistry` and replaced atomically.

### Bootstrap and reload (`BootstrapFhirConnectCommand`)

The host sends `BootstrapFhirConnectCommand(tenantId)` for every tenant of `FhirIntegrationSettings.Tenants` before it
serves requests, and fails startup on any problem; the admin reload endpoint sends the same command for one tenant, and
a problem then keeps the engine in place. It reads `{BootstrapPath}/{tenantId}/templates/*.opt` (top level only, at most
1,000 files and 64 MiB together, strict UTF-8, no links followed) and `{BootstrapPath}/{tenantId}/mappings/**` (the
FHIR Connect loader's own bounds). Every OPT is checked and the mappings loaded before anything is stored; each OPT the
tenant does not have is then provisioned through `UploadTemplateCommand`; one it has with identical text (ordinal) is
unchanged. The engine maps to the bootstrapped templates a loaded root context names.

| Outcome | Problem | HTTP (reload) | Text |
| --- | --- | --- | --- |
| Engine installed | (none: `FhirConnectBootstrapView`, counts only) | 200 | |
| No `BootstrapPath`, or no `{tenantId}` folder | (none: `EngineRegistered` false; the tenant has no engine) | 200 | |
| Tenant not configured | `NotSupported` | 501 | `FHIR Connect is not configured for this tenant.` |
| `BootstrapPath` does not exist | `Invalid` | 400 | `The FHIR integration bootstrap path does not exist.` |
| No `templates` or `mappings` folder, a link, a bound exceeded, not UTF-8, not an OPT (`line L, position P`), two files with one template id and different text, a stored template with different text, an upload refusal | `Invalid` | 400 | one fixed sentence per file, naming it relative to the tenant folder |
| A fatal mapping load issue | `Invalid` | 400 | `The mapping file mappings/{file} is rejected (line L, column C).` per issue (at most 100), never the loader's message |

### `$toopenehr` (`ToOpenEhrCommand`)

`ToOpenEhrCommand(tenantId, body, fhirVersion, templateId)`: `body` is the raw request bytes (never parsed outside the
engine, which bounds them: 8 MiB raw, 4 MiB compact, depth 64); `fhirVersion` is what the Api asserted (R4, else the Api
answers 400/415 itself) and is passed on unchanged; `templateId` is the required query parameter. A pure transform:
nothing is stored and no EHR is touched. The COMPOSITION metadata comes from the tenant's configuration (composer
name, language, territory, setting); its entries' subject is `PARTY_SELF`, given an external reference (namespace the
tenant's `SourceBaseUrl`, `GENERIC_ID` scheme `fhir` with the Patient's logical id, type `PERSON`) only when the engine
reports the source's Patient, which it does not yet (Core p11b). The tenant's `Language` must be a language of the
template, or the composition builder refuses the composition (a fatal `template-constraint` issue at `/name`).

| Outcome | Problem | HTTP | Text |
| --- | --- | --- | --- |
| Converted, with or without issues | (none: `ToOpenEhrView`) | 200 | Parameters, written by `FhirConnectParametersJson.Write` |
| Tenant not configured, or without an engine | `NotSupported` | 501 | `FHIR Connect is not configured for this tenant.` |
| No `templateId` | `Invalid` | 400 | `The templateId parameter is required.` |
| `templateId` not among the engine's templates (ordinal) | `Invalid` | 400 | `The templateId is not a template this tenant's FHIR Connect mappings convert to.` |

The Parameters carry `composition` (`valueString`, canonical openEHR JSON) when there is one, `fidelity` (`valueCode`)
always, `outcome` (an OperationOutcome) when there are issues, and `sourceAdmitted` (`valueBoolean`) when known. Each
issue has the category extension `http://ignixa.org/fhir/StructureDefinition/fhir-connect-issue-category`
(`configuration`, `source-data`, `limit`, `unclassified`), the engine's severity, the FHIR issue type of its category
(`not-supported`, `invalid`, `too-costly`, `processing`), `details` with the engine code (system
`http://ignixa.org/fhir/CodeSystem/fhir-connect-issue`) and the engine's fixed message, `expression` with the FHIR path
when there is one, and `location` with a mapping-file JSON pointer when there is one.