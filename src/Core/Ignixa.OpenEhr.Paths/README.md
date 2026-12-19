# Ignixa.OpenEhr.Paths

Positioned openEHR archetype paths (ADR 2612, contract C-PATH@1): a parser that produces an immutable AST, a reader over typed RM graphs, and a builder that constructs typed compositions from operational templates and caller-supplied values.

## Parsing

```csharp
ArchetypePathParseResult result = ArchetypePath.Parse(text);   // throws only for null text
if (result.IsSuccess)
{
    ArchetypePath path = result.Path;   // Text, IsAbsolute, IsRoot, Segments
}
else
{
    ArchetypePathIssue issue = result.Issues[0];   // Kind, Message, Span
}

bool ok = ArchetypePath.TryParse(text, out ArchetypePath? parsed);
```

- Grammar:
  - A path is `/` (the root), or segments separated by `/`. A leading `/` makes it absolute; otherwise it is relative.
  - A segment is the parent step `..`, or an RM attribute name followed by bracketed predicates.
- Predicates:
  - **Node id:** an at-code (`at0004`, `at0001.1`), an id-code (`id5`), or an archetype id (`openEHR-EHR-OBSERVATION.blood_pressure.v2`). An archetype id may carry an ADL 2 namespace, as in `org.openehr::openEHR-EHR-...`.
  - **Name:** `name/value='...'`, with single or double quotes and the `\'`, `\"` and `\\` escapes. The shorthand `[at0004,'Systolic']` is also accepted.
  - **Position:** a one-based `[n]`.
  - Terms in one bracket combine with `and` (any case). Delimiters inside quotes are literal text.
- A segment has at most one predicate of each kind. A position must be last and alone in its brackets, as in `[at0006][2]`.
- Every `Span` is a zero-based offset, in UTF-16 code units, into `Text`. Each segment and predicate keeps its span from the input.
- Failures:
  - Parsing stops at the first problem and reports one issue.
  - Issue kinds:
    - `Syntax`
    - `Unsupported`: `//`, `$parameters`, comparisons other than `name/value=`, `or`/`not`, and other predicate paths.
    - `Conflict`: a repeated predicate kind, or a misplaced position.
    - `LimitExceeded`: input longer than `ArchetypePath.MaxLength` (4096) characters.
  - Numbers parse with the invariant culture.
- Diagnostics: an issue's `Message` can contain a bounded excerpt of the input (an ADR 2613 Amendment 1 rule (e) exception). An untrusted-client boundary should map it to fixed text using `Kind` and `Span` only.
- AST: exception to ADR 2613 Amendment 1 rule (c): no visitor until a consumer walks the AST; the first such consumer adds IArchetypePathVisitor<TContext,TOutput> as C-PATH@2 (additive). Existing callers index or iterate flat segments.

### Grammar migration

`ArchetypePath.Parse` and `TryParse` run the internal Superpower `ArchetypePathGrammar`. Commit `6c107669` switched them from the hand-written `ArchetypePathParser`, and the following commit deleted that parser. Signatures, results, spans, issue tuples and diagnostic precedence are unchanged, so callers need no migration.

- **Observed differences: none.** At the cutover the public route reproduced every legacy fixture (375 named vectors, 544 caller shapes, 32 template corpora). It also matched the legacy parser, called directly, on inputs derived from those fixtures and on 42,000 seeded inputs (seed `17172025`). No difference was approved.
- **Oracle.** `Paths.Tests/Oracle/LegacyPathStructures.cs` holds structural snapshots generated only from the legacy parser at commit `208a6621`.
  - `New-LegacyPathStructures.ps1` regenerates them by `git archive` of that commit, so it reproduces the fixture byte for byte without the parser in the tree.
  - `PathFixtureTests` pins `ArchetypePath.Parse` to those snapshots, plus the excerpt-clipping and surrogate guards.
  - `PathInvariantTests` checks public invariants over the seeded corpus and derived inputs: one issue or a path, spans inside the text, segments rebuilding the text, typed accessors agreeing with predicates, and repeatable results. It also guards the length limit, conflict precedence and the longest flat inputs.
  - `PublicEntryUnwindingTests` checks that first-chance exception observers see only fixed text.
