# Ignixa.OpenEhr.Aql

A hand-written parser for a subset of [AQL 1.1](https://specifications.openehr.org/releases/QUERY/latest/AQL.html) (the openEHR Archetype Query Language). It produces an immutable, positioned AST. This package only parses and checks queries; it does not translate or execute them.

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

- A result always holds either a query or one or more issues, never both.
- Issue kinds:
  - `Syntax`
  - `Unsupported`: `Construct` names the feature.
  - `Semantic`
  - `LimitExceeded`
- Parsing stops at the first syntax, unsupported or limit error. A query that parses is then checked semantically, and every semantic issue is reported.
- `AqlParser.Parse` is static and thread-safe.

### AST

Every node is a sealed class deriving from `AqlNode`, with a 1-based `Position`. Constructors enforce invariants and throw `ArgumentException`, so every instance is valid. Clause and expression nodes render canonical AQL from `ToString()` (`AqlQuery` itself does not). A rendered FROM parses back to the same containment tree with only the parentheses that tree needs, so legal input stays within the nesting limit when reparsed. A class with its own `CONTAINS` is grouped only when more `AND`/`OR` operands follow it; a nested chain is grouped only when it is the same operator as its parent, or an `OR` beneath `AND`. A rendered WHERE follows the same rule: it parses back to the same condition tree, with a group only around a nested `AND` or `OR` of the same operator as its parent, an `OR` beneath `AND`, and an `AND` or `OR` beneath `NOT`.

| Clause | Nodes |
| --- | --- |
| SELECT | `AqlSelect` (`Distinct`, `Columns`), `AqlColumn` (`Expression`, `Alias`, `AliasPosition`), `AqlIdentifiedPath`, `AqlAggregate` (`COUNT`/`MIN`/`MAX`, `Distinct`) |
| FROM | `AqlClassExpression` (`RmType`, `Variable`, `ArchetypeId`, `EhrId`, `Contains`), `AqlContainmentAnd`, `AqlContainmentOr`, `AqlEhrIdPredicate` |
| WHERE | `AqlAnd`, `AqlOr` (n-ary), `AqlNot`, `AqlExists`, `AqlComparison`, `AqlLike`, `AqlMatches` |
| Paths | `AqlIdentifiedPath` (`Variable`, `Predicate`, `Path`), `AqlPath`, `AqlPathSegment`, `AqlPredicate` (`ArchetypeNodeId`, `NameValue`, `Comparisons`), `AqlPredicateComparison` |
| Operands | `AqlParameter`, `AqlNodeId`, `AqlStringLiteral` (with `Temporal`), `AqlIntegerLiteral`, `AqlRealLiteral` (`decimal`), `AqlBooleanLiteral` |
| Query | `AqlQuery` (`From` is always a single `AqlClassExpression`), `ORDER BY` as `AqlOrderBy` |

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
  - `[DISTINCT]`
  - Identified paths with optional `AS alias`
  - `COUNT(*)`, `COUNT([DISTINCT] path)`, `MIN(path)`, `MAX(path)`
- **FROM**
  - A single root class with an optional variable.
  - The root's predicate depends on its type:
    - EHR: only `[ehr_id/value = 'id' | $p]`
    - Other classes: an archetype id or `$p`, either as the shorthand `[openEHR-EHR-COMPOSITION.triage.v1]` or as exactly `[archetype_node_id = openEHR-EHR-COMPOSITION.triage.v1 | 'openEHR-EHR-COMPOSITION.triage.v1' | $p]`. The standard form is normalised to the shorthand, positioned at its value.
  - Below the root: `CONTAINS` with `AND`, `OR` and parentheses.
- **WHERE**
  - `AND`, `OR`, `NOT`, parentheses, `EXISTS path`
  - Comparisons `= != < <= > >=`, with a literal, parameter or path on the right
  - `LIKE 'pattern' | $p`
  - `MATCHES {literal | $p, ...}`
- **Path predicates**
  - `[at0001]`, `[id3.1]`, an archetype id or `[$p]`
  - The standard form `archetype_node_id = at0001`, with an unquoted node id or archetype id, is normalised to the shorthand and positioned at its value, whichever `and` conjunct it appears in; the node id then renders first. A predicate constrains the archetype node id at most once, in either order: the shorthand and every plain-path `archetype_node_id = value` equality each count as one, whether the value is an unquoted node id, a quoted string, a `$parameter`, a number or a boolean, so a second one is rejected as unsupported rather than dropped or kept, positioned at its value (`[archetype_node_id='x' and archetype_node_id=at0001]`, `[archetype_node_id=5 and archetype_node_id=6]`, `[at0001 and archetype_node_id=true]`, `[at0001 and archetype_node_id=$p]`). A lone numeric or boolean equality (`[archetype_node_id=5]`) is accepted and renders unchanged, as an ordinary comparison. Another operator (`archetype_node_id!='x'`, `archetype_node_id>5`) and a longer path (`name/archetype_node_id='x'`) are not node id constraints, so they are accepted beside a node id and repeatable. A bare name is reported as an unquoted value. `AqlPredicate` enforces the same single constraint when built.
  - Optionally followed by `, 'name'` or `, $name` (shorthand only)
  - Then `and path op value`, repeated as needed
  - Or comparisons only: `[path op value (and path op value)*]`. Any segment of a comparison path, the first included, may carry its own predicate, e.g. `[items[at0042]/value = 1]`.
- **Literals**
  - Strings in `'…'` or `"…"`, with `\'`, `\"` and `\\` escapes
  - Integers (`long`), decimals (`decimal`, held exactly) and booleans
  - Dates and times are strings; `AqlStringLiteral.Temporal` classifies ISO 8601 date, time and date-time shapes without changing the literal text. Dates and date-time date parts must be valid Gregorian calendar dates. Time and date-time shapes allow leap-second `:60`, but not `:61` or `24:00:00`.
- **ORDER BY** `path [ASC|ASCENDING|DESC|DESCENDING]`
- **LIMIT** `n [OFFSET m]`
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

### Unsupported (reported as `Unsupported` with `Construct`)

- `TOP`
- Functions other than `COUNT`/`MIN`/`MAX`, including `TERMINOLOGY()` after `MATCHES`, with or without braces
- Non-path columns
- `VERSION` containment
- `NOT CONTAINS`
- Multiple FROM roots
- EHR below the FROM root
- EHR predicates other than `ehr_id/value`
- Class predicates other than an archetype id, shorthand or standard: other operators, extra `and` comparisons, or non-archetype-id values
- `OR` in predicates
- More than one archetype node id constraint in a predicate
- Coded-term name predicates
- Paths or unquoted values inside predicates
- The `NULL` literal (use `NOT EXISTS`)
- URIs in `MATCHES`
- Real literals a `decimal` cannot hold without rounding: more than 28 significant fractional digits, or a significand of 2^96 or more. These are rejected rather than silently rounded; trailing fractional zeros do not count.
- Exponent notation (`1e5`, `2.5E-3`, `-1e+5`) in any number, including `LIMIT` and `OFFSET`; the issue is positioned at the start of the literal, its minus sign included. An `e` with no digits after its optional sign is not an exponent and stays an ordinary syntax error. The literal is judged before the parser reads the token after it, so this issue (and the over-precise real literal issue) is reported even when an illegal token such as `+` or `~` follows.

## Limits

The parser is LL(1) recursive descent with no backtracking, so parse time is linear in the input.

| Limit | Value | Applies to |
| --- | --- | --- |
| `AqlParser.MaxQueryLength` | 65,536 UTF-16 code units | The whole query text |
| `AqlParser.MaxNestingDepth` | 32 levels | Parentheses, `NOT` and `CONTAINS` combined |
| `AqlParser.MaxNestingDepth` | 32 levels | Predicates nested inside predicate paths (counted separately) |

- Exceeding any limit returns a `LimitExceeded` issue rather than overflowing the stack.
- `AND`/`OR` chains, paths, column lists and `MATCHES` lists are flat arrays, so no AST built by the parser is deeper than these limits. Downstream recursive visitors need no extra guard.

## Provenance and licence

The parser is MIT licensed with the rest of this repository. It was written by hand from the prose of the openEHR AQL 1.1 specification. The openEHR ANTLR grammar (CC BY-SA) was neither consulted nor copied, and none of it is included. All test queries are original.
