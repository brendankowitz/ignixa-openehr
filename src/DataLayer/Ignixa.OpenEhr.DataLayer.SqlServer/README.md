# SQL Server data layer

Requires **SQL Server 2022 or later**, or Azure SQL Database, with database compatibility
level **160 or higher**. Schema deployment checks the level before applying any migrations;
hosts that apply the schema at startup stop if the check fails. SQL Server 2019 LocalDB
(maximum level 150) cannot run the integration suite.

For local development and integration tests, set `MSSQL_SA_PASSWORD` in your shell to a strong
throwaway password and start an isolated SQL Server 2022 container on a loopback port:

```powershell
docker run --detach --rm --name ignixa-openehr-sql2022 --publish 127.0.0.1:14633:1433 --env ACCEPT_EULA=Y --env MSSQL_SA_PASSWORD mcr.microsoft.com/mssql/server:2022-latest
```

Once SQL Server is ready, point `IGNIXA_OPENEHR_SQLSERVER_TEST_CONNECTION` at
`127.0.0.1,14633` with the container credentials and run
`dotnet test test\Ignixa.OpenEhr.DataLayer.SqlServer.Tests`. The fixture creates and drops
uniquely named test databases. Stop the container after the run with
`docker stop ignixa-openehr-sql2022`.

## Connection string

Use an encrypted connection: `Encrypt=True`, which is SqlClient's default, or `Encrypt=Strict`. Do not set `Encrypt=False`: patient data would cross the network in the clear. There is a second, smaller reason: when a query times out while a value has stopped arriving, closing an unencrypted connection can, rarely, wait for one more full command timeout and hold the query slot that long (F248 in the [follow-ups](../../../docs/roadmap/v0.1-follow-ups.md)).

The local test container above has a self-signed certificate, so its connection string also needs `TrustServerCertificate=True`. Use that only there: a deployed server needs a certificate that the client can validate, or the encryption does not prove which server answers.

## Commit preconditions

The store checks optional subject and source-association expectations under the tenant write lock, before applying any changes. For an existing EHR, the latest stored EHR_STATUS determines the subject; for a new EHR, the initial status does. A committed receipt takes precedence over an association conflict, so replaying a receipt remains idempotent. A FOLDER creation is refused under the same lock when the EHR already has a directory, including one that was logically deleted.

## Commits of several tenants at once

The writes of one tenant run one after another; those of different tenants run at the same time. A write must therefore read rows of its own tenant only. SQL Server prefers to scan a table while it is almost empty, foreign key checks included and also with `READ_COMMITTED_SNAPSHOT` on, and a scan waits for the uncommitted rows of other tenants. Two tenants that wait for each other deadlock: one commit is rolled back whole, and its client gets a 500.

The statements that SQL Server was seen to scan for carry hints that make them seek the tenant. `SqlServerCrossTenantWriteTests` runs each kind of write through the store, on a new database and on one that purges have emptied, and fails when the plan of a statement, a condition or a trigger does not seek the tenant. A new statement may need a hint too. SQL Server chooses a plan from the rows and statistics there are at that time, so the test does not prove it for every state of a database; nor does it run the schema migrations, or check the template authority's lease, which has no tenant.

The hints on ingestion name the indexes `IX_IngestionReceipt_Key` and `IX_IngestionAssociation_Key`. Do not drop, disable or rename them: SQL Server would refuse the statements, and every ingestion would fail.

## AQL execution

`SqlServerAqlExecutor` implements the Domain `IAqlExecutor` port. It queries only the given tenant's currently queryable EHRs. Ordinary composition containment reads latest live compositions; `VERSION` and `VERSIONED_OBJECT` support historical access, with `ALL_VERSIONS` selecting across revisions. Named containment binds node occurrences; anonymous containment and `OR` qualify the parent without adding rows. Variables declared inside an `OR` cannot be used outside it. Without a contained class, both cover every stored kind, directories included: `VERSION` returns and counts one row per version its selector matches, a directory's deletion among them, while `VERSIONED_OBJECT` returns and counts one row per object, so a directory is one row however many versions it has, even after a logical delete. `FOLDER` directly under `EHR` or `VERSION` returns the directory; predicates on it and `CONTAINS` below it are refused.

Current `EHR_STATUS` scalar paths work through `e/ehr_status`, `EHR CONTAINS EHR_STATUS`, or `FROM EHR_STATUS`. `VERSION CONTAINS EHR_STATUS` reads the selected version's own status, but still requires the EHR's current status to be queryable. Supported status paths are `uid/value`, `name/value`, `archetype_node_id`, `is_modifiable`, `is_queryable`, and `subject/external_ref/{namespace,type,id/value,id/scheme}`. The whole status and `other_details` are returned as objects; scalar paths inside `other_details` and class predicates on `EHR_STATUS` are not supported.

`SELECT` supports literals (including `NULL`), `DISTINCT`, `COUNT`, `COUNT(DISTINCT ...)`, `MIN`, `MAX`, `SUM` and `AVG`. Aggregate and nonaggregate paths cannot be mixed; implicit grouping is not supported. `WHERE` supports `AND`, `OR`, `NOT`, `EXISTS`, `LIKE` and literal-list `MATCHES`. A comparison of one path with another path is not supported; compare a path with a literal, a parameter or a supported function. Remote terminology expansion is not supported. `TOP BACKWARD` requires `ORDER BY`; `LIMIT` and `OFFSET` are applied to the AQL result window.

Supported scalar functions are `LENGTH`, `CONTAINS`, `POSITION`, `SUBSTRING`, `CONCAT`, `CONCAT_WS`, `ABS`, `MOD`, `CEIL`, `FLOOR`, `ROUND`, `CURRENT_DATE`, `CURRENT_TIME`, `CURRENT_DATE_TIME`, `CURRENT_TIMEZONE` and `NOW`. Arguments and results are checked against the supported scalar domains. AQL `CONCAT` propagates `NULL`, unlike SQL Server's native `CONCAT`.

Repeated steps shared by projected paths bind the same occurrence. Missing optional values are returned as `null`. In `WHERE`, conjuncts on the same unprojected repeated step must match the same occurrence, without adding result rows. Negating the whole conjunction is supported; combining a negated test with a sibling test on the same unprojected repeated step returns `NotSupported` because the scope of the negation is ambiguous.

