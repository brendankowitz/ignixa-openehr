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

## VERSIONED_COMPOSITION invariants

The RM (1.1.0) requires every version of a composition to keep the first version's `archetype_node_id`
(`Archetype_node_id_valid`) and its persistence (`Persistent_validity`: `COMPOSITION.is_persistent`, true exactly when
the category is `431|persistent|` of the `openehr` terminology). Every update that carries a COMPOSITION is checked
(`VersionedCompositionRules`), in one place, the `ContributionCommitter`'s planning against the store, which every
update path goes through: `PUT .../composition/{uid}` in canonical JSON or XML (`UpdateCompositionCommand`) and FLAT or
STRUCTURED (`UpdateFormattedCompositionCommand`), a contribution's update version (`CommitContributionCommand` and
`CommitSdtContributionCommand`), FHIR `$commit` and the FHIR sync job's updates. A create has nothing to compare with;
a delete carries no content.

- **What is compared.** The new COMPOSITION with the version it follows: the latest version, already read by planning
  (no extra read). For a restore (an update whose preceding version is a deletion) it is the composition that deletion
  deleted (the version the deletion names as its predecessor; when the store has no version under that exact uid, the
  newest version with content from the version listing), which costs one more read, two for that fallback, on restores
  only. Only the root `archetype_node_id`, ordinally (as stored and
  parsed: no case folding or other normalisation, so `openEHR-EHR-COMPOSITION.Test.v1` is not
  `openEHR-EHR-COMPOSITION.test.v1`), and the persistence are compared: an update may change its template (its
  `archetype_details.template_id`) as long as the root archetype stays. A category that is missing or in another
  terminology is normally refused before this check (a missing one by the RM rule, another terminology by the template's
  category constraint); otherwise it counts as not persistent, as `is_persistent` defines it.
- **Why the latest with content, not the first.** The RM states the rule against the first version. For data written
  under the rule the latest version with content has the first's archetype and persistence, by induction, so the answer
  is the same; the server compares with that version because an object whose versions already drifted (stored before
  the rule was enforced, or written straight to the store) must not be locked: an update that keeps the latest
  version's archetype is accepted, and one going back to the first version's archetype is refused. For a restore, whose
  latest version is a deletion, the compared version is the newest version with content (the one the deletion deleted).
- **When.** After the other store checks of the update (the object found, its kind, the preceding version the latest,
  not the last version number), so a stale update is the conflict it is (412 or 409) and never refused against a version
  it does not follow. The template check (b2) runs before it, so a COMPOSITION that does not conform to its template gets
  those findings, not this refusal. Two versions of one composition in one contribution remain a request error of the
  second (`versions[i]: its versioned object is already changed by versions[j]; ...`), so a version is never compared
  with another version of the same contribution.
- **The answer.** `Unprocessable` with one or both fixed texts, in this order, naming no value:
  `The composition's archetype differs from that of its latest version with content: an update keeps the archetype.`
  and `The composition's category differs in persistence from that of its latest version with content: an update keeps a composition persistent, or keeps it not persistent.`
  The composition routes answer 422; a contribution answers 400 (`UnprocessableAsBadRequest`) and prefixes each text with
  the version's label (`versions[i]: `), canonical or simplified-format alike, like a template finding (unlike the
  request errors found against the store, which the canonical contribution leaves unlabelled); the whole contribution
  is refused and nothing is written. FHIR `$commit` answers 422; the sync job fails the entry with the same text on its
  receipt (**Entries**), retried as any failure: correcting the mapping (or the stored composition) lets the next
  attempt commit it. A committed FHIR receipt is replayed before anything is planned, so an otherwise valid replay
  bypasses these invariants.
- **Concurrency.** Stored versions are immutable and the store re-checks atomically that the preceding version is still
  the latest (the in-memory store's gate, the SQL Server store's tenant lock), so a concurrent update that changes the
  latest version makes this one a conflict, and two updates can never both commit against the same compared version.
  No store change is needed.
- **Not checked.** EHR_STATUS and FOLDER have no cross-version invariant in the RM.

## AQL execution

`ExecuteAqlQuery` serves ITS-REST `GET /query/aql` and `POST /query/aql` (`q`, `query_parameters`, `offset`, `fetch`,
`ehr_id`). Its handler, in order:

1. refuses a negative `offset` or `fetch`;
2. parses `q` with the Core AQL parser (`Ignixa.OpenEhr.Aql`);
3. applies the AQL guardrails (below): refuses a `fetch` or `LIMIT` above a configured maximum, and applies a configured
   default `fetch`;
