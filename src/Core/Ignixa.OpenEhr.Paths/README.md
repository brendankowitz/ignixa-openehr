# Ignixa.OpenEhr.Paths

Positioned openEHR archetype paths (ADR 2612, contract C-PATH@1): a parser that produces an immutable AST, and a reader that selects the values a path names in a typed RM object graph through the generated `RmTypeRegistry` getters (no reflection). It does not yet build compositions or validate against templates. For the composition builder, an internal resolver (`TemplateConstraintResolver`) descends operational-template constraints and follows `ARCHETYPE_INTERNAL_REF` within the enclosing archetype instance; `OperationalTemplate.FindByPath` still stops at a reference.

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