- **Complexity.** Tokenization is a single linear pass. Each production decides on the current token and never backtracks (no `Try`). Steps, groups and terms are loops, not recursion, so stack depth does not grow with the input. The `MaxLength` (4096) check runs before anything else and bounds all work, so a parse is linear in the input length.
- **Concurrency and allocations.** `Parse` and `TryParse` share one immutable grammar. Tokens carry the source for lexemes and diagnostic excerpts; `Parse` attaches the original input to the AST and resolves end-of-input spans, including after skipped predicate whitespace. No call stores its input on the shared grammar. On .NET 10 x64 (Release), warmed parses of `/data` measured 1,664 bytes per call, down from 4,376; the test budget is under 2,500 bytes per call.
- **Approved ADR 2613 Amendment 1 exceptions:**
  - Rule (c): there is no visitor; the first consumer that walks the AST adds `IArchetypePathVisitor<TContext,TOutput>` as C-PATH@2 (additive).
  - Rule (e): `ArchetypePathIssue.Message` can quote a bounded excerpt of the input. A field of up to 128 UTF-16 code units is quoted whole; a longer one is cut to its first 125 plus `...`.
- **Client guidance.** Do not return `Message` to an untrusted client. Map the issue to fixed text chosen by `Kind`, and locate it with `Span` only. The grammar unwinds with a private exception whose message is fixed, so first-chance exception observers and logs never receive input text.

## Reading

```csharp
IReadOnlyList<RmSelection> events = PathReader.Select(composition, path);   // Node, RmTypeName, Parent, Path
IReadOnlyList<RmSelection> items = PathReader.Select(events[0], ArchetypePath.Parse("data/items").Path!);
```

- Starting point:
  - Absolute paths start from the original root, even when given an `RmSelection`.
  - Relative paths start from the given selection.
  - `..` steps to the linked `Parent`. Results keep first-occurrence order, and each parent appears once.
- Fan-out:
  - A container fans out to its non-null elements, in list order. A hash yields its values; `Array<Octet>` yields one element per byte.
  - A single-valued attribute yields its value when it is not null.
- Filtering:
  - Node ids compare `archetype_node_id`, and names compare `name/value`. Both comparisons are ordinal.
  - A position is one-based and scoped to each parent. It counts only the values that pass the node id and name predicates.
- `RmTypeName` is the registered RM name of the runtime type, such as `POINT_EVENT<ITEM_STRUCTURE>`. When the runtime type is not registered (`String`, `Real`, or a subclass defined outside the RM library), it is the type the RM declares for the attribute.
- `Path` identifies the occurrence:
  - It is absolute from the root.
  - Each step carries the node's `archetype_node_id` when that id is valid.
  - Each container element carries its position among siblings with the same node id, for example `/data[at0001]/events[at0006][2]`.
  - Selecting `Path` from the root returns exactly that node.
- Errors:
  - A non-match returns an empty list. Non-matches include an unknown attribute, an absent value, an unregistered or primitive value, and `..` above the root.
  - Only invalid arguments throw: a null argument, or a root whose type is not registered.
- `PathReader` is static. It reads the graph without modifying it, so concurrent use over an unchanging graph is safe.

## Building

For the CNF vital-signs OPT, for example, supply the composition and entry metadata in `context`, then map a blood-pressure reading:

```csharp
var builder = new CompositionBuilder(template, context);
const string history = "/content[openEHR-EHR-SECTION.vital_signs.v1]/items[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]";
var historyHandle = builder.Bind(ArchetypePath.Parse(history).Path!);
builder.SetValue(historyHandle, ArchetypePath.Parse("origin").Path!, origin);

var reading = builder.Bind(ArchetypePath.Parse(history + "/events[at0006]").Path!, new OccurrenceKey("reading-1"));
builder.SetValue(reading, ArchetypePath.Parse("time").Path!, eventTime, rmTypeHint: "POINT_EVENT");
builder.SetValue(reading, ArchetypePath.Parse("data[at0003]/items[at0004]/value").Path!, systolic);
builder.SetValue(reading, ArchetypePath.Parse("data[at0003]/items[at0005]/value").Path!, diastolic);

BuildResult result = builder.Finalize(); // Composition on success; otherwise Issues with Path and Message
```