A COMPOSITION, EHR_STATUS, FOLDER or contained LOCATABLE can be selected whole (see [Whole objects](#whole-objects)), as can structured data values such as `DV_QUANTITY`. The executor rejects whole `EHR`, `VERSION` and `VERSIONED_OBJECT` projections, a repeated attribute selected whole, unknown attributes, unpredicated multivalued traversal, and independent repeated projection branches. Text comparisons and ordering are ordinal; offset-bearing `DV_DATE_TIME` values order chronologically, preserving the original text in results. Partial date, time and duration ordering is unsupported. Every string literal, dates and times included, is compared by the stored value's type, as described below.

For chronological comparisons, `ORDER BY`, and `MIN`/`MAX`, use complete extended `DV_DATE_TIME` values: `yyyy-MM-ddTHH:mm:ss`, optionally followed by a dot and up to seven fractional-second digits, then `Z` or `±hh:mm`. Zeros after the seventh digit do not change the instant and are ignored, as in a literal; a nonzero digit there returns `NotSupported` instead of rounding or skipping the value. Raw string projections still return the stored text unchanged.

An extended value whose seconds field is exactly `60` (for example `2026-12-31T23:59:60.25-05:00`) is evaluated as the next second, keeping its fraction and offset. Results still return the stored text, which also breaks ties with the same instant written as `:00`. If the next second falls beyond SQL's `datetimeoffset` range in UTC or local time, the query returns `NotSupported` rather than overflowing.

A complete offset-bearing value that cannot be converted exactly by the SQL executor returns `NotSupported` for every chronological use, including comparisons. This covers impossible dates or times (such as `2026-02-30T10:00:00.5Z`), leap seconds whose `:59` form cannot be converted, and valid openEHR spellings the executor does not support, such as compact date-times (`20260101T100000Z`), comma fractions (`2026-01-01T10:00:00,5Z`), and compact leap seconds (`20260101T100060Z`). Genuinely offsetless values and hour-only or hour-minute ISO forms without seconds, extended or compact, match no instant comparison and make `ORDER BY` and `MIN`/`MAX` return `NotSupported`.

Short numeric offsets (`±hh` and `±hhmm`) count as offsets, not as missing offsets. Complete values with those spellings, such as `2026-01-01T10:00:00+02` and `20260101T100000+0200`, return `NotSupported` for chronological operations; incomplete hour and hour-minute forms still match no instant comparison.

A string operand (a literal, a string parameter or a `MATCHES` item) compares with each row by the type stored there. A literal and a parameter with the same text give the same rows:

| Stored value | Operand names a value of that type | Any other operand |
| --- | --- | --- |
| `DV_DATE_TIME` | by instant, if the operand is an exact one | no match |
| `DV_DATE` | by day; see below for partial dates | no match |
| `DV_TIME` | by time of day; see below for partial times and offsets | no match |
| `DV_DURATION` | by its seconds | no match |
| Text, such as `DV_TEXT` | by characters | by characters |

`NOW()` and `CURRENT_DATE_TIME()` compared with a path are instants, not text: they compare with a `DV_DATE_TIME` and match no other value. `CURRENT_DATE()` and `CURRENT_TIME()` are compared as the strings they return, the server's local date and its local time in whole seconds, by the table above: with text they compare by characters. `CURRENT_TIME()` has no offset, so of the `DV_TIME` values it matches only those without one.

A string can name values of two types: `2026` is a year and the time 20:26, and `2026-01` is a month and the time 20:26 at offset `-01`. On a path that holds both, it matches rows of both types.

"No match" makes every operator false, `!=` included, so a `NOT` around the comparison is true. On a path that can only hold one of the four types, such as `c/context/start_time/value` or `INTERVAL_EVENT.width/value`, an operand that names no value of that type returns `NotSupported` instead.

- **Instants.** An exact instant is a date, a time with seconds and an offset, in any openEHR ISO 8601 spelling: extended or compact, a dot or comma fraction, and `Z`, `±hh`, `±hhmm` or `±hh:mm`. Fractional digits and leap seconds follow the rules for stored values above; the limit of seven digits holds for the times below too, so `10:00:00.12345678` names no value. A string that looks like a date-time but is not valid, such as an impossible date (`2026-02-30T10:00:00Z`), `T24:00:00Z` or an offset beyond `±14:00`, names no value.
- **Dates.** `2026-01-01` equals `20260101`, and `2026-01` equals `202601`. A partial date names its whole month or year. Two dates of different precision compare only when one lies outside the other: `2025` is before `2026-01-01`, but `2026-01` neither equals nor precedes `2026-01-01`, so they do not match.
- **Times.** Two times without an offset compare as written. Two with an offset compare as instants of the same day, without wrapping: `12:00:00+02:00` equals `10:00:00Z`, and `01:00:00+02:00` is before `10:00:00Z` and does not equal `23:00:00Z`. openEHR does not define this case; it is our reading. A time with an offset does not match one without. A time without seconds names its whole minute or hour, and compares as a partial date does. Two of the same precision that overlap without being equal, such as `10Z` and `10+00:30`, do not match.
- **Durations.** They compare by the seconds of the openEHR `to_seconds`, in exact decimal arithmetic. The RM ([vendored BMM](../../../vendor/openehr-bmm/)) says: "Where non-definite elements such as year and month … are included, the corresponding 'average' durations from `Time_definitions` are used to compute the result": 365.24 days a year and 30.42 days a month. So `PT60M` equals `PT1H` and `P9D` is before `P10D`, but **`P12M` (365.04 days) is shorter than `P1Y`** and `P1M` is between `P30D` and `P31D`.

An operand may use any of these spellings. A stored value is read more strictly, and one that cannot be read exactly refuses the query with `NotSupported` rather than being skipped: a `DV_DATE_TIME` or `DV_TIME` with a decimal comma, in compact form (such as the time `100000`) or with an offset without a colon (`+02`, `+0200`), a nonzero digit past the seventh fractional one, a `DV_TIME` or `DV_DURATION` longer than 1,000 characters, and any text that is no value of its type. A stored compact `DV_DATE` is read. A stored value is only read when the operand names a value of its type. `ORDER BY`, `MIN` and `MAX` over `DV_DATE`, `DV_TIME` and `DV_DURATION` are still refused.

**Cost.** Dates, times and durations are parsed in the query, row by row. In local runs of a whole `COUNT` query over 3,000 and 10,000 values of one type, visibility check included, a row took 0.08 to 0.09 ms as text, 0.09 to 0.15 ms for a `DV_DATE`, 0.12 to 0.14 ms for a `DV_TIME` and 0.21 to 0.23 ms for a `DV_DURATION`, so a condition over 100,000 durations takes 20 seconds or more. Only rows of the type the operand names are parsed, after the EHR, archetype and path have selected them; rows of other types cost about as much as a text comparison. Another value condition in the same `WHERE` does not reduce the rows parsed, so narrow such a query by EHR or archetype.

Numeric comparisons use exact decimals with magnitude below `10^20` and no nonzero digits after the 18th fractional place; stored exponential notation is unsupported. Returned numeric scalars, including extrema, must also fit the materializer's 28-significant-digit limit. An unsupported scalar encountered during evaluation can fail the query as a whole with `NotSupported`. Only a value the query may see can do that: one in a superseded or deleted version, or in an EHR that is not queryable, never does, unless the query reads all versions or picks versions by other metadata than their uid. A visible one can, even in a row that another condition, or the `CONTAINS` of the query, excludes (F256).

The visibility check runs before the value is read, so rows that fail the test are checked too. Medians on SQL Server 2022 with generated blood pressure data, answered from the JSON: over 100,000 compositions a row query with `LIMIT 5` went from 3.2 to 4.1 s and `SUM` without a condition from 5.2 to 6.1 s; over 10,000 both changed by 6 % or less. `COUNT` queries take up to 11 % longer at 10,000 and less time than before at 100,000. For one EHR, `MAX` and `ORDER BY` take about 0.5 ms longer, and `COUNT` and row queries are faster.

`DISTINCT` and `COUNT(DISTINCT ...)` identify a number by its value, not its stored spelling: `1`, `1.0` and `1e0` are one value. The comparison is exact at any precision and in exponential notation, so it does not refuse the numbers that comparisons do; a returned number still has to fit the materializer's limit.

### Whole objects

A COMPOSITION, EHR_STATUS or FOLDER is returned from its own version's `ObjectVersion.DataJson`, and a LOCATABLE inside a composition from its `Node.JsonFragment`, which is the exact text of that subtree in the version. Selecting an object does not change which rows match: tenant, current queryability, latest or `ALL_VERSIONS` selection, and tombstones apply as they do to scalars.

An abstract class such as `ENTRY`, `CARE_ENTRY` or `CONTENT_ITEM` matches every stored class that conforms to it, and each object keeps its concrete `_type`. `DISTINCT`, `ORDER BY`, comparisons and value aggregates over a whole object, or over a value that may be one, return `NotSupported`; order or filter by a scalar path instead.

A structured value such as `c/context`, a `DV_QUANTITY` or `e/time_created` is returned as parsed JSON rather than an `AqlJsonObject`. Where `DISTINCT` and `COUNT(DISTINCT ...)` are supported on structured values, duplicates are identified by identical stored JSON text; two spellings of the same instant can remain distinct. Neither form of `DISTINCT` is supported on whole data values in FOLDER or EHR_STATUS documents.

`ORDER BY` on a statically typed whole `DV_DATE_TIME` uses the instant in COMPOSITION and FOLDER, with the same restrictions as `/value`. Composition paths, VERSION's `v/commit_audit/time_committed`, and EHR's `e/time_created` support this order with or without `DISTINCT`. VERSIONED_OBJECT's creation time is available only as the scalar `time_created/value`; whole `time_created` is not lowered. EHR_STATUS does not support ordering by `s/feeder_audit/originating_system_audit/time`; its `/value` path is not lowered either.

Other structured sort operands are refused. For a mixed or open composition path, including with `DISTINCT`, the sort refuses at runtime if any matched row holds an object or array there, even if paging would omit that row. Mixed document paths in FOLDER and EHR_STATUS are refused at compile time for ordering instead. A query that compiles with `fetch=0` returns an empty page without executing SQL, so the runtime refusal cannot occur. If `TOP n BACKWARD` also matches a DV_DATE, DV_TIME or DV_DURATION on an ordered path, it can return that non-public temporal refusal instead of the public `OrderBy` refusal.

Comparisons, `LIKE`, `MATCHES`, scalar functions and `MIN`, `MAX`, `SUM` and `AVG` refuse paths known to hold structured values. Both `c/context = 'x'` (a structured EVENT_CONTEXT) and `c/context/other_context = 'x'` (a LOCATABLE) are refused. For a mixed or open composition path, a structured value does not match a primitive comparison, `LIKE` or `MATCHES`, so a `NOT` around that predicate can match it. Use supported scalar paths for these operations, such as `c/context/start_time/value` or a composition quantity's `/magnitude`.

The text returned is the text stored, not necessarily the text a client sent. The writer normalizes a composition before storing it: a `DV_QUANTITY` magnitude sent as `1.0` or `1e2` is stored as `1` or `100`, and an escaped `é` or `/` as the character itself, while characters outside the Basic Multilingual Plane are stored as `\uXXXX` pairs. Rows written before schema 5 whose nodes that migration rebuilds keep whatever number, escape and whitespace spelling they already had. Returning a number is not the same as comparing it: an object holding `1e2` is returned intact, but a comparison that evaluates that number still returns `NotSupported`.

#### Plans over 10,000 compositions

`SqlServerAqlObjectPlanTests` records actual plans for whole compositions beside a scalar control with the same fetch of 1,001 rows. It is opt-in like the benchmark below, and is run by name. These figures describe access paths and work, not latency. They come from one execution of each query on SQL Server 2022 CU28 (16.0.4335.5, Linux, compatibility 160, RCSI on): 1,000 EHRs, ten synthetic compositions of 11 nodes each, statistics updated.

| Query | Rows | Estimated cost | Logical reads | LOB reads | Result text (UTF-8) | Grant / used | Sort spill |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| One EHR, `SELECT c` | 10 | 0.0356 | 495 | 0 | 23,698 B | 1,024 / 88 KB | none |
| One EHR, `SELECT c ORDER BY c/name/value` | 10 | 0.0358 | 495 | 0 | 23,698 B | 1,024 / 88 KB | none |
| One EHR, `SELECT c/name/value` | 10 | 0.0291 | 97 | 0 | 210 B | 1,024 / 0 KB | none |
| Population, `SELECT c` | 1,001 | 3.271 | 113,691 | 0 | 2,372,199 B | 1,024 / 1,024 KB | level 2, 21,553 pages |
| Population, `SELECT c ORDER BY c/name/value` | 1,001 | 3.272 | 113,691 | 0 | 2,372,199 B | 1,296 / 1,264 KB | level 2, 19,524 pages |
| Population, `SELECT c/name/value` | 1,001 | 3.258 | 101,679 | 0 | 21,021 B | 1,024 / 1,024 KB | level 2, 21,553 pages |

- Every `Node` access is a seek keyed on tenant and EHR, for objects and scalars alike.
- For one EHR, the object plans seek `IX_Node_Parent` and then look up each of the 110 nodes in `PK_Node` (440 of the 495 reads); the control reads the EHR's nodes in one `PK_Node` seek.
- A population query reads all 110,000 nodes and sorts all 10,000 compositions before it returns 1,001. The sort is estimated at 5 to 37 rows, so its grant is too small and it spills. The unordered scalar control spills by the same amount, so whole objects are not the cause.
- **LOB reads are 0 because these documents are about 2.4 KB and fit in the row.** Text above SQL Server's 8,000-byte in-row limit is stored off the row and adds LOB reads that this fixture does not show.

### Numeric population counts (schemas 5 and 9)

The fact plan requires **both `READ_COMMITTED_SNAPSHOT` ON and a session known to be at `READ COMMITTED`**. The executor does not change either setting or take a tenant reader lock. With default locking `READ COMMITTED`, another isolation level or no affirmative capability result, it runs the original typed JSON query. A metadata-only check routes the command; the fact statement checks again rather than trusting a previous connection or setting. Changing RCSI requires other connections to leave the database. A forced disconnect cannot carry an in-flight statement across the change, and a reconnected command must pass its own check.

Azure SQL Database enables RCSI by default. On SQL Server, stop the service and close other connections to the target database, then run `ALTER DATABASE [YourDatabase] SET READ_COMMITTED_SNAPSHOT ON;` from a connection to `master`. If startup confirms that RCSI is off, the host logs `population AQL index disabled: RCSI off` once. The service does not change the setting.

Only this shape qualifies (variable names, literal archetype and node IDs, comparison and threshold may vary):

```sql
SELECT COUNT(*) FROM EHR e CONTAINS COMPOSITION c
CONTAINS OBSERVATION o[openEHR-EHR-OBSERVATION.blood_pressure.v2]
WHERE o/data[at0001]/events[at0006]/data[at0003]/items[at0004]/value/magnitude >= 140
```

The EHR is unscoped; COMPOSITION and OBSERVATION must be named. The only projection is `COUNT(*)` (alias allowed), without `DISTINCT` or `TOP`. The single, non-negated comparison uses `=`, `!=`, `<`, `<=`, `>` or `>=` and an exact numeric literal or parameter. All four node predicates and the observation archetype are literal IDs. No additional predicates, classes, historical selectors, functions or other tails qualify. Ordinary admission, paging and result limits still apply.

The compiled SQL is one batch. Its first statement checks that the session reads committed row versions, and its second looks up the path's id. The third makes every check of the stored data and the count from one snapshot, including that the id is still the only one listed for the path. If a check failed, a fourth, the typed JSON evaluator, answers from its own snapshot. The answer is always wholly one statement's, so a commit between them cannot produce a count that was never true; a fallback only answers as of a slightly later moment. The command timeout covers the whole batch.

The counting statement is compiled for each execution, because a plan made for a small tenant is slow for a large one, and it names the index `IX_ObjectVersion_LatestLive` (schema 5). Do not drop, disable or rename that index: SQL Server would refuse the statement and every population count of this shape would fail, without falling back to the JSON query.

ADR 2613 asks for a p95 under 2 s on 8 cores and names no SQL Server edition. Over 1,000,000 compositions, on a 4-vCPU Developer edition server at default settings, the p95 was 1,008.8 and 1,122.4 ms in two runs ([details](#schema-9-trial-2026-12-30-all-three-targets-met-at-default-settings)). The limits of that result:

- **Warm server.** After SQL Server starts, the first two counts can take 9 to 14 s.
- **Standard edition is not tested.** With the features it lacks switched off, the p95 was 1,920.1 and 2,006.8 ms: around the target, and it may miss it (F252).
- **Concurrency.** A broad count uses every core and reserves about 0.5 GB. Four at once had a p95 of 5.2 s, so limit how many run at once.
- **This shape only.** Answered from JSON, this same count took about 100 s here, past the default 30 s command timeout. Every other population query uses JSON too; the only other one timed, a count of all compositions, took 99,668 ms, measured at schema 8.

The count takes each matching `(tenant, EHR, object, trunk version, observation ordinal)` once, including observations below SECTIONs, only on latest live versions with a queryable latest EHR_STATUS. Any latest live COMPOSITION in the tenant whose `NumericFactsTrusted` is 0, a path listed twice, or any unsupported marker for the requested tenant/path, even alongside a match or in history, routes the whole count through the JSON evaluator. That evaluator, not the marker, decides refusal, and it can refuse a visible number that is not exact as `decimal(38, 18)` (F256).

`ObjectVersion.NumericFactsTrusted` (schema 9) says whether a version stops a count from facts, so the query does not read the tenant's Nodes:

| Value | Meaning |
| --- | --- |
| 0 | Stops it: a COMPOSITION whose facts are not known to be stored with the shape a count assumes. The default, so also what a version 8 server writes. |
| 1 | Does not: the writer stored the facts (`NumericFactsComplete`) and proved the shape, or no count reads the version (another kind, or a deletion). |
| NULL | Does not: the version is older than migration `0009`, which checked it. Nothing else may write NULL. |

A root that does not match COMPOSITION, a nested COMPOSITION or a space-padded OBSERVATION (SQL equality ignores trailing spaces, the extractor does not) breaks that shape. Superseded and deleted versions are never counted, so they do not select JSON either.

`Ehr.IsQueryable` (schema 9) holds what `JSON_VALUE(DataJson, '$.is_queryable') = 'true'` gives for the EHR's latest EHR_STATUS. The trigger `dbo.TR_ObjectVersion_IsQueryable` keeps it in the transaction that stores the status version. This query reads it in place of the document. Every other query reads the document, and also reads this column before it evaluates anything that can refuse a value, so a wrong 0 hides the EHR's rows from such a query. Two writes bypass the trigger, and whoever makes one must set `IsQueryable` too: a bulk copy without the fire-triggers option, and a direct `UPDATE` of a stored EHR_STATUS. The store does neither.

### Aggregation and limits

`SUM` and `AVG` are exact in that domain and ignore missing values; over no values they return `null` and `COUNT` returns 0. SQL Server sums the integer parts and the fractions separately, so totals never overflow and SQL `AVG` is never used. The materializer returns `AVG` only when the exact mean has at most 18 decimal places, never rounding it, and either result only when it fits 28 significant digits. A path that also yields a string, date-time, Boolean, object or array, or an unsupported number, returns `NotSupported` for the whole query.

`SqlServerAqlOptions` controls the result row cap (1,000 by default), result byte cap (8 MiB by default), and command timeout (30 seconds by default). REST paging slices the AQL `LIMIT`/`OFFSET` window. Exceeding a cap returns `NotSupported` with `IsResultLimit` rather than silently truncating the result. Every other refusal carries a `ReasonCode` from the closed set `AqlUnsupportedReason`, which the caller sees as a fixed sentence; `AqlNotSupportedException` requires one, so a new refusal cannot omit it. The caller also sees the feature when the executor does not support it at all, for compile-time refusals of whole-object or structured operations, and for the runtime structured-sort refusal on mixed or open composition paths. Other refusals, such as `LENGTH(c/content)` on a repeated attribute, do not expose the feature. A statement that runs past the command timeout returns `TimedOut`, without the SQL error's text. Cancellation, a timeout while connecting and other SQL failures propagate to the caller.

A whole object (`SELECT c`, `SELECT o`) is returned as an `AqlJsonObject`: the stored canonical text as UTF-8, checked to be one JSON object of at most 256 levels and never parsed into a document. Text that is not one, or a type code that does not fit it, is corrupt stored data: it throws `InvalidDataException`, whose message holds none of the text, and no rows are returned. Its memory:

- **Retained:** its UTF-8 size plus 64 bytes, charged for every occurrence before the copy is allocated, so at most the byte cap for the whole result. 100 objects of 30 KB take 3 MiB, and one of 4 MiB takes 4 MiB.
- **Transient:** one cell at a time is staged in a pooled buffer that doubles as it grows, beside an 8 KB read chunk. At the default cap, growing it was measured at 12 MiB for an 8 MiB object. Copying it out then holds the 8 MiB buffer and the 8 MiB of results, so one query peaks at about 16 MiB. The array pool may keep the buffer afterwards.
- **Response:** the serialized body is buffered as well, after the executor has returned and released its [admission](#work-admission). `MaxConcurrentQueries` therefore bounds the memory of running queries, not that of rows and bodies waiting to be sent; see F109 in the [Api README](../../Application/Ignixa.OpenEhr.Api/README.md).

The project's own client reads a RESULT_SET with the default JSON depth of 64, three of which are the result set's, so it cannot read an object nested deeper than 61 levels. It also refuses an escaped unpaired surrogate such as `"\ud800"`. Either fails the whole call after the server has answered 200; no rows are returned.

Separate from output bounds, the SQL compiler checks static shape budgets on every AST before lowering or resolving a connection:

| Positive option | Default | Charged work |
| --- | ---: | --- |
| `MaxContainmentNodes` | 48 | FROM root, classes and Boolean groups |
| `MaxJoinUnits` | 128 | Two per non-EHR class (node and possible version join), plus every path step, including WHERE, without credit for join sharing |
| `MaxProjectedPaths` | 32 | SELECT columns (including aggregates) plus ORDER BY paths, plus each path argument of a selected function call |
| `MaxPredicateTerms` | 64 | WHERE Boolean operators and tests (one per `MATCHES` value), FROM and path constraints, plus one per function call and one per argument (1 + arguments) |

`MATCHES` also charges path work per value, and a path argument of a function charges its steps as join work. Containment, WHERE and nested path syntax each have a fixed 24-level ceiling to bound recursive lowering and formatting; function calls nest at most 8 deep. These are conservative work estimates, not SQL plan estimates; budget refusals return `NotSupported` without including query values. For deployments where untrusted users share SQL Server, use Resource Governor or workload isolation: static shape limits do not bound database cost on live data.

Function arguments are let-bound, so the emitted SQL grows linearly with nesting, but SQL Server may inline a let-bound argument everywhere the function body reads it. A nested call is then evaluated as often as the product of those reads along its path (for example six for `POSITION`'s search string and fifteen for `SUBSTRING`'s start). Each nested call charges its 1 + arguments terms once per extra copy against a fixed, non-configurable budget of 2,048 repeated function terms. An eight-level chain of `CONCAT` calls of up to seven arguments fits (1,976 of 2,048) and eight arguments does not; a chain ending in a much wider call can be refused even within the default term budget. Alternating `POSITION` and `SUBSTRING` stops at three levels, and a chain of `MOD`, `CEIL`, `FLOOR` or `SUBSTRING` text stops at six calls. The outermost call counts as one copy; a `DISTINCT` query may read its result five to eight times (a plain selection two or three), a constant factor the term budget and workload isolation must absorb. A `CONCAT_WS` separator is repeated between every pair of values, so it must be a literal, parameter or path, never a function call. If SQL Server still reports a statement as too complex (error 8632), the executor returns a fixed `NotSupported` reason without the server's message.

The [EHRbase oracle corpus](../../../vendor/ehrbase-oracle/) pins six result differences. Two are whole objects: EHRbase omits `_type` where the attribute's declared class is already concrete (seven members in `comp-whole`, four in `contains-observation-object`), while this server returns the stored text, which has it. The test allows exactly those omissions and compares everything else. EHRbase returns all rows for the literal-only `select-literals-limit` case despite the [AQL 1.1 LIMIT clause](https://specifications.openehr.org/releases/QUERY/Release-1.1.0/AQL.html#_limit), and does not match offset-equivalent instants in `where-temporal-utc-equivalent` despite [AQL 1.1's rules for date/time literals](https://specifications.openehr.org/releases/QUERY/Release-1.1.0/AQL.html#_literals). The two duration cases differ because EHRbase renders `PT60M` as `PT1H` and the scalar comparison sees that string; [RM 1.1.0 DV_DURATION](https://specifications.openehr.org/releases/RM/Release-1.1.0/data_types.html#_dv_duration_class) distinguishes ISO 8601 representation from magnitude. None of these cases counts as a direct match.

### Work admission

`SqlServerAqlOptions` defines the following positive settings for concurrent AQL work:

| Option | Default | Scope |
| --- | ---: | --- |
| `MaxConcurrentQueries` | 16 | Active AQL calls across all tenants of one executor |
| `MaxConcurrentQueriesPerTenant` | 4 | Active AQL calls for one tenant of that executor |
| `AdmissionWaitTimeout` | 250 ms | Finite maximum wait for both limits to have capacity (`TimeSpan`) |

The executor acquires capacity before compiling a query and holds it through SQL execution and cleanup. An admission timeout returns `Busy` without compiling or resolving a connection; caller cancellation propagates. Callers sharing one executor instance share its limits. Separate instances have separate limits, even in the same process, and limits are not coordinated across processes. There is no FIFO guarantee for waiting calls.

### Latency benchmark (ADR 2613 Decision 2)

`SqlServerAqlBenchmarkTests` measures the ADR targets through `SqlServerAqlExecutor` over one million compositions. It is opt-in and in the `Benchmark` category, so neither the standard run nor the `Integration` run loads the dataset. Run it alone, because it needs the server to itself:

```powershell
$env:IGNIXA_OPENEHR_SQLSERVER_TEST_CONNECTION = '<connection string of a scratch SQL Server 2022>'
$env:IGNIXA_OPENEHR_SQLSERVER_BENCHMARK = '1'                  # opt in; without it the test is skipped
$env:IGNIXA_OPENEHR_BENCHMARK_OUTPUT = "$PWD\benchmark.txt"    # optional: also write the full report to this file
dotnet test test\Ignixa.OpenEhr.DataLayer.SqlServer.Tests --filter "FullyQualifiedName~SqlServerAqlBenchmarkTests" --logger "console;verbosity=detailed"
```

Allow hours and sufficient space for data, the atomic migration log and tempdb. Use a fresh output path per run. The scratch login needs database creation, plan and server performance DMV permissions. `IGNIXA_OPENEHR_BENCHMARK_LABEL` labels the report. The output file records progress during the run; xUnit prints the report at the end.

**Optional restart checkpoint (isolated SQL Server 2022 Linux container).** Use a dedicated empty host directory, not a database data directory. Set `IGNIXA_OPENEHR_BENCHMARK_SEED` to its absolute host path and bind-mount that directory at `/var/opt/ignixa-seed` when creating the container (`docker run --mount "type=bind,source=$env:IGNIXA_OPENEHR_BENCHMARK_SEED,target=/var/opt/ignixa-seed" ...`). The SQL service must be able to write to the mount. Leave `IGNIXA_OPENEHR_BENCHMARK_SEED_SHA256` unset for the first run. Use the same benchmark command above.

Before backup and again after restore, the harness requires a v4 ledger, neither numeric table nor the coverage column, SIMPLE recovery, compatibility 160 and RCSI ON. It verifies fixture counts, the independent Node reference and AQL visibility. It writes `v4.bak` with `COPY_ONLY`, compression and checksums, runs `RESTORE VERIFYONLY WITH CHECKSUM`, and records the host file's byte count and SHA-256 alongside the seed parameters in the report. Retain that report separately.

For a retry, use a **new** output file, mount the same directory read-only, and set `IGNIXA_OPENEHR_BENCHMARK_SEED_SHA256` to the **original verified digest**. Only use a trusted backup created by this harness. A mismatch fails before restore; no retry falls back to reseeding. Restore uses a fresh database name and new data/log paths, without `REPLACE`. The separately filtered `Category=BenchmarkSeed` smoke test exercises backup, wrong-hash rejection and restore with 30 compositions; give it its own empty mount, never the 1M seed directory.

**Persistent database at the current schema.** Set `IGNIXA_OPENEHR_BENCHMARK_DATABASE` to the name of a database to create once and never drop. The harness deploys the current schema and loads the same fixture, facts included, in batches; each batch and its progress row commit together, so an interrupted load resumes at the next batch. A finished load is reused and checked again. The commit series adds EHRs and compositions, so back the database up after loading and restore it before each run. This route does not exercise the schema 4 to 5 upgrade. `AqlBenchmarkFixtureTests` checks that an interrupted and resumed load holds the same rows as the upgraded one.

**Comparing statement candidates.** `SqlServerAqlCandidateBenchmarkTests` (category `BenchmarkCandidates`, same opt-in) runs hand-written alternatives to the population statement, one `*.sql` file each, from the directory in `IGNIXA_OPENEHR_BENCHMARK_CANDIDATES`. `{comparison}` and `{json}` stand for the compiled comparison and JSON fallback; an optional `.setup` file beside a statement holds its schema or data change. One test compares each candidate's answers with the current statement, one times each candidate, and one times commits after every setup. A setup stays in the named database, so restore it afterwards. The timing test refuses a candidate that has a setup unless it is the only one, and both timing tests refuse a database that a setup or a commit has changed. The statement proposed for schema 8 and its broken variants were removed once #165 implemented it; their files are in the history of [PR #164](https://github.com/brendankowitz/ignixa-openehr/pull/164), under `BenchmarkCandidates`. The comparison reports whether each answer came from the facts or from JSON, and a timed series reports whether its plan ran OPENJSON.

A file that starts with `CURRENT` times the compiled batch itself, with the rest of the file added to the options of its counting statement. The Standard-like series below used:

```text
CURRENT , USE HINT('DISALLOW_BATCH_MODE', 'DISABLE_ROW_MODE_MEMORY_GRANT_FEEDBACK', 'DISABLE_CE_FEEDBACK', 'DISABLE_DOP_FEEDBACK')
```

**Upgrade cost and EHR writes.** `SqlServerEhrWriteBenchmarkTests` (category `BenchmarkEhrWrites`, same opt-in) uses the database that `IGNIXA_OPENEHR_BENCHMARK_DATABASE` names, which must exist. One test times the upgrade to the latest schema; it refuses a database that is already there or does not hold the untouched 1M fixture. The other times EHR creates and EHR_STATUS updates, 5 + 100 each, and needs that fixture at the latest schema. Both change the database, so restore it and select one test by name for each run. These three classes never run beside another test.

| Series, in order | Warm-ups | Samples | p95 gate |
| --- | ---: | ---: | ---: |
| EHR-scoped, distinct EHRs | 100 | 300 | < 200 ms |
| Numeric population, RCSI ON | 20 | 100 | < 2,000 ms |
| Same-build JSON-only population control | 5 | 20 | — |
| Production commit | 5 | 100 | < 200 ms |
| Fact writes disabled | 5 | 100 | — |

**Fixture and migration.** The harness enables and verifies `READ_COMMITTED_SNAPSHOT` on its disposable database. It bulk-loads schema 4 from a production-written template (100,000 queryable EHRs, ten live compositions each, 11 million Nodes), then times one real, atomic `SchemaDeployer` upgrade to 5. No facts are bulk-copied. The check resolves the template's paths in the destination dictionary and compares anchor, leaf, version, path and magnitude against Node data: 1M covered compositions, 4M facts, zero unsupported markers. The AQL visibility count must also be 1M. See [Upgrading to schema version 5](#upgrading-to-schema-version-5) for quiescence and physical deletion requirements.

**Migration log.** In addition to allocated bytes before and after, a separate connection samples allocated bytes, DMV total and used bytes, and the largest active user write transaction's ID, bytes used and bytes reserved. The probe runs before deployment and then at five-second intervals plus query time. The report records probe failures without stopping deployment. Peaks are sampled lower bounds; the combined transaction peak uses paired readings, not the sum of separate maxima. A short deployment can finish without a transaction sample (`unobserved`).

**Reads.** A sample times one `ExecuteAsync` call, including compilation and materialization, not AQL parsing or verification. Scoped results must match all 20 ordered time/systolic pairs. On the same unchanged data, both population queries count blood-pressure observation anchors with any systolic magnitude ≥ 140: 901,098 of 2M events qualify, yielding 714,285 anchors. C# formulas, relational Node counts and indexed occurrences must agree. This is not evidence for coded-text, string or date/time indexing. Every warm-up and sample is checked. There is no slow-sample cutoff. AQL command timeout is five minutes (production default: 30 seconds); a timeout is not a latency. Incomplete series keep raw values but have no median or nearest-rank p95 and fail the trial.

**Plan evidence.** The database enables `LAST_QUERY_PLAN_STATS`. Immediately after each indexed execution, outside the timer, the harness checks how often the batch has run and the last runtime counters of its counting statement. Missing evidence or any run of the JSON statement invalidates the trial. A separate `SET STATISTICS XML ON` execution per query captures the actual plan, including reads, spills and the read of the matching facts (summed CPU and maximum thread elapsed time, not an additive share of wall time). With file output, look beside the report for `.scoped.sqlplan`, `.indexed.sqlplan` and `.json.sqlplan`. Lightweight per-call plans can lack operator timing and read counters; the separate actual plan supplies those.

**Writes.** Only `SqlServerOpenEhrStore.CommitAsync` is timed, with a prebuilt two-event composition and a separate pre-created EHR per call. Both arms use the test command recorder. In the control only, it replaces the exact numeric write batch in the scratch database with `RETURN;`, retaining extraction, payload and round trip. The delta isolates SQL maintenance, not all extraction cost. Outside timing the harness verifies commit success, 11 Nodes, four exact facts and complete coverage (control: zero facts and incomplete), and measures physical log bytes written via `sys.dm_io_virtual_file_stats`. These database-wide deltas include block rounding and possible background writes, not exact transaction record sizes. No reads are benchmarked after these commits.

#### Schema 9 trial, 2026-12-30: all three targets met at default settings

This measures the implementation from PR #165, not the hand-written statement [proposed below](#schema-8-trial-2026-12-30-scoped-and-commit-pass-population-fails). The runs used its commit `9d785046`, whose product code is the same as on main at `f7075642`. Same machine, SQL Server and 1,000,000 live compositions as the schema 8 trial. For each run, a schema 8 backup was restored and upgraded by the real `Migrations/0009_PopulationCount.sql` through the deployer. That branch was merged with this benchmark harness in a local worktree only.

**Gate: two separate harness runs, SQL Server's default settings, every sample kept (ms).**

| Series | Run | Warm-up + samples | Min | Median | p95 | Max | Target | Result |
|---|---|---|---|---|---|---|---|---|
| Population | 1 | 20 + 100 | 783.4 | 850.9 | **1,008.8** | 1,130.5 | < 2,000 | Pass |
| Population | 2 | 20 + 100 | 782.7 | 937.6 | **1,122.4** | 1,184.4 | < 2,000 | Pass |
| EHR-scoped | 1 | 100 + 300 | 10.2 | 14.1 | **17.8** | 49.1 | < 200 | Pass |
| EHR-scoped | 2 | 100 + 300 | 10.4 | 15.0 | **19.9** | 55.6 | < 200 | Pass |
| Commit | 1 | 5 + 100 | 19.5 | 24.9 | **30.2** | 41.8 | < 200 | Pass |
| Commit | 2 | 5 + 100 | 19.3 | 24.8 | **28.7** | 41.8 | < 200 | Pass |
| Commit without fact writes (control) | 1 | 5 + 100 | 15.0 | 20.3 | 23.6 | 24.5 | | |
| Commit without fact writes (control) | 2 | 5 + 100 | 13.9 | 18.5 | 21.2 | 28.6 | | |
| Population by the JSON path (control) | 1 | 5 + 20 | 78,669.3 | 90,019.3 | 113,622.8 | 114,832.1 | | |
| Population by the JSON path (control) | 2 | 5 + 20 | 87,753.8 | 96,630.7 | 115,915.7 | 117,556.2 | | |

The count did not spill and reserved about 480 MB. Only the numeric `COUNT` shape is covered. Every other population query still takes the JSON path; the only other one timed is the count of all compositions (99,668 ms, measured at schema 8).

**The first counts after a start are slow.** The first two warm-ups took 13,936.0 and 8,877.8 ms in run 1, and 13,604.7 and 10,562.8 ms in run 2. Warm-ups are not part of a p95, so the gate describes a warm server. Two later restarts of SQL Server, with a copy of the statement, separated the parts:

| Restart | First count | Second | Third |
|---|---|---|---|
| 1 | 11,728 ms | 12,387 ms | 1,528 ms |
| 2 | 3,837 ms | 1,110 ms | 1,041 ms |

Neither disk nor compilation explains it. Compiling took about 40 ms, waits for data pages 364 ms on restart 1, and its slow second count read nothing from the data files. Emptying only the data cache gave 2,049 ms. On restart 2, the only one with full counters, the first count's extra time was mostly memory allocation: 6.4 s of system CPU time over four threads and 337,000 page faults, against 0.6 s and 37,000 for the second count. Why it sometimes takes over 10 s is not known. Expect a slow first count after a start.

**Migration 0009** took 2 min 21.5 s and 2 min 28.9 s for the gate runs, and 3 min 18.5 s on a third restore. Each wrote 26,742,784 bytes of log and grew the data by 5,439,488 bytes. An earlier version, with the two tests joined by `OR`, took 8 min 57.3 s.

**EHR writes**, 5 + 100 samples per run, ms. "Before" is main at schema 8, each run on its own restore. "After" is #165 at schema 9; both runs used the second gate run's database, which also held that run's benchmark commits. No slowdown was seen.

| Write | Before: median / p95, runs 1 and 2 | After: median / p95, runs 1 and 2 |
|---|---|---|
| EHR create | 21.4 / 28.4 and 18.5 / 24.5 | 18.0 / 21.1 and 17.6 / 21.4 |
| EHR_STATUS update | 19.3 / 25.0 and 14.6 / 17.8 | 15.6 / 17.9 and 16.5 / 19.9 |

**Several counts at once.** Four connections ran 25 counts each, timed inside SQL Server with a hand-written copy of #165's form. No count failed or timed out, and there were no `RESOURCE_SEMAPHORE` waits.

| Settings | Min | Median | p95 | Max | Peak memory reserved |
|---|---|---|---|---|---|
| Default | 3,562.3 | 4,144.4 | 5,179.7 | 7,364.2 | 1,943,744 KB |
| Standard-like (below) | 4,783.5 | 6,183.1 | 7,042.5 | 7,266.3 | 705,376 KB |

A broad count uses every core and reserves about 0.5 GB at default settings, so limit how many run at once. More than four, or less memory than the 11,264 MB here, was not tested.

**One untrusted composition moves the tenant to the slow path.** A live composition whose facts are not proved complete, such as one written by a server of an earlier release, makes every numeric population count of its tenant answer from JSON, which took about 100 s here. The answer stays right, but the default 30 s command timeout ends it first. The JSON evaluator can also refuse the whole count when it reads a number that is not exact as `decimal(38, 18)` (F255).

**Selective counts and small tenants**, same method, 20 + 100 samples, median / p95 ms. Ten facts were edited, and a second tenant with 1,000 compositions was added, on a scratch copy.

| Case | Default | Standard-like |
|---|---|---|
| Ten hits among 1,000,000 compositions | 307.1 / 409.9 | 666.1 / 783.9 |
| Tenant with 1,000 compositions | 16.7 / 21.7 | 16.6 / 20.6 |

**Standard edition was not tested, and nothing here is a claim about it.** All runs used Developer edition. "Standard-like" switches off, by query hints, features that [Microsoft lists as Enterprise only](https://learn.microsoft.com/sql/sql-server/editions-and-components-of-sql-server-2022): batch mode on rowstore, and row-mode memory grant, cardinality estimation and parallelism feedback. Read-ahead, advanced scanning and star join optimization are Enterprise only too and stayed on. On this machine the count then takes around 2 s, and **one of the two harness runs missed the target**:

| Statement | Run | Samples | Median | p95 | Max |
|---|---|---|---|---|---|
| #165, harness | 1 | 100 | 1,705.6 | 1,920.1 | 2,625.7 |
| #165, harness | 2 | 100 | 1,672.4 | **2,006.8** | 2,176.4 |
| Copy of its form, inside SQL Server | 1 | 100 | 1,656.9 | 1,855.7 | 2,053.4 |
| Copy of its form, inside SQL Server | invalid | 32 of 100 | 1,710.7 | 2,132.0 | 2,224.1 |

The invalid run lost 68 samples to an output limit in the measuring script. It is listed because the 32 it kept are real.

**What earlier forms showed** (p95, ms; 100 samples in the harness unless stated). "Plan reuse" is the broad count on the large tenant after the plan was compiled for the small one, 30 samples.

| Form | Default | Standard-like | Plan reuse, Standard-like |
|---|---|---|---|
| `c0767e08`, #165's first version | 1,127.9 | 2,433.7 | not run |
| Path id read into a variable first | 680.1 | 2,299.0 | not run |
| Also with the live versions as the hash build side | 1,003.8 | 1,792.3 | **6,682.2** |

- `c0767e08` also had p95 2,562.8 ms with only batch mode switched off.
- `OPTION (RECOMPILE)` is there because of the plan reuse column. Compiling took 19 to 26 ms for the large tenant.
- The index hint is there because of a plan change **seen once, not reproduced and not explained**. On one restored database SQL Server read the live versions through the clustered key instead of `IX_ObjectVersion_LatestLive`: 1,048,448 page reads instead of 8,724. The last form above then had p95 4,706.8 ms (30 samples) instead of 1,792.3. SQL text, SET options, statistics sampling and row estimates were the same in both plans. New statistics and deleting the second tenant did not help, naming the index did, and two later restores had the fast plan. Any query that relies on that index without naming it could change plan in the same way.

#### Schema 8 trial, 2026-12-30: scoped and commit pass, population fails

**Environment.** Release .NET 11.0.1, harness and compiler on main `69b5a78`. Dedicated SQL Server 2022 Developer 16.0.4335.5 container on Ubuntu 22.04.5, compatibility 160, SIMPLE recovery, RCSI verified ON, max server memory 11,264 MB. Intel Xeon 2.1 GHz with 4 vCPUs and 15.7 GiB RAM (SQL Server saw 12,870 MB); local disk at 927 MB/s write and 1.8 GB/s read, sequential. The test process shared the machine; nothing else ran.

**Load.** 1,000,000 compositions took 33:53.409 of batch time and 2.16 s of statistics, into 35,272 MB of data files with 1,954,545,664 bytes of log allocated. The first run was stopped by hand after its load, to take a backup before measuring. The run below reused that load and confirmed 100,000 EHRs, 1,000,000 live compositions, 11,000,000 Nodes, 4,000,000 facts, zero markers, 901,098 hits and 714,285 anchors. The AQL visibility count was correct and took 99,668 ms. The compressed backup is 1,891,229,696 bytes (SHA-256 `771aebe781626a09f93cff107b72bdfa21441c45644e7dba7dffcdd5f554873a`).

| Series | Samples | Min / median / p95 / max (ms) | Target p95 | Result |
| --- | ---: | ---: | ---: | --- |
| EHR-scoped | 300 | 8.2 / 11.9 / **14.2** / 66.5 | < 200 ms | PASS |
| Numeric population | 0 | none | < 2,000 ms | **FAIL (timeout)**: the first warm-up hit the 5-minute command timeout at 300,047 ms, so there is no p95 |
| JSON-only population control | 20 | 68,436 / 85,766 / 111,289 / 114,515 | none | slower than the target, faster than the fact statement |
| Production commit | 100 | 26.1 / 41.4 / **56.0** / 62.0 | < 200 ms | PASS |
| Commit, fact writes disabled | 100 | – / 32.6 / 43.4 / 47.6 | none | delta: median 8.9, p95 12.7 ms; mean log 46,531 against 41,984 bytes |

The separate plan capture of the population statement timed out too, so its plan below comes from the running request.

**Rerun on main `d90f931`** (#163 changed the SQL for numeric `DISTINCT` and for possible date-times), on a freshly restored copy of the same database. The outcome is the same:

| Series | Samples | Min / median / p95 / max (ms) | Result |
| --- | ---: | ---: | --- |
| EHR-scoped | 300 | 9.6 / 12.7 / **14.9** / 49.2 | PASS |
| Numeric population | 0 | none | **FAIL (timeout)**: first warm-up, 300,038 ms |
| JSON-only population control | 20 | 81,330 / 105,197 / 118,079 / 118,761 | no target |
| Production commit | 100 | 18.6 / 25.4 / **43.3** / 53.9 | PASS |
| Commit, fact writes disabled | 100 | 12.3 / 18.6 / 22.2 / 27.4 | no target |

One run each, so small differences between the two tables are not evidence of a change. The causes and candidates below were measured on `69b5a78`; the candidates' answers were compared again on `d90f931` and still matched.

**Why the population statement is slow.** These are single runs of parts of the statement, not percentiles.

| Cause | Evidence |
| --- | --- |
| Structural check over `Node` (`[shape]`) | 33.7 s alone at `MAXDOP 1` and 38.6 s at the default, 3,041,099 logical reads. `PK_Node` is 23.8 GB, larger than the buffer pool, so it always reads from disk |
| Join to the EHR_STATUS version | It seeks `PK_ObjectVersion` by `TenantId` and `EhrId` only. For each of 714,285 anchors it reads the EHR's 11 latest versions and evaluates `JSON_VALUE(is_queryable)` before it compares `ObjectUid`. With the structural check removed and this join unchanged, the statement had not finished after 388 s, when it was stopped by hand |
| Serial plan | `sys.databases` forces it (`NonParallelizableIntrinsicFunction`), and so does `sys.dm_exec_sessions` (`CouldNotGenerateValidParallelPlan`). `@@SPID` and `DB_NAME()` alone do not |
| `is_queryable` read from JSON | 100,000 keyed status seeks take about 1.05 s serial or 0.35–0.50 s parallel with the JSON, and 0.56 s or 0.17–0.26 s without it |

**Candidates.** None was in the compiler or schema when measured, and they answer only the [numeric `COUNT` shape](#numeric-population-counts-schemas-5-and-9): every other population query still takes the JSON path, whose p95 for this count was 111.3 s. Each of 13 hand-written statements gave the current statement's answer for seven comparisons in six data states, which cover superseded and deleted versions, EHRs that never were or stopped being queryable, a second tenant, an unsupported number, an incomplete version and malformed structure. Seven variants of the proposed batch, each missing one condition, all fail the same comparison. No run included commits between the batch's statements. "Flag" means that the writer marks a structurally anomalous version `NumericFactsComplete = 0`, which replaces the structural check at read time.

| Candidate | Needs | Measurement |
| --- | --- | --- |
| Keyed status seek, serial | statement | 59.6 s, one run |
| Keyed status seek, parallel | statement | 35.2 s, one run |
| Grouped per EHR, parallel | statement | 44.3 s, one run |
| Hash join, structural check kept | statement | 32.0 and 31.4 s, two runs |
| Flag, status join unchanged | flag | not finished at 388 s, stopped by hand |
| Flag, keyed status seek, serial | flag | 4.9 and 3.9 s, two runs |
| Flag, keyed status seek, parallel | flag | 2.5 and 2.5 s, two runs |
| Flag, grouped per EHR, parallel, no hash join | flag | 11.9, 7.4 and 7.2 s, three runs |
| Flag, hash join (11) | flag | p95 **1,835.2 ms** (min 1,636.5, median 1,714.4, max 1,977.2; 100 samples) |
| Indexed view of anomalies, hash join (12) | indexed view | p95 **2,024.4 ms**, misses (min 1,494.5, median 1,798.0, max 2,120.2; 100 samples) |
| Flag, hash join, `Ehr.IsQueryable` (13) | flag and column | p95 **1,174.3 ms** (min 983.8, median 1,038.1, max 1,238.1; 100 samples) |

Two more, per-EHR grouping run serially with the flag and in parallel with the view, were checked for answers but not timed at 1M. The sampled series use 20 warm-ups and time opening a connection, the SQL and reading the count, not the executor's compilation, admission or routing check.

Discarded measurements: single runs of four statement-only candidates, taken while the indexed view existed, because Developer edition can match the view automatically; they were repeated on a restored database. The first sampled run of candidate 12 ended at 99 of 100 reported samples because the harness reused a SQL parameter in the plan capture; it was fixed and rerun.

**What the changes cost at 1M.**

| Change | Duration | Log written | Data growth |
| --- | ---: | ---: | ---: |
| Flag: one-off check of every version (no row was anomalous, so none was updated) | 12.65 s | about 49 KB | 0 |
| Indexed view (empty) | 13.28 s | about 94 KB | 0 |
| `Ehr.IsQueryable`, added and filled (includes repeating the flag check) | 2.60 s | about 26.7 MB | 5,242,880 bytes |

Commit p95 with the flag and `Ehr.IsQueryable` in place was 22.6 and 20.7 ms, against 25.1 and 23.5 ms without them, each from 100 samples on a freshly restored database; with the indexed view as well it was 25.4 ms. These changes show no added commit cost, but the writer code that would maintain them does not exist, so its cost is **not** included. The structural predicate alone took about 25 µs for an 11-node version already in memory. For the cost to EHR and EHR_STATUS writes, see the [schema 9 trial](#schema-9-trial-2026-12-30-all-three-targets-met-at-default-settings). The 56.0 ms above followed the long read series on the same database; the difference from these runs was not investigated.

**Proposed fix: candidate 13.** PR #165 has since implemented its approach in a changed form, measured [above](#schema-9-trial-2026-12-30-all-three-targets-met-at-default-settings). The rest of this section is the proposal as it was made. It has 41% margin; candidate 11 is a smaller change but has 8%. No statement-only candidate came near the target, because the structural check alone takes over 30 s. `Ehr.IsQueryable` must change in the same transaction as the latest status version. Parallel and batch-mode behaviour was measured on Developer edition only. Each statement of the batch reads its own snapshot, and the count comes from exactly one of them. The statement itself is in the history of [PR #164](https://github.com/brendankowitz/ignixa-openehr/pull/164).

#### Schema 5 trial, 2026-12-19 — incomplete

Harness `65e5b6dc`, Debug .NET 10. Dedicated SQL Server 2022 Developer 16.0.4335.5 container on Ubuntu 22.04.5, compatibility 160, SIMPLE recovery, RCSI verified ON. SQL Server reported 16 logical CPUs and 25,675 MB physical memory. The AMD EPYC 9V74 host had 8 cores / 16 logical CPUs and 64 GiB RAM. Other workloads shared the Docker Desktop VM (16 CPUs, 31.3 GiB).

The first attempt lost the connection during the v4 load. After Docker recovered, a new scratch run finished loading 1,000,000 compositions and updating v4 statistics in **1:29:56.095** (33,928 MB of data files). The log had **746,586,112 bytes allocated** before `SchemaDeployer.DeployAsync(..., 5, ...)`. After **36.597 s** the connection reset in `SqlNumericPathIndex.Backfill.WriteBatchAsync` (SQL client error 10054). The log-size probe failed (1225), and the Docker engine pipe was unavailable at cleanup. This is elapsed time to interruption, **not** a completed migration time. The client did not confirm commit, rollback or log growth. These failures do not establish a transaction-size limit.

**Reserved retry with checkpoint (`a9fcb1cb`).** On the same hardware, loading v4 and updating statistics took **46:54.592**. With RCSI ON, the pre-upgrade checks confirmed 100,000 queryable EHRs, 1,000,000 visible live compositions, 11,000,000 Nodes, 901,098 hits and 714,285 qualifying compositions. The verified compressed v4 backup survived the failure (1,711,169,536 bytes; SHA-256 `62F19D15FC9ACABBEB49DFE9A16636C8C5C11AB930D61344A489B692219AED48`).

The atomic upgrade lost its connection in `WriteBatchAsync` after **1:17:12.836** (10054; post-failure probe 1225; Docker engine pipe unavailable). An independent connection recorded 796 samples of the same transaction, averaging 5.82 seconds apart:

| Log measurement | Observed bytes |
|---|---:|
| Allocated before deployment | 813,694,976 |
| Highest sampled allocation | 2,625,634,304 |
| Observed allocation growth | 1,811,939,328 |
| Highest DMV total / used | 2,625,626,112 / 2,583,597,056 |
| Highest transaction used / reserved | 822,816,028 / 1,468,342,473 |
| Highest transaction used + reserved in one sample | 2,291,158,501 |

The upgrade was still running when Docker disconnected, after more than 77 minutes and with at least 2.5 GB of transaction log in use. These are lower bounds, not a completed migration time, log sizing recommendation or evidence of log exhaustion. Neither commit nor rollback was confirmed. In this trial the **1M population p95 and structural scan cost are unmeasured** (see the [schema 8 trial](#schema-8-trial-2026-12-30-scoped-and-commit-pass-population-fails)); the run never reached post-upgrade validation, any of the five timing series or full-size plans. The population latency target remained open after this trial. Restore the pinned v4 backup into a fresh database on a stable SQL host before drawing performance conclusions.

#### Historical pre-index environment

Host AMD EPYC 9V74 80-Core (8 cores, 16 logical), 64 GiB. Docker Desktop VM with 16 logical CPUs and 31.3 GiB. SQL Server 2022 Developer RTM-CU28-GDR 16.0.4335.5 on Ubuntu 22.04 in a container, database compatibility level 160, 16 logical CPUs and 25,675 MB visible memory, max server memory left at the default, recovery model SIMPLE, 33.7 GB of data files. Other containers were running on the host during the measurement (other agents' SQL Server containers and a FHIR control plane, each using part of a CPU), so treat the figures as indicative of an order of magnitude, not as precise.

#### Baseline (before compiler fix `e3b4f915`): both targets missed

Run of 2026-12-18 on the compiler of `701d6c90`; the earlier attempt on the same fixture also timed out on the first scoped warm-up at 5 minutes. The numbers below are every measurement taken. The fixture loaded in 40 min 47 s and was verified: 100,000 EHRs, 1,000,000 live compositions, 11,000,000 `Node` rows, and the formula counts above matched the relational counts.

| Series | Target | Warm-ups (ms) | Samples (ms) | p95 | Result |
| --- | --- | --- | --- | --- | --- |
| EHR-scoped | p95 < 200 ms | none completed | none | not measurable | **TIMEOUT**: the first warm-up hit the 5-minute command timeout after 305,241 ms |
| Population one-path predicate | p95 < 2,000 ms | 188,298.8 | none (stopped early) | not measurable; the single warm-up was 94 times the target | **FAIL** |
| AQL visibility count (not a target) | none | n/a | 128,102 | n/a | correct count, 1,000,000 |

The timeout is reported separately: it is a query that did not finish in 5 minutes, not a measured latency, so no p95 exists for the scoped series.

Plans (both cached with sampled parameters, no hint or path index): at 10,000 compositions the scoped plan is nested-loop seeks with an estimated cost of about 2, and it ran in 0.5 s on its first execution. At 1,000,000 SQL Server chose for the scoped query a parallel hash-and-merge join plan with an estimated cost of 307,386 that reads all 11,000,000 `Node` rows twice (`PK_Node`), and for the population query a parallel nested-loop plan of cost 315 with a lazy spool that took 188 s. The `Node` joins compare `ArchetypePath` with a computed value (`CASE WHEN ... THEN '' ELSE n.ArchetypePath END + @step`), which cannot be an index seek key; whether that, the estimates, or something else explains the plan choice was not isolated. This only describes the baseline evidence; whether to add a path index or change the compiled shape is an open decision for ADR 2613.

#### Fixed (compiler `e3b4f915`, typed EHR bound explicitly to every row source)

**Run 5 (tree `0521ea68`, full 1M fixture, loaded in 47 min 42 s and verified): no p95, harness rule at fault.** The first scoped warm-up took 3,660.2 ms (cold compile and first execution of a very large SQL text). The harness then applied its "stop when a warm-up exceeds ten times the target" rule to the gating series as well, so 0 of 300 samples were taken and the gate reported `FAIL (incomplete)`. That rule is only meant for reported series. A cold first execution says little about steady-state latency, and stopping at it made the gate unmeasurable, so the rule now applies to non-gating series only (`AqlBenchmarkSeries`).

The actual plan of run 5 (scoped query, a different EHR from the ones the series sampled, 20 result rows) is still valid evidence of the fixed shape: it is a parallel plan with estimated cost 1,544.67, and seven `Node` operators, all seeks, on `PK_Node [TenantId, EhrId, @tenantId, @p1]` (110 to 1,100 rows read each) or `IX_Node_Parent [TenantId, EhrId, ObjectUid, TrunkVersion, @tenantId, @p1]`. In total 1,760 `Node` rows were actually read, and `VERIFY` was `YES` (every `Node` access is a seek keyed on `TenantId` and `EhrId`). The estimates are far above the actual rows (12,415 estimated against 110 actual on the leaf seeks), which is why the plan is parallel with hash joins.

The population query (reported only) read 45,715,046 `Node` rows (all seeks, but driven per EHR and per composition: 1,000,000 executions of the inner seeks), and its single warm-up took 113,995 ms. The reported store-commit series gave 5 warm-ups of 343.1, 26.6, 57.4, 142.8 and 171.6 ms, then 100 samples with min 25.3, median 37.6, p95 230.6 and max 450.2 ms; it has no target.

**Run 6 (same compiler, corrected warm-up rule): scoped p95 210.8 ms, target missed.** All 10 warm-ups and 300 timed samples completed and returned the expected rows (min 67.0 ms, median 117.2 ms, max 505.7 ms). The actual scoped plan still used seven tenant-and-EHR-keyed Node seeks and read 1,760 Node rows; the plan was parallel and one leaf seek estimated 12,415 rows against 110 actual. The population query read 45,657,866 Node rows and took 131,388.4 ms on the first warm-up, so it stopped without a p95. Store-commit p95 was 30.2 ms across 100 samples.

#### Matched trials (100 warm-ups, 300 timed samples, same 1M fixture and hardware)

| Trial | EHR-scoped median / p95 / max | Scoped actual plan | Population first warm-up | Commit p95 |
| --- | ---: | --- | ---: | ---: |
| Run 7: unhinted control | 140.3 / 244.8 / 699.7 ms | Parallel; 7 tenant-and-EHR-keyed Node seeks, 1,760 rows read | 143.742 s | 63.3 ms |
| Run 8: scoped `MAXDOP 1` | 23.4 / **36.4** / 86.0 ms | Serial; 7 tenant-and-EHR-keyed Node seeks, 1,980 rows read | 135.235 s | 75.0 ms |

Both trials completed all 100 warm-ups and verified all 300 sampled results. Only the hinted trial met the scoped p95 target. Neither population series measured a p95: both stopped after the first warm-up, and both used unhinted SQL. Commit p95 uses 100 samples in each trial and is not gated.

The compiler emits the statement-local `OPTION (MAXDOP 1)` only for an ordinary forward, non-DISTINCT, nonaggregate selection with a valid typed root EHR equality and a main path join. Queries spanning historical versions are excluded. The hint avoids parallel exchanges when the cost model overestimates these scoped path joins; it neither changes the query's results nor limits database or population-query parallelism. A single EHR can still contain many compositions, so the benchmark is evidence for its measured shape, not a latency guarantee for every EHR.

## Upgrading to schema version 5

Migration `0005` adds the numeric path facts (`dbo.NumericPath`, `dbo.NumericFact`, `ObjectVersion.NumericFactsComplete`). In the same transaction, after the script and before recording version 5 in the ledger, the deployer backfills every live composition version stored earlier, current and historical. It derives each version's node rows and facts from its stored canonical JSON with the contribution writer's own traversal. A version with no node rows gets the derived ones; a version that has node rows must already hold exactly the derived tree. It then writes the facts, checks the persisted facts against the derived ones, and only then marks the version complete.

**Physical-delete closure:** a physical delete removes each affected version's `NumericFact` rows before their parent `Node` rows in the same audited transaction, for composition and whole-EHR deletion. Logical deletion and supersession retain historical facts.

- **Stop the service first.** Stop every instance of the service and any other process that uses the store, readers as well as writers, for the whole deployment, and start only the new release afterwards; never run instances of different versions against the database. The schema deployment lock coordinates deployers, not the service. Migration 5's DDL takes schema-modification locks on the tables it changes and holds them until the deployment commits or rolls back, and those block every query on those tables, including GET and AQL reads and row-versioned (snapshot or read-committed-snapshot) readers, which still need a schema-stability lock. The backfill also takes each tenant's exclusive write lock as it reaches the tenant and keeps it until the deployment ends. A service left running therefore stalls for the whole deployment rather than failing fast. A large store takes correspondingly long; reads are bounded to pages of at most 256 versions whose stored data totals at most 8 MiB (only a page's first version may be larger alone), and writes to batches of at most 33,554,432 characters of derived rows (a larger version is written alone).
- **Plan and rehearse a maintenance window.** At 1M compositions the atomic backfill was still running after 77 minutes, with at least 2.5 GB of log in use, when the test environment disconnected. Do not treat either figure as an upper bound or a sizing recommendation. Rehearse on a copy of the database to size the outage and transaction log for the full upgrade and allow time for rollback. Evaluating chunked or online backfill, or defining a supported offline upgrade window, remains a pre-1.0 follow-up.
- **All or nothing.** The backfill reads every version before it decides. When any version is refused, or any live composition version is still incomplete afterwards, it throws `InvalidOperationException` and the whole deployment rolls back: no version 5 ledger row, no new table or column, and no node row or fact is kept. Only after that rollback is the database usable again, at its previous version and by the previous release; it is never usable during the deployment.
- **Diagnostic.** The message has fixed text with counts and at most 10 object UIDs, never stored data or parser text: versions read, missing node trees rebuilt, versions refused for invalid canonical data, versions refused for a partial or inconsistent node tree, versions left incomplete, and the first refused object UIDs. Invalid canonical data is data that is longer than 33,554,432 characters (refused by its length, without being read), is not well-formed UTF-16 (a lone surrogate code unit, which SQL Server stores and returns unchanged), is not JSON, is not canonical RM JSON (an object without a registered `_type`, an unknown attribute, a repeated property, an unsafe `archetype_node_id`), is not a `COMPOSITION`, or whose node rows exceed the 32 MiB node index limit. A partial or inconsistent node tree is node rows that are not exactly those its data derives: rows missing or extra, or a differing parent, path, type or fragment.
- **Remedy.** Find each listed object's versions in `dbo.ObjectVersion` (by `ObjectUid`). For invalid data, correct or remove the version's `DataJson` through your data-repair process; the store cannot recover a version it cannot parse. For a partial or inconsistent tree, when the canonical data is right, delete that version's `dbo.Node` rows so the backfill rebuilds them from the data. Then deploy again; only the first 10 objects are listed, so repeat until the deployment succeeds.

## Migration notes

- **Ingestion receipt paging (`0004`).** Deploy before using the receipt query port. This migration adds `IX_IngestionReceipt_StateEndpoint` and a UTF-16 ordinal sort-key function without rewriting receipt rows. The index selects the tenant/state and, when supplied, endpoint hash; SQL Server does the exact keyset comparison and sort because the unbounded keys cannot be indexed directly. Only the requested page crosses the connection. Schedule the index build in a quiet window because it can block writes. A least-privilege runtime principal needs `EXECUTE` on the scalar function in addition to its table permissions. After deploying, run `GRANT EXECUTE ON OBJECT::dbo.ReceiptOrdinalKey TO [runtime_role];`, replacing `[runtime_role]` with the application's database user or role.
- **Padded template IDs (F75).** The OPT parser rejects a `template_id` with leading or trailing whitespace. An OPT persisted by an earlier parser with a padded ID will fail to reload from SQL after a cache miss or restart. If a populated store predates this parser change, re-upload affected templates with trimmed IDs. The SQL store does not rewrite persisted OPT XML or rename existing template keys.
- **Node index format changes.** An index-only migration does not rebuild node rows. A migration that changes how rows are derived must rebuild them from the canonical JSON of every data-bearing composition version, including historical versions, using the same derivation as new writes. EHR status versions and tombstones do not have node rows. Quiesce store writers during such a migration: the schema deployment lock coordinates deployers, not store writers. Advance the migration ledger only after the rebuild succeeds: run the rebuild and the ledger insert in one transaction, so a failure leaves the previous node rows and the previous ledger, never a partial rebuild. The rebuild uses the write-side derivation, which rejects an unsafe `archetype_node_id` (see below), so a historical version stored with one makes the rebuild fail; an operator must remediate such versions before running it. Migration `0003` is index-only: it adds `IX_Node_Parent` on `dbo.Node (TenantId, EhrId, ObjectUid, TrunkVersion, ParentOrdinal)` for the AQL compiler's parent-to-child step and leaves every existing node row, and migrations `0001` and `0002`, unchanged. `CREATE INDEX` is not `ONLINE` here: while it builds it holds a shared lock on `dbo.Node` that blocks writers, and it takes a schema-modification lock to finish that waits behind, and then blocks, concurrent statements on the table, so deploy it in a quiet window. The other columns the compiler compares are `max` types, which cannot be index keys, so no further index is possible without a column or format change.

## Schema readiness and the runtime grant

Applies to every upgrade, not to one migration. A host started with `ApplySchemaOnStartup: false` (the default) never writes the schema, and a host started with `ApplySchemaOnStartup: true` deploys it first, so the probe below matters for the former.

**New runtime grant.** The readiness probe reads the schema ledger `dbo.SchemaVersion`, which runtime principals did not previously need. A runtime principal that is granted permissions per object (rather than through a broad role such as `db_datareader`) must now also hold:

```sql
GRANT SELECT ON OBJECT::dbo.SchemaVersion TO [runtime_role];
```

Replace `[runtime_role]` with the application's database user or role. Grant it before the new binary starts. Without it the host stays live but is not ready and reports that the ledger cannot be read; no template authority is taken and nothing is bootstrapped. A principal already allowed to read the table through a database-wide role needs no change.

### Schema readiness probe

`SchemaProbe.ProbeAsync(connectionString, cancellationToken)` is a read-only check, made on a bounded 5 second attempt, of the ledger in the database that the store will use. It never writes. It needs only `SELECT` on `dbo.SchemaVersion`, never metadata visibility, and it does not infer "missing" from `OBJECT_ID`. The required version is the highest migration embedded in this binary (`SchemaDeployer.LatestVersion`). The result is one of:

- `Compatible`: the required version is recorded. A ledger that also records newer versions is accepted only because the required version is present, and the host logs both versions once.
- `LedgerMissing`: `dbo.SchemaVersion` does not exist. `LedgerEmpty`: it exists with no rows.
- `LedgerTooOld`: rows exist and the highest recorded version is below the required version.
- `LedgerLacksRequiredVersion`: the ledger records a version above the required one but not the required version itself. It is not older and it is not accepted; reconcile the ledger out of band.
- `Unreadable`: the ledger exists but the login cannot read it, or its shape is not the expected one.
- `Unavailable`: the server or database cannot be reached before the attempt bound.

The host maps each non-compatible result to a fixed reason on `/health/ready` (503 with `Retry-After: 1`) and a fixed warning logged once per change; API requests receive the generic "SQL storage is not ready." The probe repeats at one second intervals. Neither the probe nor a health request returns the database's own error text.

The tests that create restricted SQL logins (`SchemaProbeTests`, and the runtime-login case in the Web tests) need an administrative test connection with `ALTER ANY LOGIN` (for example `sa`) to a server in mixed mode. They run when `IGNIXA_OPENEHR_SQLSERVER_TEST_CONNECTION` uses SQL authentication. For a Windows or Entra connection they are skipped unless `IGNIXA_OPENEHR_SQLSERVER_TEST_LOGINS=1` is also set. Skipping is decided from configuration only; once enabled, a server that cannot create SQL logins fails the test with the reason.

## Schema-first upgrade and rollback

Migration `0006` (`DomainPorts`) follows `0005` (`NumericPathFacts`) and adds stored queries, item tags, template lifecycle state, and the authority lease. Stop all pre-`0006` writers before deploying the schema, and do not let an older binary write to the upgraded database: it would commit compositions without recording their template references. Deploy the schema before the new binary serves traffic:

- **Auto deployment off (`ApplySchemaOnStartup: false`, the default).** The server never changes the schema. Deploy out of band first, for example from a release step that calls `SchemaDeployer.DeployAsync` with a principal allowed DDL. After the host has started, the server probes the schema ledger (see "Schema readiness and the runtime grant" above) and takes no authority, reconciles no protection, and bootstraps nothing until the schema is compatible; it stays live and retries, so a schema deployed out of band while the host runs makes the same host ready. SQL API traffic is not admitted until the schema is compatible and authority, protection reconciliation, and FHIR Connect bootstrap succeed. With `ApplySchemaOnStartup: true`, an attempted deployment still succeeds or fails host startup before authority is attempted.
- **Auto deployment on.** The first new binary to start applies the pending migrations before serving requests.
- **Older binaries.** An older binary with `ApplySchemaOnStartup: true` refuses to start against a database at a newer schema version, so stop or upgrade such instances before the schema is deployed.
- **No downgrade.** `SchemaDeployer` never downgrades a database. To return to an older binary, restore the pre-upgrade database before restarting it.
- **Least-privilege runtime principal.** Stored queries need `SELECT` and `INSERT` on `dbo.StoredQuery`; the store never updates or deletes a row. For an object-level role: `GRANT SELECT, INSERT ON OBJECT::dbo.StoredQuery TO [runtime_role];`, replacing `[runtime_role]` with the application's database user or role.
- **Item tags.** The same migration adds `dbo.ItemTag`; deploy it before enabling the new binary. The runtime role needs `GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.ItemTag TO [runtime_role];` in addition to the existing EHR and version read permissions.
- **Template lifecycle and commits.** In addition to existing template permissions, the runtime role needs `GRANT UPDATE, DELETE ON OBJECT::dbo.Template TO [runtime_role];` for lifecycle changes and `GRANT SELECT, INSERT ON OBJECT::dbo.CompositionTemplateReference TO [runtime_role];` for reference checks and composition commits.

SQL Server enforces the opt-in `ReplaceUnreferenced` re-upload policy (the default, `Reject`, refuses every upload of a taken template id): a re-upload with changed text replaces the stored template only if it is unreferenced and unprotected.

Migration `0007` (`Directory`) adds the EHR directory: `dbo.VersionedObject` accepts the FOLDER kind, and the unique filtered index `UX_VersionedObject_Directory` allows one FOLDER object per tenant and EHR. That row is the EHR's link to its directory; a logical delete keeps it. The migration changes no existing row and needs no new grants. The same order applies: deploy the schema before the new binary, because on a version 6 database a directory creation fails on the old kind constraint. Stop the service, or deploy in a maintenance window: the migration takes a schema-modification (Sch-M) lock on `dbo.VersionedObject`. It first waits for the statements and open write transactions already using the table, and statements that arrive meanwhile queue behind it. It then blocks every read and write that touches the table, including reads under `READ_COMMITTED_SNAPSHOT`, until the deployment transaction commits or rolls back.

Migration `0008` (`PhysicalDelete`) adds the audit tables of physical delete (`dbo.PurgeTombstone`, `dbo.PurgedObject`, `dbo.PurgeDigest`), `dbo.ContributionSource`, and an index on each of `dbo.IngestionReceipt` and `dbo.IngestionAssociation`. It changes no existing row. Deploy it before the new binary, whose commits read the new tables and so fail on a version 7 database, and in a maintenance window: until the deployment transaction ends, the new foreign key's Sch-M lock blocks every use of `dbo.Contribution` and the index builds block writes to the ingestion tables. Stop every pre-`0008` binary before applying migration `0008`, not before the first purge, and do not start one again on the upgraded database: it still runs on version 8, but it can write a contribution without a version id without its `dbo.ContributionSource` row, and it does not check the reserved ids or the digests, so it can let a purged id or source back in.

Physical delete (`IPhysicalDelete`) on this store:

- **It needs a purge key.** The host supplies the keys (`IPurgeKeyProvider`). The shipped Web host reads them from the opt-in `OpenEhr:PurgeKeys` configuration ([setup and rotation](../../Application/Ignixa.OpenEhr.Web/README.md#physical-delete-and-purge-keys)); without that section its physical delete endpoints answer 501.
- **Runtime grants.** Commits and failure records now also need `SELECT` on `dbo.PurgeTombstone`, `dbo.PurgedObject` and `dbo.PurgeDigest`, `INSERT` on `dbo.ContributionSource`, and `DELETE` on `dbo.IngestionReceipt` (an unsettled receipt of an erased source is removed when the source is refused).
- **Purge grants.** A principal that also purges needs `INSERT` on the three audit tables, and `SELECT` and `DELETE` on `dbo.ItemTag`, `dbo.IngestionReceipt`, `dbo.IngestionAssociation`, `dbo.ContributionSource`, `dbo.NumericFact`, `dbo.Node`, `dbo.CompositionTemplateReference`, `dbo.ObjectVersion`, `dbo.Contribution`, `dbo.VersionedObject`, `dbo.SubjectLink` and `dbo.Ehr`. It needs no `UPDATE` or `DELETE` on the audit tables.
- **What it protects.** An erased source is refused when a stored row names it. A contribution ingested without a version id names its source only from version 8 on. Older ones are not backfilled and do not block a purge, so after a purge such a source can be ingested again as new data, unless a receipt, an association or a subject link still named it.
- **What it erases.** The rows of the live tables. Transaction logs, backups, replicas' unapplied log and exported copies keep the data until their own retention removes it.

Source keys (endpoint, resource type, logical id, version id) are stored and matched by their exact UTF-16 code units. A receipt or association that an older binary wrote with an unpaired surrogate in its key holds U+FFFD instead, and no longer matches the original key; the public commit and sync paths do not admit such keys.

Observed composition commit cost around `0007`, from the existing commit harness (Release): 5 warmups and 100 timed production commits per revision, on a database seeded with 10 compositions, in a SQL Server 2022 16.0.4335.5 container on a shared host with 16 logical CPUs.

| Production commits | Schema 6 (`0f4724b4`) | Schema 7 (`d703da9e`) |
| --- | --- | --- |
| Median | 55.166 ms | 47.447 ms |
| p95 | 305.505 ms | 317.228 ms |
| Mean log bytes written | 47,349.8 | 46,858.2 |

Both runs completed, but both missed the harness's 200 ms p95 target. The tail is noisy: p95 for the control series, which writes no numeric facts, was 159.014 ms and 61.340 ms. A build on the same host also overlapped part of the schema 6 run only. These samples do not isolate the cost of the index and show neither a regression nor an improvement.

Migration `0009` (`PopulationCount`) adds `dbo.ObjectVersion.NumericFactsTrusted`, `dbo.Ehr.IsQueryable`, the index `IX_ObjectVersion_NumericFactsUntrusted` and the trigger `dbo.TR_ObjectVersion_IsQueryable` (see [Numeric population counts](#numeric-population-counts-schemas-5-and-9)). Deploy it before the new binary, whose commits write the new columns and so fail on a version 8 database, and in a maintenance window: its Sch-M locks on `dbo.Ehr` and `dbo.ObjectVersion` block every read and write of those tables until the deployment commits. It reads all Node rows, and rewrites `dbo.Ehr` but only those COMPOSITION versions whose facts are incomplete or whose nodes have the wrong shape, normally none. It needs no new grant: the trigger updates `dbo.Ehr` as the owner of both tables.

If the latest EHR_STATUS of an EHR is not valid JSON, the deployment fails (error 50103) and rolls back whole. Superseded ones are not checked. The message gives the number of such documents and the tenant, EHR, object and version of the first, never the content. SQL Server can read some documents it does not call valid, so with more than one, the named one need not be the one that stopped the migration: repair them all and deploy again.

**Older binaries on version 9.** A version 8 binary still runs on this schema and its answers, and those of the new binary, stay right: the trigger covers its EHR_STATUS writes, and the compositions it writes keep the default 0, so the new binary answers that tenant's population counts from the JSON for as long as one of them is a latest version.

**A single such composition slows every numeric population count of its tenant**, from about 1 s to about 100 s in a tenant of 1,000,000 compositions. The default command timeout of 30 s ends such a query first, and the client gets a 408. This query lists the affected tenants, normally none:

<!-- count-untrusted-versions -->
```sql
SET QUOTED_IDENTIFIER ON; -- sqlcmd turns it off, and the filtered index needs it
SELECT v.TenantId, COUNT_BIG(*) AS UntrustedCompositions
FROM dbo.ObjectVersion AS v
JOIN dbo.VersionedObject AS o ON o.TenantId = v.TenantId AND o.EhrId = v.EhrId AND o.ObjectUid = v.ObjectUid
WHERE v.IsLatest = 1 AND v.DataJson IS NOT NULL AND v.NumericFactsTrusted = 0 AND o.Kind = 1
GROUP BY v.TenantId
ORDER BY v.TenantId;
```

**If a version 8 binary ran on the upgraded database, as in a rolling upgrade, make the following statement the last step**, once the last such binary has stopped. It checks the compositions and marks the sound ones; run the query again afterwards. What it still lists has a shape or facts that no write through the API can leave, and needs investigation.

The statement can run while the service does. Commits and the statement can deadlock; SQL Server then ends the statement's current batch, not the commit, and the loop goes on. Keep the lock hint: with `READ_COMMITTED_SNAPSHOT` on, the statement would otherwise see a composition committed while it waits, but not its nodes, and trust it without having checked it. Running it again changes nothing. With `sqlcmd`, add `-b` so that an error sets the exit code.

<!-- repair-untrusted-versions -->
```sql
SET QUOTED_IDENTIFIER ON; -- sqlcmd turns it off, and the filtered index needs it
SET DEADLOCK_PRIORITY LOW;
DECLARE @checked int = 1;
WHILE @checked > 0
BEGIN
    BEGIN TRY
        UPDATE TOP (1000) v SET NumericFactsTrusted = 1
        FROM dbo.ObjectVersion AS v
        JOIN dbo.VersionedObject AS o ON o.TenantId = v.TenantId AND o.EhrId = v.EhrId AND o.ObjectUid = v.ObjectUid
        WHERE v.IsLatest = 1 AND v.DataJson IS NOT NULL AND v.NumericFactsTrusted = 0
            AND (o.Kind <> 1 OR (v.NumericFactsComplete = 1 AND NOT EXISTS (
                SELECT 1 FROM dbo.Node AS shape WITH (READCOMMITTEDLOCK)
                WHERE shape.TenantId = v.TenantId AND shape.EhrId = v.EhrId AND shape.ObjectUid = v.ObjectUid AND shape.TrunkVersion = v.TrunkVersion
                    AND ((shape.Ordinal = 0 AND shape.RmType <> N'COMPOSITION')
                        OR (shape.Ordinal <> 0 AND shape.RmType = N'COMPOSITION')
                        OR (shape.RmType = N'OBSERVATION' AND DATALENGTH(shape.RmType) <> DATALENGTH(N'OBSERVATION'))))));
        SET @checked = @@ROWCOUNT;
    END TRY
    BEGIN CATCH
        IF ERROR_NUMBER() <> 1205 THROW;
        WAITFOR DELAY '00:00:00.100';
    END CATCH;
END;
```

## Hosted template protection authority

Run only one active SQL host per database. After optional schema deployment and host start, the SQL host tries to
take the exclusive, session-owned `Ignixa.OpenEhr.TemplateAuthority` application lock under the database's `public`
principal with zero acquisition wait on a dedicated nonpooled connection with reconnect disabled. The session claims
the single row in `dbo.TemplateAuthorityLease`, creating a new owner and incrementing its generation. SQL Server UTC
sets the expiry to `now + L` and persists the takeover deadline as `expiry + L + W`. A standby cannot shorten the
holder's deadline with its own settings. The row can be cleared immediately only on orderly shutdown, after admission
has closed and admitted requests and sync have drained, and only on the same verified, still-valid lease. Otherwise a
standby waits out the durable deadline even when SQL Server has already released the session lock.

An offline database or an unavailable lease leaves the host live but not ready; acquisition retries with bounded
attempts. Liveness stays available while readiness and API requests receive a fixed `503` with `Retry-After`.

Before SQL bootstrap or sync can run, the holding session reconciles the configured, served tenants: it removes
abandoned owners with the exact pending prefix, and the exact stable `fhir-connect` owner only where integration
is not configured. All hosted protection, provisioning, and release operations use that same verified session,
taking its async gate before acquiring the ordinary transaction-owned tenant lock with zero wait.
Reconciliation also uses zero tenant-lock wait: it yields on contention rather than postponing
renewal and retries classified transient failures only while the same lease remains valid; it never admits traffic
in between. For reload, tenant lock return codes `-1` and `-3` and an inconclusive authority probe signal typed
contention, which the Application maps to 503 with `Retry-After: 1`. Before publication the prior engine stays; after publication a blocked narrowing
leaves the new engine (or its confirmed removal) in effect with wider protection retained until a reload settles it.
An ended reload's pending-owner release instead uses the deferred cleanup described below. Each authority-bound
transaction checks the durable owner, generation, and server expiry inside the
transaction. The runtime principal needs `SELECT`, `INSERT` and `DELETE` on `dbo.TemplateProtection` and `SELECT`
and `UPDATE` on `dbo.TemplateAuthorityLease` in addition to the template store's existing permissions.

Under `OpenEhr:Storage:SqlServer:Lease`, `LifetimeSeconds` (`L`, default 30), `RenewalIntervalSeconds` (`R`, default 5),
and `SafetyMarginSeconds` (default 5) are positive whole seconds. `L` is 4–300 seconds, `R < L / 3`, and the margin
is at least `R` and leaves more than two renewal intervals before the cutoff. `W` is the SQL connection string's
positive `Command Timeout` (30 seconds by default); `0` (unbounded) is not accepted. Acquisition and authority-bound
transaction commands on the dedicated connection are capped at `min(W, L - margin - R - 1)` seconds (individual commands
may use a lower timeout). Verification and renewal commands instead use the old local cutoff as their SQL cancellation
deadline, with no shorter driver timeout.
Ordinary writers still use `W`, and the takeover deadline calculation uses the original `W`. The holder renews every `R` on
the verified session. The local cutoff is `L - margin` from the process's **monotonic renewal-start** timestamp,
published only after confirmed renewal; it does not depend on comparing the host's wall clock to SQL Server's.
An inconclusive SQL probe on an open session can recover within the old window. A five-second wait budget bounds
callers, not the SQL probe: cancelling the command early can break the original connection if SQL Server cannot
acknowledge cancellation. The outstanding probe retains the session gate until its result or failure is observed.
Completed, inconclusive SQL probes can be retried after a pause outside the gate. A shutdown with an outstanding
probe leaves the durable lease in place rather than waiting for SQL to acknowledge cancellation or clearing the lease.
Readiness and ordinary traffic remain admitted until the cutoff: a standby cannot claim the durable
lease during that window. Authority-bound work requires a fresh positive probe before starting its transaction. An
ambiguous renewal may extend the SQL row, but cannot extend the local window without a timely confirmation.
If a request is cancelled during authority-bound SQL work, or a command in that work reaches its timeout while SQL
Server is stalled, the driver may break the owning session if the server cannot acknowledge cancellation. The host
then stops even if the local cutoff has not been reached.
A missing session lock, mismatched or expired lease row, closed or broken session, unexpected non-SQL verification
failure, or reaching the local cutoff
closes admission and signals application stopping, including sync cancellation. Loss and recovery logs carry fixed
reason and stage codes, SQL error numbers if available, renewal age and attempt count; no SQL exception text.
On loss, `ProbeStage` identifies the in-flight or last unsuccessful verification attempt, or `none` if unavailable.
A host that has held authority never reconnects or reacquires. An ended reload's failed release is
reported and keeps protection until its exact release succeeds or a replacement host reconciles it. Live processing
does not sweep the pending namespace.

This is not a global writer fence. `W` bounds an individual SQL command, not the end-to-end duration of an ordinary
transaction or a sync turn. A long process pause, a discontinuity in SQL Server UTC, code that ignores cancellation,
or multi-command work already admitted can exceed the quiet period. This contract assumes one consistent database and
trusted runtime principals and operators who do not mutate the lease outside this mechanism. Do not mix it with older
writers that do not honor the lease. A writer-generation fence for all write paths is deferred (M1-F43, M3–M4).

## Write-side node safety

The node index is derived from each composition version's canonical JSON at write time.

- **Node ids are validated.** A nonempty `archetype_node_id` must be one valid node id of the path grammar (for example `at0001`, `id5`, or `openEHR-EHR-OBSERVATION.test.v1`); a value that is not, such as one containing `]`, `/` or a predicate, is rejected rather than rewritten, because it would otherwise be stored in a path that reads as a different path. A missing `archetype_node_id` is stored as the empty no-ID value. The write fails with `InvalidOperationException`, and the commit transaction rolls back, so no version, node or other row of that commit is kept.
- **Encoded size is bounded.** Each node row stores its own JSON fragment, so deeply nested data is encoded once per level. The node index rejects input longer than 33,554,432 UTF-16 code units, or encoded rows whose escaped UTF-8 size exceeds 32 MiB in total, with `InvalidOperationException` before any row is sent to SQL Server. Fragments are measured as they are escaped, in 16K-character pieces, so a payload over the limit stops promptly and a quote- or escape-heavy row that fits is stored unchanged. The limit is fixed, not configurable, and it bounds the UTF-8 payload, not process memory: rows are also held as UTF-16 text (each fragment's raw text and the final statement parameter) and the output buffer grows by doubling, so one write can transiently use a multiple of 32 MiB. Cancellation is observed while the rows are built, also before any SQL runs.
