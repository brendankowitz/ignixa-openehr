---
title: AQL
description: The hand-written AQL 1.1 subset parser and its immutable AST.
---

`Ignixa.OpenEhr.Aql` parses a subset of [AQL 1.1](https://specifications.openehr.org/releases/QUERY/latest/AQL.html), the
openEHR Archetype Query Language, into an immutable, positioned AST. Contract: C-AQL@1.

Full reference: [Ignixa.OpenEhr.Aql README](/ignixa-openehr/reference/aql/).

:::note[Parsing here, execution in the server]
This library parses and checks queries; it does not translate or execute them. The server executes them: the SQL
Server data layer compiles the AST to SQL over its node index (`SqlServerAqlExecutor`), and the in-memory store executes
no AQL. See [Execution](#execution) and the server's [AQL endpoints](/ignixa-openehr/server/rest-api/#aql-queries).
:::

## API

```csharp
AqlParseResult result = AqlParser.Parse(text);   // throws only for null text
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

- A result holds either a query or one or more issues, never both.
- Issue kinds are `Syntax`, `Unsupported` (with `Construct` naming the feature), `Semantic` and `LimitExceeded`.
- Parsing stops at the first syntax, unsupported or limit error. A query that parses is then checked semantically, and
  every semantic issue is reported.
- `AqlParser.Parse` is static and thread-safe.

## AST

Concrete nodes derive from `AqlNode`, with a 1-based `Position`. Constructors enforce invariants. Clause and expression
nodes render canonical AQL from `ToString()`. The table lists common nodes; see the [reference](/ignixa-openehr/reference/aql/)
for the full model.

| Clause | Nodes |
| --- | --- |
| SELECT | `AqlSelect`, `AqlColumn`, `AqlIdentifiedPath`, `AqlAggregate` |
| FROM | `AqlClassExpression`, `AqlContainmentAnd`, `AqlContainmentOr`, `AqlEhrIdPredicate` |
| WHERE | `AqlAnd`, `AqlOr`, `AqlNot`, `AqlExists`, `AqlComparison`, `AqlLike`, `AqlMatches` |
| Paths | `AqlIdentifiedPath`, `AqlPath`, `AqlPathSegment`, `AqlPredicate`, `AqlPredicateComparison` |
| Operands | `AqlParameter`, `AqlNodeId`, `AqlStringLiteral`, `AqlIntegerLiteral`, `AqlRealLiteral`, `AqlBooleanLiteral` |

Parameters (`$name`) are AST nodes. A caller that scopes a query to one EHR can bind an implicit `ehr_id` predicate with
`AqlEhrIdPredicate.Implicit(...)`. Only an `EHR` class takes an `ehr_id` predicate (the `AqlClassExpression` constructor
throws otherwise), and a valid query's root may be another class, so check the root type: bind on an `EHR` root with
`WithEhrId`, and wrap any other root in an `EHR` containment. `WithEhrId` replaces any existing predicate, so first
refuse a query that already filters by EHR id rather than silently discarding the author's filter. From the package
README:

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

## Supported subset

| Clause | Supported |
| --- | --- |
| SELECT | `DISTINCT`, `TOP`; identified paths with optional aliases, literals, built-in function calls, and `COUNT`, `MIN`, `MAX`, `SUM`, `AVG` |
| FROM | One root class; class predicates that depend on the class (for example, an archetype ID, `[$p]`, or a comparison such as `[uid/value=$u]` on `COMPOSITION`); `CONTAINS` with `AND`, `OR` and parentheses; `VERSION` and `VERSIONED_OBJECT`, including version selectors on `VERSION` |
| WHERE | `AND`, `OR`, `NOT`, parentheses, `EXISTS`; comparisons including supported function calls; `LIKE`; `MATCHES` with lists, a URI, or `TERMINOLOGY(...)` |
| Path predicates | Node ids, archetype ids and `$p`, optionally with a name; `and path op value` comparisons |
| Literals | Strings, integers (`long`), decimals (`decimal`, held exactly), booleans and `NULL`; dates and times as classified strings |
| ORDER BY | `path [ASC\|ASCENDING\|DESC\|DESCENDING]` |
| LIMIT | `n [OFFSET m]` |

The parser rejects constructs such as `NOT CONTAINS`, multiple FROM roots, `OR` in path predicates, and real literals
a `decimal` cannot hold exactly. Scientific literals such as
`1e3` and `.5e-2` parse as reals only when exactly representable. `LIMIT` and `OFFSET` require integer syntax,
with minima of 1 and 0 respectively ([AQL 1.1 §3.13.6.1](https://specifications.openehr.org/releases/QUERY/Release-1.1.0/AQL.html#_limit_syntax)).
The [reference page](/ignixa-openehr/reference/aql/) has the complete list and the precedence rules.

## Limits

The parser is LL(1) recursive descent with no backtracking, so parse time is linear in the input.

| Limit | Value |
| --- | --- |
| `AqlParser.MaxQueryLength` | 65,536 UTF-16 code units |
| `AqlParser.MaxNestingDepth` | 32 levels of parentheses, `NOT` and `CONTAINS`; 32 levels of predicates nested in predicate paths, counted separately |

Exceeding a limit returns a `LimitExceeded` issue rather than overflowing the stack. The server's `/query/aql` endpoints
bound the query text further, to `OpenEhr:Api:Aql:MaxQueryLength` characters (16,384 by default).

## Execution

The Domain port `IAqlExecutor` executes a parsed query for one tenant. The server binds the implementation of the
configured storage provider:

| Store | Executor | Outcome |
| --- | --- | --- |
| SQL Server | `SqlServerAqlExecutor` | Compiles the AST to SQL over the node index and runs it. |
| In-memory | `InMemoryAqlExecutor` | Executes nothing: every query is `NotSupported` with scope `Store`, which the server answers with 501. |

`SqlServerAqlExecutor` queries only the tenant's currently queryable EHRs, even for historical versions. Ordinary
composition containment selects latest live versions; version containment supports historical queries. SQL Server also
supports selected `EHR_STATUS` paths, exact `SUM` and `AVG` within its numeric limits, and scalar string, numeric, and
temporal functions.

SQL Server supports [whole-object projections](/ignixa-openehr/server/rest-api/#whole-objects-in-sql-server-aql)
for stored RM objects, including FOLDER, and abstract containment over concrete stored classes. It can select a
whole object while ordering by a scalar path. A whole EHR, VERSION, VERSIONED_OBJECT or repeated attribute
is not a supported projection.

Structured composition values such as `c/context` and DV_QUANTITY can be selected as JSON. Where structured
`DISTINCT` and `COUNT(DISTINCT ...)` are supported, they identify duplicates by identical stored JSON text.
Whole DV_DATE_TIME ordering uses the instant for statically typed composition and FOLDER paths,
VERSION's `v/commit_audit/time_committed`, and EHR's `e/time_created`, not for EHR_STATUS paths.
Composition paths and those VERSION and EHR paths also support this order with `DISTINCT`.
A mixed or open composition sort refuses if any matched row
holds an object or array, even outside the requested page. See the [REST API query rules](/ignixa-openehr/server/rest-api/#whole-objects-in-sql-server-aql)
for document path restrictions. For other structured operations, use a supported scalar path such as
`c/context/start_time/value` or a composition quantity's `/magnitude`.

Starting with schema `0007`, generic `VERSION` and `VERSIONED_OBJECT` queries that do not restrict the object class
also include EHR directory metadata within the same tenant and EHR scope. Counts from those queries can rise as
directories and their versions are added. Queries restricted to `COMPOSITION` or `EHR_STATUS` are unchanged.
FOLDER can be selected as a versioned root; nested folders are not indexed for `CONTAINS`.

SQL Server supports comparison predicates such as `COMPOSITION[uid/value=$u]`, where the UID is the version UID.
For classes other than `EHR`, `VERSION`, and `VERSIONED_OBJECT`, it refuses standard class comparisons unless the
class is `COMPOSITION` and all comparison paths are `uid/value`.

It executes less than the parser accepts: for example, remote terminology expansion is not supported. Other constructs
it refuses as `NotSupported` (answered 400 by the server) include
unknown attributes, traversal of a multivalued attribute without a predicate, independent repeated projection branches,
and ordering of partial dates, times and durations. Text
comparisons and ordering are ordinal; `DV_DATE_TIME` values with an offset order chronologically, and compare
by instant with a string literal or parameter. `DV_DATE`, `DV_TIME` and `DV_DURATION` compare with one by value. Numbers compare as
exact decimals within fixed bounds. Before compiling, it checks static shape budgets (containment nodes, joins, projected
paths, predicate terms); after, it caps the rows and bytes returned and never truncates a result. The limits and their
defaults are on the [REST API](/ignixa-openehr/server/rest-api/#aql-limits) page; the full semantics are in the
[SQL Server data layer reference](/ignixa-openehr/reference/sqlserver/).

## Register and run a stored query

Use a fresh SQL Server-backed development deployment from [Getting Started](/ignixa-openehr/getting-started/) with
schema `0006` or later and `OpenEhr:Api:Aql:Enabled=true`. That deployment uses `LocalDemo`; for a JWT deployment, include the
tenant's bearer token on both calls. Adjust `BASE` if you changed the port or tenant.

```bash
BASE=http://localhost:18080/tenant/1/openehr/v1
curl -fsS -i -X PUT "$BASE/definition/query/org.example::composition_count/1.0.0" \
  -H 'Content-Type: text/plain' \
  --data-binary 'SELECT COUNT(*) AS composition_count FROM EHR e CONTAINS COMPOSITION c'
curl -fsS "$BASE/query/org.example::composition_count/1.0.0"
```

The PUT returns `200` with a `Location` for the saved definition. The GET returns a JSON result set with a
`composition_count` column and one row (`[[0]]` if the tenant has no live compositions in queryable EHRs). Registering
the same exact name and version again returns `409`; use a new version to register a changed query.

## Provenance

The parser was written by hand from the prose of the AQL 1.1 specification. The openEHR ANTLR grammar (CC BY-SA) was
neither consulted nor copied, so the library is MIT licensed with the rest of the repository.