- **Paths and choices.** Bind absolute paths (including `/`) and write relative downward paths. Writes cannot leave their builder-local handle. A `name/value` predicate matches an explicitly listed OPT name when the constraint supplies a list, or the scoped OPT term in the context language otherwise. Supply a predicate if an alternative lists multiple names; the builder does not pick one. `ARCHETYPE_INTERNAL_REF` follows the target constraint within its archetype while preserving the reference site's identity and occurrences. `OperationalTemplate.FindByPath` is unchanged. If a route is ambiguous, one concrete RM hint can resolve one pending choice, including a choice above the handle. Neither the value nor the rest of the path chooses a branch. A hint that does not resolve a choice is an error.
- **Occurrences.** A key targets the innermost repeatable step on the bound path. `new OccurrenceKey("reading-1", new OccurrenceKey("observation-2"))` additionally keys its nearest repeatable ancestor. Keys are ordinal and scoped to the parent occurrence and attribute; binding across different children of one keyed event reuses that event. A step without a key or position uses its unkeyed occurrence. A one-based position selects among existing siblings after filtering by ID and name, or appends the next matching occurrence; gaps and combining a key and position at the same step are errors. New siblings are ordered as their structural choices resolve.
- **Sources.** The OPT supplies locatable IDs, permitted names, and archetype details. `ARCHETYPED.rm_version` is stamped from `RmRelease.Version` (`1.1.0`). Composer, subject, language, territory, category, start time, setting and the matching template ID come from `ConstructionContext`. An optional `ConstructionContext.HealthCareFacility` is copied into `context.health_care_facility` when there is no explicit facility write. `DefaultEncoding` is null unless opted into; pass `CODE_PHRASE` with terminology `IANA_character-sets` and code `UTF-8` for that default. An explicit entry encoding takes precedence. The builder does not infer origin, event time, or other clinical values. It refuses an OPT if the parser reports an unapplied template constraint.
- **Writes and validation.** Unlisted paths are rejected except for exact terminal writes of mandatory scalar or atomic RM fields on their resolved owner, such as `ENTRY.encoding`, `HISTORY.origin`, `EVENT.time`, `INSTRUCTION.narrative`, and `DV_QUANTITY.magnitude`. The exception applies only if the OPT has no declaration for the field and the field is not builder-managed. It does not admit other optional fields, bypass prohibitions, or create structural objects or containers. The one optional exception is an explicit whole `DV_CODED_TEXT` write to `ELEMENT.null_flavour` when the OPT neither declares nor prohibits it. Declared or not, a materialized `null_flavour` must have a defining code in the `openehr` terminology that is one of `253` (unknown), `271` (no information), `272` (masked) or `273` (not applicable); a declared attribute also keeps the OPT's own constraints. `null_flavour` and `value` on the same ELEMENT are mutually exclusive, in either write order, and the conflict is reported at the `null_flavour` path. Numeric zero must be written explicitly when assembling a value from its fields. A whole typed value cannot replace a structural node or be mixed with component writes to that value. Repeated writes to the same terminal use the last staged value. The builder constructs only requested nodes and checks RM mandatory fields; it is not a full OPT validator for unrequested nodes, terminology, or clinical value domains.
- **Whole values and ownership.** Populated members of a whole value must be admitted by the selected OPT constraint or required by the RM to represent that value. Both whole values and component writes recognize scalar members declared in a `C_DV_QUANTITY` list, such as `precision`, without checking the range or selecting a units row. This applies to nested members too; write a member separately if it needs its own type hint. A logical generic value is validated against the logical constraint and copied into the required CLR storage closure. For example, `DV_INTERVAL<DV_QUANTITY>` can use `DvInterval<DvOrdered>` storage, but its populated bounds must still be quantities. No composition is returned on error. Each successful finalization produces a fresh RM graph and copies caller-supplied values. The builder is not thread-safe; keep mutable input objects unchanged during finalization.

**`Finalize()` success does not establish template validity.** Callers must validate the composition against the OPT before persistence. Full OPT validation (Task 7) is not implemented here.