4. when `ehr_id` is given, requires a FROM that starts with an EHR naming no EHR id of its own (binding over an explicit
   one would replace the author's filter), requires that EHR to exist in the tenant, and binds it as an implicit
   `ehr_id/value` predicate;
5. runs the query on the store's `IAqlExecutor`, passing `offset` and `fetch` through unchanged;
6. maps the outcome:

| Outcome | Problem | HTTP | Text |
| --- | --- | --- | --- |
| Rows | (none: `AqlResultSet`) | 200 | RESULT_SET |
| Negative `offset` or `fetch` | `Invalid` | 400 | `offset and fetch must not be negative.` |
| `q` does not parse (any issue kind) | `Invalid` | 400 | `The AQL query is not valid (line L, column C).`, from the first issue; `The AQL query is not valid.` if it has no position |
| `fetch` or `LIMIT` above a configured maximum | `Invalid` | 400 | see "AQL guardrails" |
| `ehr_id` with a FROM that is not an EHR, or names an EHR id | `Invalid` | 400 | `ehr_id applies only to a query whose FROM starts with an EHR that names no EHR id.` |
| `ehr_id` is not an EHR of the tenant | `EhrNotFound` | 404 | (the Api's) |
| Executor `NotSupported`, scope `Query`, `IsResultLimit` | `Invalid` | 400 | `The result of the AQL query is above this server's row or size limit; select fewer or smaller values, or page with a smaller LIMIT or fetch.` |
| Executor `NotSupported`, scope `Query`, otherwise | `AqlUnsupported`, with the `ReasonCode`, and the feature when `IsFeaturePublic` | 400 | one sentence per reason code, see "Refused constructs" |
| Executor `NotSupported`, scope `Store` (the in-memory store) | `NotSupported` | 501 | `This server's storage does not execute AQL queries.` |
| Executor `Busy` (admission refused) | `ServiceUnavailable` | 503 | `The server cannot run the query now; retry later.` |
| Executor `TimedOut` (stopped at the store's time limit) | `ServiceUnavailable` | 503 | `The server stopped the AQL query at its time limit; narrow the query, or retry later.` |

Every text is fixed. None quotes the query, a parameter name or value, the parser's issue message, the executor's
`NotSupported` reason or the tenant: all of these can carry submitted values, so they are never surfaced.

**Refused constructs.** ADR 2612 §7 says input outside the subset "is rejected with a 400 that names the construct". The
executor reports a member of the closed set `AqlUnsupportedReason` (`NotSupported.ReasonCode`), and
`OpenEhrProblem.AqlUnsupported.Detail` maps it to one fixed sentence. The parser's messages and the executor's free-text
reasons can quote identifiers, literals and parameter values from the query, so they are never used.

| `AqlUnsupportedReason` | `errors[]` text |
| --- | --- |
| `Unspecified` | `The AQL query uses a construct, value or result size this server cannot execute.` |
| `Feature` | `The AQL query uses a language feature this server does not support.` |
| `Containment` | `The AQL query uses a class expression, containment or version selector in FROM that this server does not support.` |
| `Predicate` | `The AQL query uses a predicate that this server does not support where it stands.` |
| `Path` | `The AQL query uses a path or variable that this server does not support.` |
| `RepeatedPath` | `The AQL query uses a repeated attribute, or a path that can reach several values, where this server supports only a single value.` |
| `StructuredValue` | `The AQL query uses a whole object or structured value in a place where this server supports only scalar values; use a scalar path inside it.` |
| `Comparison` | `The AQL query uses a comparison that this server does not support for these operands.` |
| `Value` | `The AQL query uses a literal or parameter value that is missing, null or not one this server can compare exactly.` |
| `LikePattern` | `The AQL query uses LIKE with a pattern or operand that this server does not support.` |
| `Function` | `The AQL query uses a function with an argument that this server does not support.` |
| `Aggregate` | `The AQL query uses an aggregate function with values or other columns that this server does not support.` |
| `Ordering` | `The AQL query uses ORDER BY or TOP in a way that this server does not support.` |
| `Negation` | `The AQL query combines NOT with another condition on the same repeated element, which is ambiguous; negate the whole conjunction instead.` |
| `Complexity` | `The AQL query is too complex for this server; use fewer values, paths, containments or nested function calls.` |
| `StoredValue` | `The AQL query reaches a stored value that this server cannot compare, order or return exactly.` |
| `Calculation` | `The AQL query calculates a result that is undefined or that this server cannot return exactly.` |

An executor that names no kind, or an undefined value, gets the `Unspecified` sentence. The API can add a typed
`AqlFeature` as `unsupportedFeature`. The executor decides whether it may be named (`NotSupported.IsFeaturePublic`): the
SQL Server executor allows it for a feature it does not support at all, such as `TerminologyFunction`, and for a supported
feature applied to a whole object or structured value, such as `ORDER BY c` or `MAX(c/context/start_time)`. For any other
refusal the field is omitted, because a supported feature's name alone would mislead.

**Paging.** The query's own `LIMIT`/`OFFSET` select a window of rows; the REST `offset` and `fetch` slice that window
(`offset` rows of the window are skipped, then at most `fetch` are returned). The executor does the slicing; the handler
neither slices nor truncates. The SQL Server executor's row and byte limits are configurable
(`SqlServerAqlOptions.MaxRows`, default 1,000, the most rows one execution returns; and `SqlServerAqlOptions.MaxResultBytes`,
default 8 MiB, the most bytes of returned values it reads). The byte budget measures the materialised cell values (strings
as UTF-16 (2 bytes per char), numbers as 16 bytes, a COUNT as 8, a boolean as 1, a whole object such as
`SELECT c` as the UTF-8 size of its text plus 64 bytes, and any other object or array as 16 bytes per char of its JSON
text), not the serialised RESULT_SET. So 100 compositions of 30 KB, or one of 4 MiB, fit the default.
It is a materialisation budget, not only the sum of the returned
cells: a `MIN` or `MAX` also charges its encoded comparison keys, at 2 bytes per character as they are read and before
they are decoded (the text key includes its terminator and escapes, the date-time key its timestamp prefix; a numeric
result adds its 16 bytes after them), so such a query can be refused although its returned cell fits the per-cell sizes above.
A result above either limit is answered as `NotSupported` with `IsResultLimit`, so 400 with its own sentence here, never
by truncating it.

**RESULT_SET.** `AqlResultSetJson.Write` writes `meta` (`_type` `RESULT_SET`, `_created` in UTC with milliseconds,
`_generator`, `fetch` when the query ran with one (the request's, or the configured default applied when the request and
the query gave none), `offset` when the request gave one, and `resultsize`, the number of rows written), `q` (the
query as submitted), `columns` (`name`, and `path` unless the column is an aggregate) and
`rows`. Cells are written as JSON null, strings (temporal values are strings), booleans, exact numbers and JSON values;
any other CLR type is a programmer error and throws. A whole object (`AqlJsonObject`) is written as its stored text,
unchanged: number lexemes, escapes, whitespace, member order and duplicate names. It was validated when it was created, so
it is not parsed again.
The optional meta `_executed_aql` (the query after parameter
replacement) is omitted: the submitted text is not it, and parameter values are never expanded into the response. The meta `_href` and `_schema_version` are the Api's to add, since
it knows the request URL. `name` (the qualified name) is written at the top level, before `q`, as the ITS-REST Query API
places it, only for the result of a stored query (`AqlResultSet.Name`, set by `ExecuteStoredQuery`; ad-hoc results have
none).

**AQL guardrails.** Three optional properties of `AqlGuardrailOptions` (namespace `Ignixa.OpenEhr.Application.Queries`)
bound what a query may ask for; all are null (off) by
default, so a server without them behaves as before. They apply, in `ExecuteAqlQueryHandler`, after the paging check and
the parse and before the `ehr_id` scoping and the executor, so stored queries (which delegate to it) are bound alike.

| Option | Effect | Problem | HTTP | Text |
| --- | --- | --- | --- | --- |
| `DefaultFetch` | a request with no `fetch`, for a query with no `LIMIT`, runs with this `fetch`; the RESULT_SET reports it as the applied `fetch` (a request `fetch`, or a query `LIMIT`, suppresses it) | (none) | | |
| `MaxFetch` | a request `fetch` above it is refused and nothing runs; a request with no `fetch` is not bounded by it, only by the query's `LIMIT` (see `MaxLimit`) or, for a query without one, by `DefaultFetch` | `Invalid` | 400 | `fetch exceeds this server's maximum of {N}.` |
| `MaxLimit` | a query `LIMIT` above it is refused and nothing runs (a query with no `LIMIT` is not affected: see the default `fetch`) | `Invalid` | 400 | `The query's LIMIT exceeds this server's maximum of {N}.` |

`{N}` is the configured maximum, server configuration rather than a submitted value, so the text may state it. Each
option is a positive integer or null (set to zero or a negative number it throws `ArgumentOutOfRangeException`). A
default above the maximum `fetch` is a configuration error: the module resolves `AqlGuardrails` (a snapshot of the three
options) when the container is built, so `Build()` fails with an `InvalidOperationException` naming both options rather
than the first query. The Web host binds the options at startup from `OpenEhr:Application:AqlGuardrails`; omitted
settings remain off.

<a id="stored-queries"></a>

## Stored queries

ITS-REST 1.1.0 Definition and Query APIs: a stored query is one version of one named AQL query. The Api maps
`PUT /definition/query/{name}[/{version}]` (`query_type` defaults to `AQL`) to `StoreQueryCommand`,
`GET /definition/query[/{name pattern}]` to `ListStoredQueriesQuery`,
`GET /definition/query/{name}/{version}` to `GetStoredQueryQuery`, and `GET` and `POST /query/{name}[/{version}]`
(`query_parameters`, `offset`, `fetch`, `ehr_id`) to `ExecuteStoredQuery` when AQL execution is enabled.
A `StoredQueryView` is the resource: `name` (the qualified name), `type` (`AQL`), `version`, `saved` (a whole millisecond)
and `q`.

**Names.** `[{namespace}::]{query-name}`; the namespace (a reverse domain name such as `org.openehr`) and the
`query-name` each match `[a-zA-Z0-9_.-]+`; at most one `::`; at most 255 characters
(`QualifiedQueryName.MaxLength`); a `query-name` of `aql` (any case) is reserved for the ad-hoc route and refused in every
namespace. Names are kept exactly as given and compared ordinally: `Compositions` and `compositions` are different queries.

**Versions.** `major.minor.patch`, numeric only (no pre-release or build text), no leading zero except `0`, each part
within `int`. Versions order numerically, so `1.0.10` is later than `1.0.9`. A version in a read or execute request may
be a prefix, `M` or `M.m` (or none, or empty): it selects the highest stored version with that prefix, and none selects
the highest version of the name.

**Storing.** A whole version is stored as given. With none, or a prefix, the handler chooses the next version: the
highest stored version of the name matching the prefix with its patch incremented (`1.0.9` becomes `1.0.10`); when none
matches, the prefix completed with zeros (none: `1.0.0`; `2`: `2.0.0`; `2.1`: `2.1.0`). The store's add is the arbiter,
so when a concurrent writer takes the chosen version the handler chooses again from what the store now holds, at most
three attempts in all. A stored query is never replaced.

**Listing.** The pattern is empty or null (all queries), contains `::` (the one query with exactly that qualified name:
`org.openehr::compositions` lists all its versions) or is a prefix of the qualified name (`org.openehr` lists every query
whose name starts with it, so also `org.openehrx`). Only ASCII letters, digits and `_ . : -` are accepted, at most 255
characters. The result is ordered by qualified name (ordinal), then version ascending (numeric); every version of every
matching query is listed.

**Executing.** `ExecuteStoredQuery` resolves the stored text as `GetStoredQueryQuery` does and sends
`ExecuteAqlQuery` with it and the request's parameters, `offset`, `fetch` and `ehr_id` to the ad-hoc handler (injected as
`IRequestHandler<ExecuteAqlQuery, ...>`), so every check, the guardrails and the mapping above are the ad-hoc ones and
its problems are returned unchanged. The `AqlResultSet` carries the query's qualified name.

| Outcome | Problem | HTTP | Text |
| --- | --- | --- | --- |
| Stored, listed, read or executed | (none) | 200 | the view, the list or the RESULT_SET |
| The storage has no stored query port (checked first, before any input is read, so nothing is read or written) | `NotSupported` | 501 | `This server's storage does not support stored queries.` |
| The name is not a qualified query name | `Invalid` | 400 | `The qualified query name is not valid.` |
| The version is not `M`, `M.m` or `M.m.p` | `Invalid` | 400 | `The query version is not a valid SEMVER version or prefix.` |
| `query_type` is not `AQL` (any case; none is `AQL`) | `Invalid` | 400 | `Only the AQL query type is supported.` |
| `q` is empty, blank or does not parse | `Invalid` | 400 | the ad-hoc sentence: `The AQL query is not valid (line L, column C).` (or without the position) |
| The next version would pass `int.MaxValue` in the patch | `Invalid` | 400 | `The query version cannot be incremented.` |
| The list pattern has other characters or is over 255 characters | `Invalid` | 400 | `The query name pattern is not valid.` |
| The exact name and version exist (or a concurrent writer kept taking the chosen one) | `AlreadyExists` | 409 | `A stored query with this name and version already exists.` |
| No stored query of the tenant has that name and a matching version | `NotFound` | 404 | `The tenant has no stored query with this name and version.` |

The texts are fixed and never quote a submitted value. Handlers find the port by a type check on the injected
`ITemplateStore` (`templates as IStoredQueryStore`), as `ListTemplatesHandler` does for `ITemplateSummaryStore`: a store
implements `Ignixa.OpenEhr.Domain.IStoredQueryStore` once it subscribes to the DataLayer test support's opt-in
`StoredQueryStoreContractTests`, and one without it answers 501 for every stored query operation (the in-memory store
and the SQL Server store implement it; the SQL Server store needs the `DomainPorts` migration, final number `0006`,
deployed first: see the SQL Server README's "Schema-first upgrade and rollback"). Stored queries are tenant-scoped: a query stored in one tenant is not
found in another. The port has no delete; removing a stored query is a later capability.

<a id="item-tags"></a>

## Item tags

ITS-REST 1.1.0 EHR API tags (the RM `ITEM_TAG`, `common.tags`): free-text key, value and path annotations on a composition
or the EHR_STATUS, outside change control (a tag creates no version). Four requests serve them; the Api maps the routes
to them: `GET /ehr/{ehr_id}/tags` (`tag_key`, `tag_value`, `tag_target_path`) to `ListEhrItemTagsQuery`, and for each of
`/ehr/{ehr_id}/composition/{uid_based_id}/tags` and `/ehr/{ehr_id}/ehr_status/{uid_based_id}/tags` (the route names
`VersionedObjectKind` `Composition` or `EhrStatus`): `GET` to `GetItemTagsQuery`, `PUT` to `SetItemTagsCommand` and
`DELETE .../tags/{key}` to `DeleteItemTagCommand`. An `ItemTagView` is one tag: `Key`, `Value`, `TargetPath`, `Target`
(the versioned object uid in `D` form, or the version uid text, as the tag's target names it), `TargetKind` and `OwnerId`
(the EHR). The Api renders the `ITEM_TAG`: `target` as a `HIER_OBJECT_ID` or an `OBJECT_VERSION_ID` in the `local`
namespace, typed `COMPOSITION` or `EHR_STATUS` by `TargetKind`, and `owner_id` as the EHR.

**Targets.** `uid_based_id` is read exactly as the composition GET reads it (the shared `UidBasedTarget`): a bare UUID
(`D` form, either case) is the VERSIONED_OBJECT, the container of all versions; a value with two or more `::` must be an
`OBJECT_VERSION_ID` and names that VERSION. The two are independent lists: tags on the container are not tags of any
version, a new version neither moves nor copies tags, and the tags of version N stay on version N. A version uid is
looked up with its object id in lower-case `D` form, as the composition GET looks it up. A UUID-rooted `HIER_OBJECT_ID`
with an extension, a version uid whose object id is not a `D`-form UUID, a branch version (`trunk.branch.version`) and a
version that does not exist name no stored target, so after the EHR check they are `NotFound`. A composition uid used as
the EHR_STATUS (or the reverse) and a uid of another EHR are `NotFound` too. A logically deleted composition (its latest
version is a deletion) can still be tagged and its tags read, and so can its deletion version.

**Listing.** `GET .../tags` is the target's own tags, empty when none. `GET /ehr/{ehr_id}/tags` is every tag of every
target of the EHR (containers and versions of compositions and the EHR_STATUS) selected by the filters; each filter is an
exact, ordinal text match, an empty string is the same as an absent one, a tag with no value or no target path is never
selected by a filter on that attribute, and a text no tag has selects nothing. Lists are ordered by target versioned object
uid (its lower-case `D` text, ordinal), the container's tags before those of its versions (by trunk version number), then key
(ordinal), then target path (ordinal, none first).

**Replacing.** `PUT` replaces the target's whole list with the body (`[{key, value?, target_path?}]`); it does not merge,
an empty list removes every tag, and the answer is the stored list. Tags on one target are unique by the (`key`,
`target_path`) pair, both ordinal (`k` and `K`, or the same key at two paths, are different tags). A `target_path` of
`""` means the whole target and is stored as none (the ITS-REST EHR_STATUS example returns `target_path: ''`), so
`("k", "")` and `("k", null)` are duplicates.

**Deleting.** `DELETE .../tags/{key}` removes every tag of that target with that key (ordinal, nothing trimmed or
case-folded), whatever its target path, and only on that target; the request answers the number removed
(`ItemTagsDeleted.Count`) for the Api's use, and the Api route answers 204 with no body (ITS-REST 1.1.0).

**Bounds.** Key at most 256 characters, value 4096, target path 2048 (UTF-16 characters, `ItemTag.MaxKeyLength`,
`MaxValueLength`, `MaxTargetPathLength`), and at most 100 tags per target (`IItemTagStore.MaxTagsPerTarget`).

**Validation (`SetItemTagsCommand`).** The body is read in full and every failure is listed as `Invalid`, prefixed
`tags[i]: ` with the tag's zero-based index and the check order key, value, target path, then duplicates: a missing or empty
key; a key with leading or trailing whitespace; an empty value (a value of spaces is not empty); a control character
(`char.IsControl`) in the key, value or target path; a key, value or target path over its bound; a non-empty target path
that `Ignixa.OpenEhr.Paths` cannot parse as an archetype path; and a (`key`, `target_path`) pair already used by an earlier
valid tag. A list of more than 100 tags is refused whole, unread (`tags: ...`).

| Outcome | Problem | HTTP | Text |
| --- | --- | --- | --- |
| Read, replaced or listed | (none) | 200 | the list |
| Deleted | (none) | 204 (the Api route; the request returns the count removed for the Api's use) | |
| The storage has no item tag port (checked first, before any input is read, so nothing is read or written) | `NotSupported` | 501 | `This server's storage does not support item tags.` |
| `uid_based_id` is not a UUID, a version uid or a `uuid::extension` id | `Invalid` | 400 | `uid_based_id is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID).` |
| `uid_based_id` has two or more `::` and is not an `OBJECT_VERSION_ID` | `Invalid` | 400 | `uid_based_id is not a valid version uid (uuid::system_id::version).` |
| A body tag is missing (null) | `Invalid` | 400 | `tags[i]: The tag is missing.` |
| Key missing or empty | `Invalid` | 400 | `tags[i]: The key is required and must not be empty.` |
| Key with leading or trailing whitespace | `Invalid` | 400 | `tags[i]: The key must not have leading or trailing whitespace.` |
| Empty value | `Invalid` | 400 | `tags[i]: The value, when given, must not be empty.` |
| Control character | `Invalid` | 400 | `tags[i]: The key must not contain control characters.` (likewise `value`, `target_path`) |
| Over a bound | `Invalid` | 400 | `tags[i]: The key must be at most 256 characters.` (likewise `value` 4096, `target_path` 2048) |
| Target path is not an archetype path | `Invalid` | 400 | `tags[i]: The target_path is not a valid archetype path.` |
| Two tags with one key and target path | `Invalid` | 400 | `tags[i]: Another tag has the same key and target_path.` (the later one) |
| More than 100 tags | `Invalid` | 400 | `tags: A target has at most 100 tags.` |
| The EHR is not in the tenant | `EhrNotFound` | 404 | (the Api's) |
| The EHR has no such composition (or version, or one that cannot be stored) | `NotFound` | 404 | `The EHR has no composition with this uid.` |
| The EHR has no such EHR_STATUS (or version, or one that cannot be stored) | `NotFound` | 404 | `The EHR has no EHR_STATUS with this uid.` |
| The target has no tag with the key to delete | `NotFound` | 404 | `The target has no tag with this key.` |

The refusals are applied in this order, the first that applies being the answer: the port, `uid_based_id`, the body
(`PUT` only), the EHR, the target, the key (`DELETE` only). The texts are fixed and never quote a submitted value. The
handlers find the port by a type check on the injected `IVersionedObjectStore` (`versionedObjects as IItemTagStore`): a
store implements `Ignixa.OpenEhr.Domain.IItemTagStore` once it subscribes to the DataLayer test support's opt-in
`ItemTagStoreContractTests`, and one without it answers 501 for every item tag operation. The in-memory and SQL Server
stores implement it; SQL Server needs the `DomainPorts` migration. The store checks, atomically with each read or write,
that the EHR exists and that the target exists in it with that kind (and, for a version target, that the version exists),
so no handler-side check races the write; a physical delete of a target ("Admin: physical delete" below) removes the target's tags in the same lock or
transaction, so no tag outlives its target (and decrements the template reference count of each COMPOSITION version it
removes). The handler checks the EHR itself only for a `uid_based_id` that can name
no stored target. Tags are tenant-scoped.

**For the Api owner.** The `openehr-item-tag` and `openehr-version-item-tag` headers on composition and EHR_STATUS reads
and writes are Api work over these requests; they are not implemented here. Tag text may contain `"`, `;` and `,` (and
non-ASCII characters), which the header encoding must escape, and a header value is not subject to the body's bounds
until the Api has built the `SetItemTagsCommand` from it.

<a id="ehr-directory"></a>

## EHR directory

ITS-REST 1.1.0 EHR API DIRECTORY: the EHR's directory, one versioned FOLDER per EHR (`EHR.directory`), versioned like a
composition (each write is a contribution of one version whose audit is the version's own; the version uid is
`uuid::system_id::N` and the server stamps it into the FOLDER's `uid`, whatever uid the body carried; the caller's object
is not changed). Four requests, in `Ignixa.OpenEhr.Application.EhrDirectory` (not `.Directory`, which would hide
`System.IO.Directory` in every `Ignixa.OpenEhr.Application.*` namespace):

| Route | Request | Result |
| --- | --- | --- |
| `POST /ehr/{ehr_id}/directory` | `CreateDirectoryCommand(TenantId, EhrId, Folder, AuditInput)` | `VersionView` (version 1) |
| `PUT /ehr/{ehr_id}/directory` (`If-Match`) | `UpdateDirectoryCommand(TenantId, EhrId, IfMatchVersionUid, Folder, AuditInput)` | `VersionView` |
| `DELETE /ehr/{ehr_id}/directory` (`If-Match`) | `DeleteDirectoryCommand(TenantId, EhrId, IfMatchVersionUid, AuditInput)` | `VersionView` (the deletion, no `Data`) |
| `GET /ehr/{ehr_id}/directory[?version_at_time=...&path=...]`, `GET /ehr/{ehr_id}/directory/{version_uid}[?path=...]` | `GetDirectoryQuery(TenantId, EhrId, VersionUid, VersionAtTime, Path)` | `DirectoryView` |

The Api parses the body into an RM `Folder` and the audit headers into an `AuditInput` exactly as for the composition
routes, and passes `If-Match` and `version_uid` as text (quotes stripped): the handlers parse them. `DirectoryView` holds
the selected directory `Version` (its uid, contribution, audit and root FOLDER as `Data`, which name the `ETag` and
`Location`) and the `Folder` the path selects within it (the root for no path; part of the same copy); `IsDeleted` is
the version's. The write results are `VersionView`s as the composition writes return them: `ETag` the version uid, and the
`Prefer` rendering (`return=representation` the committed FOLDER, `return=identifier` the uid, minimal no body) is the
Api's.

**One directory per EHR.** The storage keeps the EHR's directory link, set by the commit that creates the FOLDER and never
removed by a logical delete: a second `POST` is `AlreadyExists` (409, the CNF "create the same DIRECTORY again" case; the
ITS-REST POST response set lists no 409), also after the directory was deleted. A `PUT` whose `If-Match` is the deletion
restores the same versioned object as its next version, with content. ITS-REST 1.1.0 says nothing about writing a
deleted directory; restoring it is a deliberate choice, the same the composition route makes (updating a deleted
composition restores it) and the precedent the design cites from EHRbase (not verified against EHRbase's source here).
A physical delete of the EHR ("Admin: physical delete" below) is the only way to remove the link: it removes the link with
the directory's versions and contributions in the same lock or transaction (and the EHR id stays reserved, so no EHR
created again with the same id could inherit it). A physical delete of the directory alone is not offered.

**If-Match.** Update and delete name the version the client says is the latest. A stale one, or a version of another
object, is `VersionConflict` with the latest version uid: 412 with that `ETag`, for `DELETE` too (ITS-REST answers this
route 412, never the composition delete's 409 `NotLatest`, which the handler converts). So the Api answers both `PUT` and
`DELETE /ehr/{ehr_id}/directory` with its `IfMatchUpdate` problem context (412 and the `ETag` for a stale `If-Match`), and
`POST` and `PUT` with `UnprocessableAsBadRequest` too, since their content errors must be 400 (`PUT` takes both contexts,
as `PUT /ehr/{ehr_id}/ehr_status` does). An `If-Match` that is not an
OBJECT_VERSION_ID is `Invalid`. A delete of a directory whose latest version is already a deletion is `Invalid`
(`The directory is already deleted.`, 400), as a composition's is.

**Path.** `path` names a sub-folder by the values of the FOLDER names from the root down, separated by `/`: one leading
and one trailing `/` are ignored, null, `""` and `/` are the root, and each segment matches a child's `name/value`
ordinally (case, spaces and an empty segment are significant; `a//b` names nothing). No match, or more than one, is
`NotFound` (`The directory has no folder at this path.`); the directory rules make more than one impossible for a FOLDER
written through these requests. The version metadata stays the directory version's whatever the path selects. The path
applies to a version that is not a deletion: a latest or at-time deletion is answered as deleted whatever the path.

**Content.** The FOLDER is validated in this order, each step a content error (`Unprocessable`) and nothing committed:
the bounds, on the caller's object before it is copied or serialised (an iterative walk that visits at most the folder
bound, so a FOLDER that contains itself is refused too); then the RM validator on the server's copy (`name/value` not
blank, OBJECT_REF `namespace` and `type` not blank and a well-formed `id`, every other RM rule); then the directory rules on
that copy: no folder name contains `/`, and the sub-folders of one folder have ordinally distinct names. A missing (null)
`folders` or `items` entry has no canonical JSON form and is refused by the copy (`/folders[1]: the content cannot be
represented in canonical JSON.`). Items are not resolved (an OBJECT_REF may name anything, a deleted composition included). The
errors are listed at index paths (`/folders[1]/items[0]/type: ...`) and never quote a name, id or value; at most 100 are
listed for one FOLDER, then `/: Further errors are not listed.`. A FOLDER has no template, and its archetype is not
checked. The bounds are `DirectoryGuardrailOptions` (each a positive integer, validated when set, read per request).
The Web host binds them at startup from `OpenEhr:Application:DirectoryGuardrails`:

| Option | Default | Refusal (`Unprocessable`, 422) |
| --- | --- | --- |
| `MaxDepth` (the root is depth 1) | 32 | `/: The directory is nested deeper than 32 folders.` |
| `MaxItemsPerFolder` | 1000 | `/: A folder holds more than 1000 items.` |
| `MaxFolders` (the root counts) | 1000 | `/: The directory holds more than 1000 folders.` |

ITS-REST lists no 422 for the DIRECTORY routes, so the Api answers `Unprocessable` 400 on them (its
`UnprocessableAsBadRequest` context, as on `PUT /ehr/{ehr_id}/ehr_status`), with the same message and errors.

**Writes (`CreateDirectoryCommand`, `UpdateDirectoryCommand`, `DeleteDirectoryCommand`).** The refusals are applied in this
order, the first that applies being the answer: the capability; then the plan (the `If-Match`, the audit, the content uid
on update, the content); then the EHR and its directory (update and delete); then the commit's checks (modifiability, the
preceding version, the store's atomic repeat and its one-directory check). A directory write requires a modifiable EHR
(`is_modifiable`), as a composition write does.

| Outcome | Problem | HTTP | Text |
| --- | --- | --- | --- |
| Created | (none) | 201 | |
| Updated | (none) | 200 (204 with `Prefer: return=minimal`, as ITS-REST lists) | |
| Deleted | (none) | 204 | |
| The storage has no directory capability (checked first, nothing read) | `NotSupported` | 501 | `This server's storage does not support the EHR directory.` |
| `If-Match` is not an OBJECT_VERSION_ID (update, delete) | `Invalid` | 400 | `preceding_version_uid is not a valid OBJECT_VERSION_ID.` |
| Invalid audit input | `Invalid` | 400 | (the composition routes' texts) |
| The FOLDER's `uid` names another object (update) | `Invalid` | 400 | `FOLDER.uid does not name the versioned object being updated.` |
| The FOLDER breaks a bound, an RM rule or a directory rule | `Unprocessable` | 400 on these routes | see **Content** |
| The EHR is not in the tenant | `EhrNotFound` | 404 | (the Api's) |
| The EHR has no directory (update, delete) | `NotFound` | 404 | `The EHR has no directory.` |
| The EHR is not modifiable | `NotModifiable` | 409 | (the Api's; its fixed text, `The EHR is not modifiable, so its compositions cannot be changed.`, names compositions, so these routes need a directory-appropriate wording) |
| `If-Match` is stale or names another object (update, delete) | `VersionConflict` | 412, `ETag` = latest version uid | `The preceding version is not the latest version of the versioned object.` |
| The latest version is already a deletion (delete) | `Invalid` | 400 | `The directory is already deleted.` |
| `If-Match` is the latest and numbered `int.MaxValue` | `Invalid` | 400 | `The preceding version is the last version a versioned object can have; no version can follow it.` |
| The EHR already has a directory (create) | `AlreadyExists` | 409 | `The EHR already has a directory.` |

**Read (`GetDirectoryQuery`).** The answers come in this order: the capability, the selector, the EHR, the directory, the
version, the path.

| Outcome | Problem | HTTP | Text |
| --- | --- | --- | --- |
| Found | (none) | 200, the FOLDER at the path | |
| The latest version, or the one current at `version_at_time`, is a deletion (any path) | (none, `IsDeleted`) | 204, no body | |
| The storage has no directory capability (checked first, nothing read) | `NotSupported` | 501 | `This server's storage does not support the EHR directory.` |
| `version_uid` is not an OBJECT_VERSION_ID | `Invalid` | 400 | `version_uid is not a valid OBJECT_VERSION_ID.` |
| Both `version_uid` and `version_at_time` | `Invalid` | 400 | `Give either a version uid or a time, not both.` (not reachable through the two ITS-REST routes) |
| The EHR is not in the tenant | `EhrNotFound` | 404 | (the Api's) |
| The EHR has no directory | `NotFound` | 404 | `The EHR has no directory.` |
| `version_uid` names no version of the directory (another object's included) | `NotFound` | 404 | `The directory has no version with this uid.` |
| `version_uid` names a deletion | `NotFound` | 404 | `The directory version with this uid is a deletion.` |
| No version at `version_at_time` (before the directory existed) | `NotFound` | 404 | `The directory has no version at the given time.` |
| The path names no folder (or more than one) | `NotFound` | 404 | `The directory has no folder at this path.` |

**Capability.** The handlers find it by type checks on the injected instances: a read needs the `IVersionedObjectStore` to
be an `Ignixa.OpenEhr.Domain.IFolderStore`; a write needs the `IOpenEhrUnitOfWork` to be one too (only such a unit of work
keeps the link). A store implements it once it subscribes to the DataLayer test support's opt-in
`DirectoryStoreContractTests`; the in-memory and SQL Server stores do. The committer never hands a
FOLDER version to a unit of work that is not an `IFolderStore` (a programmer error that throws, the directory and
contribution handlers having answered 501 first). The generic versioned-object reads (`GetVersionedObjectQuery`, `GetVersionQuery`,
`GetRevisionHistoryQuery`) and the composition and EHR_STATUS reads scope by kind, so a directory's uid is `NotFound`
through them; the item tag requests tag compositions and EHR_STATUSes only (any other kind is a programmer error that
throws); AQL does not reach a FOLDER's content.

**Contributions (`CommitContributionCommand`, CNF NE-023).** A contribution (`POST /ehr/{ehr_id}/contribution`) carries
VERSION&lt;FOLDER&gt; and writes the directory exactly as the requests above do, through the same planners
(`VersionPlan.NewFolder`'s rules: the same `DirectoryGuardrailOptions` bounds, RM validation, directory rules and fixed
texts, prefixed `versions[i]: `) and the same store link. FOLDER has no template, so a FOLDER version has no template check
and states no revision precondition. FOLDER versions may be mixed with COMPOSITION and EHR_STATUS versions; FOLDER items
are OBJECT_REFs and are not resolved, so they may name compositions the same contribution creates. Ingestion and the new-EHR
paths stay composition-only (FHIR never writes a FOLDER).

| Change type | Version | Outcome |
| --- | --- | --- |
| 249 creation | FOLDER data, no `preceding_version_uid` | Creates the EHR's directory (version 1, server uid) and sets the link atomically with the commit, as `POST /ehr/{ehr_id}/directory` does. |
| 250, 251, 252 | FOLDER data, `preceding_version_uid` the directory's latest | The next version; after a logical delete it restores the same directory, as `PUT` does. The FOLDER's `uid`, if any, must name the directory. |
| 523 deleted | no data, `preceding_version_uid` the directory's latest | A logical delete (`FolderDelete` semantics): the link is kept. A delete's kind comes from the **stored** kind of its preceding version, read by the committer: a delete whose preceding version is the directory's FOLDER deletes the directory, and one whose preceding version is a COMPOSITION deletes that composition, as before. |
| 523 deleted | FOLDER data | The same delete of the directory; the content is not kept, but it names the kind, so a preceding version of a composition is the kind mismatch below rather than a delete of that composition. |

| Refusal | Problem | HTTP | Text |
| --- | --- | --- | --- |
| A second FOLDER version (any change types; listed once with the planning errors) | `Invalid` | 400 | `versions: a contribution can change the EHR's directory only once.` |
| A FOLDER update or delete whose preceding version is a composition or the EHR_STATUS | `Invalid` | 400 | `The version's content and its preceding version are of different kinds (directory, composition).` (or `EHR_STATUS`) |
| A COMPOSITION update, or a delete carrying a COMPOSITION, whose preceding version is the directory | `Invalid` | 400 | `The version's content and its preceding version are of different kinds (composition, directory).` |
| A delete without data of the EHR_STATUS (still refused) | `Invalid` | 400 | `The version's content and its preceding version are of different kinds (composition, EHR_STATUS).` |
| A FOLDER breaks a bound, an RM rule or a directory rule | `Unprocessable` | 400 on this route | the **Content** texts, prefixed `versions[i]: ` |
| A FOLDER version, and the storage has no directory capability (the versioned object store or the unit of work is not an `IFolderStore`) | `NotSupported` | 501 | `This server's storage does not support the EHR directory.`, after planning found no error and before the template check, so before anything is read (the contribution uid lookup included); a contribution without FOLDER is unaffected |
| A delete without data whose stored preceding version is a directory, on such a storage | `NotSupported` | 501 | the same text; only the read shows its kind; judged by the same capability, so a storage the handler refuses is refused here too |
| A delete without data found to be a second FOLDER version once its kind is read | `Invalid` | 400 | the one-directory text above |
| A FOLDER create in an EHR that already has a directory (also a deleted one) | `AlreadyExists` | 409 | `The EHR already has a directory.` (the store's `DirectoryAlreadyExists`, checked before the object-uid reuse) |
| The directory is already deleted (delete) | `Invalid` | 400 | `The directory is already deleted.` |

A content of any other RM type is `Invalid` `versions[i]: data must be a COMPOSITION, an EHR_STATUS or a FOLDER.`. A FOLDER
version needs no SQL obligation beyond the `IFolderStore` ones below: the store sees the same `VersionWrite`s, at most one
FOLDER per contribution (`ContributionWrite` guards it as a programmer error, the store keeps its own one-directory check),
whichever route wrote them. A physical delete of the EHR removes a directory written by contributions like any other (the
closure is unchanged; FOLDER versions are never ingestion sources, so they add no digest, `SourcePurged` or pending receipt).

**CNF fixture exception M1-F32.** `vendor/openehr-cnf-compositions/contributions/valid/minimal/folder.contribution.modification.json`
(the NE-023 modification) has `versions[0].commit_audit.change_type.defining_code.code_string` = `"249"` (creation, line 32)
under the value `"modification"` (expected `"251"`); that is the defect. The file alone has an empty
`preceding_version_uid.value` (`""`), but the CNF flow commits it through the keyword
`commit CONTRIBUTION - with preceding_version_uid (JSON)`, which injects the creation's real version uid, so the answer
is the same either way. The change type's code
decides the operation, so by the spec's rules it is a creation; the Api reads a present `preceding_version_uid` (empty
or not) as a preceding version, so the creation names one and planning refuses it, `Invalid` (400)
`versions[0]: A creation (change_type 249) has no preceding_version_uid.`, before the store could answer the directory the
CNF flow's creation already made (409). It is not worked around. NE-023 therefore resolves to: the creation
(`folder.contribution.creation.json`) passes; the modification is M1-F32 (`CnfDirectoryContributionTests`, with the file
as it is and with the creation's version uid injected). The
conformance report's NE-023 entry and the named exception still describe the old 400 and need updating by their owner.

**SQL Server store (`IFolderStore`).** Schema migration `0007` (`Directory`) admits the kind `VersionedObjectKind.Folder`
(3). A FOLDER's versions are stored like any other object's; it gets no node rows. How the store meets the contract:

- **The link** is the FOLDER's own `dbo.VersionedObject` row, not a separate table, so it is written with the FOLDER, rolls
  back with it and stays after a logical delete. `GetDirectoryUidAsync` reads it by tenant and EHR.
- **The check.** Every write of a tenant runs under one transaction-owned exclusive lock. Under it, a FOLDER creation reads
  the link before the object-uid check and before the first write, and returns the typed
  `CommitResult.DirectoryAlreadyExists` when the EHR has one, so a creation reusing the directory's uid answers it too.
- **The unique index** on (TenantId, EhrId) for FOLDER objects is a backstop only: the store maps no SQL exception to a
  typed result, so a key violation throws and rolls the whole contribution back.
- **The tests.** The store subscribes to `DirectoryStoreContractTests`, whose races pin that the lock serialises directory
  writes and whose mixed-contribution cases pin that a refused contribution leaves the link unchanged and stores nothing.
  SQL-only tests pin the same for a database failure after the FOLDER was written.

The SQL Server store implements physical delete ("Admin: physical delete"). Deleting an EHR removes the directory's
object row with its versions and contributions in the same transaction.

<a id="admin-physical-delete"></a>

## Admin: physical delete

ITS-REST 1.1.0 Admin API (DEVELOPMENT): `DELETE /admin/ehr/{ehr_id}` physically deletes an EHR and everything owned by
or associated with it (compositions, EHR_STATUS, ITEM_TAGs, contributions, every historical version): 204 when done
synchronously, 404 for an unknown EHR. ADR 2613 (Goals M1.4) also asks for the physical delete of one composition, which
ITS-REST has no route for; it is served as a documented extension. Physical delete is distinct from a logical delete (a
deleted version) and is always audited: it leaves a tombstone. Two requests, in `Ignixa.OpenEhr.Application.Admin`,
relative to the tenant's openEHR base like every other route:

| Route | Request | Result |
| --- | --- | --- |
| `DELETE /admin/ehr/{ehr_id}` | `PurgeEhrCommand(TenantId, EhrId, ActorId, Reason)` | `PurgeView` |
| `DELETE /admin/ehr/{ehr_id}/composition/{versioned_object_uid}` (extension) | `PurgeCompositionCommand(TenantId, EhrId, VersionedObjectUid, ActorId, Reason)` | `PurgeView` |
| `DELETE /admin/ehr/all{?ehr_id*}` | none | The Api answers 405: ITS-REST allows a production server to refuse the bulk delete, and this one offers none. |

The Api passes `versioned_object_uid` as text: the handler parses it as the composition routes do (the hyphenated UUID,
`D` form, either letter case). `Reason` is a `PurgeReason` (`GdprErasure` = 1, `AdministrativeCorrection` = 2); ITS-REST
has no parameter for it, so the Api chooses how a client states it (a query parameter, say), defaulting to
`GdprErasure` so the ITS-REST route works as specified; an undefined value reaches the handler and is `Invalid`.
`PurgeView(AlreadyPurged, DeletedAt, Counts)` says whether this request removed the target (with the `PurgeCounts` of the
rows removed) or an earlier one had (no counts); the Api answers 204 with no body either way, and may log the counts. M1
is synchronous only: the server never answers 202.

**Authorization (the Api's).** Both requests are admin requests: the Api requires tenant access and its `OpenEhrAdmin`
policy (as for the FHIR Connect reload), and supplies `ActorId`, the authenticated principal's stable id (an object id or
subject claim, never a display name). Never anonymous: a host without an attributable actor (LocalDemo without
authentication) must not reach the handler; the Api refuses first (401 or 403). The handler checks only that the actor
is well formed (`PurgeAudit.IsValidActorId`: not blank, at most 256 UTF-16 code units, no control character, no unpaired
surrogate). Every request over the tombstones is admin-gated too: `IPhysicalDelete.GetTombstoneAsync` has no request in
M1 (no listing, no `GET`), and any later one is an admin request.

**Outcomes.** In this order, the first that applies being the answer: the capability and the purge key (both checked
before the request is looked at or anything is read); then the request (`Invalid` lists every request error it finds, in
the order `versioned_object_uid`, actor, reason); then the store's purge, decided atomically (`IPhysicalDelete.PurgeAsync`).
No text names an id.

| Outcome | Problem | HTTP | Text |
| --- | --- | --- | --- |
| Purged now | (none) | 204 | |
| Already purged (a repeat, or a composition its EHR's purge removed): the existing tombstone stands, nothing changes | (none) | 204 | |
| The unit of work is not an `IPhysicalDelete` | `NotSupported` | 501 | `This server's storage does not support physical delete.` |
| The tenant has no purge key (`ISourceKeyDigester.CurrentKeyId` is null, or the store finds none when it purges: `PurgeKeyUnavailableException`, nothing changed) | `NotSupported` | 501 | `This server is not configured to tombstone purged data.` |
| `versioned_object_uid` is not a hyphenated UUID (composition) | `Invalid` | 400 | `versioned_object_uid is not a valid UUID.` |
| The actor is not well formed | `Invalid` | 400 | `The purge actor is not valid.` |
| The reason is not a defined `PurgeReason` | `Invalid` | 400 | `The purge reason is not valid.` |
| The EHR is not in the tenant (and no tombstone covers the target) | `EhrNotFound` | 404 | (the Api's) |
| The EHR has no COMPOSITION with the uid (another kind's uid included) | `NotFound` | 404 | `The EHR has no composition with this uid.` |
| A FHIR ingestion receipt for the target is Pending | `AlreadyExists` | 409 | `The EHR has FHIR ingestion receipts that have not settled; retry after they do.` |
| The purge would remove more rows than `PhysicalDeleteOptions.MaxRowsPerPurge` | `AlreadyExists` | 409 | `The purge exceeds this server's synchronous limit.` |

ITS-REST lists no 409 for `DELETE /admin/ehr/{ehr_id}`; both 409s are refusals with nothing changed, which a client can
retry (the receipt settles) or take to an operator (the bound). The store needs the tenant's current purge key for every purge
(it takes the key id first, as the one key of all the purge's digests): a key withdrawn between the handler's check and the
purge is `PurgeKeyUnavailableException`, nothing changed, which the handler answers with the same 501. Any other exception
propagates (500).

**Pending.** ADR 2613, decision 3: '"Pending" in C-DOMAIN@3 means a receipt in the Pending state for that EHR. The delete
is refused until that receipt settles.' A receipt is attributed to a target through its source resource's association
(the association points into the EHR, or at the composition for a composition purge). A receipt whose source has no
association, or one pointing elsewhere, never blocks, and the tenant is never blocked as a whole. A Failed receipt does
not block. A Pending or Failed receipt is removed by the purge only when its source is associated into the target, or
when the purge erases its source at resource scope; any other one is kept (the purge cannot attribute it), such as the
sync job's failures for an erased Patient's resources that were never committed. Such a receipt goes when an ingestion
attempt of that version reaches the store's commit and is refused (`SourcePurged` removes the refused version's own
unsettled receipt): a `Failed` one only through `$commit`, since the sync job skips `Failed` receipts before the store,
and a `Pending` one through a retry that reaches the commit (one that fails before it is recorded as an ordinary
failure).

**Bound (`PhysicalDeleteOptions`).** `MaxRowsPerPurge` (default 10000, a positive integer validated when set, read per
request) bounds the rows one synchronous purge removes, as `PurgeCounts.Rows` counts them: every row of the closure, one
logical row per record whatever the store's layout (versions, versioned objects, contributions removed and trimmed, item
tags, receipts, associations, and for an EHR its record, its directory link and its subject link, one each). Rows a store
derives from versions (the SQL node index, a path-index side table, the in-memory template reference counts) are not
counted: they follow from the versions counted, so the bound means the same on every store. The store counts before it
removes anything. The
module registers the options unless the host registered its own; they are not bound from configuration yet.

**Closure.** The store removes, in one lock or transaction with the tombstone write, everything listed in the Domain
README ("C-DOMAIN@3 (physical delete)") and `IPhysicalDelete`: for a composition, its versioned object and every version
(logical deletions included), the item tags on it and its versions, its references from contributions (a contribution
left with other references keeps its uid, audit, time and their order; one left empty is removed), the associations
pointing at it and the receipts attributable to it (a committed receipt by the contribution it committed, never by an
association that may since have moved to another EHR; a Failed one by its source's association; and every other Pending or Failed receipt of a source the purge erases at resource scope, such as the sync job's failures for a source first committed without a version id, which has no association to block or attribute by), the versionless
ingestion provenance of every contribution holding a removed version (removed with the contribution, cleared from a
trimmed one), and its template references; the EHR stays. For an EHR, every
versioned object (compositions, EHR_STATUS, FOLDER) with the same rows, every contribution, the directory link, the
subject link and the EHR record. Kept: ingestion checkpoints, templates and their protections, stored queries, every
other EHR. A composition purge leaves the items of the EHR's FOLDER versions that reference the purged composition's
uid as they are (an object reference, no clinical content); since the uid is reserved, the reference never resolves
again. A purged EHR id and every purged versioned object uid stay reserved: a later create with one is the ordinary
409 (`EhrAlreadyExists`, `VersionedObjectAlreadyExists`), and a commit planned against the target before the purge fails
after it rather than recreating the purged EHR or objects; a later commit that creates new objects (new uids) in an EHR
that survives is new data and is not stopped by the purge.

**Tombstone (the M1 audit record).** ADR 2613's M1 acceptance ("physical delete is shown to remove the data and to write
an audit record") is met by the tombstone until M3's FHIR AuditEvent (C-AUDIT@1): the tenant, the target, the time (UTC,
milliseconds), the actor and the reason, and HMAC digests of two kinds, under the one purge key the store snapshots first.
No clinical content, no raw source identifier.

- A *version digest* of every committed receipt the purge removes (the source version it committed), always, whatever
  else survives.
- A *resource digest* of each candidate source (the source of an association or committed receipt the purge removes,
  the source a removed or trimmed contribution recorded as ingested without a version id, and, for an EHR purge, the
  FHIR Patient of every subject link in its EHR_STATUS history), written only when the purge removes its last owner.
  Owners, judged when the purge runs: an association of the source the purge does not remove; a committed receipt of
  the source (any version, any EHR) the purge does not remove; a versionless provenance of the source on a contribution
  the purge neither removes nor trims; and, for a Patient-typed source
  however it became a candidate, an EHR subject link with its subject key (endpoint as namespace, logical id as id) the
  purge does not remove.

Pending and Failed receipts are neither candidates nor owners and leave no version digest; a source ingested without a
version id has no receipt, so only the resource rule applies to it: the store keeps its key with the committed
contribution (`ContributionWrite.IngestedSource`, the *versionless provenance*), which makes the source a candidate of
a purge that removes or trims that contribution and an owner while it survives. A re-ingest, with or without a version
id, is refused once the purge that removes the source's last owner writes its resource digest; while another owner
survives (another composition's provenance, a committed receipt, an association), this purge writes no resource digest,
so it refuses no retry resource-wide, but a retry naming a version whose committed receipt this or an earlier purge
removed is still refused by that version's digest. The guarantees, exactly: no resource digest is written
while, at purge time, an association, a committed receipt, a versionless provenance or (for a Patient) a subject link
of the source survives the purge, so erasing one EHR never stops ingestion of a source another EHR still
holds through one of them. Surviving data without such an owner does not hold its source back: when one contribution
under one receipt created two compositions and one is purged, that receipt goes with the trimmed contribution, so the
source is tombstoned although the other composition survives (its data stays; only a re-ingest of the source is
refused). An owner created after the purge does not lift a digest (digests are never removed). A version digest
refuses that version only, never a surviving earlier version (its receipt still replays) nor a new version; no digest is
written when there is no qualifying receipt, association, versionless provenance, or FHIR Patient subject link in the purged data's history (data
written through the openEHR API under a subject that is not a FHIR Patient link leaves none; an EHR purge still digests the
FHIR Patient its EHR_STATUS history names, even with no receipt or association). `IPhysicalDelete.IsSourceVersionTombstonedAsync`
matches either kind for a source version (`IsSourceTombstonedAsync` matches the resource digest alone); the store makes
the same checks itself when it ingests (below).

**Ingestion of an erased source.** The store refuses it, in the same lock or transaction as the write, so a purge and an
ingestion of the same source serialise: either the ingestion committed first and the purge removed it, or it is refused.
Nothing in the application checks the digests beforehand; the store's answer is the only gate.

| Write | Refused when | Store answer | `$commit` | FHIR sync job |
|---|---|---|---|---|
| Commit with an ingestion write (receipt) | the receipt's version digest or its source's resource digest is kept | `CommitResult.SourcePurged`, nothing applied (no version, contribution, receipt, association or checkpoint); the refused version's own Pending or Failed receipt, if any, is removed in the same step (for this row and the new-EHR row below) | 409, `The FHIR source was physically deleted from this server and is not ingested again.` | `Purged` |
| Commit of a source without a version id (no receipt; `ContributionWrite.IngestedSource`) | its resource digest is kept | `SourcePurged` | 409, same text | (the job always has a version id) |
| Commit creating a new EHR for a FHIR writer (an ingestion write, an `IngestedSource` or a stated `ExpectedSubjectLink`) | the FHIR Patient its EHR_STATUS links has a kept resource digest | `SourcePurged` | 409, same text | `Purged` |
| `IIngestionStore.RecordFailureAsync` | the version's version digest or its source's resource digest is kept | throws `SourcePurgedException`, nothing recorded; the version's own Pending or Failed receipt, if any, is removed | (not called) | `Purged` |

- **Precedence.** The check runs after the commit's programmer-error checks (which throw) and before every precondition,
  receipt first, then the ingested source, then the Patient: an erased source answers `SourcePurged` whatever else (its
  purged EHR or composition, a receipt already committed, an association conflict) the commit would have met, so the
  refusal is terminal. The text never names the source.
- **What is not checked.** A contribution with none of the markers above (every openEHR REST write, including `POST
  /ehr` for the erased Patient's subject) is not checked and needs no key. A version digest refuses that version only: a
  surviving version still replays, and a new version of a source that still has an owner is new data. An ingestion that
  creates new objects in a surviving EHR is governed by these digest checks, not by the reserved ids (which stop only
  the purged EHR id and object uids from being created again). So once a REST `POST /ehr` recreates an EHR for the
  erased Patient (an unchecked write, with a new EHR id), `$commit` and the sync job find that EHR by the Patient's link
  and ingest the Patient's other, non-erased sources into it (the new-EHR check applies only to a FHIR writer creating
  the EHR); the erased sources stay refused by their own digests.
- **Keys.** With no tombstone digest in the tenant no key is needed, so a tenant that never purged ingests exactly as
  before, keys configured or not. With digests kept, each check makes one HMAC per digest kind per kept key id (index
  lookups, never a scan); a kept key id the provider no longer has throws `PurgeKeyUnavailableException` for every checked
  write of the tenant (fail closed: the store cannot tell an erased source apart without it), even one whose source
  matches under another kept key id (every kept key id is digested before any answer), nothing applied: `$commit`
  answers 500 and the sync run ends with the exception at that entry, its checkpoint unchanged.
- **Known M1 limit: unattributable failures.** A purge removes a Pending or Failed receipt only when its source is
  associated into the target or erased at resource scope. The raw keys of failures the purge cannot attribute (an
  erased Patient's resources the sync job failed and never committed) remain until that version is attempted again and
  refused, and are listed by `ListFailedFhirReceiptsQuery` (when `Failed`) until then. A `Failed` receipt is cleared
  only by a `$commit` of that version the store refuses: the sync job skips a `Failed` receipt before the store. A
  `Pending` receipt is cleared only when its retry reaches the store's commit and is refused; a retry that fails before
  the commit (its Patient missing, say) is recorded as an ordinary failure on that receipt.
- **Purges under a running ingestion.** The FHIR committer plans again (within its attempts) when a purge removed an EHR,
  composition, association or receipt it read, so the replan meets the store's answer rather than an exception; see
  `$commit` below.

**Purge keys.** `IPurgeKeyProvider` is the host's: each tenant's current key (`PurgeKey`: a key id and at least 32 bytes
of secret material, never logged) and every retained key by id. The module registers `NoPurgeKeys` (no key for any
tenant, so every purge is 501) and one `HmacSourceKeyDigester` over the selected provider as the `ISourceKeyDigester`,
each unless the host registered its own; the in-memory data layer and the Web host's SQL Server registration build their
store with the container's digester and `TimeProvider`, so the handlers and the store digest alike.

- The shipped Web host uses a deployment-wide ring from protected configuration; see [Web purge key setup and
  rotation](../Ignixa.OpenEhr.Web/README.md#physical-delete-and-purge-keys). A custom host can supply its own provider,
  including tenant-specific rings. Rotation makes a new key current and retains earlier keys under their original IDs
  and with their original material for as long as any tombstone names them. A missing retained key causes
  `IsSourceTombstonedAsync` and checked ingestion to throw `PurgeKeyUnavailableException`: ingestion fails closed
  rather than letting a purged source back in. With no tombstone digest in a tenant, those checks need no key.
- `EphemeralPurgeKeyProvider` is an explicit option for custom development hosts whose data and tombstones do not
  outlive the process. The shipped Web host does not enable it, and LocalDemo alone does not provide an attributable
  purge actor.

**For a SQL store (`IPhysicalDelete`).** The SQL Server store implements the capability; without a purge key
from the host the application still answers 501. A SQL store must:

- run the whole purge in one write transaction under the per-tenant exclusive lock every write takes
  (`RunInWriteTransactionAsync`, `sp_getapplock`): the tombstone and reserved-id lookups, the existence checks, the pending
  receipt check, the row counts (`SELECT COUNT` per `PurgeCounts` class, the logical rows only, never the derived node-index
  or path-index rows; the Pending and Failed receipts of the sources erased at resource scope included, so the owner
  rules are decided before the counts; compared with the bound before any `DELETE`), the tombstone
  insert and every delete; a refusal or an exception rolls everything back;
- delete, in that transaction, every row class of the closure, including the node index rows the commit derives per
  COMPOSITION version and any later derived per-version table (the AQL path-index side table): a derived row never
  outlives its version; the directory link row and both subject link directions go with the EHR;
- keep the tombstones (tenant, target kind, EHR id, composition uid, time, actor, reason) and their digests of both kinds
  (tenant, key id, HMAC, kind; indexed for the lookup by tenant, key id and HMAC, so a lookup costs one indexed seek per
  digest kind and key id the tenant's digests name, never a scan), with the owner rules above decided in the purge's
  transaction for the purge's candidate sources only, by indexed seeks (receipts, associations and versionless
  provenance by tenant and source resource, subject links by subject key). (The in-memory store keeps no receipt index
  by source, so its owner discovery scans every receipt of the tenant under the lock whenever a candidate stays unowned,
  that is, whenever the purge writes a resource digest, and none when the purge has no candidate.);
- keep the reserved ids (tenant, EHR id or versioned object uid) that `CommitAsync`'s existence checks consult,
  answering `EhrAlreadyExists` and `VersionedObjectAlreadyExists`;
- take the application's `ISourceKeyDigester` and a clock on construction, digest in the process with it (no secret reaches
  SQL; the digest input encoding, length-prefixed UTF-16 code units for every part, is part of the cross-store contract, so
  SQL never recomputes a digest itself and a key with an unpaired surrogate digests as any other),
  and stamp `PurgeTombstone.DeletionTimeOf` (truncated to the millisecond, which a `datetime2(7)` column holds exactly);
- keep `ContributionWrite.IngestedSource` with the committed contribution (a source endpoint, resource type and
  logical id in `dbo.ContributionSource`, one row per contribution that has one and none otherwise, so the contribution row carries no source column; indexed by tenant and source), delete it with the contribution and clear it when a
  purge trims the contribution, all in the purge's transaction; it is not a row of its own in `PurgeCounts`;
- enforce the ingestion refusals above in `CommitAsync`'s and `RecordFailureAsync`'s own transactions, under the same
  tenant lock, by the indexed digest lookup (the digests computed in the process with the shared digester, one per kind
  and kept key id), at the same point of the commit order (after the programmer-error checks, before every
  precondition), applying nothing of the write on a refusal. A `SourcePurged` refusal of `CommitAsync` deletes the
  refused version's own Pending or Failed receipt and commits that deletion (the transaction is not rolled back). The
  same removal in `RecordFailureAsync` is defensive: while the purge contract holds it is unreachable (an erased
  version's receipt was committed and went with the purge, and an erased source's unsettled receipts go with the purge
  that erases it), so rolling it back together with the `SourcePurgedException` is acceptable;
- subscribe to `PhysicalDeleteContractTests` (and the port guard), whose races (a stale update, a second purge, a
  re-create of the EHR id, a tag write, a directory write, an ingestion, a failure record and a replay of the same source)
  pin that the tenant lock serialises them; its ingestion part (`PhysicalDeleteIngestionContractTests.cs`) pins the
  refusals, their precedence and the key rules.
<a id="template-lifecycle"></a>

## Template lifecycle

**Before upgrading: stored templates the new parser refuses.** Every use of a stored template parses its stored text
again (`TemplateCatalog`), so when a parser release tightens its bounds, a template it once accepted can stop loading.
From the release that bounds every OPT identifier at 256 characters (node ids, archetype ids, codes, terminology ids,
languages, term keys and target path segments; see the Templates README), a stored template with a longer one fails
every lookup with `StoredTemplateUnparseableException`: the Api answers 500 `A stored template could not be read`, and
logs at Error `A stored template could not be read; trace id <id>. Tenant id: <tenant>. Template id: <template_id>. ...`
(the id escaped, and bounded to 128 characters plus a length and a SHA-256 prefix of the whole id; see the Api README),
so the template can be found. Nothing rewrites it. Before upgrading, check the stored templates: for each tenant, list them
(`GET /definition/template/adl1.4`) and fetch each OPT as stored (`GET /definition/template/adl1.4/{template_id}`,
which does not parse it), or read the template store directly, then parse every text with the new release's
`OperationalTemplateParser.Parse` (package `Ignixa.OpenEhr.Templates`). A text it refuses throws
`OperationalTemplateParseException`, whose reason names the field (`'node_id' exceeds the maximum length of 256
characters`) and whose `LineNumber`/`LinePosition` locate it. Resolve each before upgrading: replace or delete it while
no stored composition uses it; a template compositions use cannot be changed, so it blocks the upgrade.

Operational templates are provisioned by upload (`POST /definition/template/adl1.4`, `UploadTemplateCommand`), listed
(`GET /definition/template/adl1.4`, `ListTemplatesQuery`) and read (`GetTemplateQuery`) as before; C-DOMAIN@3 adds
replacing and deleting a template while no stored composition uses it and the tenant's FHIR Connect bootstrap does not
depend on it, as two administrative requests
(`ReplaceTemplateCommand`, `DeleteTemplateCommand`; their routes are the Api owner's later task), a re-upload policy for
the upload route, and a commit precondition that keeps a composition from being stored against template text it was not
validated with. Every answer is a `TemplateView`, the ITS-REST TemplateMetadata: `template_id`, `concept`,
`archetype_id`, `created_timestamp` (a whole millisecond).

**Referenced.** A template is *referenced* while some COMPOSITION version stored in the tenant names its template id
(ordinal, trailing whitespace included) as `archetype_details.template_id`: in any EHR, at any point of its history (an
older version of a composition since moved to another template, and the versions of a logically deleted composition,
count). Only a physical delete ("Admin: physical delete") removes versions, so a referenced template stays referenced
until every COMPOSITION version naming it is physically deleted. The store decides it atomically with the change (`ITemplateLifecycle`).

**Protected (FHIR Connect bootstrap).** A template the tenant's FHIR Connect bootstrap depends on (every OPT of the
tenant's bootstrap files the installed engine was built over, mapped or not, and every one a running reload has just
provisioned or found unchanged, from the moment the reload stores it) cannot be replaced or deleted by any path while it
is a dependency: an upload of different text (under `ReplaceUnreferenced`), `ReplaceTemplateCommand` and
`DeleteTemplateCommand` answer 409 with the same texts as for a referenced template, and the stored template and the
installed engine are kept, so the operator's reload keeps working. An upload of the stored text is 409 under the default
`Reject` policy, as for any taken id; under the opt-in `ReplaceUnreferenced` it succeeds unchanged (201), whether or not
the storage can replace templates. The bootstrap holds this
as owner `fhir-connect` of `ITemplateLifecycle.ProtectAsync`, and each reload holds what it provisions as a pending owner
of its own until it has published or given up (`ITemplateLifecycle.ProvisionAsync`), which the store checks in the same
lock or transaction as the references. The 409 texts name stored compositions, but `Referenced` covers both reasons, a
composition reference and an owner's protection; see [Bootstrap and reload](#bootstrap-and-reload-bootstrapfhirconnectcommand) for how a reload moves it.
To change a bootstrapped template, the operator removes its OPT file and the mappings that use it from the tenant's
bootstrap files and reloads (which releases it), replaces it, then restores the files with the new text and reloads. A
template a stored composition uses stays refused whatever the bootstrap does; use a new template id for a changed one.

**Re-upload.** An upload of a template id the tenant already has follows `TemplateUploadOptions.Reupload`
(`TemplateReuploadPolicy`), bound at Web startup from `OpenEhr:Application:TemplateUpload:Reupload`.
The default, `Reject`: every upload of a taken id is refused (409), identical text included, and the stored template is
kept, as the ITS-REST 1.1.0 ADL 1.4 template upload answers 409 when a template with the same `template_id` already
exists. `ReplaceUnreferenced` is an opt-in that deviates from it, for intentional replacement of unreferenced templates:
the stored text uploaded again (ordinal-equal) succeeds
and changes nothing, answering the stored template's metadata (its first `created_timestamp`); different text replaces
the template through `ITemplateLifecycle.ReplaceAsync` when the storage can (below), no stored composition uses it and
the FHIR Connect bootstrap does not depend on it, answering the new metadata; a template deleted between the add and the replacement is added again, once. When the
storage can replace templates, the whole decision is the store's, atomic: `ReplaceAsync` answers `Unchanged` (the stored
record, nothing written) for the stored text before it checks references, so concurrent uploads of one new text write it
once and all answer the first's metadata, even after a composition was committed against it. The route never answers 501.
The openEHR conformance suite (CNF) expects 201 for some identical re-uploads and for a different, unreferenced OPT
under an existing id (the NE-010 and NE-013 entries in `test/conformance/named-exceptions.json`); the default answers
409 to them, as those entries record. The CNF
`upload_opt-valid_opt_twice_conflict` suite expects the 409.

| Upload of a taken template id | Problem | HTTP | Text |
| --- | --- | --- | --- |
| `ReplaceUnreferenced`, the stored text (referenced, protected or not; whether or not the storage can replace) | (none) | 201 | the stored template's metadata |
| `ReplaceUnreferenced`, other text, unreferenced and unprotected, storage can replace | (none) | 201 | the new metadata |
| `ReplaceUnreferenced`, other text, storage can replace, referenced or protected (the FHIR Connect bootstrap depends on it) | `AlreadyExists` | 409 | `A template with this template id already exists in the tenant and is used by stored compositions, so it cannot be replaced.` |
| `ReplaceUnreferenced`, other text, storage cannot replace (referenced, protected or not); or `Reject`; or (storage can replace) deleted after the add found it taken and taken again by another add, whatever its text (this upload's own text included), before the upload's one retry, itself an add | `AlreadyExists` | 409 | `A template with this template id already exists in the tenant.` |

**Replace and delete.** `ReplaceTemplateCommand(TenantId, TemplateId, OptXml)` replaces the template by the OPT, which is
checked as upload checks it (`TemplateUploadRules`, the same texts) and must name the request's template id; its
`created_timestamp` is now; an OPT whose text is the stored text writes nothing and answers the stored metadata
(`TemplateChangeResult.Unchanged`, decided before references, so it succeeds even for a template in use).
`DeleteTemplateCommand(TenantId, TemplateId)` deletes it and answers its metadata. Both
answer 501 first, before anything is read, unless the storage can change templates safely: the injected `ITemplateStore`
implements `ITemplateLifecycle` and the injected `IOpenEhrUnitOfWork` declares `IEnforcesTemplateRevisions` (type checks
on the injected instances, so a decorator keeps the capability only by implementing both). On success the catalog's entry
is evicted (a replacement, as an upload, then installs its own parse and revision), so a composition committed after the
answer is validated against the new text, or refused as naming an unknown template.

| Outcome (in this order) | Problem | HTTP | Text |
| --- | --- | --- | --- |
| Replaced or deleted | (none) | the route's success status | the new, or the deleted, template's metadata |
| The storage cannot change templates safely | `NotSupported` | 501 | `This server's storage cannot replace or delete templates.` |
| Replace: the OPT fails the upload rules | `Invalid` | 400 | the upload's texts |
| Replace: the OPT names another template id (ordinal) | `Invalid` | 400 | `The template's template id is not the template id of the request.` |
| The tenant has no template with the id | `NotFound` | 404 | `The tenant has no template with this template id.` |
| Replace: the OPT's text is the stored text (ordinal), used or not | (none) | the route's success status | the stored template's metadata, nothing written |
| Replace: referenced or protected | `AlreadyExists` | 409 | `The template is used by stored compositions, so it cannot be replaced.` |
| Delete: referenced or protected | `AlreadyExists` | 409 | `The template is used by stored compositions, so it cannot be deleted.` |

**Catalog publication order.** Handlers can return in another order than the store applied their changes (a replacement
may pause after the store applied it while a newer deletion or replacement completes), so the catalog must not let a
late handler cache its older text. Every change of the store begins with `TemplateCatalog.BeginChange()`, before the store
is called; `TemplateCatalog.Warm` then always evicts the key, and installs the change's parse only when no eviction (of
any key: the count is global, so a rare spurious skip costs one store read) came after the change began, since that
eviction may be a newer change's. A newer change that evicts after an older publication removes it, so no entry outlives a
newer change. A load that read the store before an eviction or publication is not held when it completes (its entry is no
longer the key's), though the lookups already waiting on it get what it read. The parse and the revision a catalog entry
holds always come from one text (`CatalogTemplate.Parse`).

**Deployment constraint (FHIR Connect bootstrap).** For M1 a single host per SQL database owns the FHIR Connect engine
registry and the `fhir-connect` protection: the registry, which remembers the installed engine's templates, is in the
host's memory, so two hosts reloading one tenant against one database would each narrow the protection to their own
engine's templates. Multi-host coordination is deferred to the M3 high-availability work (the SQL-lease single runner of
ADR 2613), together with the stale template cache across instances (the multi-instance limit below).

**Revision precondition.** A writer validates a COMPOSITION against its template outside the store's transaction, so a
replacement or deletion between the check and the commit would otherwise store a composition against text it was never
validated with. Each template's `TemplateRevision` is the lower-case hex SHA-256 of its stored text as strict UTF-8 (no
BOM added, the text's own U+FEFF kept, no normalisation; `TemplateRevision.Of`, the one definition the application and
every store use), so a deleted template added again with the same text keeps its revision. The `TemplateCatalog` caches
each parse with the revision of the very text it parsed, and the `TemplateGate` reports the revision of every template it
validated against. The four writers (`CreateCompositionHandler`, `UpdateCompositionHandler`, `CommitContributionHandler`
and `FhirSourceCommitter`, which `$commit` and the FHIR sync job share) give them to the `ContributionCommitter`, which
states them as `ContributionWrite.ExpectedTemplates` only to a unit of work that declares `IEnforcesTemplateRevisions`
(another would ignore them; its writes keep the v0.1 behaviour). The store checks them last of the preconditions, after
the receipt and association checks, so a commit that fails another precondition answers that one; a template missing or
of another revision is `CommitResult.TemplateChanged` with nothing applied. A COMPOSITION naming a template id the map does
not state is a programmer error (`ArgumentException`).

| Writer | On `TemplateChanged` | Answer once retries are spent |
| --- | --- | --- |
| Composition `POST`/`PUT`, contribution `POST` (`TemplateCheckedCommit`) | evict the catalog entry, check the templates again (findings: the ordinary 422) and commit again, once | `AlreadyExists` 409, `The composition's template changed while it was being committed; retry the request.` |
| FHIR `$commit` and the sync job (`FhirSourceCommitter`) | evict, and plan again from the receipt read (a concurrency outcome, like a stale version), within `MaxAttempts` | the contention 409 of exhausted attempts |

A contribution carrying its own uid that a replay committed meanwhile is still answered as the replay (409, the uid in
use), whichever failure, a changed template included, its own commit met; it is not retried, but the catalog entry of
a template the store reported changed is evicted all the same.

**One revision per attempt.** Each attempt of `TemplateCheckedCommit` owns a `TemplatePins` map (ordinal template id to
catalog entry, at most `TemplateValidationMaxTemplatesPerCommand` ids, bounded before a lookup), and the `TemplateGate`
validates against those pins, never looking a pinned id up again. The canonical writers' plans are fixed, so for them
nothing changes; a simplified-format write ([below](#simplified-formats)) prepares its plans per attempt, decoding its
body with the very template the attempt pinned, so the decode, the check and the stated revision are of one text. Its
retry decodes the original body again under the current template: a body that now fails is the ordinary content refusal,
and one that decodes to a different composition (the SHA-256 of the canonical JSON of the planned copy, before the
server's uid, differs) is `AlreadyExists` 409 `The composition's template changed while it was being committed, and the
body now decodes to a different composition; review the body and retry the request.`

**Listing.** `ListTemplatesQuery` keeps its positional `TenantId` and gains init properties: `TemplateIdPattern` and
`ConceptPattern` (ITS-REST `template_id` and `concept`: `*` matches any run of characters, none included, every other
character itself, ordinally, against the whole value; only a null (omitted) pattern selects all, and an empty one
matches only an empty value; a template without a concept never matches a concept pattern), `Offset` (default 0) and
`Fetch` (null: all). The order stays ordinal by template id, and the page is taken after filtering. A negative
`offset` or `fetch` is `Invalid` (400) `offset and fetch must not be negative.`,
before anything is read.

**Known limit (multi-instance tier).** The precondition makes a *positive* stale validation safe on every instance: a
COMPOSITION valid under a template's old text but committed after it changed is refused by the store and checked again
against the stored text. A *negative* one is not: an instance whose catalog still holds the old text refuses (422) a
COMPOSITION that is valid under the new text, and nothing reaches the store to tell it, until its entry is evicted (by the
catalog's bound, a restart, or a commit that instance validates against the old text, which the store refuses). One instance evicts its own entry on every
replacement and deletion it handles; cross-instance invalidation is a recorded follow-up of the M3 HA work.

**For a SQL store.** The SQL Server store implements `ITemplateLifecycle` (subscribing to the
DataLayer test support's opt-in `TemplateLifecycleContractTests`) and its unit of work declares
`IEnforcesTemplateRevisions` (subscribing to `TemplateRevisionPreconditionContractTests`); a store that implements
neither keeps the v0.1 behaviour (re-upload of different text 409, replace and delete 501). `ReplaceAsync` compares the
stored text with the replacement's (ordinally, in the same transaction and under the same lock as the change) before the
referenced check, answering `Unchanged` without writing. The referenced check needs the
template id of every stored COMPOSITION version, read from the stored content (not the writer's objects), compared
ordinally (not with `=`, which ignores trailing spaces). The revision is `TemplateRevision.Of` of the stored `nvarchar`
text, taken once when the template is added or replaced and stored with it (a column written in the same statement), so
a commit compares the stored revision under its lock instead of encoding and hashing OPT bodies on every commit (the
in-memory store keeps it beside the record). A transaction under ordinary isolation does not serialise the lifecycle with
commits: both must take an exclusive lock per tenant and template id for their whole transaction (for example
`sp_getapplock` on a resource naming both), a commit taking the locks of all its stated templates in ordinal order of
template id. `ProtectAsync` belongs to the same port: it compares the stored revisions with the stated ones and replaces
the owner's set (for example rows keyed by tenant, owner and template id) in one transaction under the same locks, and
`ReplaceAsync` and `DeleteAsync` answer `Referenced` for a template any owner's set names. Per-template locks alone do
not serialise it: two calls for one tenant and owner naming disjoint templates (or an empty release, which names none)
would interleave their rewrites of the owner's set, so the replacement of a whole (tenant, owner) set, releases included,
must be serialised too, as well as with the replacements and deletions of every template the old or new set names; a
tenant-wide exclusive lock for the transaction (for example `sp_getapplock` on the tenant) does both. `ProvisionAsync`
belongs to the port too: in one transaction under that tenant-wide lock it decides every record against the stored
revisions, inserts the absent templates (with their revision, as an add does) and adds the absent and identical ones to
the owner's set, never removing an id from it and never claiming a template of another revision. The protection is persistent,
so the SQL Server host reconciles it after acquiring authority and before starting FHIR Connect: release the
`fhir-connect` owner (`BootstrapFhirConnectHandler.ProtectionOwner`) of every served tenant without a FHIR integration,
since no bootstrap runs for it to release it, and, in every served tenant, every owner whose name starts with
`BootstrapFhirConnectHandler.PendingOwnerPrefix` (`fhir-connect:pending:`): a reload's pending owner left by a crash
between its provisioning and its release. Compare with that constant, not a copy of its value.

<a id="simplified-formats"></a>

## Simplified formats

The FLAT and STRUCTURED simplified data formats (`Ignixa.OpenEhr.Sdt`, C-SDT@1) are registered by
`OpenEhrApplicationModule`: `FlatFormat` as `IFlatFormat` and `StructuredFormat` as `IStructuredFormat` (stateless,
single instances), `SdtSettings` (below) and the `SdtFormatOptionsFactory` over it, each a single instance unless the
host registered its own. The Application serves the web template, the template example, the simplified-format composition writes and read,
and the simplified-format contribution (the [requests and outcomes](#simplified-formats-requests) below). The Api
maps and routes them over HTTP as described in its [Simplified formats section](../Ignixa.OpenEhr.Api/README.md#simplified-formats).

> **Operator terminology interop dependency.** The server bundles no openEHR terminology (the terminology is CC BY-SA 3.0,
> and the package must not carry its share-alike terms). A text-only `|mode` of a participation, which EHRbase writes
> (for example `"not specified"`), and the other context short forms given by their display text (`setting`,
> composition `category`, instruction `states`) resolve only through the template's own terms and the rows the operator
> configures below. **With no rows configured, a text-only participation mode is refused with `unresolved-term`**
> (the rest of the composition is unaffected), so an EHRbase-written document that carries one does not import until the
> operator adds the rows. Operators who need that interoperability must configure them, and own the rights to the text.

### Configuration (`OpenEhr:Application:Sdt`)

`SdtOptions` is a mutable bag for binding; `SdtSettings` validates it (`SdtOptionsValidator`) and snapshots it as an
immutable `ImmutableArray<SdtTerminologyRow>` when the container is built, so malformed configuration fails startup with
the failures listed, each naming the row index, the field and the rule and never a configured value. Changes take effect
on restart. The module only validates what it is given. Defaults: no rows, a 30-second elapsed-time limit.

The Web host binds `TerminologyRows` and `MaxElapsedTime` under `OpenEhr:Application:Sdt`. Leave the section out
to use the defaults, or set `OpenEhr:Application:Sdt:MaxElapsedTime` as `[d.]hh:mm:ss[.fffffff]`. A malformed
setting fails startup without echoing the configured value.

| `TerminologyRows[i]` field | Rule |
| --- | --- |
| `Group` | exactly one of `participation mode`, `setting`, `composition category`, `instruction states` (ordinal) |
| `Language` | non-blank, at most 16 characters |
| `Code` | non-blank, at most 64 characters |
| `Display` | non-blank, at most 512 characters |
| every text field | no leading or trailing whitespace, no control characters |
| the list | at most 4,096 rows and 1 MiB of UTF-8 in total (all four fields of all rows) |

Refused: an exact duplicate row; two codes with one display in the same group and language (an ambiguous display
lookup); one code and language in one group with two displays (a conflicting rubric); and a code that appears in more
than one group, whatever the language. A list over 4,096 rows or over 1 MiB of UTF-8 is refused on that rule alone, without
checking its rows.

| Option | Type | Range | Default | Configuration key |
| --- | --- | --- | --- | --- |
| `MaxElapsedTime` | `TimeSpan` (`[d.]hh:mm:ss[.fffffff]`) | greater than zero and less than `TimeSpan.MaxValue`; the host fails startup otherwise, with `MaxElapsedTime: the elapsed-time limit is not greater than zero and less than TimeSpan.MaxValue.` (never the value) | `00:00:30` | `OpenEhr:Application:Sdt:MaxElapsedTime` |

`SdtFormatOptionsFactory.Create(capturedUtc, payloadCount = 1)` builds the `SdtFormatOptions` of one read or write, which
reads and writes alike use (every request below calls it once per command): a clock fixed at the attempt's captured UTC
instant, the settings' rows, and the settings' `MaxElapsedTime` measured on the host's `TimeProvider` (the factory's
second constructor argument), with the Sdt default limits; `CreateWebTemplate(cancellationToken)` gives a web template
generation the same base elapsed-time limit and clock, and the request's token. Write attempts replace the base limit
with the time remaining before each SDT operation. For `N` payloads of one attempt (a contribution's
compositions, processed one after another) each gets the lesser of the default and its share of 8,000,000 work units,
400,000 nodes, 64 Mi UTF-16 code units of text and 64 MiB of output (`MaxOutputBytes`, which also bounds the canonical
JSON a write takes of each decoded composition), divided by `N` and rounded down, with no floor, so the payloads together
never pass the aggregate; `N` is between 1 and 400,000. `IOpenEhrTermRubrics` (the openEHR code labels of the web
template) is a different seam of `Ignixa.OpenEhr.Sdt`, keyed by code and language only; the Application has no
implementation and does not supply one.

### Elapsed time and cancellation

`MaxElapsedTime` is a **cooperative limit, not a hard wall-clock cutoff.** An SDT write attempt starts one allowance on
the host's monotonic `TimeProvider` (`TimeProvider.System` by default; not the fixed clinical clock). Web template
generation, all payload decodes and any FLAT or STRUCTURED response encode get only the time left when they start.
Elapsed time between these operations counts; if none is left, the next SDT operation is not entered. This does not
add deadline checks to admission, canonical serialization, validation or the store. The template gate still enforces
its own cooperative 10-second pattern allowance per attempt, independently of the SDT deadline.

Create, update and contribution commits make at most two attempts (one retry on a template revision conflict), each with
a new SDT allowance. At the 30-second default, the two attempts therefore have at most 80 seconds of nominal
allowances combined (2 × (30 seconds for SDT + 10 seconds for template patterns)), not counting cooperative overruns
or unmetered work. FHIR source commits do not use the SDT allowance and may make up to three attempts, for 30 seconds
of nominal template-pattern allowance combined. These figures are not bounds on total request duration.
The template example request likewise shares one allowance across web-template generation, example generation and any
FLAT or STRUCTURED encode. It does not enforce the SDT deadline during validation or canonical serialization; time
spent validating reduces the allowance left for any subsequent SDT encode. Other requests still get the full allowance
per SDT operation. The codecs poll at charges (calls 1, 64, 128, …, and before success) and before and after opaque calls.
See “Blind intervals” in the Sdt README for work that can run past a poll.

- **Expiry vs cancellation.** Expiry is the codec's existing typed `work-limit` refusal, mapped as each request already
  maps that refusal (below). Expiry at entry uses the same mapping, including a contribution's `versions[i]` label.
  Cancellation takes precedence over expiry: the request's token reaches each generation, read and render (through a
  per-call copy of the options; a render's copy is the renderer's, so a write's render before submit and a read's
  render observe it alike), which throw `OperationCanceledException` carrying it at their next charge, never a
  problem, also when it lands while a refusal is raised; the handlers also check it between the codecs, as before.
- **Expiry only before commit.** On every write path (create, update, contribution) the codecs run before the store
  commits: decoding in planning, and the render of a FLAT or STRUCTURED response in the committer's `beforeSubmit`. An
  expiry detected in or before an SDT operation therefore refuses the write with nothing committed. Expiry after the
  store commits cannot turn the committed write into a refusal (`SdtDeadlineTests` pins both).
- The 256-character identifier cap of the Sdt and OPT parsers and the template-id limit in UTF-8 bytes
  (`OpenEhrApplicationOptions.TemplateIdMaxUtf8Bytes`, `Invalid` 400 `The template id is longer than the server
  accepts.`) are separate checks; neither replaces the other.

Each cell gives the Application's problem kind and its text, then the HTTP status the Api route returns.
The Api answers `Invalid` 400 with `errors[]` holding the text; `Unprocessable` 422 with the message `The request content
is not acceptable openEHR content.` and the text in `errors[]`, but **400 for a contribution**, as the existing
contribution endpoint does (ITS-REST lists no 422 there); and `NotAcceptable` 406 with the Api's own fixed text `The
requested media type is not supported.` and no `errors[]`: the Application's NotAcceptable text, quoted below, names
the cause but is not sent. "Decode" is reading the request's body (or, for an example, the keys the example is built
from); "render" is writing a FLAT or STRUCTURED document.

| Request | Identifier over 256 characters | Work limit | Deadline expired |
| --- | --- | --- | --- |
| Web template GET | **OPT:** refused when it is uploaded (`Invalid` 400, the existing upload route), so it never reaches the GET; a revision stored before the cap fails its cold parse (500 `A stored template could not be read. Trace id: <id>`, see the stored-template rollout note). **Generated id over 256:** generated and answered; only its use as a wire key is refused (decode and render below) | `Unprocessable`: `The template cannot be expressed as a web template.` (422) | as work limit |
| Example | **OPT:** as above. **Decode:** a key built from a generated id over 256 is `key-length-limit`: `Invalid`, `The template's example cannot be constructed.` (400). **Render:** not reached for such a key (the decode refuses first) | web template generation: `Invalid`, `The template's example cannot be constructed.` (400); example: `Invalid`, `The template's example cannot be constructed: the example exceeds a limit of the server. (work-limit)` (400); render: `NotAcceptable` (406; internal reason: `The example cannot be represented in the requested format.`) | as work limit, by phase |
| Read (FLAT, STRUCTURED) | **Decode:** none (a read has no body). **Render:** an identifier of the stored composition over 256 is `value-limit`, and a generated output key over 256 is `key-length-limit`; either is `NotAcceptable` (406; internal reason: `The composition cannot be represented in the requested format.`) | generation: `NotAcceptable` (406; internal reason: `The composition's template is not available to represent it in the requested format.`); render: `NotAcceptable` (406; internal reason: `The composition cannot be represented in the requested format.`) | as work limit, by phase |
| Create, update | **Decode:** a key part is `key-length-limit`, a value `value-limit`: `Unprocessable`, `The body exceeds a limit of the simplified format. (key-length-limit)` or `(value-limit)` (422). **Render** of the copy to commit, before submit, for a FLAT or STRUCTURED answer: a generated output key over 256 is `key-length-limit` (an identifier value over 256 is `value-limit`): `NotAcceptable` (406; internal reason: `The composition cannot be represented in the requested format; nothing was committed.`). Nothing is committed either way | generation: `Unprocessable`, `The template cannot be expressed as a web template.` (422); decode: `Unprocessable`, `The body exceeds a limit of the simplified format. (work-limit)` (422); render before submit: `NotAcceptable` (406; internal reason: `The composition cannot be represented in the requested format; nothing was committed.`). Nothing is committed | as work limit, by phase; never after the store commits |
| Contribution | **Decode:** as create, each error prefixed `versions[i]: `; `Unprocessable`, answered **400**. **Render:** none (a contribution answers no document) | generation and decode as create, each error prefixed `versions[i]: `; `Unprocessable`, answered **400** | as work limit; never after the store commits |

**No existing status or text changes:** expiry reuses each request's `work-limit` refusal, and an identifier over 256
reuses `key-length-limit` and `value-limit` with their existing mappings.
The Api includes the 400 and 422 refusal details above as bounded `errors[]` items. For `NotAcceptable` it returns the
fixed 406 message `The requested media type is not supported.`, never the internal reason.

<a id="simplified-formats-requests"></a>

### Requests and outcomes

Every request is an immutable Medino `IRequest<OpenEhrResult<T>>` record with its own handler, and its first field is the
authenticated `TenantId` (never tenant 0). The shared types:

- `SdtBody(templateId, SdtShape, utf8)`: a FLAT or STRUCTURED composition as the request carries it. It copies its bytes
  and hands out only their `Length` and copies (`ToArray`), so no caller can change them between attempts; duplicate
  properties are kept for the format to refuse. `TemplateId` is the template-id header's value, compared ordinally;
  `SdtShape` (`Flat`, `Structured`) comes from the request's `Content-Type`.
- `CompositionOutput`: the representation the Api negotiated, `None` (a minimal or identifier response), `CanonicalJson`,
  `CanonicalXml(OpenEhrXmlNamespace)`, `Flat` or `Structured`; its `MediaType` is the `Content-Type` to answer with.
- `CompositionDocument(MediaType, Content)`: a representation as complete UTF-8 bytes, ready to send.
- `SdtWarningCount(Code, Count)`: warnings counted by code, never their text or paths, none with a zero count, and empty
  when there were none. Every response counts with one allowlist, in one order, `SdtWarningCount.Codes`: the read codes
  (`context-overridden`, `context-unused`, `assumed-reference`, `assumed-terminology`, `defaulted-time`), then the web
  template codes (`unaddressable-children`, `unapplied-template-constraint`, `no-template-language`, `missing-term`,
  `duplicate-term-binding`, `unrecognised-code-reference`, `unrepresented-constraint`, `diagnostic-limit`), then `other`
  for any code the server does not know (any other template parser warning included). A code warned more than once, by
  the reads, the web template or both, is one count, their sum, so there are at most 14 counts. `diagnostic-limit=1`
  from a web template says the generator stopped recording warnings (it records 1,024 and then this one), so its other
  counts are of the warnings it recorded. A write's or a contribution's warnings are its reads' and those of the pinned
  web template they were read with, counted once per command: a contribution's payloads share one web template, which is
  not counted per payload, and a retry reports the successful attempt's web template, never the sum of the attempts'.

| Request (fields) | Success view | HTTP, as the Api maps it |
| --- | --- | --- |
| `GetWebTemplateQuery(TenantId, TemplateId)` | `WebTemplateDocument(MediaType, Content, ImmutableArray<SdtWarningCount> Warnings)`: the web template of the tenant's current revision of the template (exact, ordinal id), `application/openehr.wt+json`, generated per request (nothing is kept between requests), with the generation's warnings | 200 with the bytes and `OpenEhr-Sdt-Warnings` from `Warnings`. `NotFound` 404 `The tenant has no template with this template id.`; `Unprocessable` 422 `The template cannot be expressed as a web template.` |
| `CreateFormattedCompositionCommand(TenantId, EhrId, SdtBody Body, AuditInput Audit, CompositionOutput Output)` | `FormattedCompositionView(VersionView Version, CompositionDocument? Document, ImmutableArray<SdtWarningCount> Warnings)`; `Document` is null exactly for `Output` `None` | 201 with `Location` (the new version), the version uid as weak `ETag` and `Last-Modified`, from `Version`, as the canonical create. `Prefer: return=minimal` (the default) and `return=identifier` send `Output` `None`, identifier answering `{"uid": …}` JSON; `return=representation` answers `Document` with its `MediaType`. `OpenEhr-Sdt-Warnings` from `Warnings` (the read's and the pinned web template's, once per command), on every success, minimal included. |
| `UpdateFormattedCompositionCommand(TenantId, EhrId, Guid VersionedObjectUid, ObjectVersionId PrecedingVersionUid, SdtBody Body, AuditInput Audit, CompositionOutput Output)` | `FormattedCompositionView` | As the canonical update, with `PrecedingVersionUid` the `If-Match` value: 204 minimal, 200 identifier or representation, the same headers and `OpenEhr-Sdt-Warnings` (the read's and the pinned web template's, once per command); a stale `If-Match` is 412 with the latest version as the weak `ETag`. |
| `GetSdtCompositionQuery(TenantId, EhrId, string UidBasedId, DateTimeOffset? VersionAtTime, CompositionOutput Output)`; `Output` is never `None` | `SdtCompositionView(VersionView Version, CompositionDocument? Document, ImmutableArray<SdtWarningCount> Warnings)`; `Document` is null exactly for a deleted version (`Version.IsDeleted`); `Warnings` are the generator warnings of the web template a FLAT or STRUCTURED document is written with (writing reports none of its own), empty for a deleted version and for canonical JSON and XML, which use no web template | 200 with `Document` (`Content-Type` its `MediaType`) and the version's weak `ETag` and `Last-Modified`, as the canonical read, and `OpenEhr-Sdt-Warnings` from `Warnings`; a deleted version is 204 with no body and no warnings header, and a canonical JSON or XML answer has no warnings header. |
| `CommitSdtContributionCommand(TenantId, EhrId, string TemplateId, SdtShape Shape, IReadOnlyList<SdtContributionVersion> Versions, AuditInput Audit, Guid? ContributionUid)`, each version `SdtContributionVersion(SdtBody? Data, ObjectVersionId? PrecedingVersionUid, AuditInput Audit)` | `SdtContributionView(ContributionView Contribution, ImmutableArray<SdtWarningCount> Warnings)` | 201 with `Location` (the contribution) and the contribution uid as weak `ETag`, as the canonical contribution, and `Prefer` as there: minimal, `{"uid": …}`, or the CONTRIBUTION, whose versions are OBJECT_REFs without data, in canonical JSON or XML. `OpenEhr-Sdt-Warnings` from `Warnings`: the reads' counts summed over the payloads, and the pinned web template's counted once per command, not per payload. The contribution is read back with the existing `GetContributionQuery`, unchanged. **Contribution `Accept` exception, POST and GET alike:** a contribution POST answering a representation and a contribution GET (`GetContributionQuery`, `ContributionView`) under a simplified-format `Accept` (`application/openehr.wt.flat+json` or `application/openehr.wt.structured+json`) answer the canonical JSON CONTRIBUTION with `Content-Type: application/json`, not 406: the CONTRIBUTION holds only OBJECT_REFs and no composition data, so no codec runs and there is nothing to write in a simplified format. |
| `GetTemplateExampleQuery(TenantId, TemplateId, string? Type, string? DetailLevel, CompositionOutput Output)`; `Type` and `DetailLevel` are the `type` and `detail_level` query parameters as sent (null when absent), `Output` is never `None` | `TemplateExampleDocument(CompositionDocument Document, ImmutableArray<SdtWarningCount> Warnings)`: the required input example of the tenant's current revision of the template (exact, ordinal id), generated per request with the operator's terminology rows and one read of the injected `TimeProvider`, without a uid, in `Output`; nothing is stored; `Warnings` combine the example's read warnings and its web template's generator warnings, counted once in the shared order | 200 with `Document` (`Content-Type` its `MediaType`), `Cache-Control: no-store` and `OpenEhr-Sdt-Warnings` from `Warnings`. `Invalid` 400 (see Conditions); `NotFound` 404 `The tenant has no template with this template id.`; `NotAcceptable` 406. Every response of the route, problems included, carries `Cache-Control: no-store`. |

`OpenEhr-Sdt-Warnings` is a **non-standard extension header**: ITS-REST 1.1.0 does not define it and it is not part of
the conformance statement. It carries the `Warnings` as comma-separated `code=count` pairs in their order, for example
`OpenEhr-Sdt-Warnings: context-unused=2, defaulted-time=1`, omitted when `Warnings` is empty. Its pairs are bounded
whatever the request: at most 14 pairs, one per code of the shared allowlist and `other`, in its order. A count is
bounded by what it sums. A successful read has at most `SdtFormatOptions.MaxIssues` − 1 warnings (1,023 by default):
the last slot is reserved for the read's own `diagnostic-limit` refusal, so a read that would warn once more is refused
(`The body exceeds a limit of the simplified format. (diagnostic-limit)`, 422, or 400 for a contribution; an example
whose read is refused so is 400 without the code) and answers no warnings. That refusal is distinct from the web
template's `diagnostic-limit` warning, which is the only `diagnostic-limit` a count carries. A web template's warnings
are at most the generator's 1,025, counted once per command; but a contribution's read counts are summed over its
payloads, so one can reach the sum of the payloads' warning counts, up to `MaxIssues` − 1 times the number of payloads,
plus the web template's. The Api sends each count as it is and must
not clamp it at one payload's limit. The RM JSON is never changed to carry warnings.

**Composition writes.** The body is parsed once (at most 64 MiB, depth 128). Each attempt decodes it with the web
template of the template it pinned (generated and cached within the attempt only), takes the decoded composition's
canonical JSON once under the payload's `SdtFormatOptions.MaxOutputBytes` (a create's root uid dropped first, as the
server assigns it), compares its digest with the first attempt's on a retry, plans and validates the composition from
that JSON as the canonical writes do, and renders the output from the copy carrying the uid the commit assigns. It
renders once the committer has checked the EHR and the preceding version (so a missing EHR or a stale version is
answered as such) and before the commit, so a representation that cannot be produced is refused with nothing
committed. The codecs' clock is one read of the injected `TimeProvider` for the command, not the commit time.

**Composition read.** The version is selected by the injected `GetCompositionQuery` handler, whose outcomes (an EHR or
version not found, a malformed uid or time) are answered unchanged. Canonical JSON and XML are written by the canonical
serializers and read no template. FLAT and STRUCTURED are written with the web template of the template the selected
version names (`archetype_details/template_id`) at the catalog's **current** revision: the server keeps one revision
of a template, and a template a retained version uses is protected from replacement and deletion, so that is the
revision the version was written with unless the template changed outside those protections, when the current one is
used, since no older text is kept. A template no longer there, or with no web template, is 406 (the canonical
representations remain available). The writer's clock is one read of the injected `TimeProvider`.

**Contribution.** One template id and one shape hold for every payload: data of another template or shape is refused.
A creation (249) or a composition update (250, 251, 252) carries its composition as data; a deletion (523) carries none.
The data is always a composition, so a contribution cannot update an EHR_STATUS through a simplified format. A deletion
is always of a composition: one whose preceding version is the EHR's directory (a FOLDER) is refused with the kind
mismatch (`versions[i]: The version's content and its preceding version are of different kinds (composition,
directory).`, 400), and the directory is not deleted. Before any
body is parsed: the envelope (no versions, a nil contribution uid, the audit), the data rules per version, then 64 MiB
of data in all, then more payloads than one attempt can share its budget between (`SdtFormatOptionsFactory.MaxPayloads`,
400,000); then every body is parsed once, in order. Each attempt decodes the payloads one after another with its
pinned templates and each payload's `1/N` share of the budget (`N` the payloads, deletions excluded), checking
cancellation between them, takes each payload's canonical JSON as the writes do, and plans every version through the
canonical contribution's planning (the duplicate-object check included), template check, contribution uid replay
precedence and atomic commit: all or nothing, so a refusal of any version, the last included, writes nothing. A retry
after a template change decodes every original payload again, and one that now decodes to another composition is 409.

<a id="simplified-formats-conditions"></a>

### Conditions

| Condition | `OpenEhrProblem` | HTTP |
| --- | --- | --- |
| A body that is not one well-formed JSON value in valid UTF-8 within 64 MiB and depth 128; key syntax, shape, a duplicate field, an unknown root, key, context field or suffix; a contribution version's data of another template or shape, a deletion with data, a creation or update without data, more than 64 MiB of data in all, more payloads than `SdtFormatOptionsFactory.MaxPayloads` (400,000; `The contribution has more compositions than the server decodes in one request.`); a contribution deletion whose preceding version is the directory (the kind mismatch; nothing is deleted); every request error of the canonical writes | `Invalid` | 400 |
| `GetTemplateExampleQuery`: a `type` or `detail_level` ITS-REST 1.1.0 defines other than `input` and `required` (`Only the example of type input at detail level required is supported.`), or one it does not define, compared ordinally (`The example type must be input or output, and the detail level required, medium or complete.`), both before any template is read; a template with no web template, or whose example cannot be constructed (`The template's example cannot be constructed: {reason}. ({code})`, the reason and code only for an allowlisted code); an example with any RM, template or template gate finding, the gate's taken on a disposable create plan with the version uid a commit would assign (`The template's example does not validate against the template.`, no finding reported) | `Invalid` | 400 |
| `GetTemplateExampleQuery`: a template id the tenant has no template with (another tenant's included) | `NotFound` | 404 |
| The EHR, or the composition or version, is not found | `EhrNotFound`, `NotFound` | 404 |
| An unknown template id (writes); a template with no web template (writes); a body that decodes to a composition of another template; every other read refusal; a decoded composition whose canonical JSON passes the payload's output ceiling; RM and template findings | `Unprocessable` | 422; 400 for `CommitSdtContributionCommand` (`UnprocessableAsBadRequest`) |
| A contribution uid already used (a replay); the template changed during the commit and a payload now decodes to another composition (changed meaning); the template changed again on the retry | `AlreadyExists` | 409 |
| A preceding version that is not the latest | `VersionConflict` | 412 with the latest version as the weak `ETag` on the update (`If-Match`); 409 on the contribution |
| A contribution deletion whose preceding version is not the latest | `NotLatest` | 409 |
| The EHR is not modifiable | `NotModifiable` | 409 |
| The requested format cannot write the composition or the example, or canonical XML cannot carry it; the example's representation is larger than `TemplateExampleGenerator.MaxEncodedBytes` (10 MiB), or the lesser `SdtFormatOptions.MaxOutputBytes`, canonical JSON and XML measured as serialized (`The example cannot be represented in the requested format.`); on the read, the version's template is not available as a web template | `NotAcceptable` | 406 |
| Transport only, decided by the Api before any request is sent | none | 415 for an unsupported `Content-Type`; 413 for a body over the Api's limit; 406 when no representation the request accepts exists |

Each error is a fixed sentence, a read's refusal followed by its allowlisted code in parentheses (`{sentence} ({code})`),
and a contribution version's errors are prefixed with its `versions[i]: ` label. No message repeats a key, a value, the
template id or a codec's text. The Api answers `NotAcceptable` with its fixed negotiation sentence
(`The requested media type is not supported.`).

<a id="simplified-formats-wire-rules"></a>

### Wire rules for the Api

- **Media types select the format.** `Content-Type` selects the input (`application/openehr.wt.flat+json` is
  `SdtShape.Flat`, `application/openehr.wt.structured+json` is `SdtShape.Structured`, canonical JSON and XML keep their
  existing requests), and `Accept` selects the output (`application/json`, the default, `application/xml` and the two
  simplified types), with `OpenEhrAccept`'s quality, specificity and exclusions and `Vary: Accept`. Input and output are
  independent: a FLAT write can answer STRUCTURED or canonical XML. The contribution POST and GET are the exception for
  output: a simplified-format `Accept` gets the canonical JSON CONTRIBUTION of OBJECT_REFs (see its row above).
- **No query parameters select anything.** There is no `format` query parameter and no `templateId` query parameter:
  ITS-REST 1.1.0 defines neither, and EHRbase's `format=` exists only on its ECIS URL and is not supported.
- **Template id headers.** `openehr-template-id` is the canonical header; `openEHR-TEMPLATE_ID` is its deprecated
  predecessor (a different header name, not a case variant of it), also accepted. Exactly one value is allowed across
  both: a repeated header, a second value, or both headers present is a fixed 400. The value is the id as sent, within
  `TemplateIdMaxUtf8Bytes` (256 UTF-8 bytes by default; the Application rechecks it and refuses a longer id as
  `Invalid`, before any comparison or lookup of it) and the template id path rules, never trimmed, completed or
  inferred from a previous version; ids match exactly, by ordinal comparison. A simplified-format composition POST or PUT
  requires it, and a simplified-format contribution sends one for all its `versions[i].data`.
- **Contribution envelope.** The NewContribution envelope is canonical JSON; only `versions[i].data` is in the simplified
  shape of the request's `Content-Type`, kept as an owned `SdtBody` rather than deserialized as a `Locatable`.
  `ContributionRequest`'s metadata, duplicate and count checks (`MaxContributionVersions`) apply as for the canonical
  contribution. There is no contribution PUT.
- **`/example`.** `GET /definition/template/adl1.4/{template_id}/example` sends `GetTemplateExampleQuery` with the
  authenticated tenant, the path's template id and the `type` and `detail_level` query parameters exactly as sent (null
  when absent; no other query parameter is read, and there is no `format` parameter). Only `type=input` at
  `detail_level=required`, the defaults, is generated: any other value or combination is 400 (the error ITS-REST 1.1.0
  permits), never a fallback to another level. `Accept` selects the representation as for a composition read
  (`application/json`, the default, `application/xml`, `application/openehr.wt.flat+json`,
  `application/openehr.wt.structured+json`; 406 when none is acceptable; `Vary: Accept`). The example is generated on
  every request, has no uid and is not stored, so every response of the route carries `Cache-Control: no-store`. The
  composition's category, and an unlisted ISM state, need the operator's terminology rows: without them the example is
  400 (`unresolved-term`). An unlisted setting does not: without a `setting` row in the composition's language it is
  `238` / `other care` (Simplified Formats 6.16).
- **Operator terminology.** Interoperable reads of text-only context terms depend on the operator's rows (see the
  [terminology note](#simplified-formats) above); without them a text-only participation mode is refused with
  `unresolved-term`.

### Limits per request and attempt

| Bound | Default | Where |
| --- | --- | --- |
| Request body | `MaxJsonBodyBytes`, 10 MiB (413 over it) | Api |
| Contribution versions | `MaxContributionVersions`, 500 | Api |
| Simplified-format bytes | 64 MiB per body and 64 MiB in all per command, rechecked before anything is parsed; JSON depth 128 | Application |
| Each payload of an attempt of `N` payloads | the lesser of the Sdt default and 8,000,000/`N` work units, 400,000/`N` nodes, 64 Mi/`N` text characters and 64 MiB/`N` output bytes, rounded down, no floor; the other Sdt limits at their defaults (100,000 keys, key length 4,096, 8 MiB per value, 1,024 issues) | Application |
| Templates per command | `TemplateValidationMaxTemplatesPerCommand`, 16 | Application |
| Template check work | `TemplateValidationMaxWorkUnitsPerComposition`; `TemplateValidationMaxWorkUnitsPerCommand`, 1,000,000 | Application |
| Attempts | 2: one retry after a template changed during the commit | Application |

<a id="fhir-connect-operations-api-contract-for-bison-task-23"></a>


## FHIR Connect operations (Api contract)

The built-in FHIR integration (ADR 2612) as the Api serves it. Every operation is a Medino request whose handler returns
an `OpenEhrResult<T>`; the Api maps the request, sends it, and streams the result with the Application's static writer
(the Api never builds FHIR JSON itself), or maps the problem with the table below.

### Routes and content

| Operation | Route | Medino request | Success | Writer |
| --- | --- | --- | --- | --- |
| `$toopenehr` | `POST /tenant/{tenantId}/fhir-connect/$toopenehr?templateId=` | `ToOpenEhrCommand` | 200 | `FhirConnectParametersJson.Write(writer, ToOpenEhrView)` |
| `$commit` | `POST /tenant/{tenantId}/fhir-connect/$commit?templateId=` | `CommitFhirCommand` | 201 (`Created`), 200 (`Updated`, `Replayed`) | `FhirConnectParametersJson.Write(writer, CommitFhirView)` |
| `$tofhir` | `POST /tenant/{tenantId}/fhir-connect/$tofhir` | `ToFhirQuery` | 200 | `FhirConnectBundleJson.Write(writer, ToFhirView)` |
| reload | `POST /tenant/{tenantId}/admin/fhir-connect/$reload` (`OpenEhrAdmin` policy; the Api README, [FHIR Connect](../Ignixa.OpenEhr.Api/README.md#fhir-connect)) | `BootstrapFhirConnectCommand` | 200 | none: the Api renders `FhirConnectBootstrapView` (counts only) as a JSON object with camelCase members |

Success answers are `application/fhir+json; charset=utf-8` (FHIR R4) when the request's `Accept` allows
`application/fhir+json` (no `Accept`, `*/*` and `application/*` included, whatever the q-values of other types), and
the same bytes as `application/json; charset=utf-8` (R4 also defines it as a FHIR JSON format) when `Accept` allows
`application/json` but not `application/fhir+json`; an `Accept` that allows neither (for example `application/xml`, or
both types at q=0) is 406 `The requested media type is not supported; this resource produces application/fhir+json,
application/json.` (`FhirConnectContent.ResponseContentType`, the Api's content negotiation filter). Request bodies
must be `application/fhir+json` or `application/json`, otherwise 415. The writers write one JSON value to a
`Utf8JsonWriter`; on a writer
exception the partial document must be discarded (it cannot occur for a view the handler made). `tenantId` follows the
openEHR routes' tenancy rules (tenant 0 is never addressable).

- **Body cap (all three operations).** The Api reads each body within `OpenEhrApiOptions.MaxFhirConnectBodyBytes`
  (`OpenEhr:Api:MaxFhirConnectBodyBytes`): default 8,388,608 bytes (8 MiB, the engine's raw bound), accepted range 1 to
  104,857,600 bytes (100 MiB), anything else failing host start. It is enforced at the transport, so a body past it,
  chunked ones included, is refused before anything reaches the Application with 413 `Payload Too Large`; the server's
  own request body limit, when lower, applies instead, with the same answer.
- **`$toopenehr` and `$commit` bodies** are passed to the command as the raw request bytes (`ReadOnlyMemory<byte>`):
  the Api must not parse, validate or re-serialize them. Within that cap, the engine reads them within its own bounds
  (8 MiB raw, 4 MiB compact, depth 64) and   reports anything past them as a `limit` issue (raising the cap above 8 MiB does not let the engine read more). What
  the caller gets then differs by operation:
  `$toopenehr` answers 200 with that issue in `outcome` (a pure transform reports what it could not read), while
  `$commit` answers 422 because the source was not admitted (`The FHIR source was not admitted.` with the limit issue's
  refusal line), and stores nothing. The FHIR version is the Api's
  to assert (ruling 3) from the `Content-Type` `fhirVersion` parameter: no parameter, or `4.0`, `4.0.0` or `4.0.1`
  (quoted or not, every occurrence), is R4; anything else is 415 (`FhirConnectContent.UnsupportedFhirVersion`), checked
  before the body is read; the accepted version is passed as `FhirVersion.R4`, unchanged by the
  Application. `templateId` is the required query parameter, passed as given (null or empty is `Invalid`).
- **`$tofhir` body** is an IG `Parameters` resource, which the Api reads within the lower of the body cap
  and its JSON body limit (`OpenEhrApiOptions.MaxJsonBodyBytes`, default 10 MiB, range 1 to 100 MiB; 413 past it) and maps to `ToFhirQuery(tenantId, compositionJson, ehrId, uid,
  patientSupplied)`: `composition` (`valueString`, the COMPOSITION as canonical openEHR JSON) to `CompositionJson`;
  `ehr_id` (`valueString`) to `EhrId`, read as the openEHR routes read `{ehr_id}` (`EhrRouteParameters.Uuid`, 400
  `ehr_id is not a UUID.`); `uid` (`valueString`), **an Ignixa extension of the IG** that names a stored composition by
  its versioned object uid (the latest version) or a version uid (that version), checked as the composition read's
  `{uid_based_id}` (`EhrRouteParameters.UidBased`) and passed as text; and `patientSupplied` true when a `patient`
  parameter is present in any form. A parameter that is absent is null. Unknown or repeated parameters are the Api's to
  refuse (400). The Application decides everything else, including that exactly one source is given.

### Problems

| Problem | HTTP | Returned by |
| --- | --- | --- |
| `Invalid` | 400 | every operation |
| `EhrNotFound` | 404 | `$tofhir` |
| `NotFound` | 404 | `$tofhir` |
| `NotModifiable` | 409 | `$commit` |
| `AlreadyExists` | 409 | `$commit` |
| `Unprocessable` | 422 | `$commit` (never answered 400 here: these routes have no ITS-REST response set to follow) |
| `NotSupported` | 501 | every operation: the tenant has no FHIR Connect engine; `$commit` also when the storage does not enforce its commit preconditions |

`VersionConflict`, `NotLatest` and `ServiceUnavailable` are never returned (a stale version inside `$commit` is planned
again, see below). Each problem's message and errors are fixed text that never quotes the request, the source, an OPT
or a mapping file. The rows list what a consistent store can produce; `$commit` can also pass on the committer's
answers to an inconsistent one (`EhrNotFound`, `NotFound`, `Invalid` for a kind mismatch), mapped the same way.

### Configuration (`OpenEhr:FhirIntegration`)

The Web host binds the section to `FhirIntegrationOptions` (`FhirIntegrationOptionsSetup`, setting by setting; the key
rules are in the Api README, [Configuration](../Ignixa.OpenEhr.Api/README.md#configuration)); `OpenEhrApplicationModule` snapshots and validates it into
`FhirIntegrationSettings` when the container is built, so malformed configuration fails `Build()` with an
`InvalidOperationException` listing every failure by option path (`Tenants[i].Field`,
`Tenants[i].CarriedSecurityLabels[k]`) and rule, never a configured value. The defaults serve no tenant.

| Field | Rule |
| --- | --- |
| `BootstrapPath` | optional (null for none); not blank when set |
| `Tenants[i].TenantId` | positive, each tenant at most once |
| `Tenants[i].SourceBaseUrl` | required: absolute `http`/`https` in ASCII, no user information, query, fragment, percent-encoding (also after `System.Uri` canonicalization) or surrounding white space, and **written in its canonical form without a final slash**: `System.Uri`'s form (lower-case scheme and host, no default or empty port, no dot segments, an IPv6 address in its shortest lower-case form, so `https://[::1]/fhir`, not `https://[0:0::1]/fhir` or `https://[::1/64]/fhir`) minus its final slash, for example `https://fhir.example.org/r4` (a host root is `https://fhir.example.org`). `https://fhir.example.org/r4/`, `https://FHIR.example.org/r4` and `https://fhir.example.org:443/r4` all fail startup (the failure names the field, never the value). It is used unchanged as the receipt endpoint and the EHR subject namespace, so one server has one spelling and one Patient one namespace. An absolute Patient reference is on the source when the REST base the engine reports for it (`FhirSubjectIdentity.AbsoluteBase`: canonical, with its final slash) is ordinal-equal to `SourceRestBase`, this URL with one final slash (`https://fhir.example.org/r4/`). `SourceRestBase` must also be a REST base the engine's subject grammar can name (FhirConnect's `SubjectLiteral`: a host name without a final dot, or an IP literal, then non-empty path segments of letters, digits and ``-._~!$&'()*+,=:@``), so a base with an empty segment (`https://example.test/fhir//`) or a `;` (`https://example.test/fhir;v=1`), which `System.Uri` keeps but no reference can name, is refused at startup. |
| `Tenants[i].CarriedSecurityLabels` | `system\|code` strings: one `\|`, both parts non-empty and unpadded, each at most once; matched exactly |
| `Tenants[i].ComposerName` | not blank (default `Ignixa openEHR FHIR integration`) |
| `Tenants[i].Language` | ISO 639-1, two lower-case ASCII letters (default `en`); must be a language of the tenant's templates |
| `Tenants[i].Territory` | ISO 3166-1 alpha-2, two upper-case ASCII letters (default `US`) |
| `Tenants[i].Setting` | an openEHR `setting` code, `225` or `227` to `238` (default `238`, other care) |

Each served tenant gets at most one FHIR Connect engine, held by the single `FhirConnectEngineRegistry` and replaced
atomically: a request keeps the engine it read for its whole run.

### Bootstrap and reload (`BootstrapFhirConnectCommand`)

Ruling 8 calls the reload request `ReloadFhirConnectCommand`; the one request that serves both startup and reload is
`BootstrapFhirConnectCommand(tenantId)`. The host sends it for every tenant of `FhirIntegrationSettings.Tenants` before
it serves requests, and fails startup on any problem; the admin reload endpoint sends it for one tenant, and a problem
then keeps the engine in place. It reads `{BootstrapPath}/{tenantId}/templates/*.opt` (top level only, at most 1,000
files and 64 MiB together, strict UTF-8 after one leading UTF-8 byte order mark is stripped as on HTTP upload, no
links followed) and `{BootstrapPath}/{tenantId}/mappings/**` (the FHIR
Connect loader's own bounds). Every OPT is checked by all the rules upload applies before it stores a template
(`TemplateUploadRules`: it parses, its template id is a get-route path segment within `TemplateIdMaxUtf8Bytes`, its
concept is not blank) and the mappings are loaded before anything is stored, so a refusal by these checks (before
provisioning: an OPT the upload rules refuse, two files with one template id and different text, a rejected mapping file)
stores nothing. A refusal by provisioning itself (an OPT that differs from the stored template) can come after other
templates of the reload were stored; they stay stored.
Bootstrap never replaces a template: one the tenant has with identical text (ordinal) is unchanged, and one it has with
other text is the "differs" failure. With a template store that implements `ITemplateLifecycle` (the in-memory store),
provisioning is one atomic `ITemplateLifecycle.ProvisionAsync` call for a pending owner of the reload's own
(`BootstrapFhirConnectHandler.PendingOwnerPrefix`, `fhir-connect:pending:`, then a fresh GUID): every OPT the tenant does
not have is stored and reserved for the reload at once, and every identical one reserved, so no upload, replacement or
deletion can change it before the reload protects its engine's templates (below); templates it added beside an OPT that
differs stay stored. The reload releases its pending owner whatever happens next (installed, refused, superseded,
canceled or failed), after the engine's own protection step. The release removes only this reload's reservation: a
template it added or reserved stays protected while the installed engine's owner (`fhir-connect`), another reload's
pending owner or a stored composition still holds it, and the reload never touches the `fhir-connect` protection when it
does not install. Without the lifecycle (a store that cannot change a stored template) each OPT the tenant
does not have is provisioned through `UploadTemplateCommand`, add-only (`AddOnly`, whatever the upload route's re-upload
policy), one another request stores with identical text between the comparison and the provisioning counts unchanged,
one stored with other text then is the "differs" failure, and one deleted again before bootstrap reads it is added once more; if that add finds the id taken and the read finds it gone again, the OPT fails with `The OPT file {file} could not be provisioned: its template id was taken and freed again concurrently; retry the reload.` (never an exception). That provisioning is not atomic: if it is canceled, or a concurrent upload takes one of the template
ids with other text, the templates provisioned before stay, and the next bootstrap finds them unchanged. The engine maps to the bootstrapped templates a loaded root context names. Of overlapping reloads of one
tenant, the result of the one that started last wins.

Every OPT of the tenant's files is then protected for as long as the installed engine depends on it (owner
`fhir-connect`, `ITemplateLifecycle.ProtectAsync`; see Protected under [Template lifecycle](#template-lifecycle)): no
upload, replacement or deletion can change it, so none can make a later reload fail as "differs". The bootstraps of a
tenant publish one at a time. A reload overtaken by a later one changes neither the engine nor the protection; otherwise
it first protects the installed engine's templates and its own together, checking that each is still stored with the
revision of the text it parsed (one missing or changed, which the reservation rules out for a store that keeps its
contract, is the "differs" failure, and the installed engine and its protection are kept), then installs
its engine, then narrows the protection to its own templates, releasing those its files dropped. Once the first
protection succeeded the installation and narrowing finish even if the request is canceled, and the wait for its turn
is not canceled either, so cancellation does not prevent a confirmed absence from removing the engine (only a newer
reload that has already published supersedes it, and then its result stays); a narrowing that fails
leaves more protected than needed, with the new engine still installed. Hosted SQL tenant-lock contention returns
`ServiceUnavailable` rather than an exception; other timeouts do not get this mapping. A confirmed absence (no
`BootstrapPath` or no tenant folder) removes the engine first, then releases its protection; contention on that
release can likewise leave the old protection in place after removal. Retry reload to settle protection. A template
store without `ITemplateLifecycle` cannot change templates, so nothing is protected there.

If releasing a pending reservation also throws while bootstrap is failing, the original exception still determines
the outcome. The cleanup failure is reported with a fixed warning and no exception details.

Trust model: `BootstrapPath` and everything under it is operator-owned configuration, like the configuration file that
names it, and must be writable only by the operator. Bootstrap refuses a `BootstrapPath` that is itself a link and any
link inside it (the tenant folder, `templates`, `mappings`, an OPT file, and what the loader finds below `mappings`),
but does not check the folders above `BootstrapPath`. .NET cannot open a file without following a link, so an OPT file
is checked before and after it is opened; a file swapped for a link and back within that window is not detected, which
is why the tree must not be writable by anyone else. Bootstrap does not detect hard links either: a hard link to a
file outside the tree is, to the file system, the file itself, so an OPT or mapping file hard-linked to a file another
party can write is read as operator configuration. Deployment must therefore keep the whole tree operator-owned (created
by the operator, writable only by the operator, with no hard links to files others own); detecting hard links is
follow-up F162. A folder that cannot be listed or a file that cannot be read is an
`Invalid` with a fixed sentence (never an absolute path or an exception message), and the engine in place is kept.

Bootstrap results name files only by their path relative to the tenant's folder (for example `templates/x.opt`), never the absolute bootstrap root, and never include a raw loader or parser diagnostic.

| Outcome | Problem | HTTP (reload) | Text |
| --- | --- | --- | --- |
| Engine installed | (none: `FhirConnectBootstrapView`: `EngineRegistered`, `TemplatesProvisioned`, `TemplatesUnchanged`, `MappingDocumentsLoaded`, `MappableTemplates`, `Warnings`, all counts) | 200 | |
| No `BootstrapPath`, or no `{tenantId}` folder (confirmed absent: nothing at that path, and the bootstrap path confirmed again to be a folder and not a link, and the tenant folder still not found; a bootstrap path removed or replaced since its first check is `Invalid` with the `BootstrapPath` rows below, a tenant folder that appears by then is `Invalid` with the "changed during the reload" row, and one that cannot be inspected then with the "cannot be inspected" row, keeping the engine in place) | (none: `EngineRegistered` false; this reload installed no engine and removed the tenant's, then released its templates' protection, unless a newer concurrent reload has already installed one, which then stays) | 200 | |
| Tenant not configured | `NotSupported` | 501 | `FHIR Connect is not configured for this tenant.` |
| Hosted SQL tenant write lock is contended | `ServiceUnavailable` | 503, `Retry-After: 1` | `The server cannot reload FHIR Connect now; retry later.` Before publication the previous engine stays; after publication the new engine (or confirmed absence) stays with the wider protection. |
| `BootstrapPath` does not exist | `Invalid` | 400 | `The FHIR integration bootstrap path does not exist.` |
| `BootstrapPath` is a link | `Invalid` | 400 | `The FHIR integration bootstrap path is a link, which bootstrap does not follow.` |
| The bootstrap path, tenant folder or a subfolder cannot be inspected (including a tenant folder whose existence cannot be told: access denied or an I/O error, so the engine in place is kept rather than removed) | `Invalid` | 400 | `The FHIR integration bootstrap folders cannot be read.` |
| The tenant folder was not found, then appears after the bootstrap path was confirmed again (the tree was replaced during the reload; the engine in place is kept, the reload can be retried) | `Invalid` | 400 | `The FHIR integration bootstrap folders changed during the reload; retry it.` |
| A file where the `{tenantId}` folder should be | `Invalid` | 400 | `The tenant's bootstrap folder is not a folder.` |
| The `templates` folder cannot be listed | `Invalid` | 400 | `The tenant's templates folder cannot be read.` |
| The `mappings` folder cannot be read (the loader throws) | `Invalid` | 400 | `The tenant's mappings folder cannot be read.` |
| No `templates` or `mappings` folder, a link, a bound exceeded, an OPT file that cannot be read (`The OPT file templates/{file} cannot be read.`), not UTF-8, refused by the upload rules (`The OPT file templates/{file} is refused: ` and upload's fixed sentence, for example `The template is not a valid OPT 1.4 document (line L, position P).`), two files with one template id and different text, a stored template with different text (also one changed between the comparison and its protection; the engine in place and its protection are kept) | `Invalid` | 400 | one fixed sentence per file, naming it relative to the tenant folder |
| A fatal mapping load issue | `Invalid` | 400 | `The mapping file mappings/{file} is rejected (line L, column C).` per issue (at most 100), never the loader's message |

### Issues in responses

All three operations report the engine's issues as one OperationOutcome, one issue per engine issue in the engine's
order, rendered by one helper: the extension `http://ignixa.org/fhir/StructureDefinition/fhir-connect-issue-category`
(`valueCode` `configuration`, `source-data`, `limit` or `unclassified`); the engine's severity (`fatal`, `error`,
`warning`); the FHIR issue type of the category (`not-supported`, `invalid`, `too-costly`, `processing`); and `details`
with the engine code as a coding (system `http://ignixa.org/fhir/CodeSystem/fhir-connect-issue`) when it is one of the
constants of `FhirConnectIssueCodes` (fixed identifiers; any other code is left out) and, as `text`, the fixed sentence
of the category:

| Category | `details.text` |
| --- | --- |
| `configuration` | `The FHIR Connect configuration reported an issue.` |
| `source-data` | `The source data could not be fully mapped.` |
| `limit` | `A processing limit was reached.` |
| `unclassified` | `The conversion reported an issue.` |

Nothing else of an engine issue is written: not its message, FHIR path (no `expression`), JSON pointer (no
`location`), openEHR path, mapping name or file position. Those can quote mapping-authored text (a mapping's name,
its `with.fhir` or `with.openehr`, a key of a mapping file), which is tenant configuration that may hold anything. The
server's own warnings follow the engine issues as fixed sentences. The engine reports a conversion lossless exactly
when it has no issues.

### `$toopenehr` (`ToOpenEhrCommand`)

`ToOpenEhrCommand(TenantId, ReadOnlyMemory<byte> Body, FhirVersion? FhirVersion, string TemplateId)`. A pure transform:
nothing is stored and no EHR is touched. The COMPOSITION metadata comes from the tenant's configuration (composer
name, language, territory, setting); its entries' subject is `PARTY_SELF`, given an external reference (namespace the
tenant's `SourceBaseUrl`, `GENERIC_ID` scheme `fhir` with the Patient's logical id, type `PERSON`) only when the engine
names the source's Patient (`FhirConnectResult.Subject`, which it does only for an admitted source). A Patient named by an
absolute reference whose REST base is not the tenant's (`SourceRestBase`, see the options table) is on another FHIR server: the entries are left unlinked (a pure transform refuses
nothing; `$commit` refuses such a source) and the result carries the warning `The source's Patient belongs to another
FHIR server, so the entries are not linked to it.` The tenant's `Language` must be a language of the
template, or the composition builder refuses the composition (a fatal `template-constraint` issue at `/name`). A relative
or bare Patient reference is taken to be on the tenant's `SourceBaseUrl` (see the trust assumption under `$commit`).

| Outcome | Problem | HTTP | Text |
| --- | --- | --- | --- |
| Converted, with or without issues | (none: `ToOpenEhrView`) | 200 | Parameters |
| Tenant not configured, or without an engine | `NotSupported` | 501 | `FHIR Connect is not configured for this tenant.` |
| No `templateId` | `Invalid` | 400 | `The templateId parameter is required.` |
| `templateId` not among the engine's templates (ordinal) | `Invalid` | 400 | `The templateId is not a template this tenant's FHIR Connect mappings convert to.` |

The Parameters carry `composition` (`valueString`, canonical openEHR JSON) when there is one, `fidelity` (`valueCode`
`lossless`, `lossy` or `unmapped`) always, `outcome` (the OperationOutcome) when there are issues or warnings (each
engine issue, then each warning as an issue of severity `warning`, code `informational` and the warning as
`details.text`), and `sourceAdmitted` (`valueBoolean`, the engine's `FhirConnectResult.SourceAdmitted`) always. `true` is admission of the source as
a whole, not of every entry: an entry the engine dropped (for example one withheld for a security label the tenant does
not carry) is reported among the issues.

### `$commit` (`CommitFhirCommand`)

`CommitFhirCommand(TenantId, ReadOnlyMemory<byte> Body, FhirVersion? FhirVersion, string TemplateId)`, with the same
inputs as `$toopenehr`, converts the source the same way and commits the COMPOSITION to the EHR of the source's Patient
through the composition routes' planning, RM validation, template gate (fail-closed for value-set references without a
tenant provider) and committer (`CommitFhirHandler`).

Trust assumption (ruling 5): the ingress of `$commit` and `$toopenehr` is the tenant's authenticated FHIR source, the
server at `SourceBaseUrl`; the Api must admit to these routes only callers that speak for that source. The server does
not verify where a submitted resource came from: it takes the source's word for which Patient a resource is about. A
relative (`Patient/p1`) or bare Patient reference therefore means the Patient with that logical id on the tenant's
`SourceBaseUrl`, and is linked (and for `$commit`, filed) under that namespace; only an absolute reference carries its
own server, which must then be the tenant's (`SourceRestBase`). A caller that is not the tenant's source could name any
of its Patients by a relative reference.

Order: `$commit` is **unordered** in v0.1. It is an authoritative write by an authenticated client that speaks for the
tenant's FHIR source (ruling 5, above), so it does not compare the version it commits with the composition's stored
source version as the FHIR sync job does (**Entries**, **Order** under the sync job), and its `FEEDER_AUDIT` records no
instant (step 5). It may therefore replace a newer version the sync job committed: `$commit` of `Observation/bp`
version 2 after the job committed version 3 makes version 2 the latest composition. A later sync run that reads
version 3 again finds its receipt committed and **replays** it, writing nothing, so the re-read does not repair the
composition; it is replaced only by a newer source version (one the job applies, ordered against version 2's version id
as a number since `$commit` recorded no instant, and failed as unorderable when either id is not an integer; or another
`$commit`). Ordering `$commit` against the stored `FEEDER_AUDIT` too is follow-up F178.

In order:

1. The `$toopenehr` checks (tenant, `templateId`) and the conversion.
2. Admission (ruling 6): the engine admitted the source (`FhirConnectResult.SourceAdmitted`) and no issue is fatal or
   an error. Otherwise 422, listing every reason that applies. Entries the engine dropped from an admitted source are
   warnings: they do not block the commit and are returned with it.
3. Subject (ruling 5): the engine names the source's Patient (`FhirConnectResult.Subject` of type `Patient`); one named
   by an absolute reference must have the tenant's REST base (`SourceRestBase`, see the options table). The EHR is the one linked to the subject (`EHR_STATUS.subject.external_ref`:
   namespace `SourceBaseUrl`, `GENERIC_ID` scheme `fhir` holding the Patient's logical id, type `PERSON`). Without
   one, the EHR is created with that subject **in the same contribution** as the COMPOSITION (EHR, EHR_STATUS version 1
   and the composition share one commit time), so a refused commit never leaves an EHR behind. The entries' subject is
   linked as for `$toopenehr`. The subject link matches the namespace and id value alone, so an EHR it finds (also for
   a replay, step 4) must have a FHIR Patient link as its subject (`external_ref.type` `PERSON` and a `GENERIC_ID` in the
   scheme `fhir`, ordinal; `FhirSubjectReference.IsPatientLink`), else 422 with nothing written: an EHR created with the
   same namespace and id value in another scheme (`mrn`, say) or party type is someone else's. `$toopenehr` resolves no
   EHR, so this does not apply to it. The commit states that whole link (namespace, id value, scheme `fhir` and party
   type `PERSON`; `FhirSubjectReference.PatientLink`) as its subject precondition (`ContributionWrite.ExpectedSubject`
   and `ContributionWrite.ExpectedSubjectLink`, C-DOMAIN@2), which the store checks atomically with the write (F163): an
   EHR_STATUS update that keeps the namespace and id but changes the link's scheme or party type between this check and
   the commit (a `fhir` Patient link replaced by an `mrn` identifier with the same namespace and id, say) makes the store
   refuse the commit, and the retry (step 6) finds the EHR by the key but no FHIR Patient link: 422 `The EHR subject is
   not a FHIR Patient link.`, nothing written. The FHIR sync job's commits and deletions state the same link.
4. Receipt (rulings 4 and 10), when the source root (`FhirConnectResult.SourceRoot`) has a logical id and a version id: the receipt key is
   (`SourceBaseUrl`, root resource type, logical id, version id). A committed receipt is replayed: 200 with the
   composition version that commit made, nothing written. The replay is found from the receipt's contribution (not the
   resource's present association, which another writer can move), and only when both hold: that contribution is in
   the EHR now linked to this request's Patient, and its composition's `feeder_audit` names this request's Patient as
   the one it was committed for (step 5; an EHR relinked to another subject keeps its contributions, so the link alone
   does not show whose they are). Otherwise (the version was committed for another Patient, or that EHR was relinked
   since: after a relink, neither the new subject nor the original Patient, who no longer has that EHR, gets it back)
   the answer is 422 and none of its identifiers or content is returned. Otherwise the resource's association
   decides: none creates a new versioned COMPOSITION (201); one in the subject's EHR commits the next version of its
   composition, preceding its latest version, change type modification (200); one in another EHR is 422. The commit
   records the receipt and the association, with the association read as its precondition (F45). A root without a
   logical id or version id commits a new COMPOSITION with no receipt or association and the warning `The source has no
   logical id and version id, so this commit is not idempotent and no receipt was recorded.`: the same request again
   creates another COMPOSITION.
5. Identity: when the root has a logical id, the COMPOSITION's `feeder_audit` is `FEEDER_AUDIT` {
   `originating_system_audit`: `FEEDER_AUDIT_DETAILS` { `system_id`: `SourceBaseUrl`, `subject`: the Patient it is
   committed for, in the EHR subject's shape (`PARTY_SELF`, `external_ref` namespace `SourceBaseUrl`, `GENERIC_ID`
   scheme `fhir` holding the Patient's logical id, type `PERSON`) }, `originating_system_item_ids`:
   [`DV_IDENTIFIER` { `issuer`: `SourceBaseUrl`, `id`: `{type}/{id}/_history/{versionId}` (`{type}/{id}` without a
   version id), `type`: `fhir-resource` }] }. Any uid the engine set is dropped; the committer assigns the version uid.
6. Concurrency: when a concurrent writer invalidates what an attempt read (the subject got an EHR, the subject's EHR was
   relinked to another subject by an EHR_STATUS update, the association changed, the associated composition got a
   version), the commit is planned again from the receipt read, at most 3 attempts in all, then 409. A receipt
   committed concurrently is answered as a replay. Every commit, with or without a receipt, states the whole FHIR
   Patient link it found the EHR by as its precondition (`ContributionWrite.ExpectedSubject`, the key, and
   `ContributionWrite.ExpectedSubjectLink`, the key with the scheme and party type), so neither a relinked EHR nor one
   whose subject kept the key but changed its scheme or party type receives the composition. This relies on the store
   enforcing `IngestionWrite.ExpectedAssociation` and both subject preconditions. A store declares the first two by its
   unit of work implementing the Domain's `IEnforcesCommitPreconditions` (it subscribes to the
   `IngestionAssociationClaimContractTests` and `SubjectLinkPreconditionContractTests` suites) and the whole link by
   implementing `IEnforcesSubjectLinkIdentity`, which extends it (it subscribes to
   `SubjectLinkIdentityPreconditionContractTests` too); every suite checks its declaration. `$commit` requires
   `IEnforcesSubjectLinkIdentity`, which the in-memory store and the SQL Server store both declare (p24b), so `$commit`
   works on SQL Server.
   `$commit` fails closed: when the injected `IOpenEhrUnitOfWork` does not declare `IEnforcesSubjectLinkIdentity`, every
   `$commit` is 501 `This server's storage cannot commit FHIR sources safely.`, checked first (before the
   tenant, the `templateId` and the conversion), with nothing read or written.
7. Physical delete (**Admin: physical delete**, *Ingestion of an erased source*): a store that keeps tombstones refuses
   a source a purge erased, by its version or resource digest, and a new EHR for an erased Patient; the answer is 409
   with a fixed text that names no source, nothing written, never planned again. A root with a logical id but no
   version id states its resource key (`ContributionWrite.IngestedSource`), so the store checks it too. A purge
   between an attempt's reads and its commit (an EHR, composition, association or receipt gone) never throws: the
   attempt is planned again (within the 3 attempts, then the 409 for contention; an association naming another EHR
   than the one the subject lookup found is read again, and is the 422 only while it still stands as read), a replay
   whose receipt went with the purge goes on as for no receipt (the receipt is read again after the version it would
   return, and a replay is answered only while it is still committed to the same contribution, so a contribution a
   purge trimmed to one surviving composition is never replayed under the receipt that went with the trim), and a
   composition purged right after its commit is answered by the replan when the commit recorded a receipt and with a
   fixed 404 when it did not (committing it again would re-create the erased data).

An admitted conversion that maps nothing (a composition without content) is not refused: when the normal commit checks
pass, `$commit` persists it as an empty composition (201 when it creates the composition, 200 when it updates or
replays one), and the response carries the engine's `fidelity` and every issue in `outcome`; the sync job never
commits one (**Entries**). Recorded as F218.

| Outcome | Problem | HTTP | Text |
| --- | --- | --- | --- |
| Created (new composition, and EHR if needed) | (none: `CommitFhirView`, `Outcome` `Created`) | 201 | Parameters |
| Updated, or replayed | (none: `Outcome` `Updated` or `Replayed`) | 200 | Parameters |
| The storage does not enforce the commit preconditions (a store whose unit of work does not declare `IEnforcesSubjectLinkIdentity`; checked first) | `NotSupported` | 501 | `This server's storage cannot commit FHIR sources safely.` |
| Tenant not configured, or without an engine | `NotSupported` | 501 | `FHIR Connect is not configured for this tenant.` |
| No `templateId`, or one the engine does not map to | `Invalid` | 400 | as for `$toopenehr` |
| The associated composition's latest version is the last version number (`int.MaxValue`) | `Invalid` | 400 | as for the composition routes |
| Source not admitted | `Unprocessable` | 422 | `The FHIR source was not admitted.` |
| A fatal or error issue (each listed) | `Unprocessable` | 422 | `The conversion reported a fatal {category} issue ({code}).` / `The conversion reported an error {category} issue ({code}).`, `{category}` one of `configuration`, `source-data`, `limit`, `unclassified`; ` ({code})` only when the code is one of `FhirConnectIssueCodes` (the Parameters' allowlist), else `The conversion reported a fatal {category} issue.` / `The conversion reported an error {category} issue.` |
| No Patient subject | `Unprocessable` | 422 | `The FHIR source names no Patient subject.` |
| Patient on another FHIR server | `Unprocessable` | 422 | `The FHIR source's Patient belongs to another FHIR server.` |
| The EHR linked to the Patient's subject key has a subject that is not a FHIR Patient link (another id scheme or party type) | `Unprocessable` | 422 | `The EHR subject is not a FHIR Patient link.` |
| Resource associated with another EHR | `Unprocessable` | 422 | `The FHIR resource is already associated with another EHR.` |
| Source version already committed, but not for this Patient or not in their EHR | `Unprocessable` | 422 | `The FHIR resource version was committed for another Patient.` |
| COMPOSITION breaks an RM rule, or a template gate finding | `Unprocessable` | 422 | as for the composition routes |
| An update of the associated composition whose COMPOSITION has another archetype, or a category of the other persistence, than the latest version with content (**VERSIONED_COMPOSITION invariants**; a mapping change that maps the resource to another root archetype, say). A committed receipt is replayed before anything is planned, so an otherwise valid replay bypasses these invariants | `Unprocessable` | 422 | `The composition's archetype differs from that of its latest version with content: an update keeps the archetype.` / `The composition's category differs in persistence from that of its latest version with content: an update keeps a composition persistent, or keeps it not persistent.` |
| The Patient's EHR is not modifiable | `NotModifiable` | 409 | (the Api's) |
| Still invalidated by concurrent writers after 3 attempts | `AlreadyExists` | 409 | `Concurrent commits of the same FHIR resource or Patient kept conflicting with this one; retry the request.` |
| Source version already committed and its receipt's contribution found in the requesting Patient's EHR, but it does not hold exactly one composition version with content (another writer recorded it; `$commit` never makes one). The order is fixed: the receipt's contribution is looked up in the requesting Patient's EHR first, and one not found there is the 422 above, so this 409 only ever concerns a contribution in that Patient's own EHR (a replayable one whose composition names another Patient in its FEEDER_AUDIT is again the 422) | `AlreadyExists` | 409 | `The committed FHIR resource version cannot be replayed.` |
| A server-generated uid collides with an existing one | `AlreadyExists` | 409 | as for the composition routes |
| The source version, the source, or (for a new EHR) its Patient was erased by a physical delete (`CommitResult.SourcePurged`, step 7) | `AlreadyExists` | 409 | `The FHIR source was physically deleted from this server and is not ingested again.` |
| A source without a version id whose new composition was physically deleted right after the commit, before it was read back (step 7) | `NotFound` | 404 | `The committed composition was physically deleted before it could be read back.` |
| The tenant keeps tombstone digests under a key id the purge key provider no longer has (`PurgeKeyUnavailableException`, nothing written) | (exception) | 500 | (the Api's) |

An admission refusal names each issue by its severity, its F130 category (the same codes as the Parameters' category
extension) and its engine code when that code is one of `FhirConnectIssueCodes` (the allowlist the Parameters writer
applies to `details.coding`; any other code is left out), which together are the structured, redacted form of the issue: an issue's FHIR path
and pointer can be the mapping's own text and its message can quote the mapping file, so none of them is repeated in
the problem (the engine issues are not otherwise returned on a refusal). The 409 for exhausted retries is
`AlreadyExists` because it maps to 409 on every endpoint and needs no `ETag`; `VersionConflict` would have needed a
latest version uid and maps to 412 on routes with `If-Match`. The unreplayable receipt is `AlreadyExists` too: the
request conflicts with what another writer stored, and there is no server-error problem type to answer with. A `Location` header for 201 is the Api's choice (the
composition's openEHR URL can be built from `EhrId` and `VersionUid`).

The Parameters carry `ehr_id` (`valueString`), `composition_uid` (`valueString`, the version uid; for a replay the one
the earlier commit made), `status` (`valueCode` `created`, `updated` or `replayed`), `receiptRecorded`
(`valueBoolean`), then the `$toopenehr` parameters: `composition` (`valueString`, the persisted version as canonical
openEHR JSON, read back from the store, its `uid` the version uid; for a replay the earlier commit's content, returned
only after the Patient check above), `fidelity` (`valueCode`), when there are issues or warnings `outcome`: an
OperationOutcome with each engine issue, then each warning as an issue of severity `warning`, code `informational` and
the warning as `details.text`; and `sourceAdmitted` (`valueBoolean`), always `true`, since only an admitted source is
committed. A replay reports the fidelity and issues of this request's conversion.

### `$tofhir` (`ToFhirQuery`)

`ToFhirQuery(TenantId, string? CompositionJson, Guid? EhrId, string? Uid, bool PatientSupplied)` converts one
COMPOSITION to an R4 collection Bundle with the tenant's engine (ruling 9; `ConversionOptions.Default`). It writes
nothing. The template is the COMPOSITION's `archetype_details.template_id`. In order:

1. A `patient` parameter is refused (F154: Core will take it later).
2. The tenant must have an engine; this is checked before the other parameters, as for `$toopenehr`.
3. Exactly one source: `composition` alone, or `ehr_id` and `uid` together.
4. An inline composition is at most 8 MiB in UTF-8 (`ToFhirHandler.MaxCompositionUtf8Bytes`), then read as canonical
   openEHR JSON for a COMPOSITION (`OpenEhrJson`, depth 256); a syntax error is named by its line and position
   (1-based, the position in UTF-8 bytes) alone, and any other reading failure (another RM type, an unknown
   attribute) by the fixed sentence alone, since the reader's message can quote the input. It is converted as read: its
   RM validity is not checked.
5. A stored composition is read exactly as `GET /ehr/{ehr_id}/composition/{uid_based_id}` reads it
   (`GetCompositionHandler`), so the EHR is looked up first and the uid rules are that route's (strict hyphenated
   UUIDs, a `uuid::extension` uid is not found); a deleted composition is not found, since it has no content.
6. The template must be one the tenant's engine maps to (ordinal).

| Outcome | Problem | HTTP | Text |
| --- | --- | --- | --- |
| Converted, with or without issues | (none: `ToFhirView`) | 200 | Bundle |
| `patient` given | `Invalid` | 400 | `The patient parameter is not supported.` |
| Tenant not configured, or without an engine | `NotSupported` | 501 | `FHIR Connect is not configured for this tenant.` |
| Not exactly one source | `Invalid` | 400 | `Give either the composition parameter, or both the ehr_id and uid parameters.` |
| Inline composition over 8 MiB | `Invalid` | 400 | `The composition parameter is larger than 8388608 UTF-8 bytes.` |
| Inline composition not canonical JSON for a COMPOSITION | `Invalid` | 400 | `The composition parameter is not canonical JSON for a COMPOSITION (line L, position P).` (no position when there is none) |
| `uid` neither a version uid nor a versioned object uid | `Invalid` | 400 | `The uid parameter is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID).` |
| `ehr_id` not an EHR of the tenant | `EhrNotFound` | 404 | (the Api's) |
| The EHR has no composition with the uid | `NotFound` | 404 | `The EHR has no composition with this uid.` (or the version read's equivalent) |
| The composition is deleted | `NotFound` | 404 | `The composition with this uid is deleted.` |
| The COMPOSITION names no template | `Invalid` | 400 | `The composition names no template (archetype_details.template_id).` |
| The template is not among the engine's templates | `Invalid` | 400 | `The templateId is not a template this tenant's FHIR Connect mappings convert to.` |

**Resource ids and fullUrls.** Each top-level resource gets the id and entry `fullUrl` `DeterministicFhirResourceIds`
computes from one SHA-256 of (versioned object uid, mapping name, occurrence key), each as UTF-8 prefixed with its
4-byte big-endian length. The id is the lower-case RFC 4648 base32 text of the digest, without padding: 52 characters
of `[a-z2-7]`, a valid FHIR id. The `fullUrl` is `urn:uuid:` and an RFC 9562 version 8 UUID (lower-case, hyphenated):
the first 16 bytes of the digest with the version nibble set to `8` and the variant bits to `10`. Both are the same for
every revision of a composition and on every request, so a client can update the resources it stored from an earlier
call. Another entry references such a resource by its exact `fullUrl` (`urn:uuid:…`), the interoperable in-Bundle
reference in R4: a relative `Type/id` does not resolve against a `urn:uuid` `fullUrl`, which has no REST base, so a
FHIR client cannot resolve it even though the engine itself matches `Type/id` internally (for example to drop references
to a withheld entry). A COMPOSITION without a uid, or with
one that is not an OBJECT_VERSION_ID (an inline composition can be either), yields entries with neither an id nor a
`fullUrl`. The tenant is not hashed (ADR 2612: the uid, the mapping name and the occurrence key): stored uids are UUIDs
this server mints, so two tenants share one with negligible probability.

**Bundle.** The engine's collection Bundle, unchanged, plus, when the conversion has issues, one last entry
`{"resource": OperationOutcome}` without a `fullUrl` (the IG allows an OperationOutcome entry; it describes this
response, not a resource of the composition, so it has no deterministic identity). The OperationOutcome carries the
fidelity
as the extension `http://ignixa.org/fhir/StructureDefinition/fhir-connect-fidelity` (`valueCode` `lossy` or
`unmapped`; an R4 Bundle cannot carry extensions) and the issues as above, so a Bundle without one is lossless. When
the engine produced no Bundle (an engine-level fatal issue) the response is still 200:
`{"resourceType":"Bundle","type":"collection","entry":[{"resource": OperationOutcome}]}`.

<a id="fhir-sync-job-apiweb-contract-for-bison-task-24"></a>

## FHIR sync job (Api/Web contract)

The sync job polls each configured tenant's FHIR source (the FHIR integration's `SourceBaseUrl` for the tenant) for
its system-level history and commits every resource version through the same committer as `$commit`
(`FhirSourceCommitter`). The Application runs one window of one tenant per `RunFhirSyncCommand`. The hosts implement the
rest (p23b), and the Api README, [FHIR sync job](../Ignixa.OpenEhr.Api/README.md#fhir-sync-job), is the reference for it:
the Web host schedules the runs (`FhirSyncHostedService`, a `BackgroundService`) and exports the metrics, and the Api
serves the failed-receipts listing (`GET /tenant/{tenantId}/admin/fhir-sync/failed-receipts`, `FhirSyncAdminEndpoints`).

### Configuration (`OpenEhr:FhirSync`)

The Web host binds the section to `FhirSyncOptions` (`FhirSyncOptionsSetup`, setting by setting and strictly: the Api
README, [Configuration](../Ignixa.OpenEhr.Api/README.md#configuration), has the accepted forms of each value);
`OpenEhrApplicationModule` validates it against the FHIR integration
settings and snapshots it into `FhirSyncSettings` when the container is built, so malformed configuration fails
`Build()` with an `InvalidOperationException` listing every failure by option path (`Tenants[i].Field`,
`Tenants[i].Auth.Field`) and rule, never a configured value (tokens and secrets included). The defaults sync no
tenant. A disabled entry is validated like any other.

| Field | Default | Rule |
| --- | --- | --- |
| `Tenants[i].TenantId` | | positive, at most once, and a tenant of `OpenEhr:FhirIntegration`, whose `SourceBaseUrl` must use `https` unless its host is loopback (`localhost` or a loopback IP address) |
| `Tenants[i].Enabled` | `true` | whether the host runs the job for the tenant (the Web host starts one loop for each enabled tenant and none for a disabled one) |
| `Tenants[i].Interval` | `00:01:00` | positive, at most 49 days; the Web host also requires at least one second (`OpenEhr:FhirSync:Tenants[i].Interval: the interval must be at least 00:00:01.`), and waits it after a run **ends** |
| `Tenants[i].Overlap` | `00:05:00` | 0 to 1 day: a window starts this long before the checkpoint, and receipts make the re-read a no-op; a start that would fall before the earliest representable instant is that instant |
| `Tenants[i].Skew` | `00:00:30` | 0 to 1 day: a window ends this long before now (the end itself is excluded: a version at it belongs to the next window) |
| `Tenants[i].InitialStart` | | **required**: where the first window starts when the tenant has no checkpoint, so how much history the first run reads is always the operator's decision; ignored once a checkpoint exists |
| `Tenants[i].PageSize` | `100` | 1 to 1000, the history `_count`; also a cap: a page with more entries stops the run without advancing the checkpoint, whatever `_count` a `next` link asks for |
| `Tenants[i].MaxPagesPerRun` | `100` | positive; the most pages one walk of a window reads: a window with more is shrunk and walked again (**Shrinking** below). Also bounds a run's Patient reads, which are at most one per walked entry: `MaxPagesPerRun × PageSize` |
| `Tenants[i].MaxResponseBytes` | `8388608` | positive; the largest response body read (8 MiB, the engine's raw input bound); a history page over it makes the run shrink the window and walk again (**Shrinking** below) |
| `Tenants[i].MaxWindowBytes` | `67108864` | positive; the most bytes of history pages one walk of a window reads in all (64 MiB); a larger window is shrunk and walked again (**Shrinking** below). A run holds the window it completed, so this bounds its memory (without it the bound would be `MaxPagesPerRun × MaxResponseBytes`, 800 MiB with the defaults) |
| `Tenants[i].RequestTimeout` | `00:00:30` | positive, at most 49 days |
| `Tenants[i].RunTimeout` | `00:10:00` | positive, at most 49 days, at least `RequestTimeout` |
| `Tenants[i].MaxAttempts` | `5` | positive; failed attempts after which a source version is failed (poison) |
| `Tenants[i].DeleteMode` | `Ignore` | `Ignore` or `Delete` |
| `Tenants[i].TemplateId` | | **required**, not blank: the one template the tenant's sources convert to (v0.1); whether the engine maps to it is checked by each run, since the engine is bootstrapped after startup |
| `Tenants[i].Auth.Mode` | `None` | `None`, `Bearer` or `ClientCredentials`; only the fields of the configured mode are checked |
| `Tenants[i].Auth.BearerToken` | | Bearer: an RFC 6750 `b64token` (letters, digits and `-._~+/`, then any `=` padding) |
| `Tenants[i].Auth.TokenEndpoint` | | ClientCredentials: absolute `https` (`http` only for a loopback host), no user information or fragment |
| `Tenants[i].Auth.ClientId`, `ClientSecret` | | ClientCredentials: not blank |
| `Tenants[i].Auth.Scope` | | ClientCredentials: optional, not blank when set |

### Reading the source (`IFhirSourceClient`, `HttpFhirSourceClient`)

The outbound trust boundary: one `GetAsync(tenantId, uri)` that returns the raw body (`FhirSourceRead.Succeeded`, not
parsed), `NotFound` (404), `Gone` (410) or `Failed` with a fixed sentence, never an exception (a cancellation of the
caller's token is thrown). The caller builds the URI and parses the body.

- A URI is sent only when it is under the tenant's `SourceBaseUrl` (`FhirSyncTenant.IsUnderSourceBase`): absolute, no
  user information, no `%` in its path, and in `System.Uri`'s canonical form the base itself or below it at a `/`
  boundary (same scheme, host and port). Otherwise `The request is not under the FHIR source's configured base URL, so
  the sync job does not send it.`
- Redirects are never followed: any 3xx is `The FHIR source answered with a redirect, which the sync job does not
  follow.`
- A success body over `MaxResponseBytes` (declared or streamed) is abandoned, and the read is the typed
  `FhirSourceRead.TooLarge` rather than a failure with a sentence: the caller decides what it means (the walk stops at
  it and the run shrinks the window, **Shrinking** below; a Patient read skips or fails the entry, **Entries** below). A request
  over `RequestTimeout`: `The FHIR source did not answer within
  the request timeout.` A network failure: `The FHIR source could not be reached, or broke off its response.` Any
  other status: `The FHIR source answered with HTTP status {status}.` (the number only; the body is not read).
- `Accept: application/fhir+json`. Bearer sends the configured token; ClientCredentials POSTs the form to the token
  endpoint, caches the token per tenant until a minute before `expires_in`, and on a 401 renews it and retries once;
  a second 401 is `The FHIR source refused the sync job's credentials.` Token failures are `The token endpoint did not
  issue a usable access token.`, `... did not answer within the request timeout.` or `... could not be reached, or
  broke off its response.` No token, secret, header, URL or response text appears in a result, and the client does not
  log.

### Window and history walk (`FhirSyncWindow`, `FhirHistoryWalker`)

- **Window.** Half-open: `[checkpoint - Overlap, now - Skew)`, or from `InitialStart` when the tenant has no
  checkpoint; empty (nothing is read) when its end is not after its start. FHIR's `_since` and `_until` are both
  inclusive, so the walker filters entries locally to `Start <= timestamp < End` (the entry's `meta.lastUpdated`, or a
  deletion's `response.lastModified`) and drops the rest without counting them: a version at `End` belongs to the next
  window, which starts at most there. A version in the overlap is read again and receipts make that a no-op. The first
  page is `{SourceBaseUrl}/_history?_since={start}&_until={end}&_count={PageSize}`, each instant in UTC in the
  round-trip format and percent-encoded.
- **Shrinking.** A walk that stops only because the window has more pages than `MaxPagesPerRun` or more bytes than
  `MaxWindowBytes`, or because one of its pages is larger than `MaxResponseBytes` (the client's typed `TooLarge`, at
  which the walker stops with `A history page is larger than one response holds (MaxResponseBytes).`; a window holding
  fewer versions answers smaller
  pages), does not end the run: the run halves the window's span after the checkpoint (after its start when
  there is no checkpoint), never below 5 seconds (`FhirSyncWindow.MinimumSpan`), keeps its start, and walks the shrunk
  window again, until one fits; it then handles that window's entries and moves the checkpoint to that window's end
  (only the half-open window `[start, end)` it read completely is ever passed). So a backlog larger than one run (a
  first run over a long history, or an outage) is caught up over successive runs, each advancing the checkpoint, instead
  of stalling. The start never moves, so the next run reads the overlap before the new checkpoint again, as always:
  what must fit one walk is the overlap plus at least 5 seconds after the checkpoint. When even that does not fit the
  run **fails** and the checkpoint stays, with a text naming the operator's action by what stopped the last walk: more
  versions than `MaxPagesPerRun × PageSize` or `MaxWindowBytes` within the overlap and 5 seconds is `The history after
  the checkpoint does not fit one run's bounds even in the shortest window a run reads; raise MaxPagesPerRun, PageSize
  or MaxWindowBytes.`, and a page of that window still larger than `MaxResponseBytes` is `A history page is larger than
  MaxResponseBytes even in the shortest window a run reads; lower PageSize or raise MaxResponseBytes.`; the operator
  changes those bounds (or lowers `Overlap`). Every walk counts: a run makes at most `1 + ceil(log2((end - checkpoint) / 5 s))` walks (at most
  37 over the whole range of `DateTimeOffset`; 19 for a 14-day backlog), each of at most `MaxPagesPerRun` pages and
  `MaxWindowBytes` (plus the page that exceeds it), all within `RunTimeout`; `PagesRead` counts the pages of every
  walk, and `Window` is the window the run read.
- **Pages.** Each page (already bounded by the client) is parsed at depth 64 only to check it is a `Bundle` of type
  `history`, list its entries and find its `next` link. A `next` link is followed only when it continues the tenant's
  system history (`FhirSyncTenant.IsHistoryContinuation`): an absolute URL on the source's origin (scheme, host and
  port compared canonically; no user information) whose path, as written, is exactly `{SourceBaseUrl}/_history`, so
  only its query differs from the first page's (`;` parameters, percent-encoding, dot segments, backslashes and empty
  segments are refused). A followed `next` link must also keep the window: every `_since` and `_until` it carries (the
  names percent-decoded and compared ignoring case, as the source reads them: `_SINCE` and `_Until` are bounds too)
  must be the window's own start and end (the same instants, in any format or offset); a link that changes either, or
  carries one that is not an instant, stops the walk (`The FHIR source's next link changes the window's _since or
  _until.`). A link that carries neither (an opaque continuation token) is followed. Either way the window is enforced
  locally on every entry (**Window** above), so a `next` link can never make a run apply a version outside its window;
  what local checks cannot see is a source leaving versions out, which is why a link that visibly narrows (or moves)
  the window is refused rather than trusted. The walk stops, returning no entries so the run must not advance the checkpoint, on: a page
  that is not JSON within bounds (`The FHIR source's history page is not JSON within the sync job's bounds.`), not a
  history Bundle (`The FHIR source's history page is not a history Bundle.`), a page with more entries than `PageSize`
  whatever `_count` its link asked for (`A history page has more entries than the sync job asks for (PageSize).`), an
  entry whose `response` reports a failure, a `status` that is not 2xx or an `outcome` with an error or fatal issue
  (`A history entry reports that the FHIR source failed, so the window cannot be read completely.`), a link whose
  `relation` or `url` is a string that cannot be decoded (an escaped unpaired surrogate; it may be the `next` link, so
  it is never read as absent: `A history page has a link whose relation or url is not a valid string.`), a refused `next`
  link (`The FHIR source's next link is not an absolute URL under its configured base URL.`), more pages than
  `MaxPagesPerRun` (`The history window has more pages than one run reads (MaxPagesPerRun).`), pages adding up to more
  than `MaxWindowBytes` (`The history window is larger than one run holds (MaxWindowBytes).`; these two make the run
  shrink the window and walk again, **Shrinking** above, rather than fail), 404 or 410 (`The FHIR
  source has no system history at its base URL.`), a page over `MaxResponseBytes` (`A history page is larger than one
  response holds (MaxResponseBytes).`, which makes the run shrink the window too), or any other client failure (its
  reason).
- **Entries.** `POST`, `PUT` and `PATCH` are upserts identified by the resource's `resourceType`, `id`,
  `meta.versionId` (else the `response.etag` version) and `meta.lastUpdated` (else `response.lastModified`); `DELETE`
  is identified by `request.url` (`Type/id`), `response.etag` and `response.lastModified`. An entry with another
  method, an upsert without a resource, or without a valid type name, FHIR id, version id or instant with an offset is
  skipped and counted with a fixed reason (`A history entry has no valid version id, so it cannot be deduplicated.` and
  its siblings): without a version a receipt cannot deduplicate it. An entry's `fullUrl`, when present, must be exactly
  `{SourceBaseUrl}/{type}/{id}` or `{SourceBaseUrl}/{type}/{id}/_history/{versionId}` of that identity, or the same
  relative to the source's base URL, `{type}/{id}` or `{type}/{id}/_history/{versionId}` (a relative `fullUrl` resolves
  against the history endpoint's base, which is `SourceBaseUrl`; Ignixa FHIR writes `{type}/{id}`), compared ordinally
  (one that is not a string is none of them); otherwise (another server's URL, another resource or version, a
  `urn:uuid:` such as the error entry's, `/{type}/{id}`) the entry is kept but marked, and the run **fails** it as an
  item (**Entries** below), not the walk: the rest of the window is the source's own and is still applied. An absent
  `fullUrl` is accepted. The resource is passed on as the exact UTF-8 bytes
  of its JSON value; nothing of it beyond its identity is interpreted by the walk (hydration reads the version its
  subject reference names, **Entries** below), and the engine measures it again through its raw ingress.
- **Order.** History lists the newest version first, so the whole window is held (its pages add up to at most
  `MaxWindowBytes`) and sorted oldest first: by instant,   then version id (ids whose digit value fits `Int64`
    numerically and before every other id; all other ids ordinally), stably. A resource's versions therefore commit in the order they were made, and its latest version is the latest
  composition.

### Running the job (`RunFhirSyncCommand`)

`RunFhirSyncCommand(TenantId)` → `OpenEhrResult<FhirSyncRunView>` runs one window for one tenant. The Web host's
`FhirSyncHostedService` (a `BackgroundService`) sends it, in a fresh DI scope, for every tenant of
`FhirSyncSettings.Tenants` whose `Enabled` is true: once the host has started (after the schema deployment and the FHIR
Connect bootstrap), one loop per tenant, the first run at once and each next run `Interval` after the previous one
**ended** (the Api README, [FHIR sync job](../Ignixa.OpenEhr.Api/README.md#scheduling), has the scheduling, the logging
and the HTTP EventSource guard). The Application requires **at most one sync run per tenant at a time, across every
instance of the server**, and does not serialise runs; the host enforces it only within its process (the loop above, so
the runs of one tenant never overlap there) and has no cross-instance lease. Across instances it is the operator's rule
([Operator rules](../Ignixa.OpenEhr.Api/README.md#operator-rules)): run the job for a tenant on exactly one instance and
set `OpenEhr:FhirSync:Tenants:{i}:Enabled` to `false` for that tenant on the others. The ordering
guarantees below (a resource's versions are applied in the order they were made: deferral and superseded skips) rely
on it. Concurrent runs of a tenant still deduplicate entries by receipt and move the checkpoint by compare-and-set (only
one of them advances it), but they can apply a resource's versions out of order and a late run can commit a version
another run had already failed for good. `$commit` is a separate writer the job does not serialise with: a newer
version `$commit` commits, before or during a run, whether or not the walk holds it, is never overwritten or deleted by
an older one, because every sync update and deletion is ordered against the composition's stored source version and
names the composition version it read as its preceding version, which the store checks atomically with the write
(**Order** below). A run enforces its own `RunTimeout`; the host's token cancels it too
(shutdown), and that cancellation propagates.

**Refusals** are problems, checked before anything is read from the store or the source, in this order; nothing is
committed and the checkpoint does not move:

| Problem | HTTP | When | Message |
| --- | --- | --- | --- |
| `NotSupported` | 501 | the unit of work does not declare `IEnforcesSubjectLinkIdentity`, or the ingestion store does not implement both `IIngestionCheckpointStore` and `IIngestionReceiptQuery` (without the receipt query the failed receipts a run leaves behind could not be listed for an operator) | `This server's storage cannot run the FHIR sync job safely.` |
| `NotSupported` | 501 | the tenant has no sync entry, or its entry is disabled | `The FHIR sync job is not configured or not enabled for this tenant.` |
| `NotSupported` | 501 | the tenant has no FHIR Connect engine (not bootstrapped) | `FHIR Connect is not configured for this tenant.` |
| `Invalid` | 400 | the engine does not map to the sync `TemplateId` | `The templateId is not a template this tenant's FHIR Connect mappings convert to.` |

A refused run records no metrics. The Web host logs the message at Warning and tries again on the next interval (a bootstrap or a
reload may fix the last two). A disabled tenant is never sent, so the second refusal comes only from a caller other than the host's loop.

**The run summary** (`FhirSyncRunView`) holds no source value: `TenantId`, `Outcome`, `Window` (`Start`, `End`),
`PagesRead`, `Counts` (`Committed`, `Updated`, `Replayed`, `Deleted`, `Skipped`, `Failed`, `Poison`, `Deferred`,
`Lossy` and `Purged`), `IssueCategories`, `CheckpointAdvanced`, `Reason` (null when the checkpoint advanced, else a fixed sentence) and `ForeignEntryError` (null,
or `The history entry's fullUrl is not the FHIR source's URL of its resource.` when the run failed an entry with a
foreign `fullUrl`, which is never recorded on a receipt, below; independent of `Reason`, so it is there whether or not
the checkpoint advanced, and in a `Failed` run whose walk completed).

Sync reports the fidelity and the issue categories (not the issue text) of what it commits, per run, as `$commit`
reports them per request: `Counts.Lossy` is how many of the `Committed` and `Updated` entries were committed from a
conversion that was not lossless (the engine reported an issue for it, so its aggregate fidelity was `lossy`, or
`unmapped` for part of the source: a committed composition always has content), and `IssueCategories`
(`FhirSyncIssueCategories`, a read-only dictionary compared by value) counts those conversions' engine issues keyed by
the F130 category codes alone (`configuration`, `source-data`, `limit`, `unclassified`, the codes of the issue category
extension under **Issues in responses**), a category without an issue having no key; it is empty when every committed
conversion was lossless. Replayed, deleted, skipped and failed entries add to neither (a replay writes nothing; a
refused conversion's reason is on its receipt). No issue code, message, path or mapping name is reported.

- `Completed`: every entry of the window was handled. The checkpoint advances to `Window.End` (the end of the window
  the run read, shrunk or not) unless `Reason` is
  `The window holds no instant yet, so nothing was read.`, `An entry of the window failed and will be retried, so the
  checkpoint stays for the next run.` (an entry is **failed** with its receipt `Pending`, or **deferred**),
  `Another run moved the checkpoint after this run read it.` or `The checkpoint is already at or after the window's
  end.`
- `Failed`: the run stopped part way; the checkpoint did not move, and the next run reads the window again (entries
  already committed are replayed without a read). `Reason` is the walker's (see above; for too many pages or bytes, or
  a page over `MaxResponseBytes`, only once the window cannot shrink further: `The history after the checkpoint does
  not fit one run's bounds even in the shortest window a run reads; raise MaxPagesPerRun, PageSize or MaxWindowBytes.`
  or `A history page is larger than MaxResponseBytes even in the shortest window a run reads; lower PageSize or raise
  MaxResponseBytes.`), a Patient read's transport
  failure (the client's sentence; 404, 410 or a Patient over `MaxResponseBytes` fail the entry instead, or skip it when
  the probe maps nothing and reports no loss, and a concurrent
  supersession does not suppress the transport failure), `The run took longer than its RunTimeout.` or `The tenant's FHIR Connect
  configuration changed during the run.` (below)
  A failed run is a successful result, not a problem: no problem kind fits a source that misbehaves (there is no 502).
- Any other exception (a store failure, a bug) propagates, as does the caller's cancellation; the checkpoint has not
  moved (it moves last), and receipts make the next run's re-read a no-op.

**The run's engine (F192).** A run converts with the tenant's FHIR Connect engine as the registry held it when the run
was admitted (the snapshot whose templates the refusals above checked), for every conversion of the run: an entry's
probe and its hydrated conversion are always the same engine's, so a reload (`BootstrapFhirConnectHandler`) landing
during an entry, while its Patient is read, say, never mixes two mapping sets in one entry; that entry is converted
and committed with the run's engine. Before each entry is converted, the run checks that the registry still holds that
snapshot (by reference: every bootstrap installs a new one, even from unchanged files); when a reload or a removal has
installed another, the run stops as `Failed` with `The tenant's FHIR Connect configuration changed during the run.`
before anything is converted, read from the source or recorded for that entry, the checkpoint unchanged, and the next
run (admitted with the new engine) reads the window again: entries already committed are replayed, and the rest are
converted with the new engine. Entries that convert nothing (replayed, skipped before conversion, deletions) do not
check.

### Entries

Entries are handled oldest first.

- **Order.** A resource's versions (same type and id) are applied in the order they were made (this relies on one run
  per tenant at a time, above):
  - Before an update or a deletion of the associated composition is planned (and again on each replan after a write
    conflict), the composition's stored source version is read from its latest version's `FEEDER_AUDIT` (the
    originating item id `{type}/{id}/_history/{versionId}` and `originating_system_audit.time`) and compared with the
    entry's. When the latest version is a deletion the job applied, the stored source version is the deletion's own:
    the job writes it, atomically with the deletion's receipt, as that version's commit audit description
    (`AUDIT_DETAILS.description`), exactly `FHIR source deletion {type}/{id}/_history/{versionId} lastUpdated
    {instant}`, the instant the deletion's `response.lastModified` in the round-trip format
    `yyyy-MM-ddTHH:mm:ss.fffffffzzz` (for example `FHIR source deletion Observation/bp/_history/3 lastUpdated
    2026-12-15T04:04:00.0000000+00:00`). The description is read only as the job writes it (ordinally the text it would
    write for the version and instant read, so `+0000` or `-00:00` for `+00:00` is not the form), and only as proof
    together with the receipt it was written with: the receipt of the version it names must be `Committed` by the
    contribution that made the deleted version. A composition API caller can write the same description naming any
    version and time, so a description without that receipt is not the job's deletion. When the latest version is any
    other deletion (one made through the composition API, whatever its description), it is read from the version it
    deleted (**Known limits** below). Two versions that both have an instant
    are ordered by instant, then by version id (the walker's order); otherwise by version id when both are integers
    (a `$commit` records no instant). A stored version that is **not older** makes the entry **skipped** as superseded,
    with nothing written or recorded: a newer version `$commit` or an earlier run committed never gets overwritten or
    deleted, and a version older than a deletion the job applied never re-creates the deleted composition, whether or
    not the window holds that newer version or deletion. When the two cannot be ordered the entry **fails** with `The stored
    composition's FHIR source version cannot be ordered against this one.`, and when the stored composition names no
    readable source version of the resource (another writer replaced it, or the version in its originating item id is
    not a FHIR id, `[A-Za-z0-9\-.]{1,64}` as the walker reads version ids, whatever its time) with `The stored
    composition names no FHIR source version of this resource to order this one against.`; nothing is overwritten. The
    write names the
    composition version it read as its preceding version, so a `$commit` landing after that read makes the store
    refuse the write, and the replan reads and compares again.
  - A version without a committed receipt is also **skipped** as superseded, before any work, when a newer version of
    the same resource in the window has a committed receipt. The receipts of a resource's versions in the window are
    read once per run, newest first and stopping at the first committed one, when its first entry is handled, so this
    costs at most one read per entry of the window; it is not refreshed during the run, which the ordering above makes
    safe (it only ever skips). It orders an entry against a newer deletion that is in the window before any work; the
    stored deletion's source version (above) does so whether or not the window holds the deletion: a version that
    becomes visible late, or a deletion skipped for want of an association before a newer version created one, read
    again in the overlap together with the newer version or deletion, never overwrites or deletes it. (An earlier run's
    deletion is not always in a later window that holds an older version: a run can apply the deletion and stop before
    moving the checkpoint, and its retry, finding a late version that makes the window too large, shrinks the window to
    a span that ends before the deletion; the stored deletion's source version is what keeps that older version from
    re-creating the composition.)
  - When a version fails and its receipt stays `Pending`, every newer version of the same resource in the window is
    **deferred**: not converted, committed or recorded, and it holds the checkpoint like the failure, so the next run
    reads them again and applies them in order once the older one succeeds. A version whose older version failed for
    good (poison) is not deferred.
- A source version whose receipt is committed is **replayed**, and one whose receipt failed for good in an earlier
  run is **skipped** (it was counted **poison** once, by the run that failed it); neither is converted or reads
  anything.
- An entry whose source version, resource or Patient a physical delete erased (**Admin: physical delete**, *Ingestion
  of an erased source*) is **purged**: the store refuses it at its commit (`CommitResult.SourcePurged`) or, when the
  entry fails before any commit (a Patient the source does not have, say), at its failure record
  (`SourcePurgedException`). Nothing is written or recorded (no receipt names the erased source), and it is terminal:
  never retried, it holds no checkpoint (the window advances past it as for any other terminal outcome) and defers no
  newer version of the resource, each of which meets the store's check in its turn. The job does not look the digests
  up itself: an erased entry is converted (and its Patient read) as any other before the store refuses it. **Purged**
  counts the store's refusals only, so the outcomes that come first take precedence: an erased version a newer version
  supersedes (a committed newer version in the window, or the stored composition's newer source version; **Order**
  above) is **skipped** before it reaches the store, nothing written or recorded and the checkpoint as for any skipped
  entry; a version whose receipt is committed is **replayed**. Nothing erased comes back either way: every write still
  meets the store's check. A deletion of an erased resource finds no association and is **skipped**, as for any
  resource without one.
- An entry whose `fullUrl` is not the source's URL of its resource (see **Entries** under the walk; another server's
  resource, or another resource or version of this source) **fails** before anything else is decided for it and before
  anything is converted, read or written, and **touches no receipt**: its key names a version of this source it may not
  be, so recording on that receipt could spend the real version's attempts (with `MaxAttempts` 1, failing it for good
  before the real version is read, which would then be **skipped**) or replace its `LastError` (a standing deletion
  refusal, say). So it is never **replayed** or **skipped** (not for a committed or failed receipt of that key, not in
  `Ignore` mode, not as superseded), never **deferred**, defers no newer version of the resource, and is no evidence
  that supersedes another version (**Order** above). It counts **failed**, records nothing and does not hold the
  checkpoint (it has no receipt to retry, and the source answers the same every time); the run view reports it as
  `ForeignEntryError` (`The history entry's fullUrl is not the FHIR source's URL of its resource.`), whether or not the
  checkpoint advanced, and `Reason` is unaffected. Every such entry of a completed walk is counted before any other
  entry is handled, so a run that stops at an earlier entry (a Patient read's transport failure, say) still counts and
  reports it. It is diagnosed again by every run that reads it (**Known limits**
  below).
- A create or update is first ordered against the stored composition (**Order** above: association, latest version,
  its `FEEDER_AUDIT` or the job's deletion audit): when a stored version supersedes it, it is **skipped** before
  anything else is done for it, so before it is converted, before its Patient is read and before any refusal that
  depends on its subject (a Patient the source no longer has, an EHR no longer linked to its Patient), with nothing
  read from the source or recorded. A version a newer `$commit` superseded (after a relink and a `$commit` for the new
  Patient, say) never fails and holds the checkpoint for a Patient or EHR it will never be applied to. The commit
  orders it again, atomically with its write (**Order** above). A newer version stored after that first order (a relink
  and a `$commit` landing while its Patient is read, say) is checked again before an item failure is recorded: a failure
  decided before the commit's ordered write (a Patient read answering 404 or 410 or over `MaxResponseBytes`, a subject
  the job does not read, a refusal for its subject) is **skipped** instead (**replayed** when the stored version is this
  very one, which `$commit` committed meanwhile), with nothing recorded, if a stored version supersedes it by then. A
  Patient read's transport failure always stops the run with the client's reason, without a supersession re-check.
- Otherwise it is converted on its own (a probe), which establishes its subject. When the engine names a Patient of
  the tenant's source as that subject, the entry is always hydrated (next item) and decided on the hydrated
  conversion, whatever the probe maps (F215b): a mapping can read the hydration Bundle's Patient entry directly
  (`$resource.entry.resource.ofType(Patient).name.family` in a model that starts at the Bundle), following no
  reference, so a probe that maps nothing and reports no `unresolved-reference` issue does not show that the Patient
  cannot add content. The cost: every resource that names a readable Patient costs one Patient read, even one the
  mappings do not cover. When such a probe maps nothing and reports no loss (the test below), the job's policy is that a
  Patient read giving no usable bytes (404 or 410, too large, or not that Patient: an identity or version mismatch,
  a duplicate `meta.versionId` included, checked before any conversion) **skips** the entry, as before F215b, rather
  than failing it (F220, table below): there is no Patient for the hydration to add. This is a policy, not a proof:
  a mapping can need the hydration Bundle without reading the Patient entry (one gated on the resource entry's
  `fullUrl`, say), and such a resource is skipped too when its Patient cannot be read. A Patient that is read is always converted with the resource, and every
  admission refusal (a Patient not admitted alone, one withheld for a security label, a hydration Bundle not admitted)
  **fails** the entry as before F220, whatever the probe maps (F220-r2: **Known limits**); a hydration that names no
  subject yet carries something (content, a loss) is refused (F220-r1). The read's own failures decide only when the
  probe maps something or reports a loss. Only when the engine names no
  Patient of the source to read (no subject, another server's
  Patient, a subject of another type, or the Patient itself) does the probe decide. When the engine admits it and the
  template maps nothing of it (a composition without content), it is **skipped** with nothing read or recorded if the
  conversion reports no loss of source data (F215: every issue is a `Configuration` one, which concerns the mappings
  or the template and never the source's content, or `unmapped-source`, the admitted content no mapping covers; a
  resource type or code the mappings do not cover, such as the Patients themselves; or, F219, a `SourceData` issue
  without a `MappingName`, which the engine's whole-resource admission scan reports for an element without its R4 JSON
  form or a member R4 does not define, such as an undeclared `fooBar`, `valueQuantity.value` `"abc"`, `issued`
  `"yesterday"` or `note[0].text` `5` on an Observation no mapping covers: no mapping read it, and a mapping that does
  read such an element reports it again under its own name). Any other issue is a loss: a `SourceData` issue a
  mapping raised (an invalid value such as a mapped `code.text` that is a number or empty, a withheld resource, a
  party reference to a resource of another type, ...), an unresolved reference, or a `Limit` (the scan's too: past
  its cap of rejected positions none of the source is read, and the issue list's truncation summary can hide a
  mapping's issue). When it reports an
  `unresolved-reference` issue, the subject could add content but the job does not read it, so whether it is unmapped
  cannot be decided and the entry **fails** (`The FHIR resource's content depends on a subject the sync job does not
  read from its source.`); when it reports any other loss the entry **fails** (`The FHIR resource version maps
  nothing, and its conversion reports source data it did not carry.`). Either failure holds the checkpoint while its
  receipt is pending.
- When the engine names a Patient of the tenant's source as the resource's subject, `{SourceBaseUrl}/Patient/{id}` is
  read (at most one read per entry, so a run's Patient reads are bounded by the entries it walked:
  `MaxPagesPerRun × PageSize`) and the commit converts the collection Bundle
  `[resource, Patient]` (each with its `fullUrl` on the source), built from the raw bytes; the Patient read must be a
  JSON object of type `Patient` with that id (its `resourceType` and `id` each present once, as strings that decode,
  among member names that all decode: a duplicate or undecodable identity field makes the answer not the Patient,
  never failing the run). A `meta` or `meta.versionId` the answer supplies is read as strictly on every read, the current
  Patient's too (F196-r2): `meta` once and an object, its `versionId` once, a string that decodes and a FHIR id; a
  duplicate, undecodable or malformed one makes the answer not the Patient rather than bundling a Patient the engine
  would drop. A Patient read that gives no usable Patient (not the Patient, a 404 or 410, or one over
  `MaxResponseBytes`) skips the entry when the probe maps nothing and reports no loss, and fails it otherwise (the
  table below); a transport failure stops the run either way. A current-version read requires no version. When the entry's resource bytes are not one JSON value the
  Bundle can hold, the entry fails with `The FHIR resource version was not admitted or could not be converted.`
  (never an exception out of the run).
  Which version is read is the sync job's read policy, not the engine's: the engine names the subject without its
  version, resolves a versioned reference only to the version it names, and may resolve an unversioned reference
  against whatever version of the Patient the Bundle supplies, a historical one included. The job reads the current
  Patient, `{SourceBaseUrl}/Patient/{id}`, unless the resource's own top-level subject elements name exactly one
  version of that Patient and none of them names it without a version (F196); then it reads that version,
  `{SourceBaseUrl}/Patient/{id}/_history/{vid}` (built from the configured base, the validated id and `vid`, never
  from the reference's text; under the source's base like any read), and the answer must also have that
  `meta.versionId`, else it is not the Patient; that, like a 404 or 410, is a read giving no usable Patient, decided as
  above (skipped when the probe maps nothing and reports no loss, failed otherwise). The subject elements are the R4 elements `subject` and `patient` **of the
  entry resource's type** that allow a Reference (every repetition of a repeating one, mirroring FhirConnect's
  `FhirSource.CheckSubjects`), so a member the type does not have, such as `Observation.patient`, is ignored as the
  engine ignores it. Only the entry's resource itself is read (F196-r2): references in the resources it holds
  (`contained`, `Bundle.entry.resource`, `Parameters.parameter.resource`) do not affect the version read, since which
  of those the engine admits is its own decision (it drops a `Parameters` group with a `null` item, say); whether a
  nested reference is satisfied by the version read is the engine's to resolve or report. In those elements a
  reference names the Patient when it is `Patient/{id}` or `{base}Patient/{id}`, optionally followed by
  `/_history/{vid}` (`vid` a FHIR id other than `.` or `..`), with a written base that is the source's when compared
  canonically, as the configured base is validated and the engine reports a base (`FhirIntegrationTenant.RestBase`:
  scheme and host case-insensitive, no default port, so `https://fhir.example.org:443/r4/Patient/p1/_history/1` is the
  source's); a base with a dot segment, user information, or a character outside the engine's reference grammar (`%`,
  `\`, white space) names no Patient. One that names no version, two different versions, or a subject element that
  cannot be read for certain (a duplicate or undecodable member) reads the current Patient, and the engine reports
  what it then cannot resolve. That canonical comparison is the job's, and only chooses the version once the engine
  has named the Patient; whether a written reference establishes the subject at all is the engine's rule
  (FhirConnect's `SubjectLiteral`), which takes a lower-case scheme and host only. So for
  `HTTPS://FHIR.EXAMPLE.ORG/r4/Patient/p1/_history/1` the engine names no Patient of the source and nothing is read
  or hydrated: the resource is converted alone (and fails as depending on a subject the job does not read when that
  maps nothing, below). The receipt, association and `FEEDER_AUDIT` are those of the history
  entry's resource (`Type/id/_history/version`), which must be the root the engine reported for the resource alone.
  The sync job's `FEEDER_AUDIT` also records the entry's instant (`meta.lastUpdated`, or `response.lastModified`) as
  `originating_system_audit.time`, a `DV_DATE_TIME` in `yyyy-MM-ddTHH:mm:ss.fffffffzzz`, for
  **Order**; `$commit` records none, so its compositions are unchanged.
  Otherwise the resource alone is converted. When the hydrated conversion is admitted, the Patient read is also
  converted alone, as the root: its JSON value exactly as the hydration Bundle embeds it (without the whitespace around
  it in the response, which the engine's raw input bound counts, so a valid Patient padded past that bound by a raised
  `MaxResponseBytes` is admitted in the Bundle and alone alike), so the engine reports it as the admitted root exactly
  when it read it. A refusal means the engine does not admit that resource (as root, with the same admission rules an
  entry gets). A
  Patient the engine does not admit alone **fails** the entry (`The FHIR Connect engine did not admit the FHIR source's
  Patient.`), whatever it maps and whatever subject the Bundle names (F201): the engine reads a resource only whole, and
  drops from the Bundle a Patient whose `id`, `meta` or `contained` resources lack their R4 JSON form (an empty object, a
  duplicate member such as two `meta.source`, which the job's identity checks do not refuse), reporting it with an
  ordinary source-data warning that no structured field tells from a lossy one at the same path. The subject cannot
  tell either: a reference elsewhere in the resource (an absolute one in a contained Bundle, say) can still name that
  Patient once its entry is dropped. This text is used only for that confirmed admission failure. A hydrated
  conversion whose Patient is admitted but which does not name it as the subject (no subject is established, for
  example when a reference to the Patient names another version than the one read, which it does not resolve to) is
  never committed without its Patient: it is **skipped** as unmapped when the probe and the hydration both map nothing
  and report no loss and no fatal or error issue (F220-r1, below), and otherwise **fails** with the committer's refusal
  for want of a subject of the source (`The FHIR resource version was refused: not admitted, no Patient of this source,
  or not conformant to the template.`). A hydration the engine does not admit at all is refused by the
  committer with the same text (a Patient with a security label the engine withholds, say, which refuses the whole
  Bundle: one subject cannot be established without withheld evidence; or a resource within the engine's 4 MiB
  compact-input cap alone whose Bundle with its Patient is past it: the engine checks that limit before a Patient's
  security label). When the probe maps nothing and reports no loss (F220, the table below), the read's own failures
  (404 or 410, too large, not that Patient) **skip** the entry instead, and so does a hydration that names no subject
  when it too maps nothing and reports no loss and no fatal or error issue (F220-r1). Every admission refusal still
  **fails** (F220-r2): a Patient not admitted alone, since the engine may drop only that entry and map the rest of the
  Bundle (a mapping of the resource's own entry, say); and a hydration Bundle not admitted, since its refusal may be the
  Bundle's own rather than the Patient's. One that names no subject yet has content or a loss is from a Patient
  version the resource does not name, and also **fails** with the committer's refusal.
  A hydrated conversion that is admitted, names the Patient and maps nothing (no content) never files an empty
  composition, and has two outcomes. When it reports no loss of source data (the same test as above; for example a
  resource the mappings do not cover, or a mapping that reads only the Patient and a Patient without that data) it is
  **skipped** with nothing recorded. When it
  reports one (the Patient's mapped `name.family` a number, empty, duplicated, an array or an unpaired surrogate, a
  `name` that is `[{}]` or an object, more names than one read may match, the resource's own mapped `code.text` a
  number or empty, or a reference to the Patient naming another
  version than the one read, say `focus` = `Patient/p1/_history/2` beside a subject naming version 1) it is not
  unmapped, so the entry **fails** (`The FHIR resource version maps nothing, and its conversion reports source data it
  did not carry.`) and,
  like any item failure, holds the checkpoint while its receipt is pending (a poison receipt no longer does). When no
  Patient is read, the probe decides as above. Any other conversion is committed, and the committer's outcome
  is **committed** (a new composition), **updated** (the next version of the resource's composition) or **replayed**.

  The outcome of an entry whose engine names a readable Patient of the source, by what its probe (the resource alone)
  found and what its Patient read gave (F220, F220-r2). "Maps nothing, no loss" is the probe's test above; the hydrated
  conversion's outcome is the same in both columns once the Patient is read and admitted and named as the subject.

  | Patient read or hydration | Probe maps something, or maps nothing with a loss | Probe maps nothing, no loss |
  | --- | --- | --- |
  | 404 or 410 | **fails**: `The FHIR source has no Patient the resource names (404 or 410).` | **skipped** |
  | Larger than `MaxResponseBytes` | **fails**: `The FHIR source's response is larger than the sync job reads (MaxResponseBytes).` | **skipped** |
  | Not that Patient (another id or version, an identity that cannot be read for certain) | **fails**: `The FHIR source's answer to the Patient read is not that Patient.` | **skipped** |
  | Not admitted alone (a `meta` holding an empty object or a duplicate member, say) | **fails**: `The FHIR Connect engine did not admit the FHIR source's Patient.` | **fails** with the same text (F220-r2) |
  | Admitted, but not the hydrated subject (a reference naming another version) | **fails**: `The FHIR resource version was refused: not admitted, no Patient of this source, or not conformant to the template.` | **skipped** when the hydrated conversion too maps nothing and reports no loss and no fatal or error issue; else **fails** with the same text (F220-r1) |
  | The hydration Bundle not admitted (a security label the engine withholds, the Bundle past the engine's 4 MiB compact-input cap, say) | **fails** with the committer's refusal: `The FHIR resource version was refused: not admitted, no Patient of this source, or not conformant to the template.` | **fails** with the same text (F220-r2) |
  | Transport failure | the run stops with the client's reason, nothing recorded | the same |
  | Read, admitted and the subject: the hydrated conversion has content | committed (or updated, replayed, refused by the committer) | the same |
  | Read, admitted and the subject: maps nothing, with a loss | **fails**: `The FHIR resource version maps nothing, and its conversion reports source data it did not carry.` | the same |
  | Read, admitted and the subject: maps nothing, no loss | **skipped** | the same |

  The entry's own failures are not the Patient's and are unchanged in both columns: entry bytes the Bundle cannot hold
  (`The FHIR resource version was not admitted or could not be converted.`), and a hydrated conversion that is admitted
  but carries a fatal or error issue (refused by the committer).
- A deletion is **skipped** in `Ignore` mode. In `Delete` mode the resource's associated composition gets a deleted
  version, committed with the deletion's receipt, the association unchanged as its precondition, the FHIR Patient link
  of the Patient the composition was committed for (key, scheme and party type) as its subject precondition, and the
  deletion's source version as the deleted
  version's commit audit description (**Order** above) (**deleted**); a resource with no association, or whose
  composition is already deleted, is **skipped** with nothing recorded (no receipt without a contribution), and one
  whose composition's stored source version is not older than the deletion is **skipped** as superseded (**Order**
  above; checked before the Patient checks below). That
  Patient is the one the composition's latest version's `FEEDER_AUDIT` names, never the EHR's present link, and the
  associated EHR must still be linked to exactly that Patient (a FHIR Patient link: scheme `fhir`, party type `PERSON`,
  namespace the `SourceBaseUrl`, the Patient's id). An EHR relinked to anyone else (seen first, or only on a retry after
  the store refused the commit) is never adopted, and a retry is pinned to the Patient the first attempt planned for, so
  it is refused too when a relink and a `$commit` for the new Patient have since made the audit and the link agree on
  someone else: the entry fails with `The deleted FHIR resource's EHR is no longer
  linked to the Patient its composition was committed for.` and the composition stays. So it does when the store
  refused the write of any attempt because the EHR was not linked to that Patient when it wrote (the subject
  precondition) and the attempts run out: a link that moves away before every write and back before every replan is a
  relink, never contention after which a later run would plan afresh. Once the store has refused an attempt that way,
  any later attempt that ends neither in success nor as overtaken (below) fails the same way, whatever its own problem
  (the EHR made not modifiable after the link was restored, say). More generally, once an attempt has pinned the
  Patient, the deletion never fails with any other problem (the committer's, such as `The Patient's EHR is not
  modifiable.`; a store result; an ordering refusal on a retry; contention when the attempts run out) unless the EHR's
  link, read again after that problem, is still exactly the pinned Patient's FHIR Patient link; otherwise it fails with
  the relink text above. So one EHR_STATUS update that relinks the EHR and makes it not modifiable, landing after the
  deletion checked the link and before planning read the EHR_STATUS again (planning refuses the locked EHR before the
  store's atomic subject check can refuse the relink), records the relink refusal, which stands, not a problem after
  which a later run, once the EHR is unlocked and `$commit` has stored an older version for the new Patient, would
  plan afresh and delete that Patient's composition (unless the link is reverted to the pinned Patient before that
  re-read: **Known limits**, F194). The retry is pinned to the
  composition version the first attempt planned against as well: when the Patient still matches but the composition
  has another latest version that does not supersede the deletion (a `$commit` of an older FHIR version of the
  resource, for the same Patient, after the deletion was planned; a newer one supersedes it), the entry fails with `The
  deleted FHIR resource's composition got a newer version after the deletion was planned.` and the composition stays.
  A retry checks both pins after the superseded check and before the ordering refusals: a version that breaks the pin
  is refused for the relink or as overtaken even when its own source version cannot be read or ordered (a composition
  API update without a `FEEDER_AUDIT`, say), so the receipt gets the refusal that stands rather than one a later run
  would not keep.
  Both refusals stand: a `Pending` deletion whose `LastError` is either exact text is refused again with that text,
  without planning or writing, in every later attempt (it is on the receipt, so this survives a crash or restart), even
  when the EHR's link is restored or the audit and the link have come to agree on another Patient, until the deletion is
  superseded (**Order** above: a newer version in the window with a committed receipt, or a stored source version not
  older than the deletion, even one outside the window) or its receipt becomes `Failed` (poison) after `MaxAttempts`.
  The text is never replaced: a later attempt that fails for any other reason (a stored version it cannot be ordered
  against or without a readable source version, contention) records the refusal's text again, not its own, so the
  next attempt still refuses instead of planning afresh.
  (A refused deletion that finds nothing left to delete, no association or a composition already deleted, is skipped
  as above, with nothing written.) Other `Pending` deletion failures are retried normally.
- An entry that fails is recorded on its receipt (`RecordFailureAsync` with the tenant's `MaxAttempts`); the run goes
  on. It counts **failed** while the receipt stays `Pending`, and **poison** on the attempt that makes it `Failed`
  (after `MaxAttempts` attempts), so each source version is counted poison exactly once. When `$commit` committed the
  same source version while the run worked on it, the store keeps the committed receipt and the entry counts
  **replayed**. The receipt's `LastError` is
  one of: `The FHIR resource version was not admitted or could
  not be converted.`, `The FHIR resource's identity is not the one its history entry names.`, `The FHIR source has no
  Patient the resource names (404 or 410).`, `The FHIR source's answer to the Patient read is not that Patient.`, `The
  FHIR Connect engine did not admit the FHIR source's Patient.`, `The
  FHIR source's response is larger than the sync job reads (MaxResponseBytes).` (the Patient read), `The
  FHIR resource version was refused: not admitted, no Patient of this source, or not conformant to the template.`,
  `Concurrent commits of the FHIR resource or its Patient kept conflicting with the sync job.`, `The Patient's EHR is
  not modifiable.`, `The FHIR resource version could not be committed.`, `The FHIR resource's content depends on a
  subject the sync job does not read from its source.`, `The FHIR resource version maps nothing, and its conversion
  reports source data it did not carry.`, `The stored composition's FHIR source version cannot be
  ordered against this one.`, `The stored composition names no FHIR source version of this resource to order this one
  against.`, `The composition's archetype differs from that of its latest version with content: an update keeps the
  archetype.` or `The composition's category differs in persistence from that of its latest version with content: an
  update keeps a composition persistent, or keeps it not persistent.` (an update the committer refuses under the
  VERSIONED_COMPOSITION invariants, **VERSIONED_COMPOSITION invariants** above: the first rule it breaks, so an operator
  can tell it from a generic refusal; it follows the normal bounded retry: `Failed`/`Poison` after `MaxAttempts`, and
  with `MaxAttempts` 1 the first refusal is terminal) or (a deletion) `The deleted FHIR resource's
  EHR is no longer linked to the Patient its composition was committed for.` or `The deleted FHIR resource's
  composition got a newer version after the deletion was planned.` (never a problem's or the engine's text).
  While the receipt is `Pending` the checkpoint stays, so the next run tries the entry again; once it is `Failed` it no
  longer holds the checkpoint, and later runs that read it again count it **skipped**.
- Entries the walker could not use (no version, no instant, another method) are counted **skipped**.

### Metrics (`FhirSyncMetrics`)

One `System.Diagnostics.Metrics.Meter` named `Ignixa.OpenEhr.FhirSync` (`FhirSyncMetrics.MeterName`), registered as a
single instance by `OpenEhrApplicationModule`; the Web host exports it: `Program.cs` adds it to the OpenTelemetry metrics
pipeline (`AddMeter(FhirSyncMetrics.MeterName)`, exported over OTLP when `OTEL_EXPORTER_OTLP_ENDPOINT` is set; the Api
README, [Metrics](../Ignixa.OpenEhr.Api/README.md#metrics)). A run the host skips (its EventSource guard) records nothing either.

| Instrument | Kind | Unit | Tags |
| --- | --- | --- | --- |
| `fhir_sync.items` | counter (`long`) | `{entry}` | `tenant` (the tenant number, an `int`), `outcome` (`committed`, `updated`, `replayed`, `deleted`, `skipped`, `failed`, `poison`, `deferred`, `purged`) |
| `fhir_sync.fidelity` | counter (`long`) | `{entry}` | `tenant`, `fidelity` (`lossless`, or `lossy` for a conversion that reported an issue, `Counts.Lossy`) |
| `fhir_sync.issues` | counter (`long`) | `{issue}` | `tenant`, `category` (`configuration`, `source-data`, `limit`, `unclassified`) |
| `fhir_sync.run.duration` | histogram (`double`) | `s` | `tenant` |

Each history entry a run handles is counted once, under one outcome. `failed` counts failed attempts whose receipt
stays `Pending` (a later run attempts it again; when the store then refuses it as erased, it counts `purged` and the
receipt is removed), and every entry with a foreign `fullUrl` (nothing recorded, in every run that
reads it); `poison` counts the attempt that makes a receipt `Failed`, once per source version, so alerting on `poison`
alerts once per version that failed for good (a version read again after that is `skipped`). Failed attempts recorded
on receipts are `failed` + `poison` less the foreign entries, which the run view's `ForeignEntryError` flags. `deferred`
counts versions left for a later run behind an older version of the same resource that is still to be retried.
`purged` counts entries the store refused because a physical delete erased their source or Patient (nothing recorded;
it is not a failure); an erased version skipped as superseded before reaching the store counts `skipped`. The Web host's run log line lists the counts field by field and does not include `Purged` yet: the
metric and the run view carry it.

`fhir_sync.fidelity` counts each `committed` and `updated` entry once more, by the fidelity of the conversion it was
committed from (so its sum equals those two outcomes of `fhir_sync.items`, and `lossy` is the run view's
`Counts.Lossy`); `fhir_sync.issues` adds, per such entry, the number of its engine issues of each category it has (the
run view's `IssueCategories`). They are separate instruments, so `fhir_sync.items` keeps its two tags. Every tag has a
fixed, closed set of values besides the tenant: the two fidelities and the four F130 category codes.

No other tag and no source value is recorded (no issue code, message or path). A run that was refused records nothing; every other run (completed,
failed, or ended by an exception) records its duration.

### Failed receipts (`ListFailedFhirReceiptsQuery`)

The Api serves it as `GET /tenant/{tenantId}/admin/fhir-sync/failed-receipts?limit=&after=` (`FhirSyncAdminEndpoints`,
`OpenEhrAdmin` policy) and writes the JSON itself; the route, the parameters, the answer
(`{"receipts":[{"resourceType","id","versionId","attempts","lastError"}],"next":"Type/id/_history/version"|null}`) and its
problems are in the Api README, [Failed receipts](../Ignixa.OpenEhr.Api/README.md#failed-receipts). `ListFailedFhirReceiptsQuery(TenantId,
Limit, After)` → `OpenEhrResult<FailedFhirReceiptsView>` lists the tenant's `Failed` receipts of its FHIR source in key
order (resource type, logical id, version id, each ordinal), one keyset page at a time.

- `Limit`: 1 to 1000, else `Invalid` (400) `The limit must be from 1 to 1000.`
- `After`: null for the first page, else the previous page's `Next` (a `SourceVersionKey`; its endpoint is always the
  tenant's `SourceBaseUrl`, so the Api can carry it as resource type, id and version).
- `FailedFhirReceiptsView`: `Receipts`, each `Key`, `Attempts` and `LastError` (one of the fixed sentences above; a
  version refused under the VERSIONED_COMPOSITION invariants shows the rule it broke, the archetype or the persistence
  text, never the content), and
  `Next`, set when the page is full (there may be more) and null on the last page.
- `NotSupported` (501) `This server's storage cannot list FHIR ingestion receipts.` when the ingestion store does not
  implement `IIngestionReceiptQuery`; `NotSupported` (501) `FHIR Connect is not configured for this tenant.` for a
  tenant the FHIR integration does not serve.

### Storage

The job needs three things of the store: the commit preconditions with the whole subject link
(`IEnforcesSubjectLinkIdentity`, as `$commit`), and
two optional ports in the `Ignixa.OpenEhr.Domain` namespace, which the Application finds on the `IIngestionStore`
instance (`ingestion as ...`; the in-memory store registers `AsImplementedInterfaces`):

- `IIngestionCheckpointStore.TryAdvanceCheckpointAsync(tenantId, sourceEndpoint, expected, nextCheckpoint)`:
  compare-and-set under the tenant's lock or in one transaction; true when the stored checkpoint is `expected` (null:
  unset) and `nextCheckpoint` is later, else false with nothing changed. Contract: `IngestionCheckpointStoreContractTests`.
- `IIngestionReceiptQuery.ListReceiptsAsync(tenantId, state, sourceEndpoint?, limit, after?)`: receipts of one state,
  ordinal key order (a SQL store needs a binary collation), exclusive keyset `after`, `limit` 1 to 1000 else
  `ArgumentOutOfRangeException`. Contract: `IngestionReceiptQueryContractTests`.

They are not in `Ignixa.OpenEhr.Domain.Storage`, whose interfaces every provider must register. The in-memory store
implements both. A run needs both ports (and the preconditions) or is refused (501): the checkpoint port to advance,
and the receipt query so the failed receipts it leaves behind can be listed. **The SQL Server store implements both
ports and declares `IEnforcesSubjectLinkIdentity` (p24b), so `$commit`, the sync run and the failed-receipts listing work
on SQL Server.** These are capabilities of the provider, not of the installed schema: the receipt query additionally
needs schema v4 (migration `0004`, which adds the index and the ordinal sort-key function it pages by; see the SQL Server
README, "Ingestion receipt paging"). Apply `0004` before the receipt listing is used; on an older schema the listing
fails in the database rather than answering 501.
A store that does not declare `IEnforcesSubjectLinkIdentity`, or does not implement both ports, is refused as above
(501).

### Outbound security (summary)

- Requests go only to URLs under the tenant's `SourceBaseUrl` (https unless the host is loopback): the history pages,
  each `next` link (absolute, same origin compared canonically, no user information, and with exactly the path
  `{SourceBaseUrl}/_history` as written, so only its query differs from the first page's: `;` parameters,
  percent-encoding, dot segments, backslashes and empty segments are refused before anything is sent) and
  `Patient/{id}` reads with a validated FHIR id (and `Patient/{id}/_history/{vid}` for a versioned subject reference,
  `vid` a validated FHIR id other than a dot segment). Redirects are never followed.
- Proxies: a plaintext request (an `http` source or token endpoint, loopback only) never goes through a proxy, so its
  credentials never leave the machine unencrypted; an `https` request may use the system's proxy, which only tunnels
  it.
- Tracing: the client's handlers have no `ActivityHeadersPropagator`, so they send no trace headers to the source, start
  no `System.Net.Http` activity (whose `url.full` would carry a Patient id) and raise no `HttpHandlerDiagnosticListener`
  event (whose payload is the request, `Authorization` header included). .NET still writes every request to two
  process-wide EventSources no client can opt out of: `System.Net.Http` (`RequestStart`: the path, so a Patient id;
  the query is redacted) and, at Verbose, `Private.InternalDiagnostics.System.Net.Http` (the full URL and headers,
  the bearer token included) with `Private.InternalDiagnostics.System.Net.Sockets` (the raw bytes sent). **The host
  must not enable those EventSources** (an in-process `EventListener`, or EventPipe/`dotnet-trace` providers) where
  the sync job runs, or must filter them. The Web host registers no listener, and its job checks them before every run
  and pauses (failing closed) while one is enabled (the Api README, [HTTP EventSource guard](../Ignixa.OpenEhr.Api/README.md#http-eventsource-guard-f172)).
- Bounds: `PageSize` (`_count`, and the most entries a page may hold), `MaxPagesPerRun` per walk, at most
  `1 + ceil(log2(span / 5 s))` walks per run (**Shrinking**), `MaxResponseBytes` per response (streamed, abandoned over the
  bound, and an abandoned response's connection is closed rather than drained), `MaxWindowBytes` per walk, at most `MaxPagesPerRun × PageSize` Patient reads per run (one per walked entry at most), `RequestTimeout` per request
  and `RunTimeout` per run; pages and Patient reads are parsed at depth 64, and the engine bounds what it converts.
- Credentials (a static bearer token, or client credentials POSTed to an `https` token endpoint, `http` only for
  loopback, and cached until shortly before expiry) are never logged or echoed; token endpoint answers are bounded
  and never quoted. Every reason in a result, a receipt or a metric is fixed text.
- **Memory:** a run holds its whole window (to sort it oldest first), at most `MaxWindowBytes` of pages, plus one
  Patient read and the Bundle built from it at a time, and an index of its entries' version keys linear in their
  number (each resource's keys held once, each entry an offset into them). The store reads it makes are linear in the
  window's entries too: per entry its own receipt and the committer's constant reads, plus each window version's
  receipt at most once for the superseded pre-check.

### Known limits and operator duties

- **Ties between opaque version ids.** Two versions of one resource with the same instant (`meta.lastUpdated`, or a
  deletion's `response.lastModified`) are ordered by version id: numerically when both are integers, else an integer
  before any other id, else ordinally (UTF-16 code units). For a source whose version ids are opaque (not integers),
  that ordinal order is not necessarily the order the source made the two versions in, so of two versions sharing an
  instant the one applied last (the latest composition) may be the source's older one. Versions with distinct instants
  are always applied in instant order. (The same order decides whether a stored source version supersedes an entry.)
- **Version ids that are equal as numbers (F180).** `1` and `01` are distinct source versions (receipt keys compare
  version ids ordinally) but the same number, so the job's order cannot tell them apart: at the same instant they tie
  (the walk keeps them in page order, and the source lists its newest first), and two versions that tie are not older
  than each other, so whichever is applied first (or is already stored) supersedes the other, which is **skipped** with
  nothing recorded. Without an instant on one side (a version `$commit` stored) they tie the same way. With distinct
  instants they are ordered by instant.
- **Version ids beyond a 64-bit integer (F180).** A version id that is all digits is read as a number unless its value
  does not fit a signed 64-bit integer (more than `9223372036854775807`); leading zeros do not count against that,
  so `00000000000000000001` is the number 1 and ties with `1` (above). Only a digit string whose value is larger is
  ordered like an opaque id:
  after every integer id and ordinally among themselves (so `10000000000000000000` sorts before
  `9999999999999999999`), which matters only between versions sharing an instant (above). Against a stored version
  without an instant (a `$commit`), such an id cannot be ordered at all: the entry fails with `The stored composition's
  FHIR source version cannot be ordered against this one.`
- **A deletion while the composition is already deleted (F180).** A `DELETE` whose composition's latest version is
  already a deletion is **skipped** with nothing recorded (no receipt without a contribution), before it is ordered, so
  the stored deletion source version stays the earlier deletion's (or none, for a deletion made through the composition
  API). A version made between the two deletions that becomes visible late is ordered against that earlier deletion,
  is newer, and re-creates the composition although the source deleted the resource after it. When the later `DELETE`
  is in the same window it is handled after that version (oldest first) and deletes the composition again; when it has
  already left every window a run reads (behind the checkpoint and the overlap), the re-created composition stays until
  a newer version of the resource arrives.
- **A date-only `_since` or `_until` in a `next` link (F180).** The walker reads each bound a `next` link carries with
  .NET's invariant-culture parse, taking a value without an offset as UTC: a date-only value (`2026-12-01`) is midnight
  UTC of that day. So such a link is followed only when the window's bound is exactly that midnight (an `InitialStart`
  at midnight UTC, say), and stops the walk (`The FHIR source's next link changes the window's _since or _until.`)
  otherwise. When it is followed, the job relies on the source reading the date as that same instant; FHIR defines
  `_since` as an instant and a date-only value as nothing, so a source that reads it in its own time zone, or as the
  whole day, may answer a different range: versions outside the window are still dropped locally, but versions the
  source leaves out are not seen.
- **`next` links and the window.** A source may write any query into a `next` link. The walker enforces the window
  locally on every entry (`Start <= instant < End`) whatever the link says, refuses a link whose `_since` or `_until`
  differs from the window's (**Pages** above), and follows one that carries neither (an opaque continuation). What it
  cannot detect is a source whose continuation silently leaves versions out; the job trusts the configured source not
  to.
- **Clocks.** A window ends at the job host's clock minus `Skew`, while versions carry the source's clock. The operator
  must keep the job host's clock within `Skew + Overlap` of the source's (for example both synchronized by NTP): a host
  clock ahead of the source's by more than `Skew` can move the checkpoint past instants the source has not reached
  yet, and the next run's overlap reads back only `Overlap` before the checkpoint, so a host ahead by more than
  `Skew + Overlap` can skip versions for good. A host clock behind the source's only delays versions to a later run.
- **Deletions made through the composition API.** A composition version deleted through the composition routes (not
  by the job) records no FHIR source version (its commit audit description, even one in the job's form, comes with no
  receipt the job committed with it), so the job orders a
  later entry against the version that deletion removed: an entry newer than that version is applied after the
  deletion (the composition is re-created), whatever the deletion's own time. Only the job's own deletions order
  entries against the deletion itself.
- **Operator rule: compositions synced from a FHIR source are not edited through the openEHR API (F179).** The job
  orders every write against the composition's latest `FEEDER_AUDIT` (**Order** above), so a native update (the
  composition routes) changes what it orders against: one that drops the `FEEDER_AUDIT` or its originating item id
  makes the next version of the resource fail (`The stored composition names no FHIR source version of this resource to
  order this one against.`) until it is poison; one that keeps the identifier but sets a later
  `originating_system_audit.time` makes every genuine source version made strictly before that time look not newer,
  so the job **skips** them as superseded with nothing recorded and no failure to see (a genuine version at that very
  instant is ordered by version id, **Order** above: applied when its id orders after the stored one's, else skipped
  too); and one that keeps the audit as it was is
  overwritten by the next source version. The openEHR API cannot tell such compositions apart, so this is the
  operator's rule to keep (and a native deletion is the limit above).
- **The job needs a store that compares the whole subject link (F163).** An upsert and a deletion state the Patient's whole
  FHIR Patient link (scheme `fhir`, party type `PERSON`, namespace the `SourceBaseUrl`, the Patient's id) as the subject
  precondition the store checks atomically with the write (`ContributionWrite.ExpectedSubjectLink`, C-DOMAIN@2), so an
  EHR_STATUS update that keeps the namespace and id but changes the link's scheme or party type between the job's check
  and the write (a `fhir` Patient link replaced by an `mrn` identifier, say) refuses the write; the retry fails the
  upsert as refused and the deletion with the relink refusal, and the composition stays. A store that compares the key
  alone would let that change through, so the job (and `$commit`) requires `IEnforcesSubjectLinkIdentity`, which the
  in-memory and SQL Server stores declare; on a store that declares only
  `IEnforcesCommitPreconditions` the job answers 501 `This server's storage cannot run the FHIR sync job safely.`
- **Entries with a foreign `fullUrl` leave no record.** Such an entry touches no receipt (**Entries** above), so it is
  not in the failed-receipts listing and does not hold the checkpoint: it is visible only as the run view's
  `ForeignEntryError` and in the `failed` count of each run that reads it (the run whose window first holds it, and
  the runs whose overlap still does), after which the job no longer sees it. A host that wants a durable trail logs
  `ForeignEntryError` with the run.
- **A deletion's relink refusal stands only once it is on the receipt (F189).** A `DELETE` whose attempt the store
  refused for the subject (the EHR was not linked to the composition's Patient when it wrote, a relink) records its
  standing refusal (`The deleted FHIR resource's EHR is no longer linked to the Patient its composition was committed
  for.`) only when the attempt's failure is written to the receipt (`RecordFailureAsync`, **Entries** above). An
  interruption between the store's refusal and that write (the run's `RunTimeout`, the host's cancellation, a crash)
  leaves no standing refusal, so a later run, after a relink and a newer `$commit` have made the composition's audit
  and its EHR's link agree on another Patient, can plan the deletion afresh for that Patient. The same holds for a
  relink the deletion detects itself rather than through the store: its own link check when it plans, a retry's pin
  check, or the settlement (the link read again after a problem, once the Patient is pinned) answers the relink refusal
  only in memory, and it stands only once `RecordFailureAsync` has written it. So recording the store's subject refusal
  atomically would not close this alone: an interruption before the receipt write loses a relink detected on either
  path (the store's mismatch, or the planning and settlement checks). Closing it needs a
  standing refusal recorded atomically with the attempt that detected the relink, whichever detected it, or a
  receipt-carried pin of the Patient the first attempt planned for (a C-DOMAIN@3 candidate).
- **A transient relink the settlement does not see (F194).** A deletion that pinned the Patient can have its plan
  refused because the EHR is not modifiable, when one EHR_STATUS update relinked the EHR to another Patient and locked
  it after the deletion's link check. The settlement reads the link again after that problem; when the link has been
  reverted to the pinned Patient by then (the EHR still locked or not), it finds exactly that Patient's link and the
  attempt records the ordinary failure (`The Patient's EHR is not modifiable.`), which does not stand. The store never
  saw a write, so no subject refusal is recorded either. A later relink of the EHR to the other Patient, with a
  `$commit` storing for that Patient a version still older than the deletion, then makes the audit and the link agree on
  that Patient, and a later run plans the deletion afresh and deletes that Patient's composition (still in the source's
  order: the deletion is newer than what it deletes). Closing it means checking the pinned link against the EHR_STATUS
  the plan was made from (the planning snapshot), or the atomic standing refusal of F189 (C-DOMAIN@3, with F189).
- **Operator action: a backlog whose overflow and shrunk walk exceed `RunTimeout` (F190).** Each run plans the full
  window, from the checkpoint less `Overlap` (or `InitialStart`) to now less `Skew`, and only shrinks it once a walk overflows
  (**Shrinking** above), so every run first pays for discovering the overflow (up to `MaxPagesPerRun` pages or
  `MaxWindowBytes`) and then for the shrunk walks, all within one `RunTimeout`. When that takes longer than
  `RunTimeout`, every run fails with `The run took longer than its RunTimeout.` and the checkpoint never moves. The
  operator raises `RunTimeout`. Lowering `MaxPagesPerRun` finds the overflow after fewer pages, but only helps while
  the shortest window a run reads (the overlap plus the minimum span) still fits within it; otherwise every run fails
  as too dense instead. A per-tenant
  hint of the span a run last fitted, to start the next run's window from, is follow-up F190.
- **A mapping whose target cannot be written makes an entry look unmapped (F217).** When the only mapping that would
  carry a resource's data targets a node the engine cannot construct, the engine writes nothing for it and reports
  only `Configuration`/`unsupported-construct` (for the mapping) and `SourceData`/`unmapped-source` (for the content
  no mapping converted). Neither is a loss of source data (F215), so the sync job **skips** the entry as unmapped,
  with nothing recorded, and the checkpoint moves past it. Example: a mapping whose target is an `INTERVAL_EVENT` (the
  vendored blood pressure model's `position` and `confoundingFactors`, at `events[at1042]`): an `INTERVAL_EVENT` needs a
  width, a math function and period semantics that no FHIR source supplies, so it is never constructed. The operator
  verifies the mappings before syncing with the read-only `$toopenehr` over a representative resource (and, where the
  mapping reads the Patient, a collection Bundle holding it and its Patient, as the job hydrates), inspecting its
  `fidelity` and `outcome`. Not with `$commit`: that persists what it converts and records a receipt the job then
  replays. Refusing such a mapping belongs in bootstrap (load-time) validation, follow-up F217.
- **Every resource that names a readable Patient costs a Patient read, and its read failures count only where the
  resource maps something or reports a loss (F215b, F220, F220-r1, F220-r2).** The job reads the Patient for every
  resource whose engine-named subject is a Patient of the source, mapped or not (F215b: a mapping can read the
  hydration Bundle's Patient entry directly), so a window of resources the mappings do not cover costs one Patient read
  each, at most `MaxPagesPerRun × PageSize` per run, the same Patient read again for each of its resources. A read that
  gives no usable bytes of the Patient (404 or 410, too large, not that Patient) fails the entry with its text when the
  resource alone (the probe) maps something or reports a loss. When the probe maps nothing and reports no loss, it is
  ignored: the entry is **skipped** with nothing recorded, as before F215b, and a skipped entry does not hold the
  checkpoint (whether the run advances it is decided by the run's other entries, as for any skip). So such a read
  failure is not reported for those resources, including a resource whose only mapping reads the Bundle's Patient
  entry: with no Patient to read it has nothing to map. Not ignored (F220-r1): a hydration that names no subject yet has
  content, a loss or a fatal or error issue fails with the committer's refusal. A transport failure still stops the
  run. Reading each Patient once per run (a per-run Patient-read cache, keyed by the Patient's URL and version,
  discarded with the run) is follow-up F220b.
- **Known behaviour: a Patient the engine withholds or rejects at admission fails an otherwise unmapped resource
  (F220-r2, by design: fail-closed).** (A Patient rejected before any conversion, as not that Patient, for example a
  duplicate `meta.versionId`, is a read failure and skips, above.) A Patient that is read is always converted with the resource, and an admission refusal is never taken
  as "the Patient adds nothing": the engine may refuse the hydration Bundle for a limit (its 4 MiB compact-input cap)
  before it looks at the Patient's security label, or drop only a malformed Patient's entry (a `meta` with a duplicate
  member, say) and still map the resource's own entry. So a resource the mappings do not cover, whose Patient the engine
  withholds for a security label or does not admit alone, **fails** rather than being skipped: with the committer's
  refusal (`The FHIR resource version was refused: not admitted, no Patient of this source, or not conformant to the
  template.`) for a hydration not admitted, or `The FHIR Connect engine did not admit the FHIR source's Patient.` for a
  Patient not admitted alone. Its receipt is `Pending` and holds the checkpoint while it is retried, then `Failed`
    (poison) after `MaxAttempts`, which no longer holds it, and listed in the failed receipts (`ListFailedFhirReceiptsQuery`). The over-fail is
  accepted: it is visible and closes fail-safe, where a skip could hide content or a limit.
