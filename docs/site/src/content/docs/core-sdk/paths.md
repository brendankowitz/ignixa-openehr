---
title: Paths
description: The archetype path parser, the RM path reader and the template-driven composition builder.
---

`Ignixa.OpenEhr.Paths` parses openEHR archetype paths into an immutable, positioned AST, selects nodes of typed RM
graphs, and builds typed compositions from an operational template and caller-supplied values. Contract: C-PATH@1.

Full reference: [Ignixa.OpenEhr.Paths README](/ignixa-openehr/reference/paths/).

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

- A path is `/` (the root) or segments separated by `/`; a leading `/` makes it absolute. `..` steps to the parent.
- Predicates: a node id (at-code, id-code or archetype id, optionally namespaced), a name (`name/value='...'` or the
  shorthand `[at0004,'Systolic']`), and a one-based position `[n]`. Terms in one bracket combine with `and`.
- Every segment and predicate keeps its `Span` in the input.
- Parsing stops at the first problem. Issue kinds are `Syntax`, `Unsupported` (for example `//`, `$parameters`,
  comparisons other than `name/value=`, `or`/`not`), `Conflict` and `LimitExceeded` (more than
  `ArchetypePath.MaxLength`, 4096, characters).

## Reading

```csharp
IReadOnlyList<RmSelection> events = PathReader.Select(composition, path);   // Node, RmTypeName, Parent, Path
```

- Absolute paths start from the original root; relative paths start from the given selection.
- Containers fan out to their non-null elements in list order. Node ids and names compare ordinally. Positions are
  one-based, per parent, counted after the node id and name filters.
- Each result's `Path` identifies the occurrence, for example `/data[at0001]/events[at0006][2]`; selecting it from the
  root returns exactly that node.
- A non-match returns an empty list. Only invalid arguments throw.
- `PathReader` reads without modifying the graph, so concurrent use over an unchanging graph is safe.

## Building compositions

`CompositionBuilder` constructs a composition from an `OperationalTemplate` and a `ConstructionContext`. The caller
binds absolute paths to occurrence handles, writes values at relative paths, then calls `Finalize()`:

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

- **The builder never invents clinical values.** The OPT supplies node ids, permitted names and archetype details
  (`rm_version` is stamped from `RmRelease.Version`). `ConstructionContext` supplies the composer, subject, language,
  territory, category, start time, setting and template id. Origin, event times and other values come from the caller.
  `DefaultEncoding` is null unless you opt in.
- **Choices need a hint.** Where the OPT allows more than one RM type and the route is ambiguous, `rmTypeHint` resolves
  the choice; without one the builder reports an error rather than picking.
- **Occurrence keys** (`OccurrenceKey`) bind repeated nodes, so values for the same repetition land in one node.
- **Writes are restricted.** Paths the OPT does not list are rejected, except exact writes of mandatory scalar RM
  fields (such as `EVENT.time` or `DV_QUANTITY.magnitude`) that the OPT does not declare and the builder does not manage.
- **`null_flavour`.** The one optional exception is a whole `DV_CODED_TEXT` written to `ELEMENT.null_flavour` when the
  OPT neither declares nor prohibits it. Declared or not, its defining code must be in the `openehr` terminology and one
  of `253` (unknown), `271` (no information), `272` (masked) or `273` (not applicable). `null_flavour` and `value` on
  one ELEMENT are mutually exclusive, in either write order; the conflict is reported at the `null_flavour` path.
- **Results.** `BuildResult` holds a `Composition` on success, or `Issues` (`BuildIssue` with `Path` and `Message`) and
  no composition. Each finalization produces a fresh RM graph. The builder is not thread-safe.

:::caution[Finalize() does not establish template validity]
The builder constructs only the requested nodes and checks RM mandatory fields. It is not a full OPT validator. Before
persisting a composition, run `TemplateValidator.Validate` against the OPT and `RmValidator.Validate`; the server runs
both on every composition it commits.
:::
