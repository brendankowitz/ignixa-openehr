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

Every node is a sealed class deriving from `AqlNode`, with a 1-based `Position`. Constructors enforce invariants, so
every instance is valid. Clause and expression nodes render canonical AQL from `ToString()`.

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
| SELECT | `DISTINCT`; identified paths with `AS alias`; `COUNT(*)`, `COUNT([DISTINCT] path)`, `MIN(path)`, `MAX(path)` |
| FROM | One root class with an optional variable; `EHR` with only an `ehr_id/value` predicate; other classes with an archetype id or `$p`; `CONTAINS` with `AND`, `OR` and parentheses |
| WHERE | `AND`, `OR`, `NOT`, parentheses, `EXISTS`; `= != < <= > >=`; `LIKE`; `MATCHES {...}` |
| Path predicates | Node ids, archetype ids and `$p`, optionally with a name; `and path op value` comparisons |
| Literals | Strings, integers (`long`), decimals (`decimal`, held exactly), booleans; dates and times as classified strings |
| ORDER BY | `path [ASC\|ASCENDING\|DESC\|DESCENDING]` |
| LIMIT | `n [OFFSET m]` |

Rejected as `Unsupported`, naming the construct: `TOP`, functions other than `COUNT`/`MIN`/`MAX` (including
`TERMINOLOGY()`), non-path columns, `VERSION` containment, `NOT CONTAINS`, multiple FROM roots, `OR` in predicates, the
`NULL` literal, URIs in `MATCHES`, and real literals a `decimal` cannot hold exactly. Scientific literals such as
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

`SqlServerAqlExecutor` queries only the tenant's queryable EHRs and the latest live version of each composition. It
executes less than the parser accepts. Among the constructs it refuses as `NotSupported` (answered 400 by the server):
projections of a whole LOCATABLE or container, unknown attributes, traversal of a multivalued attribute without a
predicate, independent repeated projection branches, and ordering of partial dates, times and durations. Text
comparisons and ordering are ordinal; `DV_DATE_TIME` values with an offset order chronologically. Numbers compare as
exact decimals within fixed bounds. Before compiling, it checks static shape budgets (containment nodes, joins, projected
paths, predicate terms); after, it caps the rows and bytes returned and never truncates a result. The limits and their
defaults are on the [REST API](/ignixa-openehr/server/rest-api/#aql-limits) page; the full semantics are in the
[SQL Server data layer reference](/ignixa-openehr/reference/sqlserver/).

## Provenance

The parser was written by hand from the prose of the AQL 1.1 specification. The openEHR ANTLR grammar (CC BY-SA) was
neither consulted nor copied, so the library is MIT licensed with the rest of the repository.
