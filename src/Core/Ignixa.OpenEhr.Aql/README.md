# Ignixa.OpenEhr.Aql

A parser for a subset of [AQL 1.1](https://specifications.openehr.org/releases/QUERY/latest/AQL.html) (the openEHR Archetype Query Language), built on [Superpower](https://github.com/datalust/superpower). It produces an immutable, positioned AST. This package only parses and checks queries; it does not translate or execute them.

## API

```csharp
AqlParseResult result = AqlParser.Parse(text);   // throws for null text; see below for defects
if (result.IsSuccess)
{
    AqlQuery query = result.Query;               // Select, From, Where, OrderBy, Limit, Offset
}
else
{
    foreach (AqlIssue issue in result.Issues)    // Kind, Message, Position (line:column), Construct
    { }
}
```

- A result always holds either a query or one or more issues, never both.
- Issue kinds:
  - `Syntax`
  - `Unsupported`: `Construct` names the feature.
  - `Semantic`
  - `LimitExceeded`
- Parsing stops at the first syntax, unsupported or limit error. A query that parses is then checked semantically, and every semantic issue is reported.
- `AqlParser.Parse` is static and thread-safe.
- Malformed input never throws; it returns issues. The one exception besides null text is a defect in the parser itself: if the grammar fails without producing an issue, `Parse` throws `InvalidOperationException` rather than reporting a syntax error about text that may be fine. No input is known to cause this.

### AST

Every node is a sealed class deriving from `AqlNode`, with a 1-based `Position`. Constructors enforce invariants and throw `ArgumentException`, so every instance is valid. Clause and expression nodes render canonical AQL from `ToString()` (`AqlQuery` itself does not). A rendered FROM parses back to the same containment tree with only the parentheses that tree needs, so legal input stays within the nesting limit when reparsed. A class with its own `CONTAINS` is grouped only when more `AND`/`OR` operands follow it; a nested chain is grouped only when it is the same operator as its parent, or an `OR` beneath `AND`. A rendered WHERE follows the same rule: it parses back to the same condition tree, with a group only around a nested `AND` or `OR` of the same operator as its parent, an `OR` beneath `AND`, and an `AND` or `OR` beneath `NOT`.

| Clause | Nodes |
| --- | --- |
| SELECT | `AqlSelect` (`Distinct`, `Top`, `Columns`), `AqlTop` (`Count`, `Direction`), `AqlColumn` (`Expression`, `Alias`, `AliasPosition`), `AqlIdentifiedPath`, `AqlAggregate` (`COUNT`/`MIN`/`MAX`/`SUM`/`AVG`, `Distinct`), `AqlFunctionCall` (`Function`, `Arguments`), any `AqlLiteral` |
| FROM | `AqlClassExpression` (`RmType`, `Variable`, `ArchetypeId`, `EhrId`, `StandardPredicate`, `VersionSelector`, `Contains`), `AqlContainmentAnd`, `AqlContainmentOr`, `AqlEhrIdPredicate` |
| WHERE | `AqlAnd`, `AqlOr` (n-ary), `AqlNot`, `AqlExists`, `AqlComparison`, `AqlFunctionComparison`, `AqlLike`, `AqlMatches`, `AqlMatchesUri`, `AqlMatchesTerminology` |
| Paths | `AqlIdentifiedPath` (`Variable`, `Predicate`, `Path`), `AqlPath`, `AqlPathSegment`, `AqlPredicate` (`ArchetypeNodeId`, `NameValue`, `Comparisons`), `AqlPredicateComparison` |
| Operands | `AqlParameter`, `AqlNodeId`, `AqlStringLiteral` (with `Temporal`), `AqlIntegerLiteral`, `AqlRealLiteral` (`decimal`), `AqlBooleanLiteral`, `AqlNullLiteral`, `AqlFunctionCall` |
| Query | `AqlQuery` (`From` is always a single `AqlClassExpression`), `ORDER BY` as `AqlOrderBy`, `Features` |

The API change is additive at the signature level: no public type, constructor signature, property type or existing enum value was removed or changed, and `AqlAggregateFunction` gains `Sum` and `Avg` after `Max`. Behaviour seen by an existing consumer is not fully compatible:

- **Dispatch on node types alone is not safe.** A consumer written against the older AST can see new constructs on nodes it already handles and silently ignore them, or match them with an existing case:
  - Existing nodes have new members: `AqlSelect.Top`, and `AqlClassExpression.StandardPredicate` and `VersionSelector`.
  - `AqlNullLiteral` derives from `AqlLiteral`. `AqlFunctionCall` is an `AqlOperand`, so it can appear wherever an operand can, such as the right side of a comparison.
  - `AqlLiteral` now implements `IAqlColumnExpression`.
  - An existing `switch` over `AqlAggregateFunction` can route `Sum` or `Avg` into a default arm.
- **The older `AqlClassExpression` constructor is narrower.** It now rejects an archetype id on `VERSION`. The parser has always rejected that form, and such a node rendered as text that did not parse back to it.

A consumer that must not mis-execute queries should check `Features` against a positive allowlist before translating (see below).

### Feature detection

`AqlQuery.Features` is an `ImmutableHashSet<AqlFeature>` of the constructs the query actually uses. It is computed structurally from the AST (lazily, once per instance), so it reflects `WithFrom` and programmatically built queries, not the original text. The walk is iterative and has no depth limit, so ASTs built deeper than the parser allows are still scanned. It visits each node instance once, so a programmatic AST that shares one subtree under several parents is scanned in time linear in its distinct nodes. The set is the supported way to decide whether a translator can handle a query. Treat it as a positive allowlist: reject the query unless every feature in the set is one you have explicitly allowed. Never use a denylist of features you know to be unsupported, because new `AqlFeature` members will be added as the grammar grows.

| Area | Features |
| --- | --- |
| SELECT | `SelectDistinct`, `ColumnAlias`, `PathColumn`, `CountStar`, `CountPath`, `CountDistinct`, `Min`, `Max`, `Sum`, `Avg`, `FunctionColumn`, `LiteralColumn`, `Top` |
| FROM | `Contains`, `ContainmentAnd`, `ContainmentOr`, `ArchetypePredicate`, `EhrIdPredicate`, `ClassPredicate` (a standard predicate on a non-VERSION class, such as `c[uid/value=$u]`), `VersionPredicate` (the same on VERSION), `Version`, `VersionedObject`, `LatestVersion`, `AllVersions` |
| WHERE | `WhereAnd`, `WhereOr`, `WhereNot`, `Exists`, `Comparison`, `PathComparison` (a path on the right), `FunctionComparison`, `Like`, `MatchesValues`, `MatchesUri`, `MatchesTerminology`, `NullLiteral` |
| Functions | `StringFunction`, `NumericFunction`, `TemporalFunction`, `TerminologyFunction`, counted wherever a call appears, nested calls included |
| Other | `OrderBy`, `Limit`, `Offset`, `EhrIdPath` (exactly `e/ehr_id/value` on an EHR variable), `EhrMetadataPath` (any other path on an EHR variable, in any clause) |

`COUNT(e)` on a bare EHR variable is `CountPath` only, not an EHR path. Composition metadata paths (`c/uid/value`, `c/context/start_time/value`) are ordinary `PathColumn`/`Comparison` uses. A literal inside a function or `MATCHES` list is not a `LiteralColumn`; `NullLiteral` marks a `NULL` anywhere.

### Visitors

Every concrete AST node implements `Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput>, TContext)`, which calls the node's own method (`VisitQuery`, `VisitComparison`, ...) and returns its result. Derive from `DefaultAqlExpressionVisitor<TContext, TOutput>` to walk the whole tree: each method visits the node's children in rendering order with the same context and returns `default`, so override only the nodes you need and call the base method to keep descending. `AqlQuery.Features` does not inherit this walk: its scanner implements `IAqlExpressionVisitor` directly with an explicit stack, so every node type must be classified there explicitly. Exception to ADR 2613 Amendment 1 rule (d): the scanner is a mutable visitor. It is private and single-use: `Scan` creates one instance per call and the instance is never shared, so concurrent scans of one tree are independent. Its mutable worklist keeps the walk stack-safe at any depth, and its visited set deduplicates shared subtrees.

The default walk is recursive. It is safe on anything `AqlParser` accepts, because the depth of a parsed AST is bounded by a constant: each nesting counter is capped at `MaxNestingDepth` and flat sequences are iterative (see Limits), but an AST built in code can be arbitrarily deeper and is not guaranteed stack-safe: do not run the default walk on untrusted programmatic trees, and keep a visitor that must handle them iterative, as the feature scan is. A node shared under several parents is visited once per parent.

### EHR id binding

`EHR e[ehr_id/value = $ehrId]` is parsed into an `AqlEhrIdPredicate`, a node separate from the archetype predicates. It holds the `ehr_id/value` path and a string literal or parameter value. A caller that scopes a query to one EHR can bind an implicit predicate:

```csharp
if (query.From.EhrId is { } explicitEhrId)
{
    // WithEhrId would replace the author's filter; refuse rather than silently widen or redirect the query.
    throw new InvalidOperationException(
        $"Query already filters by EHR id at {explicitEhrId.Position}; refusing to bind an implicit EHR id.");
}

AqlEhrIdPredicate ehrId = AqlEhrIdPredicate.Implicit(new AqlParameter("ehrId", AqlPosition.None));
AqlQuery scoped = query.From.RmType == "EHR"
    ? query.WithFrom(query.From.WithEhrId(ehrId))
    : query.WithFrom(new AqlClassExpression("EHR", null, null, ehrId, query.From, AqlPosition.None));
```

Implicit predicates have `IsImplicit = true` and `Position = AqlPosition.None`.

**`WithEhrId` replaces any existing predicate.** Without the guard above, binding over an explicit `EHR e[ehr_id/value = ...]` would discard the author's filter. A caller that must accept such queries instead keeps both and enforces both: the explicit value must equal the bound EHR id, otherwise the result is empty. This package does not combine the two for you.

## Supported subset

- **SELECT**
  - `[DISTINCT] [TOP n [FORWARD|BACKWARD]]`
  - Identified paths with optional `AS alias`
  - `COUNT(*)`, `COUNT([DISTINCT] path)`, `MIN(path)`, `MAX(path)`, `SUM(path)`, `AVG(path)`; `DISTINCT` inside an aggregate is accepted only in `COUNT`
  - Built-in function calls, nested up to `MaxNestingDepth` levels per column (see Limits)
  - Literals, `NULL` included
- **Functions** (names are case-insensitive; the parser checks the name and arity)
  - String: `LENGTH(s)`, `CONTAINS(s, sub)`, `POSITION(sub, s)`, `SUBSTRING(s, start[, length])`, `CONCAT(s, ...)` (1 or more), `CONCAT_WS(sep, s, ...)` (2 or more)
  - Numeric: `ABS(x)`, `MOD(x, y)`, `CEIL(x)`, `FLOOR(x)`, `ROUND(x[, digits])`
  - Temporal, no arguments: `CURRENT_DATE()`, `CURRENT_TIME()`, `CURRENT_DATE_TIME()`, `NOW()`, `CURRENT_TIMEZONE()`
  - `TERMINOLOGY(operation, service_api, params)`: exactly three strings or parameters
  - Arguments are literals, parameters, identified paths or nested calls. Each call counts one level towards `MaxNestingDepth`. In WHERE that count is shared with parentheses and `NOT`; in SELECT it is the call chain of one column.
- **FROM**
  - A single root class with an optional variable.
  - The root's predicate depends on its type:
    - EHR: only `[ehr_id/value = 'id' | $p]`
    - VERSION: `[LATEST_VERSION]`, `[ALL_VERSIONS]`, or a standard predicate on its own attributes (`[commit_audit/time_committed/value > $t]`)
    - Other classes: an archetype id or `$p`, either as the shorthand `[openEHR-EHR-COMPOSITION.triage.v1]` or as exactly `[archetype_node_id = openEHR-EHR-COMPOSITION.triage.v1 | 'openEHR-EHR-COMPOSITION.triage.v1' | $p]`. The standard form is normalised to the shorthand, positioned at its value. Alternatively, a standard predicate of comparisons that never names `archetype_node_id`, such as `[uid/value = $uid]`.
  - Below the root: `CONTAINS` with `AND`, `OR` and parentheses.
  - `VERSION` and `VERSIONED_OBJECT` anywhere in the containment tree.
  - `AqlClassExpression` enforces the same rules when built: each class carries at most one predicate form, and only one its type allows, so every class it accepts renders back to an equivalent parse.
- **WHERE**
  - `AND`, `OR`, `NOT`, parentheses, `EXISTS path`
  - Comparisons `= != < <= > >=`, with a literal (`NULL` included), parameter, path or function call on the right
  - A function call on the left of a comparison (`LENGTH(c/name/value) > 3`)
  - `LIKE 'pattern' | $p`
  - `MATCHES {literal | $p, ...}`
  - `MATCHES {uri}`: a single absolute URI such as `{terminology://snomed-ct/hierarchy?rootConceptId=50043002}`, kept verbatim; a `%` must start a valid escape
  - `MATCHES TERMINOLOGY(...)`, or a `MATCHES {...}` list holding one or more `TERMINOLOGY(...)` calls among literals and parameters
- **Path predicates**
  - `[at0001]`, `[id3.1]`, an archetype id or `[$p]`
  - The standard form `archetype_node_id = at0001`, with an unquoted node id or archetype id, is normalised to the shorthand and positioned at its value, whichever `and` conjunct it appears in; the node id then renders first. A predicate constrains the archetype node id at most once, in either order: the shorthand and every plain-path `archetype_node_id = value` equality each count as one, whether the value is an unquoted node id, a quoted string, a `$parameter`, a number or a boolean, so a second one is rejected as unsupported rather than dropped or kept, positioned at its value (`[archetype_node_id='x' and archetype_node_id=at0001]`, `[archetype_node_id=5 and archetype_node_id=6]`, `[at0001 and archetype_node_id=true]`, `[at0001 and archetype_node_id=$p]`). A lone numeric or boolean equality (`[archetype_node_id=5]`) is accepted and renders unchanged, as an ordinary comparison. Another operator (`archetype_node_id!='x'`, `archetype_node_id>5`) and a longer path (`name/archetype_node_id='x'`) are not node id constraints, so they are accepted beside a node id and repeatable. A bare name is reported as an unquoted value. `AqlPredicate` enforces the same single constraint when built.
  - Optionally followed by `, 'name'` or `, $name` (shorthand only)
  - Then `and path op value`, repeated as needed
  - Or comparisons only: `[path op value (and path op value)*]`. Any segment of a comparison path, the first included, may carry its own predicate, e.g. `[items[at0042]/value = 1]`.
- **Literals**
  - Strings in `'…'` or `"…"`, with `\'`, `\"` and `\\` escapes
  - Integers (`long`), reals (`decimal`, held exactly) and booleans. Scientific notation (`1e5`, `2.5E-3`, `-.5e+2`) always produces an `AqlRealLiteral`, even for integral values. A leading dot is accepted only with a complete exponent.
  - Dates and times are strings; `AqlStringLiteral.Temporal` classifies ISO 8601 date, time and date-time shapes without changing the literal text. Dates and date-time date parts must be valid Gregorian calendar dates. Time and date-time shapes allow leap-second `:60`, but not `:61` or `24:00:00`.
- **ORDER BY** `path [ASC|ASCENDING|DESC|DESCENDING]`
- **LIMIT** `n [OFFSET m]`. Both counts require integer syntax: `n >= 1` and `m >= 0` ([AQL 1.1 §3.13.6.1](https://specifications.openehr.org/releases/QUERY/Release-1.1.0/AQL.html#_limit_syntax)). `TOP` also requires a positive integer count. `TOP` and `LIMIT` cannot be combined; the query is rejected at `LIMIT`.
- **Other syntax**
  - Keywords and RM types are case-insensitive. RM types are normalised to upper case.
  - Variables keep their case and resolve case-insensitively.
  - `--` starts a line comment.

### Interpretation

- `CONTAINS` takes the entire `AND`/`OR` expression to its right. Use parentheses to limit its scope. In `A CONTAINS B AND C`, `A` contains both `B` and `C`.
- `NOT` binds more tightly than `AND`, and `AND` more tightly than `OR`, in both WHERE and CONTAINS.
- Chains of the same operator are flattened into one n-ary node. Parenthesised groups stay nested.
- ORDER BY takes paths over FROM variables. SELECT aliases are not accepted there.
- Explicit SELECT aliases must be unique. This is our reading of the specification prose only, not of its grammar. Comparison is case-sensitive, so `AS a` and `AS A` coexist, unlike FROM variables; each repeat is a `Semantic` issue at the repeated alias name. Columns without `AS` are not aliases and are never compared.
- Attribute names in paths may be reserved words.
- `TOP` is deprecated in AQL 1.1 in favour of `LIMIT`, so the parser accepts either but not both. `FORWARD`/`BACKWARD` after `TOP n` is a direction unless it is followed by `/`, `[`, `,`, `AS` or `FROM`; in those cases it is the first column's variable. `DISTINCT` comes before `TOP`.
- The `[LATEST_VERSION]` and `[ALL_VERSIONS]` VERSION selectors follow the specification's examples; its prose does not define them as grammar. Neither word is reserved.
- `CONCAT_WS` requires a separator and at least one value. `TERMINOLOGY` arguments must be strings or parameters, because the specification defines them as service parameters rather than data.
- A `MATCHES` URI is recognised only as the sole item in the braces, and extends to the next whitespace or `}`, so a comma written directly after it becomes part of the URI. In that position, if the first raw run (up to whitespace, `}`, a comma, a quote or a parenthesis) holds `:` or `/` and the text is not a valid URI, the issue is a fixed syntax message at its start that does not repeat the text. This covers relative references, bad schemes and bad percent escapes. Other messages in later list items can still name the offending token. A complete literal followed by `--` always wins over URI recognition: see [Differences from the previous parser](#differences-from-the-previous-parser).

### CNF conformance corpus

- The tests parse every `*.json` fixture under `vendor/openehr-cnf-robot/robot/_resources/test_data_sets/query/aql_queries_valid`. Today there is one, `get_time_from_ehr.json`.
- Separately, they parse the 22 inline queries in `vendor/openehr-cnf-robot/robot/_resources/keywords/aql_query_keywords.robot`, after substituting robot variables. These include TOP, composition `uid/value` class predicates and EHR metadata paths.
- One inline query is deliberately excluded: it uses `TIMEWINDOW`, which AQL 1.1 removed, so it is reported as a syntax error.
- Every corpus query that parses (the JSON fixture and the other 21 inline queries) is also compared structurally against the previous parser's AST: see [Differences from the previous parser](#differences-from-the-previous-parser).

### Unsupported (reported as `Unsupported` with `Construct`)

- Parameters as SELECT columns
- Functions in `ORDER BY`, `EXISTS` or aggregate arguments; aggregates in WHERE or inside function arguments; functions other than the built-ins listed above
- A function on the left of `LIKE` or `MATCHES`
- `NOT CONTAINS`
- Multiple FROM roots
- EHR below the FROM root
- EHR predicates other than `ehr_id/value`
- An archetype id predicate on `VERSION`, and `[LATEST_VERSION]`/`[ALL_VERSIONS]` on any class other than `VERSION`
- Class predicates that mention `archetype_node_id` but are not exactly one archetype id equality: other operators, extra `and` comparisons, longer paths, or non-archetype-id values
- `OR` in predicates
- More than one archetype node id constraint in a predicate
- Coded-term name predicates
- Paths or unquoted values inside predicates
- Real literals a `decimal` cannot hold without rounding: more than 28 significant fractional digits, or a significand of 2^96 or more. These are rejected rather than silently rounded; trailing fractional zeros do not count.
- Scientific literals outside the exact range or precision of `decimal` are rejected with a fixed issue at the start of the literal, including its minus sign. The literal is judged before the parser reads the following token, so this issue (like the over-precise plain real issue) takes precedence over a later illegal token. An `e` or `E` without digits after its optional sign does not form an exponent.

### Rejected as syntax errors

- `TOP` combined with `LIMIT`
- Non-integer `TOP`, `LIMIT` or `OFFSET` counts, including scientific notation even when its value is integral
- A function used as a bare boolean condition (`WHERE TERMINOLOGY(...)`), which needs a comparison operator
- `TERMINOLOGY` arguments that are not strings or parameters; a function with the wrong number of arguments
- `NULL` as a `LIKE` pattern
- Arithmetic operators (`+ - * /`) in expressions
- `TIMEWINDOW`, which AQL 1.1 removed

### Parsed but refused by the SQL Server executor

This package does not execute queries. `SqlServerAqlExecutor` answers `NotSupported` for these constructs, although they parse; the in-memory data layer executes no AQL at all. The main limits are:

- An aggregate beside a non-aggregate path column (implicit grouping)
- A path compared with another path (`WHERE c/name/value = o/name/value`); the right side must be a literal, a parameter or a supported function
- Remote terminology expansion (`TERMINOLOGY(...)` and URIs in `MATCHES`)
- Whole `EHR`, `VERSION` and `VERSIONED_OBJECT` projections, and a repeated attribute selected whole
- Independent repeated projection branches, and multivalued traversal without a predicate
- Class predicates on `EHR_STATUS`, scalar paths inside its `other_details`, and predicates on `FOLDER` or `CONTAINS` below it
- `ORDER BY`, `MIN` and `MAX` over `DV_DATE`, `DV_TIME`, `DV_DURATION` and partial `DV_DATE_TIME` values
- Date-only (`'2026-01-01'`) and time-only (`'10:00:00'`) literals compared with a path or listed in `MATCHES`, whatever the path, `DV_DATE` included. Other string literals are compared by the stored value's type
- A string that is not an exact instant, such as an offset-less date-time (`'2026-01-01T10:00:00'`) or a compact date (`'20260101'`), compared with a path that can only hold a `DV_DATE_TIME`
- Numbers in comparisons with a magnitude of `10^20` or more, or with nonzero digits after the 18th decimal place, stored numbers in exponent notation (`1e2`), and an `AVG` whose exact mean needs more than 18 decimal places
- `DISTINCT`, `ORDER BY`, comparisons and value aggregates over whole objects

The exact rules are in the SQL Server data layer README: [AQL execution](../../DataLayer/Ignixa.OpenEhr.DataLayer.SqlServer/README.md#aql-execution) and [Whole objects](../../DataLayer/Ignixa.OpenEhr.DataLayer.SqlServer/README.md#whole-objects).

## Architecture

`AqlParser.Parse` checks for null and the length limit, then runs three stages:

1. **Tokenizer** (`AqlTokenizer`). Reads the whole text eagerly into Superpower tokens. It knows just enough context to read a `MATCHES` URI or a predicate head, and it never fails: malformed text becomes an invalid token, tokenizing stops there, and the grammar reports it only when it becomes the current token, so earlier problems keep their priority.
2. **Grammar** (`AqlGrammar`, split by clause across the `AqlGrammar.*.cs` partial files). A predictive `TokenListParser` grammar. Each branch is chosen from the current token and at most one token of lookahead and is then committed to. After commitment a failure is an AQL issue, never a retry of another production. Repetitions (lists, paths, `AND`/`OR` chains) are iterative and always consume input, and there is no wide `Try`, so the parser does not speculatively re-parse text. Nesting depth is passed down the recursive edges.
3. **Semantic check** (`AqlSemantics`). Runs only on a query that parsed.

The tokenizer, grammar and semantic checks are internal. The public surface is `AqlParser`, the AST, `AqlParseResult` and `AqlIssue`.

## Limits

| Limit | Value | Applies to |
| --- | --- | --- |
| `AqlParser.MaxQueryLength` | 65,536 UTF-16 code units | The whole query text |
| `AqlParser.MaxNestingDepth` | 32 levels | FROM: parentheses and `CONTAINS` combined (its own counter) |
| `AqlParser.MaxNestingDepth` | 32 levels | WHERE: parentheses, `NOT` and function calls combined, including those in `MATCHES` (its own counter) |
| `AqlParser.MaxNestingDepth` | 32 levels | SELECT: function calls nested in one column (its own counter) |
| `AqlParser.MaxNestingDepth` | 32 levels | Predicates nested inside predicate paths, counted from each identified path and independent of the other three; a FROM class predicate is the first level |

- The four nesting counters are independent: each starts at zero and none is added to another, so a query may reach the cap in each of them at once.
- Exceeding any limit returns a `LimitExceeded` issue rather than overflowing the stack.
- Separately from the depth counters, the parser checks the calling thread's remaining stack each time it enters a nesting level (`RuntimeHelpers.EnsureSufficientExecutionStack`). If too little remains, `Parse` returns one `LimitExceeded` issue with the fixed message `Nesting exceeds the available stack.`, positioned at the token that opened the level. The issue does not echo the query. The threshold belongs to the .NET runtime and is not configurable here, so a query within the depth limits can still be refused when it is parsed on an already deep stack.
- The test suite guards allocation: parsing a flat list of about 32,700 items (just under the length limit) must stay under a fixed 32 MiB ceiling. That is a regression guard against per-item parser construction, not a performance claim.
- `AND`/`OR` chains, paths, column lists and `MATCHES` lists are parsed iteratively into flat arrays, so their length does not add to any depth counter. The counters are independent, so a query that combines constructs (for example parentheses in WHERE, nested functions in SELECT and nested predicates) can build an AST deeper than 32 levels. Its depth is still bounded by a constant, but not by `MaxNestingDepth` alone. Downstream recursive visitors need no extra guard for parsed queries.
- `ToString()` normalises spacing (`c/a=1` renders as `c/a = 1`), so the rendering of a query at exactly `MaxQueryLength` can be longer than the limit. Parsing that rendering back returns `LimitExceeded`. A rendering is not guaranteed to reparse when it is near the limit.
- A `MATCHES` URI must be absolute: a scheme, `:`, then at least one character that is not whitespace or `}`. Every `%` must start a two-digit hex escape (`%41`). A relative reference or a bad escape is not accepted: the parser reports one fixed syntax issue at the start of the URI and the `AqlMatchesUri` constructor throws a fixed `ArgumentException`. Neither message repeats the rejected text.
- `VERSION v[archetype_node_id='…']` and `VERSION v[data/archetype_node_id='…']` stay `Unsupported` (`VERSION archetype predicate`). The grammar is not widened to accept them.

## Differences from the previous parser

An earlier, independent hand-written parser was replaced by the Superpower grammar. Before it was retired, the two were compared on 103 differential tests, including 40,000 seeded inputs, comparing ASTs, values, positions, rendering, feature sets and ordered issues. The legacy parser is preserved at commit `ea00221b1ab23ae5c460bd03fecac03a7001f19e67dbd8a77b056628dd81fbb2`. The retained `ParserVectorTests` and `CnfCorpusTests` pin rendered queries and diagnostic outcomes. Every input among them that parses is also compared with a canonical structural dump (`AqlStructure`): concrete node types, positions, scalar values, ordered children and sorted features. The inputs are the 17 successful vectors, 7 successful boundary inputs and 22 corpus queries. The expected dumps in `LegacyParserStructures` were generated by the legacy parser at that commit, never by the current one, and its header gives the regeneration procedure. The three dumps of more than 200 lines (the 10,000-item and 3,000-operand boundaries) are compared by SHA-256 digest and line count. The nine F18 list inputs (`TRUE`, `FALSE` or `NULL` followed by a URI-shaped comment, and five other values whose result is unchanged) are compared with the legacy parse of the same text with the comment removed. The comment ends line 1, so every recorded position is unchanged.

The original differential run found differences at the first-item `MATCHES` comment boundary. The current parser also accepts exact scientific values where the legacy parser rejected exponents. A complete scientific token before `--` ends the first item lexically, even when the value itself is inexact and will be rejected. The positions below follow the prefix `SELECT c FROM COMPOSITION c WHERE c/a MATCHES {`, so the first item is at 1:48.

| Class | Input (after the prefix) | Legacy result | Current result |
| --- | --- | --- | --- |
| `TRUE`, `FALSE` or `NULL`, then a URI-shaped comment, with `}` on the next line | `TRUE--note:x` newline `}` | `AqlMatchesUri` holding the whole run, because the run is a valid URI whose scheme is `TRUE` | `AqlMatches` holding the boolean or null |
| The same, with a comma on the next line | `TRUE--note:x` newline `, $second}` | Syntax: `Expected '}', found ','.` | A two-item list; the second item is at 2:3 |
| The comment swallows `}` on the same line | `TRUE--note:x}` | `AqlMatchesUri` | Syntax `Expected '}', found end of query.` at 1:61 (`FALSE`: 1:62; `NULL`: 1:61) |
| No complete value before `--`, malformed URI-like run | `private--note/path`, `a--b:x%ZZ`, `$--note:x`, `1.--note:x`, `9223372036854775808--note/x` | Syntax that echoed an identifier, or named a missing parameter name, a stray dot or an out-of-range integer | One fixed Syntax at 1:48 with no construct: `A MATCHES URI is absolute: a scheme, ':', then text without whitespace or '}', with each '%' starting two hex digits.` |
| A plain real with a nonzero 29th fractional digit before `--` | `0.00000000000000000000000000001--note:x` newline `}` | `Unsupported` (`real literal beyond decimal precision`) | The same fixed URI Syntax at 1:48 |
| A complete, exact scientific literal before `--` | `1e3--note:x` newline `}` | `Unsupported` (`exponent notation`) | `AqlMatches` holding an `AqlRealLiteral` equal to `1000.0` |
| A complete, inexact scientific literal before `--` | `1e-29--note:x` newline `}` | `Unsupported` (`exponent notation`) | `Unsupported` with the fixed exactness diagnostic at 1:48, not a URI error |

Unchanged: a complete legal plain number, parameter or quoted string before `--` (`1--note:/x`, `$p--note/x`) was never a URI, because a URI scheme starts with a letter, and still admits a comment; a valid URI with an internal `--` that does not follow a complete literal prefix (`a--b:x%20`, `http://a--b/c`, `trueX--y:z`) is still a URI; and a URI-shaped comment at the end of the query gets no special handling.

## Provenance and licence

The parser is MIT licensed with the rest of this repository. It was written from the prose of the openEHR AQL 1.1 specification. The openEHR ANTLR grammar (CC BY-SA) was neither consulted nor copied, and none of it is included. All test queries are original.
