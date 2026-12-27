# Ignixa.OpenEhr.Sdt

Generates the openEHR web template (`application/openehr.wt+json`) from a parsed operational template
(ADR 2612, contract C-SDT@1 part 1). The web template describes, for every field of a composition, a
simple id, the archetype path, the occurrence limits, localized names and the inputs a form needs. This
package contains the generator and the JSON writer, and the FLAT and STRUCTURED data formats that use the web
template ids and paths (C-SDT@1 part 2, see [FLAT and STRUCTURED compositions](#flat-and-structured-compositions)),
and the generator of a template's required example composition (C-SDT@1, additive, see [Examples](#examples)).

```csharp
using var stream = File.OpenRead("blood_pressure.opt");
OperationalTemplate template = OperationalTemplateParser.Parse(stream);   // Ignixa.OpenEhr.Templates

WebTemplate webTemplate = WebTemplateGenerator.Generate(template);        // options are optional
string json = WebTemplateJson.Serialize(webTemplate);                     // compact JSON
// WebTemplateJson.Serialize(webTemplate, utf8Stream, new WebTemplateJsonOptions { Indented = true });

string contentType = WebTemplateJson.MediaType;                           // "application/openehr.wt+json"
foreach (WebTemplateIssue warning in webTemplate.Issues) { /* warning.Path, warning.Code */ }
```

`Generate` either returns a complete web template or throws `WebTemplateGenerationException` (its `Issue`
has the refusal code); it never returns a partial result. `WebTemplate` and everything under it is
immutable. `WebTemplate.Issues` holds the non-fatal warnings and is not part of the JSON.

## The JSON format

The members of each object are written in a fixed order. An omitted member means "not present": nulls,
empty strings, empty lists and empty maps are never written, with the exceptions named below.

Top level: `templateId`, `version` (`"2.3"`), `defaultLanguage`, `languages`, `tree`. `languages` is the
default language first, then every other language of the template's term definitions in ordinal order.

A node (`tree` and each element of `children`): `id`, `name`, `localizedName`, `rmType`, `nodeId`, `min`,
`max`, `dependsOn`, `localizedNames`, `localizedDescriptions`, `annotations`, `aqlPath`, `children`, `inputs`,
`inContext`, `termBindings`, `proportionTypes`, `cardinalities`.

- `min` and `max` are always written; an unbounded maximum is `-1`. `aqlPath` is always written and is
  `""` for the root.
- Integer intervals of the OPT (occurrences, existence, cardinality) are read by their effective inclusive
  bounds: an excluded lower bound counts as one more and an excluded upper bound as one less, as the template
  validator reads them (occurrences `0..<2` is `max` 1). `min`, `max`, cardinalities, removing an event, a
  prohibited or required attribute all use these bounds.
- `nodeId` is the at-code or archetype id of a locatable node. It is written as `""` for a node the OPT
  constrains that has no node id (`category`, `context`, `math_function`, an interval bound), and omitted
  for a node the generator adds for an RM attribute the OPT leaves unconstrained (a synthetic node).
- `name` and `localizedName` are the node's display name. Only locatable nodes and synthetic nodes have one.
- `localizedNames` and `localizedDescriptions` map a language to text; the default language comes first,
  then the others in ordinal order.
- `annotations` is `{ "comment": "..." }` when the term a node is named from has a `comment` item in the default
  language, as on the specification example's blood pressure node. Other term items are not annotations, and the
  OPT's own `<annotations>` are not read (see `opt-annotations`).
- `inContext` is written only when it is `true`. `proportionTypes` is written for `DV_PROPORTION` nodes.
- `termBindings` maps a terminology to `{ "value": "[SNOMED-CT(2003)::271649006]", "terminologyId": "SNOMED-CT" }`
  in the order of the template's bindings.
- `cardinalities` is a list of `{ "min", "max", "ids" }` objects; see [Cardinalities](#cardinalities).

An input (each element of `inputs`): `suffix`, `type`, `list`, `listOpen`, `validation`, `terminology`,
`defaultValue`. `type` is `TEXT`, `CODED_TEXT`, `DECIMAL`, `INTEGER`, `BOOLEAN`, `DATE`, `TIME` or
`DATETIME`. `suffix` is omitted when a value has one input; `listOpen` is written only when `true`.

A list item: `value`, `label`, `ordinal`, `localizedLabels`, `localizedDescriptions`, `currentStates`,
`validation`. `value` is always written. `currentStates` is an array of the state codes a careflow step applies
in.

Validation: `range`, `precision`, `pattern`. A range or precision holds `minOp` and `min`, then `maxOp` and
`max`; each pair is written only when that side is bounded. The operators are `">="`, `">"`, `"<="` and
`"<"`.

Numbers keep their kind. Integers (`min`, `max`, ordinals, integer bounds, precision) are JSON integers.
Decimals are written in the shortest form that reads back to the same double, and always with a fraction
or an exponent: `0.0`, `1000.0`, `37.5`. This is the .NET formatting, so a decimal below `0.0001` or from
`1E+17` up is written with an exponent (`1E-06`, `1.5E-07`, `1E+17`, `1.2345678901234568E+17`). These are
valid JSON numbers; a consumer must read them as decimals, not match them by text. NaN and infinity do not
occur (the template parser rejects them). Temporal ranges are strings (see
[Divergences](#divergences)).

Strings are written with `JavaScriptEncoder.UnsafeRelaxedJsonEscaping` (the same as `RmJson`), so `[`, `'`
and non-ASCII letters stay readable. The output is JSON, not HTML: encode it before embedding it in a
page. The output is UTF-8 without a byte order mark and the indented form uses `\n`.

## Generation rules

### Ids

A node id comes from the node's name (the RM attribute name for nodes without a name; `<type>_value` for
the value choices of an element, such as `coded_text_value` for `DV_CODED_TEXT`):

1. every character that is not alphabetic, an ASCII digit, `_`, `.` or `-` becomes `_`;
2. runs of `_` collapse to one `_`, the id is lowercased (invariant culture) and trimmed of `_`;
3. an empty id becomes `id`; an id that starts with a digit gets the prefix `a`;
4. among the final siblings (after levels are removed) the first node keeps the id, later ones get `_1`,
   `_2`, ... and a suffix that is already taken is skipped.

"Alphabetic" is an approximation of Java's `\p{IsAlphabetic}`, pinned here: Unicode letters (Lu, Ll, Lt, Lm,
Lo), letter numbers (Nl) and the combining marks Mn and Mc are kept; everything else is replaced, including
non-ASCII digits (Nd), enclosing marks (Me), symbols (S) and punctuation. Text is read as whole code points,
so a surrogate pair becomes one `_`, never two, and a lone surrogate is replaced. An id may start with `.` or `-`.

### Levels that are removed

`HISTORY` and every `ITEM_STRUCTURE` (`ITEM_TREE`, `ITEM_LIST`, `ITEM_SINGLE`, `ITEM_TABLE`, including
generic forms) are removed and their children move up. An `EVENT` is removed when its `max` is 1 and it
is the only event in its history. The `aqlPath` of the children still includes the removed segments.
Archetype slots produce no node (an unfilled slot has no fields) and no warning.

### Elements

An `ELEMENT` is described by its value:

- one value type: one node with the element's id, names, `nodeId`, `min`, `max`, bindings and
  `dependsOn`, the value's `rmType`, the element path plus `/value` as `aqlPath`, and the inputs of the value;
- coded text and text together: one `DV_CODED_TEXT` node whose `code` input is `listOpen` when it has a
  list, followed by an input with suffix `other` and type `TEXT` (Simplified Formats 4.7). A constraint on the text
  alternative cannot be expressed in `other` and is warned;
- several value types: the `ELEMENT` node is kept and has one child per type, with `min` 0, `max` 1, the
  element's names and `nodeId`, and the element path plus `/value`. The child ids are `<type>_value`;
- no value constraint: one child for every data value type, in the order `DV_TEXT`, `DV_CODED_TEXT`,
  `DV_MULTIMEDIA`, `DV_PARSABLE`, `DV_STATE`, `DV_BOOLEAN`, `DV_IDENTIFIER`, `DV_URI`, `DV_EHR_URI`,
  `DV_DURATION`, `DV_QUANTITY`, `DV_COUNT`, `DV_PROPORTION`, `DV_DATE_TIME`, `DV_TIME`, `DV_ORDINAL`,
  `DV_DATE`. A prohibited value gives the element no children.

### aqlPath and name predicates

A path is the parent's path plus `/attribute` and, for a locatable, `[node id]` (`[archetype id]` for an
archetype root). Non-locatable nodes have no predicate. When two or more nodes in one attribute share a
node id or archetype id, every one of them also gets its name: `[at0041,'Adequacy for testing']`, with `'`
and `\` escaped by `\`. Each generated path parses with `ArchetypePath.Parse`. A node id that cannot be
written as a predicate (it contains `[`, `]`, `/`, `,` or `'`) is refused with `invalid-node-id`.

### Names and localization

- The root is named after the template id (the Simplified Formats 4.1 example does the same); its
  descriptions and bindings are those of its archetype.
- A locatable node is named with the term text of its node id in the default language. If the node's `name`
  is constrained to listed values (a string list, or local codes of a coded text name), there is one node
  per listed name; each has that name, its own `localizedNames` (the listed name in the default language,
  or the code's text in every language) and its name in the path predicate. A name constraint that is a
  pattern, an open list or any other form is not represented and is warned; the node keeps its term name.
- `localizedNames` and `localizedDescriptions` hold the term `text` and `description` per language.
- A code without a term in the default language uses the code itself as the name and is warned
  (`missing-term`).
- `termBindings` are the bindings of the archetype root that match the node's at-code. A second binding
  for the same terminology is dropped with `duplicate-term-binding`.
- When the OPT has no `language` the effective default language is `WebTemplateOptions.DefaultLanguage`,
  else the ordinally first language of the ontologies, else `en`, with the warning `no-template-language`.

### Synthetic RM attribute nodes and inContext

For a locatable node (and for `EVENT_CONTEXT`, `ISM_TRANSITION` and `INSTRUCTION_DETAILS`) the generator adds
one node for each RM attribute the OPT does not give an object (or prohibit) that is mandatory in the RM, is
required by the OPT (an object-less attribute constraint with existence lower bound 1 or more), or is one of
`ACTIVITY.timing`, `INSTRUCTION.expiry_time`, `ISM_TRANSITION.transition` and `COMPOSITION.context`.
It never adds `name`, `archetype_node_id`, `HISTORY.origin`, `ELEMENT.value`, `ACTION.ism_transition` or an
attribute whose type is locatable. A synthetic node is named after its attribute with the first letter in
upper case (`Start_time`), has `min` 1 when the attribute is mandatory or the template existence requires
it and 0 otherwise, has `max` -1 for a container and 1 otherwise, has the inputs of its type, and
recursively gets its own synthetic nodes (`context` gets `start_time` and `setting`). A composition's
synthetic nodes are written in the order `category`, `language`, `territory`, `composer`, `context`, after
the nodes from the OPT. An attribute whose type is locatable that the OPT requires without giving it an object
(`protocol` with existence 1..1 and no object) gets no node, since a locatable's structure comes from its
archetype; it is warned (`unrepresented-constraint`) at its path.

`inContext` is `true` for these direct children, by parent type: `COMPOSITION` `language`, `territory`,
`composer`, `category`; `ENTRY` `language`, `encoding`, `subject`, `provider`, `other_participations`;
`EVENT` and `ACTION` `time`; `INSTRUCTION` `narrative`; `ACTIVITY` `timing`, `action_archetype_id`;
`EVENT_CONTEXT` `start_time`, `end_time`, `location`, `setting`, `health_care_facility`, `participations`;
`ISM_TRANSITION` `current_state`, `careflow_step`, `transition`; `HISTORY` `origin`. A removed event's `time`
keeps `inContext` in its observation. `inContext` and `dependsOn` are presentation metadata; they do not
decide how a later data format routes or validates a value.

### ism_transition

An `ACTION` always has one `ism_transition` node (`ISM_TRANSITION`, `inContext`, `min` and `max` 1) with
the children `careflow_step` (`min` 0), `current_state` (`min` 1) and `transition` (`min` 0), all coded text
and all `inContext`. The code lists are the union over all transitions of the OPT, in template order.
`careflow_step` lists each step once, and each item's `currentStates` holds the current states of
the transitions it occurs in, each code once, in the order first seen. `current_state` has `terminology: "openehr"`.
Without transition constraints all three are unconstrained coded text.

### dependsOn

After levels are removed, in an `OBSERVATION` every child that comes from `protocol` depends on the ids of the
children that come from `data`; in an event, every child from `state` depends on the children from its `data`.
For a removed event the same rule applies inside the observation. `dependsOn` lists sibling ids.

### Cardinalities

A multiple attribute whose cardinality is non-trivial adds `{ min, max, ids }` to the nearest retained ancestor
node. It is non-trivial when its lower bound is above 1, or its upper bound is below what its members' occurrences
already allow together: the sum of their upper occurrence bounds, unbounded when any member is unbounded (so a single
member with occurrences `0..*` under a cardinality `0..2` carries it). The members are the generated nodes: an object
generated under several names (see Names and localization) is that many members, each with the object's occurrences,
so an element of at most one with two listed names under a cardinality `0..1` carries it. Slots count as members. A
lower bound of 1 is not carried, as EHRbase does not carry it; like every attribute constraint it stays on the members'
internal routes. `ids` are the final ids of the nodes generated for that attribute's alternatives. A cardinality over
slots only has no members and is left out.

### Internal references

`ARCHETYPE_INTERNAL_REF` is replaced by its target: the subtree of the target is generated at the use site with
the use site's occurrences and path. The resolution is the one of `Ignixa.OpenEhr.Templates`
(`TemplateConstraintResolver`), and the resolver's work is charged to the generation. A reference whose resolution
follows more than 32 references (`TemplateConstraintResolver.MaxHops`, counting itself and every reference its target
path passes through or ends at) is refused with `reference-limit`; that bound is the resolver's own and is not
configurable. Any other reference the resolver cannot resolve is refused with `unresolved-reference`.

### Template default values

A scalar default (`OperationalTemplate.DefaultValues`) of `DV_TEXT`, `DV_CODED_TEXT`, `DV_ORDINAL`,
`DV_QUANTITY`, `DV_COUNT`, `DV_BOOLEAN`, `DV_PROPORTION`, `DV_DATE`, `DV_TIME` or `DV_DATE_TIME` becomes the
`defaultValue` of the matching input of the node with the same path and RM type. Assumed values in the OPT
(`C_STRING`, `C_INTEGER`, `C_REAL`, `C_BOOLEAN`, temporal and code constraints, quantity and ordinal assumed
values) also set a `defaultValue`. A default that matches no node, cannot be read, or has fields the inputs do
not carry is warned (`unrepresented-constraint`). Because the inputs have no leaf for the text or terminology of
a coded value or the value of an ordinal, a coded-text or ordinal default always carries that warning, even
though its code is applied.

Each default is read once per generation, on the first node it matches, and the result is reused by every other
node it matches (one object generated under several names is several nodes on one name-free path). Reading is charged
once, but every node on a default's path examines it, so each such examination costs one work unit whether or not
the default maps: names times defaults is bounded by the work limit. Reading builds
the path of local names of each leaf element only while it fits the longest field path
(`symbol/defining_code/code_string`); a leaf below a longer path, such as one under a very long element name, is
counted as a field the inputs do not carry without its path being built, so reading is linear in the XML. A default
is read with a document type declaration prohibited, no external resolution, at most 64 levels of nesting and at
most 1 Mi characters; XML outside those bounds cannot be read and is warned.

### Inputs

| RM type | inputs |
|---|---|
| `DV_TEXT` | `TEXT`; a string list gives `list` (`value` and `label` both the entry), `listOpen` and `validation.pattern` |
| `DV_CODED_TEXT` | see below |
| `DV_QUANTITY` | `magnitude:DECIMAL`, `unit:CODED_TEXT` with one item per unit row (`value` and `label` the units, `localizedLabels` from terms keyed by the units, item `validation.range` and `validation.precision` from the row); with exactly one row its validation is also on `magnitude`; no rows give `unit:TEXT` |
| `DV_COUNT` | `INTEGER`; a range gives `validation.range` with exclusive bounds moved inward so both are inclusive; a list gives `list` items with the number as text |
| `DV_ORDINAL` | `CODED_TEXT` without `terminology`, one item per row: `value` the code, `label`, `ordinal`, `localizedLabels`, `localizedDescriptions` |
| `DV_PROPORTION` | `numerator:DECIMAL`, `denominator:DECIMAL`, and `proportionTypes` from the type list 0 to 4 as `ratio`, `unitary`, `percent`, `fraction`, `integer_fraction` (all five without a list); exactly `unitary` or `percent` fixes the denominator range to 1 or 100.0 |
| `DV_BOOLEAN` | `BOOLEAN`; when only one of true and false is valid it is the single `list` item |
| `DV_DATE`, `DV_TIME`, `DV_DATE_TIME` | `DATE`, `TIME`, `DATETIME`; `validation.pattern` is the OPT pattern; a range gives text bounds |
| `DV_DURATION` | `INTEGER` inputs `year`, `month`, `day`, `week`, `hour`, `minute`, `second`, each with `validation.range >= 0`; a pattern limits the fields to the ones it names |
| `DV_IDENTIFIER` | `id`, `type`, `issuer`, `assigner` : `TEXT` |
| `DV_URI`, `DV_EHR_URI`, `DV_MULTIMEDIA` | one `TEXT` |
| `DV_PARSABLE` | `value`, `formalism` : `TEXT` |
| `DV_STATE` | `code`, `value` : `TEXT` |
| `PARTY_PROXY` types | `id`, `id_scheme`, `id_namespace`, `name` : `TEXT` |
| `String` (written `STRING`) | `TEXT` with list and pattern of a string constraint |
| `CODE_PHRASE` | the `code` input of a code constraint; none when unconstrained |
| `DV_INTERVAL<T>` | no inputs; the child nodes `lower` and `upper` (`min` 0, `max` 1) have the inputs of `T`. A bound the OPT constrains keeps `nodeId ""`; an unconstrained one is synthetic; a prohibited one is left out |

`DV_CODED_TEXT` takes its inputs from `defining_code`:

- local codes (terminology `local` or none): `code:CODED_TEXT` with items `value` the at-code, `label`,
  `localizedLabels` and `localizedDescriptions`, and no `terminology`;
- `openehr` codes: `code:CODED_TEXT`, `terminology: "openehr"`, items `value` only, plus labels from the optional
  rubric port (below);
- another terminology with a code list: `code:CODED_TEXT`, `terminology` the id, items `value` only;
- a terminology without codes, a code reference (value set), a constraint reference or no constraint:
  `code:TEXT` and `value:TEXT`, both with `terminology` when one is known (a reference gives its name). A
  reference with a code list, or a constraint reference, is warned; a reference with an unrecognised form is
  warned with `unrecognised-code-reference` and its text is used as the terminology.

Constraints an input cannot express are never dropped silently; each one is a warning (see Diagnostics).

## Options and budgets

`WebTemplateOptions` (every property is `init` and validated when set):

| property | default | refusal when exceeded |
|---|---|---|
| `MaxDepth` | 128 (at most 256) | `depth-limit` |
| `MaxNodes` | 100,000 | `node-limit` |
| `MaxWorkUnits` | 2,000,000 | `work-limit` |
| `MaxTextCharacters` | 32 Mi UTF-16 code units | `text-limit` |
| `OpenEhrTermRubrics` | none | |
| `DefaultLanguage` | none (derived) | |
| `MaxElapsedTime`, `WorkClock`, `CancellationToken` | 30 s on `TimeProvider.System`, no token | `work-limit` (see Elapsed time and cancellation) |

- Depth counts removed levels and expanded references too, so a level that does not appear in the JSON still
  uses depth.
- Nodes counts every node created (removed and synthetic ones too) and every input list item.
- Work counts one unit per constraint object or attribute visited, reference step, term lookup, listed name or
  code of an explicit name constraint, sibling id assignment, unique-id candidate tried (`_1`, `_2`, ... past ids a
  sibling already carries) and binding; a generated id, which comes from a name of any length, also costs one unit per
  whole KiB of it where it is generated from the name, each time it is hashed while sibling ids are made unique, and for
  each suffixed candidate built; for indexing the ontologies when generation starts, one per
  ontology, one per language of each ontology and, when an ontology repeats an archetype id and language already
  indexed, one per term it merges plus, on the first such merge, one per term already indexed (copied once); for
  indexing the template defaults by path when generation starts, one per default plus one per character of its
  differential path and RM attribute name; one per default examined at each node on its path (a default
  that cannot be mapped is still charged at every matching node); one per KiB of default value XML, plus one, for
  each default once; and for an action's `careflow_step`, one per listed step; for collecting each transition's current
  states, once per transition constraint (references to one transition share it), one per `defining_code` attribute
  and per object of it, before its objects are visited, and one per current state code; and one per current state
  given to each step, each of these codes also one per whole KiB of it before it is hashed (a code has no length
  bound of its own), so a long step list times a long state list is refused rather
  than built. An attribute of a transition that is no part is reported once per name and visited once per action
  however many references share the transition, for one unit.
- Term binding keys are hashed only once charged: besides its unit, a binding costs one more per KiB of its code
  when its archetype's bindings are indexed by code, and per KiB of its terminology when it is read, and looking a
  code up costs one per KiB of the code. Keys shorter than 1 KiB add nothing. A term lookup is one unit per language
  whatever the code: a code longer than 256 units (a quantity's units, which the parser does not bound, are looked up
  as term codes for their `localizedLabels`) matches no term, as every term code is a capped identifier, so it is a
  miss without being hashed. Likewise a `DV_DURATION` pattern costs
  one unit per whole KiB before it is normalized into the fields it names, an object's RM type name one unit per
  whole KiB each time the generator takes the object (it is normalized once and its registry resolution kept, so no
  later question about the type scans it again, and the switch that chooses a value's inputs never hashes a name
  longer than any registered one), and an attribute of a value constraint that the inputs do not read one
  unit per whole KiB of its name, besides its own, before it is reported once per name.
- An explicit `name` constraint is charged at its `name` path: one unit for the `name` attribute and one per object
  of it, as for any attribute; for each such object, one unit per attribute and object of its `value` (text) or
  `defining_code` (coded text), each charged before it is inspected. Reading stops at a second object, which leaves
  the name unrepresented, so no more than two are read however many there are. Then one unit per listed name or
  code, repeats included, before the code's term is looked up or the name is compared with those already kept. Each
  unit is charged before the read, lookup or comparison it pays for, so a refusal there comes before that name is
  built, and before the `unrepresented-constraint` warning of a form that is not represented.
- Text counts the generated ids, names, maps, paths, labels, binding values and `currentStates` codes.
- Work and text are charged before the work is done or the text is built, and a charge that would pass a limit
  refuses the generation instead. This includes the template resolver's own work (see Internal references).
- A generated `aqlPath` longer than `ArchetypePath.MaxLength` (4096) is refused with `path-limit`. Every path is
  sized from its parts (the parent's path, the RM attribute, the node id or archetype id, and the escaped name)
  before any of it is built, and counting stops once it is past the limit. The refusal comes at the first step that
  stages part of a node's path: its parent's path, attribute and node id or archetype id, before the node's terms,
  names and bindings are looked up, or else its whole path with the name predicate. So no path longer than the limit
  is built and no name of one is escaped; only the part an issue path keeps is built for the refusal. A path that only locates an issue, such as a warning at an attribute the web template does not
  represent, is never refused for its length and is built only that far; so is the path of a template default
  longer than the limit, which can match no node.
- Internal references are bounded by the template resolver's fixed hop limit (32), not by an option; a reference
  that follows more is refused with `reference-limit` (see Internal references).
- `WebTemplateJsonOptions.MaxOutputBytes` (default 64 MiB) is enforced while writing; a larger document is
  refused with `output-limit` as soon as the next write would exceed it, and the stream overload copies the
  document to the stream only when it is complete.

The template parser has its own limits (see the Templates README); they are separate from these. Among them, every
`rm_type_name` and `rm_attribute_name`, and every OPT identifier (node ids, archetype ids, codes, terminology ids,
languages, term keys, target path segments), is at most 256 characters as written, so no web template, FLAT or
STRUCTURED read or write, or example ever reads a longer type name, attribute name or identifier from a template: a
template with one is refused when it is parsed, before any of them runs, and each later lookup, normalization or hash
of one is a small constant cost. `WebTemplateOptions.DefaultLanguage` is held to the same 256 (a longer one is an
`ArgumentOutOfRangeException` when set). A generated node id derived from a longer name is still generated; only its
use as a wire key is refused (see Limits).

## Elapsed time and cancellation

Every operation (a web template generation, a FLAT or STRUCTURED read or write, an example) has one elapsed-time
budget from its start, across all its phases. **The deadline is a safety net polled at charges; it does not interrupt
running work.** It sits behind the deterministic limits, which bound the work; it catches an operation that is slow
anyway (a slow machine, a slow host callback, an opaque call). No timer or task is involved.

| Option (both `SdtFormatOptions` and `WebTemplateOptions`) | Type | Range | Default |
|---|---|---|---|
| `MaxElapsedTime` | `TimeSpan` | greater than zero (`Timeout.InfiniteTimeSpan` and negatives are an `ArgumentOutOfRangeException`) | 30 seconds (`SdtFormatOptions.DefaultMaxElapsedTime`) |
| `WorkClock` | `TimeProvider` | not null; only its monotonic timestamps are read | `TimeProvider.System`; not `Clock`, which a host may freeze |
| `CancellationToken` | `CancellationToken` | any | none |

The Application gives every operation its configured limit, with the host's `TimeProvider` as the work clock and the
request's token (see the Application README, "Simplified formats"). Its configuration key is
`OpenEhr:Application:Sdt:MaxElapsedTime` (`TimeSpan`, greater than zero and less than `TimeSpan.MaxValue`, default
`00:00:30`), but the shipped Web host does not bind the `OpenEhr:Application:Sdt` section yet: any key under it,
`TerminologyRows` included, fails startup. As this release ships, the library default of 30 seconds therefore applies and
the host cannot change it; the key becomes configurable when the host binding lands.

- **Polling.** The start is read when the operation begins (a generation before it indexes the ontologies). Every
  charge, zero units included (work, text, nodes, keys, leaves, depth), checks the token first; the first charge and
  every 64th charge (calls 1, 64, 128, …, counted in calls, not units) also read the clock. The clock is read again
  unconditionally before success, and immediately before and as soon as each opaque call listed below returns, so an operation already expired
  or canceled never starts one; cancellation is checked first at each of these polls.
- **Expiry** (elapsed time at or past `MaxElapsedTime` at a poll) is the existing typed refusal `work-limit` at `/`
  with the existing fixed text: `Format limit exceeded.` for a read, write or example, `The web template work limit
  was exceeded.` for a generation. It never yields a partial result, and it carries no ordinal or span.
- **Pattern time.** A read, write or example shares one 10-second cumulative Templates pattern allowance across
  slot assertions and example text checks. Cache access (including construction or a wait) and matches count against
  it on the same work clock. The operation's elapsed deadline still applies; cache waits use the smaller remaining
  allowance. Either limit yields the same fixed `work-limit` refusal.
- **Cancellation is not expiry.** A canceled token throws `OperationCanceledException` carrying that token, never a
  refusal, also when it lands while a refusal is being raised (each refusal handler checks the token). When the token
  is canceled and the time has run out at the same poll, cancellation wins. An example observes its explicit token
  before the options token.
- **Expiry only before commit.** The library commits nothing: a host must run every operation of a write before it
  commits, as the Application does, so expiry can refuse a write but never turn a committed one into a refusal.
- The 256-character identifier cap (see Limits) and the Application's template-id limit in UTF-8 bytes
  (`OpenEhrApplicationOptions.TemplateIdMaxUtf8Bytes`, `The template id is longer than the server accepts.`, 400) are
  separate checks; neither replaces the other.

**Outcome per request.** The library's codes and refusals become the Application's problems as below. Each cell gives
the problem kind and the Application's text, then the status the Api maps that kind to; the simplified-format requests
are **planned routes** (the Api does not route them yet), so a status is the mapping of the kind, not a documented
answer. `Invalid` is 400 and `Unprocessable` 422, each with the text in `errors[]`, except that a contribution's
`Unprocessable` is **400**, as on the existing contribution endpoint. `NotAcceptable` is 406 with the Api's own fixed
text `The requested media type is not supported.`: the Application's text quoted below is not sent. "Decode" is reading
a body (or the keys an example is built from); "render" is writing FLAT or STRUCTURED.

| Request | Identifier over 256 characters | Work limit | Deadline expired |
|---|---|---|---|
| Web template GET | **OPT:** refused at upload (parser, `Invalid` 400 on the existing upload route), so it never reaches the GET; a revision stored before the cap fails its cold parse (500, see the Application's rollout note). **Generated id over 256:** generated and answered; only its use as a wire key is refused (decode and render below) | `Unprocessable`, `The template cannot be expressed as a web template.` (422) | as work limit |
| Example | **OPT:** as above. **Decode:** a key built from a generated id over 256 is `key-length-limit`: `Invalid`, `The template's example cannot be constructed.` (400). **Render:** not reached for such a key | web template generation: `Invalid`, `The template's example cannot be constructed.` (400); example: `Invalid`, `The template's example cannot be constructed: the example exceeds a limit of the server. (work-limit)` (400); render: `NotAcceptable`, `The example cannot be represented in the requested format.` (406, Api text) | as work limit, by phase |
| Read (FLAT, STRUCTURED) | **Decode:** none. **Render:** a stored identifier over 256 is `value-limit`, a generated output key over 256 `key-length-limit`; either is `NotAcceptable`, `The composition cannot be represented in the requested format.` (406, Api text) | generation: `NotAcceptable`, `The composition's template is not available to represent it in the requested format.` (406, Api text); render: `NotAcceptable`, `The composition cannot be represented in the requested format.` (406, Api text) | as work limit, by phase |
| Create, update | **Decode:** a key part `key-length-limit`, a value `value-limit`: `Unprocessable`, `The body exceeds a limit of the simplified format. (key-length-limit)` or `(value-limit)` (422). **Render** of the committed copy, before submit: a generated output key over 256 `key-length-limit` (an identifier value `value-limit`): `NotAcceptable`, `The composition cannot be represented in the requested format; nothing was committed.` (406, Api text). Nothing is committed either way | generation: `Unprocessable`, `The template cannot be expressed as a web template.` (422); decode: `Unprocessable`, `The body exceeds a limit of the simplified format. (work-limit)` (422); render before submit: `NotAcceptable`, `...; nothing was committed.` (406, Api text). Nothing is committed | as work limit, by phase; never after the store commits |
| Contribution | **Decode:** as create, each error prefixed `versions[i]: `; `Unprocessable`, answered **400**. **Render:** none (no document is answered) | generation and decode as create, each error prefixed `versions[i]: `; `Unprocessable`, answered **400** | as work limit; never after the store commits |

No existing status or text changes: expiry reuses each request's `work-limit` refusal, and an identifier over 256
reuses `key-length-limit` and `value-limit` with their existing mappings.

### Blind intervals

Between two polls nothing checks the time. Each significant interval of the design's inventory (M1-23 §3) is polled,
bounded (its iterations and their width are paid by a charge before it runs, or capped, so it is no longer than charged
work), or remains:

| Phase | Interval | Status |
|---|---|---|
| Generation | `WebTemplateWalker` shared predicates, member maxima | bounded by the object, name and prefix charges; a predicate is at most 4096 |
| Generation | `WebTemplateNames` binding lookup build | bounded: prepaid from the bindings' count (each code is at most 256 characters) before the lookup is built; no sizing pass runs first |
| Generation | ontology merge (`WebTemplateGenerationContext.AddOntologyTerms`) | bounded by the charge before the copy and merge |
| Generation | `WebTemplateIds` id from a name; unique-id candidates | id: bounded by the name's text and width charges; candidates: polled (each is charged) |
| Generation | `WebTemplateSiblings` grouping, ids by serial | bounded by the children charge |
| Generation | `WebTemplatePaths` length and escape loops | bounded by the 4096 path cap |
| Generation | `WebTemplateDefaultValues` XML | bounded by its per-KiB charge, 1 Mi characters and depth 64 |
| Generation | `WebTemplateDefaultPresets` apply, report | bounded by the defaults charge; their bodies charge |
| Generation | parser warnings copied | bounded by the parser's 1,024 issues |
| Generation | host rubric source (`IOpenEhrTermRubrics`) | polled immediately before and after each call (`WebTemplateGenerationContext.cs:261`, `:263`) |
| Formats | `FlatKeyTokenizer`, `FlatKeyGrammar`, `StructuredPath` | bounded by the key's charges, `MaxKeyLength`, `MaxSegments` and `MaxSuffixes` |
| Formats | `FlatIdentifierTokenizer` | polled (each token is charged) |
| Formats | `SdtJsonGuards` batch walks | bounded by the property-count and length charges before them |
| Formats | `SdtStagingDriver`, `SdtStagingObject` sorts and groups | bounded by the n log n and count charges before them |
| Formats | `SdtTemplateIndex` positions, same-base groups | bounded by the charge before them; the groups charge each name |
| Formats | `SdtContextFields` indices, times | bounded by the context field charge |
| Formats | `SdtValueInput` expectations and children | bounded by the per-entry and children charges |
| Formats | route grouping and filtering (`SdtEmitter`, `SdtFragmentRoutes`) | bounded by the route and child charges (C005) |
| Formats | `SdtHistoryTimes` | bounded by the per-time charges; fractions have at most 18 digits |
| Formats | `SdtJsonOutput` steps, string chunks | bounded by the step charge; chunks by the charged text and `MaxValueBytes` |
| Formats | `SdtContextResolver` path copies | polled per child visited; a copy is bounded by `MaxDepth` × (attribute + index) |
| Formats | canonical fragment decode (`SdtRawFragment`) | polled immediately before and after the decode (`SdtRawFragment.cs:62`, `:74`); the walk that follows charges each value and object |
| Formats | canonical serializer of a written raw fragment | polled immediately before and after (`SdtJsonOutput.cs:312`, `:315`); its string bytes are charged only after it writes, bounded meanwhile by the output buffer |
| Formats | written document parsed back (`SdtJsonOutput.Write`) | polled immediately before and after (`SdtJsonOutput.cs:74`, `:76`); the copy that follows is polled as the writer returns (`SdtWriter.cs:40`) |
| Formats | `RmValidator.CheckMandatory` (`SdtMaterializer`, `SdtWriter`) | bounded by the node charge and the writer's graph walk; polled immediately before and after (`SdtMaterializer.cs:431`, `:433`; `SdtWriter.cs:70`, `:72`) |
| Examples | `ExampleBuilder` truncation, emission | bounded (a binary search over charged fields); emission polled |
| Examples | `ExampleOccurrence` children, `Satisfy` | bounded by the charge before them; `Satisfy` polled |
| Examples | `ExampleTemporals` pattern, bounds, candidates | bounded by the 9-character pattern and the bound charge; candidates polled |
| Examples | values encoded, then decoded (`TemplateExampleGenerator`) | encode polled per field; the decode polled immediately before and after (`TemplateExampleGenerator.cs:185`, `:98`), bounded by the 10 MiB example cap |
| Formats and examples | shared Templates pattern cache access and match | polled before and after cache access and before and after matching, whether the pattern is new or cached; a single cache construction contains the regex compilations |
| Outside both meters | OPT parsing and the template's indexes | remains: bounded by the parser's character limit and the upload size, once per stored revision (cached) |
| Outside both meters | web template serialization (`WebTemplateJsonWriter`) | remains: bounded by `WebTemplateJsonOptions.MaxOutputBytes` and the generation's node and text charges; it has no clock or token |

What remains blind: the time **inside** an opaque call (a host's rubric source, a regular expression's compilation or
match, the canonical serializer, the JSON decode of an example's values) until it returns, OPT parsing, and web
template serialization. Each is bounded by a cap or by work already charged, except a host's rubric source, whose
duration is the host's own. A canceled request is still observed at the next charge.

## Diagnostics

`WebTemplateIssue` has a `Path` (an aqlPath, `/` for the template; clipped to 512 code units ending `...`), a
stable `Code` and a fixed `Message` that never contains text from the template. Match on `Code`.

Refusals (thrown as `WebTemplateGenerationException`; no partial template is returned):

| code | when |
|---|---|
| `depth-limit`, `node-limit`, `work-limit`, `text-limit` | the matching option is exceeded |
| `reference-limit` | an internal reference follows more than 32 references (the template resolver's fixed limit) |
| `path-limit` | an aqlPath is longer than 4096 characters |
| `unresolved-reference` | an internal reference has no target or its target path does not resolve |
| `invalid-node-id` | a node id or archetype id cannot be written as a path predicate |
| `output-limit` | `WebTemplateJson` output exceeds `MaxOutputBytes` |

Warnings (in `WebTemplate.Issues`, at most 1,024; the next one becomes a final `diagnostic-limit` warning at `/`
and no more are recorded):

| code | when |
|---|---|
| `unaddressable-children`, `unapplied-template-constraint` | copied from the template parser at `/`, with a fixed message |
| `no-template-language` | the OPT declares no language (at `/`) |
| `missing-term` | a node id or code has no term in the default language |
| `duplicate-term-binding` | a node has a second binding in one terminology |
| `unrecognised-code-reference` | a code reference has no recognised form |
| `unrepresented-constraint` | a constraint of the OPT cannot be expressed; see below |

`unrepresented-constraint` is raised at the path of the constraint, for example: an OPT attribute of an
`ELEMENT` other than `name` and `value` (`null_flavour`, `feeder_audit`); a constrained attribute of a value type
the inputs do not read (`DV_MULTIMEDIA.media_type`, `DV_PROPORTION.is_integral`, `width`...); a `C_DV_QUANTITY`
`property` without unit rows; a `DV_DURATION` range or assumed value (the range is not split over the fields); a
date, time or date time timezone validity; a list on a proportion numerator or denominator, or a denominator
range that the fixed `unitary`/`percent` denominator replaces; a proportion type outside 0 to 4 or given as a
range; a second alternative where one is read; an open or pattern name list, or a `name` that is neither a string
list nor local codes; an explicit `name` constraint on the root; an interval attribute other than `lower` and
`upper`; an `ISM_TRANSITION` attribute other than the three parts, or transitions that constrain a part in
different forms; a constraint reference, or a value set with a code list; a template default that cannot be mapped;
an attribute of a locatable type that the OPT requires without giving it an object.

## openEHR terminology rubrics

The labels of `openehr` codes (`433` is "event") come from the openEHR terminology. That terminology is published
under CC BY-SA 3.0, and its share-alike terms would apply to this package if it embedded the text, so the package
does not include it. The generator asks a port for the labels instead:

```csharp
public interface IOpenEhrTermRubrics
{
    string? Rubric(string code, string language);   // null when unknown
}
```

Set `WebTemplateOptions.OpenEhrTermRubrics` to supply it. The generator asks for each code in the default language
and every other language of the template; items get `label` and `localizedLabels` from the answers. Without a
port (or for an unknown code) the item has only `value`, and no warning is raised. A lookup costs one work
unit; the answer is charged as text.

## FLAT and STRUCTURED compositions

`FlatFormat` and `StructuredFormat` (C-SDT@1 part 2, `IFlatFormat`/`IStructuredFormat`) read a composition from, and
write it to, the FLAT and STRUCTURED JSON forms of a web template generated by this package (Simplified Formats 1.1.0,
sections 4 to 6). Both are stateless and thread-safe; one bidirectional mapping serves both shapes.

```csharp
var flat = new FlatFormat();                                                  // or new StructuredFormat()
SdtReadResult read = flat.Read(document.RootElement, webTemplate, options);   // bound size and depth before parsing
if (read.IsSuccess) { Composition composition = read.Composition; /* read.Issues: warnings */ }
JsonElement written = flat.Write(composition, webTemplate, options);          // throws SdtWriteException on refusal

FlatKeyParseResult key = FlatKeyParser.Parse("vital_signs/body_weight:0/any_event:1/weight|magnitude");
key.Expression?.Accept(myVisitor, state);                                      // IFlatKeyExpressionVisitor<TContext, TOutput>
```

**Media types.** FLAT is `application/openehr.wt.flat+json` and STRUCTURED `application/openehr.wt.structured+json`
(ITS-REST Simplified Formats). This package does no content negotiation and defines no constants for them: the API
layer maps a media type to one of the two formats. Simplified formats are selected only by the `Content-Type` and `Accept`
media types: ITS-REST 1.1.0 defines no `format` parameter, and EHRbase's `format=` exists only on its ECIS URL and is not
supported.

### Contract

* A read returns the composition and its warnings, or exactly one error and no composition (no partial graph). Every
  input field must bind: an unknown key, suffix, root or context field is refused, never ignored. A read checks
  mandatory RM attributes only: run `RmValidator.Validate` and `TemplateValidator.Validate` against the source OPT
  before persisting.
* A write returns an independent JSON value whose read restores the same canonical composition, or throws
  `SdtWriteException` with one fixed issue and returns nothing. There is no lossy output and no warning-only omission.
* Every call borrows the DOM, the web template and the composition only for its duration and returns fresh RM objects.
  Null arguments are programmer errors (`ArgumentNullException`); everything about the data is an `SdtIssue`.
* The web template must be one this package generated from the composition's OPT (it keeps its source template); a
  write checks the composition's root archetype and template id against it (`template-mismatch`).

### Field language

FLAT keys and STRUCTURED property names share one grammar (Superpower tokenizer and parser, `FlatKeyParser`, with an
immutable `FlatKeyExpression` AST and a public visitor):

```text
key       = ( "ctx" "/" ctxField | root { "/" segment } ) tail EOF ;
segment   = ( id | "_" word ) [ index ] ;         ctxField = word [ index ] ;
tail      = { "|" suffix [ index ] } ;            suffix   = word | "_type" ;
index     = ":" ( "0" | nonzero { digit } ) ;     word     = lower { lower | digit | "_" } ;
id        = initial { initial | digit | "_" } ;   initial  = Unicode letter or mark | "." | "-" ;
```

No whitespace, leading slash, escape, sign, empty part, leading zero, index on the root, slash after a pipe or
unconsumed tail. Names match ordinally as supplied, never re-slugged. A segment names a web template child by its `id`;
an `_` segment names an allowlisted RM attribute (below). An index is required where the node's `max` is not 1,
prohibited where it is 1; indices are dense from 0 per parent occurrence and node (`cardinality` otherwise), checked
against a finite `max` and `MaxIndex`, and never used to allocate. The compact `ctx/participation_identifiers` value
(`issuer::assigner::id::type;…`) has its own bounded grammar (`FlatIdentifierListParser`) and is read, never written.

**Roots.** A document has one root: the web template root id (`Tree.Id`, always written) or the id EHRbase uses, the
`WebTemplateIds` form of the root archetype's own term in the default language; one spelling per document.
`ctx` is reserved: a template whose root id or EHRbase spelling is `ctx` is refused with `unsupported-template` by the
reader and the writer alike (one admission rule), so nothing is written that its reader refuses. **STRUCTURED** nests
the same parts: one root object (plus an optional `ctx` object); each segment
is a non-empty array of primitives (bare values) or occurrence objects; `|x` properties of an occurrence object are its
suffixes. A repeated node is written `"id:0": [ … ], "id:1": [ … ]`; the published and EHRbase form `"id": [a, b]`
(position supplies the index) is read too, never mixed with explicit indices for one sibling group. Where a bare value
sits beside other parts, STRUCTURED carries it as `|value` for value types whose `|value` is not a part of their own
(for example a proportion's quotient); a coded text's or ordinal's `|value` keeps its meaning.

**RM attributes (`_` segments)**, translated, then checked against the RM registry and the template:

| Owner | Fields |
|---|---|
| Any addressable LOCATABLE | `_uid`, `_link:i`, `_feeder_audit`, `_name`, `_archetype_details` (`\|raw` only, at an archetype root) |
| COMPOSITION / EVENT_CONTEXT | `language`, `territory`, `category`, `composer`, `context`; `start_time`, `setting`, `_end_time`, `_location`, `_health_care_facility`, `_participation:i` |
| ENTRY (CARE_ENTRY adds `_guideline_id`) | `language`, `encoding`, `subject`, `_provider`, `_other_participation:i`, `_work_flow_id` |
| OBSERVATION / EVENT | `history_origin` (the hidden history's origin), event `time`; INTERVAL_EVENT `width`, `math_function`, `\|sample_count` |
| INSTRUCTION / ACTIVITY | `narrative`, `_expiry_time`, `_wf_definition`; `timing`, `action_archetype_id` |
| ACTION | `time`, `ism_transition/{current_state,transition,careflow_step}`, `/_reason:i`, `_instruction_details` |
| ELEMENT | `_null_flavour` (openehr 253, 271, 272, 273 only), `_null_reason` (with a flavour only) |

### Values

`@` is the bare value (the key without a suffix); suffixes are `|x`; `/x` are sub-paths. The field's template or RM
type, never the token's JSON kind, selects the codec; strings are never trimmed or coerced, integers need integer
tokens, reals are finite. Every listed type also accepts `|raw` (a typed canonical fragment).

| Type | Fields |
|---|---|
| `STRING`, `DV_BOOLEAN`, `DV_URI`, `DV_EHR_URI` | `@` |
| `DV_TEXT` | `@` (or `\|value`), `\|formatting`, `/_language`, `/_encoding`, `/_mapping:i` (`\|match`, `/target`, `/purpose`) |
| `CODE_PHRASE` | `\|code`, `\|terminology`, `\|preferred_term` |
| `DV_CODED_TEXT` | `\|code`, `\|value`, `\|terminology`, `\|preferred_term` + text metadata; `\|other` (free text at a merged coded/text leaf) |
| `DV_QUANTITY` | `\|magnitude`, `\|unit`, `\|precision`, `\|units_system`, `\|units_display_name` + amount extras |
| `DV_COUNT` | `@` (Int64) + amount extras |
| `DV_ORDINAL` | `\|ordinal`, `\|code`, `\|value` + range extras (symbol terminology from the template list, else `local`) |
| `DV_PROPORTION` | `\|numerator`, `\|denominator`, `\|type` (0 to 4), `\|precision`, `@` the calculated quotient (written; checked on read) + amount extras |
| `DV_DATE`, `DV_TIME`, `DV_DATE_TIME`, `DV_DURATION` | `@` (the ISO 8601 string, kept verbatim), `/_accuracy` (temporal), status and range extras |
| `DV_IDENTIFIER` | `\|id` (or `@` on read), `\|type`, `\|issuer`, `\|assigner` |
| `DV_PARSABLE` | `@` or `\|value`, `\|formalism`, `/_charset`, `/_language` |
| `DV_MULTIMEDIA` | `@` (uri), `\|mediatype`, `\|size`, `\|alternatetext`, `\|data` (base64), `\|compression_algorithm`, `\|integrity_check`, `\|integrity_check_algorithm`, `/_thumbnail`, `/_charset`, `/_language` |
| `DV_INTERVAL<T>` | `/lower`, `/upper` (T's fields), `\|lower_unbounded`, `\|upper_unbounded`, `\|lower_included`, `\|upper_included` |
| Other registered values (`DV_STATE`, `DV_SCALE`, …) | `\|raw` only |

Range extras are `/_normal_range` and `/_other_reference_ranges:i` (`/meaning` and the interval fields at its own
level); status extras `|magnitude_status`, `|normal_status`; amount extras add `|accuracy`, `|accuracy_is_percent`.

| Object | Fields |
|---|---|
| PARTY_PROXY | `\|name`, `/_identifier:i`, `\|id`, `\|id_namespace`, `\|id_scheme`, `/_relationship` (makes it PARTY_RELATED), `\|_type` = `PARTY_SELF` |
| PARTICIPATION | `\|function`, `\|mode`, performer `\|name`, `\|id`…, `/relationship`, `\|identifiers_{id,issuer,assigner,type}:i` |
| LINK | `\|type`, `\|meaning` (or `\|meaning\|code`, `\|meaning\|value`, `\|meaning\|terminology`), `\|target` |
| FEEDER_AUDIT | `/originating_system_item_id:i`, `/feeder_system_item_id:i`, `/original_content`, `/original_content_multimedia`, `/originating_system_audit`, `/feeder_system_audit` (`\|system_id`, `\|version_id`, `\|time`, `/subject`, `/provider`, `/location`) |
| INSTRUCTION_DETAILS | `\|composition_uid`, `\|path`, `\|activity_id` |
| OBJECT_REF (`_work_flow_id`, …) | `\|id`, `\|namespace`, `\|type`, `\|scheme` (also `\|id_scheme`) |

A party reference with a scheme is a `GENERIC_ID`, without one a `HIER_OBJECT_ID` (no scheme is invented); its
`PARTY_REF.type` is inferred by role (`ORGANISATION` for a facility, `PERSON` for composer, performer, provider and
subject, else `PARTY`) with an `assumed-reference` warning. `_uid` and `|composition_uid` with three `::` parts are
`OBJECT_VERSION_ID`, otherwise `HIER_OBJECT_ID`; the original text is kept.

### Context (`ctx/`)

Context resolves after every field has bound. Precedence: explicit field > targeted context > general context > a
unique template-fixed value > the stated default; a party, coded value or list defaults as a unit, and nothing
explicit is overwritten. A shadowed context value is still validated (`context-overridden` warning) and an unused one
warns `context-unused`. Accepted families (every other `ctx/` field is `unknown-context`):

| Family | Target |
|---|---|
| `language`, `territory` | COMPOSITION language and territory; ENTRY language defaults to it, encoding to `IANA_character-sets::UTF-8` |
| `composer_name`, `composer_id`, `composer_self` | COMPOSITION.composer |
| `id_namespace`, `id_scheme` | defaults of external references built from an id |
| `work_flow_id` (OBJECT_REF fields) | ENTRY.workflow_id |
| `participation_{name,function,mode,id,identifiers}:i` | EVENT_CONTEXT.participations and ENTRY.other_participations, one participation per index |
| `health_care_facility` | EVENT_CONTEXT.health_care_facility |
| `time`, `history_origin`, `action_time` | context start time; history origins; ACTION.time |
| `end_time`, `location`, `setting` | context end time, location, setting (default `openehr::238` "other care") |
| `activity_timing` | ACTIVITY.timing; a missing `action_archetype_id` is the template's constant or `/.*/` |
| `provider_name`, `provider_id` | ENTRY.provider |
| `action_ism_transition_current_state` | ACTION.ism_transition.current_state |
| `instruction_narrative` | INSTRUCTION.narrative |
| `link:i` | LINKs of every materialized locatable |

A missing general time is one UTC clock snapshot (`SdtFormatOptions.Clock`). EVENT_CONTEXT is created for explicit
context fields, context defaults, a template that requires it, or category 433 (event), never for a persistent
composition merely because a clock or default exists. **History:** an explicit origin wins, then
`ctx/history_origin`, then `ctx/time`, then the earliest explicit event time (compared with offsets, copied verbatim;
a `defaulted-time` warning), then the clock. A missing event time is the origin plus the template's fixed minimum
offset; a calendar-dependent or unreadable offset is `unsupported-offset`. On write `history_origin` is always carried.

**Terminology rows.** Coded short forms (a participation `|mode` text, a context `setting` or state by display) resolve
only through the template's own terms and the caller's `SdtFormatOptions.TerminologyRows`
(`(group, language, code, display)`, such as `("participation mode", "en", "193", "not specified")`). This package
bundles no openEHR terminology. **Interop gap:** a host that supplies no rows refuses a text-only `|mode`, which is what
EHRbase writes (`unresolved-term`); the follow-up in the API layer provides a terminology source. A write emits a mode
as text only when that text resolves back to the same code; otherwise the participation is a fragment.

### Loss policy and fragments

Ordinary fields come first. A value the fields cannot carry goes into the smallest addressable typed fragment, `|raw`
(an object with exactly one top-level string `_type`, read with `OpenEhrJson` against the expected slot and checked
recursively against the template); where no legal owner exists the write is refused `unrepresentable`. Never a root
fragment, never an omitted value. The CNF corpus pins where fragments occur and why
(`Composition/CnfRoundTripTests`): `_archetype_details|raw` for another RM release than the derived 1.1.0 (or a
non-derived nested template id), `_uid|raw` for a version-like `HIER_OBJECT_ID`, `_participation:i|raw` and
`_other_participation:i|raw` for a mode no terminology row resolves (or a participation time), and the nearest
addressable owner (for example `current_activity|raw`) for the non-derived archetype details of a hidden level. A
hidden level that holds no occurrence (an item tree with no items, an event whose data is empty; an observation's
data history is kept by its `history_origin`) has no field to be recreated from, so its nearest addressable owner is
the fragment too (for example `<entry>:0|raw`). A fragment is no way around the template:

* Every locatable on a web template route keeps its route's node id and archetype identity. One no route reaches must
  be admitted by the operational template, and its subtree is checked against what admits it: the one child
  constraint of its node id (same-id siblings no route tells apart by name refuse it), a slot whose
  `archetype_id/value matches {/pattern/}` assertions include and do not exclude its archetype id (any other assertion
  form is `unsupported-template`), or an attribute the template leaves open. Below an open attribute or a slot filler
  no archetype root may claim a template or an archetype id other than its own node id. Identity changes are
  `template-mismatch`; unadmitted objects are `template-mismatch` on read and `unrepresentable` on write.
* An `ELEMENT.null_flavour` outside the four openEHR codes is `invalid-value` on read and `unrepresentable` on write,
  as its `_null_flavour` field is.
* FLAT restores one RM list in template order (then occurrence index); a list in another order whose owner cannot be
  a fragment (the composition's `content`) is refused `unrepresentable` at the first entry out of order.

### Limits

`SdtFormatOptions` is an immutable record; every limit is validated when set and refused with the fixed message
`Format limit exceeded.` and the code below. Read and write share the limits; a written document must also pass the
reader's limits.

| Option | Default | Code |
|---|---|---|
| `MaxInputBytes` | 64 MiB of UTF-8 input | `input-limit` |
| `MaxKeys` | 100,000 property visits, and separately 100,000 leaf fields | `key-limit` |
| `MaxKeyLength` | 4,096 UTF-16 units, local and as the equivalent full key | `key-length-limit` |
| `MaxSegments`, `MaxSuffixes` | 128 (at most 256), 2 (at most 2) | `segment-limit`, `suffix-limit` |
| `MaxIndex`, `MaxArrayLength` | 99,999 (0 allows index 0 only), 100,000 items | `index-limit`, `array-limit` |
| `MaxDepth` | 128 (at most 256) for JSON, RM graph and routes separately | `depth-limit` |
| `MaxValueBytes` | 8 MiB per primitive or whole fragment | `value-limit` |
| `MaxNodes`, `MaxTextCharacters` | 200,000 staged objects, the objects materialized from them and every canonical fragment object; 32 Mi UTF-16 units | `node-limit`, `text-limit` |
| `MaxWorkUnits`, `MaxIssues` | 4,000,000 units; 1,024 issues including the reserved last | `work-limit`, `diagnostic-limit` |
| `MaxOutputBytes` | 64 MiB of written UTF-8 JSON | `output-limit` |
| `MaxElapsedTime`, `WorkClock`, `CancellationToken` | 30 s on `TimeProvider.System`, no token | `work-limit` (see Elapsed time and cancellation) |
| (fixed) identifier width | 256 UTF-16 units, the OPT parser's identifier limit: each key segment (the root, a path segment without its `_` marker, a context field) and suffix, without its index; each code, terminology, `ctx/language` and `ctx/territory` value (even one an explicit field overrides), and every `archetype_node_id`, archetype id, terminology id and `code_string` a canonical fragment or a written composition holds, at any depth. A key part is bounded while it is read: the tokenizer reads at most 258 units of a run outside an index, and a property name within `MaxKeyLength` is decoded only up to there, so a longer part is neither copied nor scanned (its excess span covers the units read). An index is read in full | `key-length-limit` for key parts, `value-limit` for values |

Identifiers are checked before anything looks them up, hashes or copies them: a key part on its span while the key is
parsed (in STRUCTURED, before the member name is hashed to refuse a repeat); a value's JSON string token, refused unread
when it is longer than six bytes per allowed unit plus its quotes, then its decoded length; a fragment's top-level
`_type` before it is resolved, and every identifier of its RM objects right after its one charged decode, walked by RM
type (never by JSON member name) with one unit per object, member and item, before it is routed. The writer walks the
composition the same way before planning, and checks each emitted root, segment and suffix before grouping or writing
them, as an example checks the keys it builds, so nothing is written that the reader refuses. A term chosen from the
caller's rows (a context setting or state, a participation mode) whose code is past the width is refused `value-limit`;
the rows themselves stay length-metered. Text longer than the width can still be a display (`ctx/setting`): it is not
looked up among the template's codes, which cannot match it, and is still looked up among their labels. Free text,
names, `|value` and identifiers held as clinical data (`DV_IDENTIFIER`) are not bounded by it.

Work is charged before it is done: one unit per property, item, token, segment, suffix, template step, lookup,
occurrence, attribute, default target, term row, issue and emitted field, plus one per KiB of every text or byte scan,
hash, comparison or copy. Looking a key up in a template list (a context short form among a list's codes or labels,
a value's code among its listed codes) and looking the composition's language up in a listed value's localized labels,
a node's localized names or an archetype's terms each charge one more unit per whole KiB of the key before it is hashed,
so the language (an identifier, at most 256 units, so under a KiB) adds no unit to a lookup; it is compared with the
template's default language once per read, and a coded value whose display is given and whose terminology is derived
looks no label up. Telling same-id siblings apart by name (writing, or checking a fragment) compares an element's name
with every sibling's; each comparison of names of equal length is charged one more unit per whole KiB of the name
before it is made.
Sizes are checked on borrowed spans before a key or value is decoded or copied; an index is
checked before it is accumulated. A canonical fragment (`|raw`, whole-occurrence, value or `_archetype_details`) is
walked once before it is decoded: one unit per JSON value and one node per JSON object, the most RM objects the
canonical reader can allocate for it (its root included, which is then not charged again as a built object), so a
fragment over `MaxNodes` is refused unread. The RM depth of a read counts every object a field reaches, its value sub-path
included (each thumbnail, range, bound or mapping is one more level), as the writer's graph walk does. Output is
bounded token by token: a string whose least encoded size (one byte per UTF-16 unit) does not fit the rest of the
document is refused unwritten, and a long string is written in bounded segments, so a small `MaxOutputBytes` never
lets the JSON writer reserve the worst-case escaped size of a huge token. Bound the request body and JSON depth before
`JsonDocument.Parse`: the DOM is the caller's. `Limits/` in the test project pins every limit at its measured need and
one below (index 0, a finite template maximum and the 256 ceiling included), the allocation of hostile inputs at size
n and 2n, and the absence of input text from every error channel.

### Diagnostics

`SdtIssue(Path, Code, Message, Severity, Kind?, Span?, FieldOrdinal?)`: `Path` is `/` or a path of registered RM
attribute names and zero-based ordinals (never names, keys, values or template text), clipped to 512 units;
`FieldOrdinal` is the zero-based property visit; `Span` locates a key error in the decoded key. Messages are fixed per
code. Errors: `invalid-character`, `invalid-segment`, `invalid-index`, `invalid-suffix`, `invalid-path`,
`invalid-shape`, `invalid-value`, `invalid-raw`, `unknown-root`, `unknown-key`, `unknown-suffix`, `unknown-context`,
`duplicate-field`, `conflict`, `ambiguous-route`, `cardinality`, `missing-required`, `wrong-type`,
`template-mismatch`, `unsupported-template`, `unresolved-term`, `unsupported-offset`, `unrepresentable`, `cycle` and the
limit codes. Warnings (a read still succeeds): `context-overridden`, `context-unused`, `assumed-reference`,
`assumed-terminology`, `defaulted-time`, coalesced per code and target. No exception text, input or JSON path from a
library ever reaches an issue or a write exception.

### Decisions and rulings

* **Route deserializer, not the composition builder (decision 1).** ADR 2613 says the formats reuse the Paths
  composition builder. At this revision the builder is not a faithful deserializer (one hint resolves one choice,
  undeclared optional paths are refused, identity and context are its own, repeated terminals are last-write-wins,
  there is no per-entry context and no spend hook), so reading binds web template routes to staged occurrences and
  materializes them once through the registered RM factories. This deviates from the ADR's wording, not from C-SDT@1.
* **Identity restatement (decision 1a, option A).** The Paths identity helpers are internal, so locatable names come
  from this package's web template nodes (a collapsed level's from the OPT terms of its owning archetype), and the
  openEHR RM rules for `archetype_node_id`, `ARCHETYPED` (use-site archetype id; the template id on the composition,
  below only a nonblank nested template id; `rm_version` = `RmRelease.Version`) and the `ELEMENT.null_flavour` codes
  (openehr 253, 271, 272, 273; RM `ELEMENT` invariant) are short restatements in `Formats/Construction` (design
  section 6). The mandatory parity test (`Composition/CompositionBuilderParityTests`) builds an instance of every
  corpus template with the Paths `CompositionBuilder`, writes and reads it here, and requires equal node ids,
  `ARCHETYPED`, names and null flavour codes at every locatable; it fails on a mutation of each restated rule.
  Follow-up **M1-F28**: public `LocatableIdentity`/`NullFlavourCodes` helpers in Paths, with both Sdt and the
  composition builder delegating to them.
* **Interval flags.** An absent `|lower_included`/`|upper_included` is true on a bounded side (the specification's
  default) and false on an unbounded side (the RM requires it); the writer emits every false flag and a true flag on
  an unbounded side, so it never relies on the default.
* **Proportions.** The kind invariants (`type` against numerator and denominator, `is_integral`) are left to RM
  validation; the read checks only that a supplied quotient equals numerator / denominator.
* **Event offset.** Fields on the node generated for an event's `offset` are `unknown-key`: the offset is derived from
  the event time and the history origin, not an RM attribute.
* **Event composition without context.** An event composition (`433`) without context is refused on write
  (`unrepresentable`): reading would create one.
* **Earliest event time** considers only event times read from fields; a time inside an event's `|raw` fragment does not
  take part.
* **Writing walks registered getters.** The writer traverses populated attributes through the RM registry's getters
  and matches them to routes, instead of `PathReader.Select` per web template path (design section 6): one walk,
  bounded and charged, with no path parsing per repeat.
* **STRUCTURED bare value.** A bare value beside other parts of a type whose `|value` is a part of its own has no
  STRUCTURED form; writing it is refused `unrepresentable`.
* **Open attributes.** Below an open attribute an archetype root may name only its own node id as archetype id and
  may claim no template id.
* **Same-id siblings.** A fragment member whose node id several template siblings share, with no name to tell them
  apart, is refused rather than guessed.
* **Fragment overlap checks** hash each field's prefixes at every `/` boundary: O(segments × length) per field,
  charged per KiB against the work limit.
* **Explicit coded fields** whose terminology comes from a template list that names none are read as `local` with an
  `assumed-terminology` warning, as context defaults are.
* **Sibling alias, both root prefixes, `_instruction_details`**: see `sdt-second-id`, `sdt-root` and
  `sdt-instruction-details` under Divergences.

## Examples

`TemplateExampleGenerator` (namespace `Ignixa.OpenEhr.Sdt.Examples`) generates a template's required example: the one
composition ITS-REST 1.1.0 calls `type=input`, `detail_level=required`, "a minimal composition including only mandatory
data points ... expected to be committable without adjustment". The other types and detail levels are not generated.

```csharp
SdtReadResult example = TemplateExampleGenerator.Generate(webTemplate, options, cancellationToken);
if (example.IsSuccess) { Composition composition = example.Composition; }   // else example.Issues[0] is the refusal
```

**Contract.** The result is the same as a read: the composition and its warnings, or exactly one error and no
composition. The web template must be one this package generated (it keeps its source OPT). The composition is a fresh
graph with no `uid`; run `RmValidator.Validate` and `TemplateValidator.Validate` against the source OPT before using it,
as for any read. Null arguments are programmer errors; cancellation is observed between occurrences and between
pipeline stages and throws `OperationCanceledException`. Stateless and thread-safe.

**No second builder.** Generation plans typed fields, parsed key expressions (`FlatCompositionKey`,
`FlatContextKey`) with their values, and feeds them to the reader's own `SdtStagingDriver`, `SdtContextResolver` and
`SdtMaterializer` (ADR 2613 Amendment 1). No key is spelled and parsed, no grammar or RM builder is added, and every
rule of a read (identity, context, history times, mandatory attributes) applies to the example unchanged. The traversal
context is immutable (`ExamplePath`, a persistent list of key segments); all mutable state is the call's: its ledger,
its planned fields and its per-occurrence plans.

### What an example holds

Each structural occurrence is planned from the web template routes (`UseSite`/`Effective`, collapsed levels included),
the source OPT and the RM metadata, not from the visible `min` alone (`ExampleOccurrence`):

* Presence comes first. The occurrence is present; a collapsed level (an observation's history, its lone event, an
  item structure) is present only when its attribute requires a member (OPT existence or cardinality, RM mandatory).
  A child's own minimum applies within a present level and never makes an optional level occur: an optional protocol
  whose element is required within it is left out.
* Within a present level, a child occurs its own minimum times, as dense repeats (`:0`, `:1`, ...) in template order.
  The nodes one object generates under several listed names share that object's occurrences: the minimum goes to the
  first name.
* Then, from the occurrence down through every present level, each attribute the OPT (existence, cardinality) or the
  RM (mandatory, its own cardinality) requires gets members until it has enough: the first member in template order
  with room is repeated up to its maximum, then the next; a required collapsed level is made present with its own
  minima, else with a member of its first attribute it requires (an optional descendant listed before that attribute,
  such as a history's summary before its required events, is never entered for it), else, when it requires nothing,
  its first feasible descendant. A required level is never left empty, since an empty level has no field
  to be read from.
* An element takes its first value choice that has an example; a merged coded text takes its first listed code, else
  free text through `|other` that meets the text branch's own OPT constraint (see Text). A child chosen only to meet a
  requirement that turns out to have no example is excluded
  and the occurrence is planned again with the next candidate; a child that occurs for its own minimum has no
  alternative, so its refusal is the example's.
* Optional and prohibited branches are left out. Minima whose sum exceeds the attribute's cardinality, or a requirement
  no remaining member meets, is refused (`unsatisfiable-constraint`).
* A level that must hold an archetype slot (a filler the template does not name), or a mandatory RM attribute that
  nothing in the web template and no reading rule supplies, is refused (`unsupported-branch`); no filler is invented.
* A required locatable none of whose children is required (a section whose items are all optional) is written with its
  own derived name (`_name`, the name its node already implies), so that reading keeps it.
* The context (`ctx/`) gives the root language (the template's default language, or the first the composition's
  `language` lists), the territory (`US`, or the first listed), a synthetic composer (`Example composer`) and, only
  when an event context, observation or action takes a time, the one frozen instant. Reading then supplies, as for any
  read, the entries' language, `UTF-8` encoding and `PARTY_SELF` subject, the event context's start time (its setting
  is chosen as below), history origins and event times (origin plus the template's minimum offset), action times and an
  activity's action archetype id. An event composition (`433`) gets its event context.

### Values

`ExampleValues` chooses each value from the node's inputs and the source constraint of its value branch, charging the
work and text before the value is built:

* **Legal defaults first**: an assumed value or template default where one exists and its constraint admits it, as the
  template validator reads that constraint (a count's list and range, a boolean's valid values, a date, time, date time
  or duration's lexical form, pattern, zone and range, a text's list and pattern, a code's or ordinal's list, a quantity's
  unit rows); otherwise the value is chosen as below, as if there were no default. A date, time or date time takes its
  template-level default (the OPT's `constraints`) first, then its assumed value; an unconstrained one takes a default
  that is ISO 8601 text of its type. The check is charged by the text it reads.
* **Coded values** (`ExampleTerms`): the first listed code that has a display, the display from the template's label in
  the composition's language (for openEHR codes, the label the web template's rubric provider gave), else the caller's
  `TerminologyRows` row for that code, else the setting `238` / `other care` that Simplified Formats 6.16 states. An
  openEHR group the template leaves unlisted (category, setting, ISM current state) takes the caller's rows of that
  group and language in ordinal code order. Code, display and terminology always come from one source; a code without a
  display is `unresolved-term`, and a coded text that lists nothing (an unlisted value set) is `missing-evidence`.
* **Setting**: a listed setting is a coded value as above. An unlisted one is chosen the same way, from the caller's
  `setting` rows in the composition's language, ordinally first code, and given to reading as `ctx/setting`, which
  resolves it through the same rows. The built-in pair `238` / `other care` (Simplified Formats 6.16) is used only when
  the caller has no `setting` row in that language, or as the display of a listed `238` that has no label or row.
* **Ordinals**: the first row with a label, its code, label and ordinal together.
* **Quantities**: the template's assumed quantity when it is legal for a row (its units, a magnitude in the row's
  range, and a precision the row admits on whose grid the magnitude lies); else the first unit row with a
  representable value, its magnitude and precision solved together: every precision the row admits from 0 to 15
  decimal places (exclusive ends kept), then `-1` (unlimited), is tried, and the value nearest to zero wins at the
  fewest places that reach it (`[0.11..0.12]` with precision `0..2` is `0.11` at precision 2). It is written with the
  row's units, that precision (only where the row constrains it) and units system. A quantity without unit rows is
  `missing-evidence`; rows none of whose admitted precisions has a grid point whose double is in range are
  `unsatisfiable-constraint`.
* **Numbers** (`ExampleNumbers`): the representable value nearest to zero inside the range, computed in decimal on the
  grid of the precision, or of 6 decimal places when there is none (so `[0.5..2]` is `0.5`, not `1`); grid points are
  found by directed rounding at the grid's places, never by scaling a bound, so a large bound cannot overflow. An
  exclusive end that falls on the grid steps one grid unit inward (`(0.1..10]` at precision 2 is `0.11`). Decimal only
  finds candidates: membership is decided against a real end's own double, comparing the double the RM stores for a
  candidate, so an end with no decimal form (finer than decimal's 28 places, such as `-1e-30`, or beyond its range,
  such as `1e300`) still bounds a range, and `[-1e-30..1]` or `[-1e300..1e300]` is `0`. A grid point that rounds back
  onto an excluded end (one step of `1e-15` above an exclusive `1e12`) is replaced by the first grid point at or past
  the next double (`1000000000000.0001`). Beyond decimal's range every finite double is a whole number on every grid:
  the nearest end itself, or the next double inward for an exclusive end, is taken only if both bounds admit it.
  A range with no finite double inside at that grid has no value there. The written number reads back as the same
  double. Counts are whole numbers: a listed count is its first listed value within its range, in list order, and a
  list none of whose values is in range is `unsatisfiable-constraint`. A proportion's denominator is never zero.
* **Booleans**: the default where its constraint admits it, else the only valid value, else `true`; a `C_BOOLEAN`
  neither of whose values is valid (which the web template cannot tell from both, as it lists neither) is
  `unsatisfiable-constraint`.
* **Dates and times** (`ExampleTemporals`): `SdtFormatOptions.Clock` in UTC, written to the components the pattern
  allows (required and optional ones; forbidden ones and everything finer left out; no fractional seconds), with `Z`
  where a zone is mandatory or a date time has a time, and moved into the range when the clock lies outside it, an
  exclusive end stepping one unit of the finest written component inward. A time and its bounds are compared as times
  of day on one fixed date (bounds normalized to UTC; a bound whose normalization crosses midnight is not compared,
  as the template validator does not compare it). When no value of the written components is known to lie in the
  range (none does, a step leaves the representable range, or a bound is finer than a `DateTime` tick or a leap
  second), the clock's value, each inclusive bound as written and a value just inside each exclusive bound (one
  fractional digit finer: `23:59:59` exclusive gives `23:59:59.1`) are checked by the template validator (each check
  charged), and when none passes the example is `unsatisfiable-constraint` only where the validator's own comparison
  shows the bounds admit nothing between them, else `missing-evidence`; a bound longer than
  64 characters is `missing-evidence` unscanned. A duration is the first of a fixed set of at most eight
  candidates, built from the constraint in this order, that the validator's check admits (each check charged): the
  assumed value; each inclusive range end; one step of the finest unit the pattern allows inside each exclusive end;
  each end re-expressed in that unit, rounded inward (`PT1H` is `PT60M` under `PTM`); zero in that unit (a
  `C_DURATION` has no list). This is not a solver: when no candidate passes, the example is `missing-evidence`, and
  `unsatisfiable-constraint` only where that is shown, for ends the validator's own (exact) comparison shows admit no
  value between them, or a pattern that cannot be read; ends are never compared folded into a `decimal`, which cannot
  tell apart ends that differ beyond its precision. An end whose nominal seconds, or one step inside it, pass a
  `decimal`'s range derives no candidate (it is still checked as written), and a check the validator cannot make (a
  year-0000 range end) admits nothing and proves nothing, so neither throws. An unconstrained duration is `PT0S`.
* **Text**: one selector for ordinary text and for the `|other` text of a merged coded text: the legal default (listed,
  or the list is empty or open, and admitted by the pattern, matched as the template validator matches it), else the
  first listed value the pattern admits, else the fixed synthetic text `Example text` (an identifier's
  `example-identifier`) where neither a closed list nor the pattern forbids it; otherwise `unsatisfiable-constraint`.
  Ordinary text is constrained by its input (its list, `list_open`, pattern and default, a template default included);
  `|other`, whose input carries no constraint, by the text branch's OPT constraint. A pattern admits a text as the
  template validator decides it, using the same cache and whole-string matcher. An unsupported pattern (including
  one longer than 4,096 UTF-16 code units) admits no text and can yield `unsatisfiable-constraint`; exhausting a time
  limit instead refuses with `work-limit`. Each check still charges two scans of the pattern and one of the text. An explicit
  empty pattern, which the web template does not write, is kept from the source `C_STRING`: the validator admits only
  the empty text against it, so no other text is chosen. URIs, media types and formalisms are fixed synthetic values (`https://example.org/example`,
  `text/plain`), and a required party other than the composer is named `Example party`.
* Types a read takes only as a fragment (`DV_STATE`, `DV_SCALE`, ...) are `unsupported-branch`.

### Limits and refusals

Each limit is the lesser of the example cap and the caller's `SdtFormatOptions`, for the whole call (planning,
staging, context and materialization share one ledger). Repeats are charged before they are expanded, alternatives
before they are scanned and values before they are built, so a minimum of a million repeats is refused at the node cap
without allocating per repeat. An occurrence's plan is charged by its number of children before its arrays are
allocated, and again by its width before each replan (after a filler is excluded) clears them and its children are
rescanned; finding a group's next feasible name charges each name it passes, and a level's archetype slots are charged
per object when first examined, while levels, attributes and group totals are kept so that no other plan step scans.
Finding a default in a code or text list (a coded text's, an ordinal's or a code phrase's code, the root language and
territory, a text), or the row of an assumed quantity's units, charges each entry it visits, and each comparison of two
strings of equal length one unit per started KiB, before it is made (strings of different lengths differ without being
read). Each duration range end is charged the same way before it is read, once, for the candidates, each
lookup of a code's label by the composition's language one unit per started KiB of the language, and choosing a value
one unit per started KiB of its RM type's name, which the choice is dispatched on. Resolving a template's RM type name
in the RM registry (which strips whitespace from it and hashes it) is charged one unit per started KiB of the name, once
per resolution: once per occurrence planned, per child's owner and per collapsed level, each resolved type reused for
every rule asked of it; deciding whether a node is a structure costs two such units (the structural set, then the
registry). An unlisted group's value is chosen from the
caller's terminology rows, which are not length-bounded, in one pass without sorting: each row's language comparison,
its code's lookup and its comparison with the ordinally first code so far are charged by what they read (a comparison
one unit per started KiB of the shorter code). Finding a value's primitive constraint charges each attribute and
object its scan visits. An ordinal's code and an empty locatable's coded name code are charged
as text with the label or name they are queued with. Reading the planned fields indexes a listed coded input's or an
ordinal's codes once, each charged one unit and one more per whole KiB of the code before it is hashed. The encoded values are written (a
string in 256-character segments) into a buffer whose hard allocation bound is the encoded cap plus 8 KiB: a request
for room past it is refused `output-limit` before anything is allocated. Separately, the JSON writer's largest single
request is 4,608 bytes (a 256-character segment, up to 6 escaped characters each for a `\uXXXX` escape, 3 bytes
reserved for each), so every request is granted while the bytes written are at or below the cap. The cap itself is
exact, checked after each segment, escaped text included, so one large value is refused before the buffer grows to its
size. The template parser reads at most 64 nested constraint objects, so the depth cap admits the deepest template it
reads.

| Cap (`TemplateExampleGenerator`) | Value | Code |
|---|---|---|
| `MaxDepth` | 64 | `depth-limit` |
| `MaxNodes` | 10,000 planned occurrences, staged and materialized objects | `node-limit` |
| `MaxTextCharacters` | 1 Mi UTF-16 units | `text-limit` |
| `MaxWorkUnits` | 1,000,000 | `work-limit` |
| `MaxEncodedBytes` | 10 MiB of encoded field values (`MaxOutputBytes`); also the bound a host renders the example within | `output-limit` |

`Examples/TemplateExampleLimitTests` pins each limit at its measured need and one below, the caps against higher caller
limits, the allocation of minima of one and two million repeats, of 4,000 and 8,000 children under a small work cap,
and of one 200,000- and 400,000-character value under a 4 KiB encoded cap (each also at its need and one below), the
work of 100 and 200 listed names that each fail as a filler (quadratic, as its replans' rescans are), and
values of escaped characters (`é` and `<`, six bytes each, and a tab, two) at exactly their encoded need and one below.

Refusals are at `/` with a fixed message and never quote the template (an aqlPath would quote its node ids). This
holds for a refusal of the reading pipeline the planned fields go through too: its own path (an RM path, or a key built
from the web template's ids, which come from the template's terms) is not reported.

| Code | When |
|---|---|
| `missing-evidence` | A required value has no admissible choice: an unlisted code, a quantity without unit rows. |
| `unsatisfiable-constraint` | A required value or count cannot meet its constraint: a pattern, an empty range, minima beyond a cardinality. |
| `unsupported-branch` | A required branch has no example form: a slot that must be filled, a fragment-only type, a mandatory attribute with no route. |
| `unresolved-term` | A required code has no display in the template's labels or the caller's rows. |
| `unsupported-template` | No source OPT, a reserved root id, or parser warnings the template validator reports against every composition. |
| any read refusal or limit code | Reading the planned fields refused them (for example `missing-required` for a name no term derives). |

**Terminology prerequisite.** The composition's category and an unlisted ISM state need a display from the web
template's rubric provider or the caller's terminology rows; without either, the example is `unresolved-term`, never a
guessed display. An unlisted setting does not: when the caller has no `setting` row in the composition's language, it is
the built-in pair `238` / `other care` (Simplified Formats 6.16). A host therefore supplies the same operator rows it
reads with (see Terminology rows).

### Corpus

`Examples/TemplateExampleCorpusTests` generates the example of all 39 templates of the corpus (the 32 CNF
`valid_templates` OPTs, the two openFHIR fixtures and the five authored templates that generate a web template), with
an operator's rows in the corpus languages: **35 are generated, 4 refused**. Every generated example has no
`RmValidator` or `TemplateValidator` finding against its source OPT, no warning and no `uid`, and reads back to the same
canonical composition from its FLAT and STRUCTURED writes and through canonical JSON and XML. The refusals are pinned:

| Template | Code | Why |
|---|---|---|
| `removed_optional_elements/minimal_action_removed_language.opt` | `missing-required` | It declares no language and its terms carry none, so no composition name can be derived. |
| `validation/cardinality_of_section.opt` | `unsatisfiable-constraint` | The content admits one member, but its sections require at least 1, 1, 3 and 3. |
| `validation/clinical_content_validation.opt` | `unsupported-template` | A constraint outside any attribute, which the validator reports against every composition. |
| `openfhir/KDS_Laborbericht.opt` | `unsatisfiable-constraint` | The observation's mandatory history has one event, which requires a coded text naming a FHIR value set with no listed code; without that event the history has no member. (Its optional `other_context` is left out.) |

The two remaining authored templates are invalid and have no web template, so their example is refused at that stage,
before generation (`WebTemplateGenerationException`); both are pinned too:

| Template | Web template code | Why |
|---|---|---|
| `TestData/unresolved_reference.opt` | `unresolved-reference` | An internal reference names a path no object of the template has. |
| `TestData/cyclic_reference.opt` | `depth-limit` | An internal reference reaches its own ancestor, so its expansion never ends before the depth limit. |

## Divergences

The Simplified Formats specification (4.1) gives one example and says the web template is separate from the data
formats, so beyond the example the generator follows the specification's rules (4.2.1 ids, 4.6 level removal,
4.7 `other`) and, where those are silent, the observable behaviour of EHRbase. These are all the places where the
output differs from the specification's example or from EHRbase, or goes beyond them. Each entry starts with a stable
id; the rules of the [EHRbase oracle comparison](#ehrbase-oracle-comparison) name these ids.

Differences from the specification example:

- `sem-ver`: the example has a `semVer` member. This generator writes none: the OPT model does not read a template
  semantic version.
- `example-context`: nodes that come from the OPT and are not locatable (`category`, `context`, an interval bound) have
  no `name` and `nodeId ""`, as `context` in the example. The example's `context` has `min` 1 because its template
  requires it; the generator takes the OPT's occurrences for a constrained `context` and writes 0 for a generated one.
- `example-id-suffix`: duplicate sibling ids get `_1`, `_2` (the specification's table; the example has
  `blood_pressure_1`).

Differences from EHRbase (observed behaviour of its web template parser and REST filter, and of the EHRbase 2.39.0
captures in `vendor/ehrbase-oracle`):

- `id-suffix`: duplicate sibling ids: EHRbase appends `2`, `3` without a separator; this generator uses `_1`, `_2` (the
  specification).
- `root`: the root is named after the template id, and its id is built from that name, as in the specification
  example (`Blood_Pressure_Demo.v0`); its `aqlPath` is `""`, as in the example. EHRbase names the root like any other
  locatable node, with the term of its archetype (`Minimal` for the template `minimal_observation.en.v1`, id
  `minimal`), and writes no `aqlPath` on it.
- `synthetic-names`: a node the generator adds for an RM attribute is named after the attribute with the first letter
  in upper case (`Start_time`, `Ism_transition`), as in the specification example (`Language`, `Composer`); EHRbase uses
  the attribute name as it is (`start_time`). The ids are the same.
- `non-locatable-name`: EHRbase puts a `name` (and usually a `localizedName`), the attribute name, on non-locatable
  nodes the OPT constrains; this generator does not, and writes `nodeId ""` for them, where EHRbase writes no `nodeId`.
- `name-predicates`: a name predicate is written `[at0004,'Pulse Rate']`; EHRbase writes
  `[at0004 and name/value='Pulse Rate']`. This generator writes one only where siblings share a node id (see aqlPath
  and name predicates); EHRbase also writes one on every segment whose name the template fixes to a single value
  (`/content[...,'Section #0']/items[openEHR-EHR-EVALUATION...]` here is
  `/content[... and name/value='Section #0']/items[openEHR-EHR-EVALUATION... and name/value='Evaluation #0']` there).
  Both address the same data in a composition that conforms to the template.
- `sibling-order`: children are written in the OPT's order, followed by the nodes the generator adds for RM attributes
  in a fixed order (for a composition `category`, `language`, `territory`, `composer`, `context`, as in the specification
  example; an action's `ism_transition` first), and an interval's `lower` before its `upper`. EHRbase places the nodes
  without an at-code or archetype id differently (its RM metadata order, `ism_transition` last, interval bounds in OPT
  order). Children with an at-code or archetype id are in the same order in both. A client addresses nodes by id or
  path, not by position.
- `languages`: EHRbase reads the languages of the OPT description details; this generator reads the languages of the
  OPT ontologies, with the default language first. A language that is only in the description is not listed.
- `term-bindings-and-depends-on`: EHRbase emits neither `termBindings` nor `dependsOn`; this generator emits both (see
  above).
- `opt-annotations`: the OPT's own `<annotations>` section (items per path, such as `fhir_mapping` in
  `KDS_Laborbericht.opt`) is not read: the template parser skips it, so `annotations` only ever holds the term comment.
  EHRbase also reads OPT annotations into a node's `annotations` (`annotations.other`). None of the compared OPTs has an
  `<annotations>` section, so the comparison does not show this.
- `openehr-rubrics`: EHRbase bundles the openEHR terminology and labels `openehr` codes; this generator only has the
  optional port, so without it those items have only `value`.
- `local-terminology`: a `local` terminology is never written: listed local codes are the archetype's own at-codes, as
  in the specification example (`position` has no `terminology`), and free-text `code` and `value` inputs leave it out
  too. EHRbase writes `terminology: "local"` on the `code` input of a local coded text, a careflow step's `code`
  included, and on both free-text inputs when the OPT names `local` without codes.
- `internal-references`: EHRbase does not expand `ARCHETYPE_INTERNAL_REF`; this generator expands them at the use site.
- `temporal-ranges`: temporal ranges (`validation.range` of date, time and date time) are written as text bounds, an
  extension; EHRbase does not emit them. A temporal pattern is passed through as written, without EHRbase's pattern
  checks.
- `duration-range`: a `DV_DURATION` range or assumed value is not split over the field inputs (EHRbase does); it is
  warned, and each field keeps its `>= 0` range.
- `duration-pattern`: a `DV_DURATION` pattern limits the inputs to the fields it names (`PTM` gives `minute`). For the
  pattern `PTM` EHRbase writes no inputs at all, which leaves nothing to enter.
- `string-pattern`: the pattern of a `String` constraint (`action_archetype_id`) is written as `validation.pattern`;
  EHRbase writes no validation for it.
- `quantity-unit-text`: a `DV_QUANTITY` without unit rows has `unit:TEXT`, since there is no list to choose from;
  EHRbase writes `unit:CODED_TEXT` without a list.
- `unrepresented-constraints`: constraints the inputs cannot express are warned with `unrepresented-constraint`:
  `media_type`, `is_integral`, `width`, a quantity `property` without unit rows, open name lists and the other cases
  listed under Diagnostics.
- `element-choices`: the value children of an element have `min` 0, since only one of them can be the value; EHRbase
  takes `min` from the occurrences of each value object (1 when the OPT writes 1..1). The children generated for an
  element without a value constraint are not `inContext` (EHRbase marks them; neither marks the children of the OPT's
  value alternatives).
- `interval-bounds`: the `lower` and `upper` nodes of an interval have `min` 0, because the RM attribute is optional
  and the OPT gives it existence 0..1; EHRbase takes `min` from the occurrences of the bound object (1 when the OPT
  writes 1..1). See `sibling-order` for their order.
- `careflow`: the `currentStates` of a step list each state code once. The `careflow_step` and `current_state` nodes
  have `max` 1 (the unfiltered EHRbase parser copies the prototype's `min` into `max`), and `careflow_step` has `min` 0,
  since it is optional in the RM (EHRbase writes 1). An action always has `careflow_step`, also when the OPT does not
  constrain `ism_transition`; EHRbase then builds `ism_transition` like any RM attribute node, without
  `careflow_step`, the RM-optional attribute. A step's `code` has no `terminology` (see `local-terminology`).
- `in-context-names`: `inContext` is set by RM attribute name on direct children by parent type (see above); EHRbase
  compares against the parser's ids, so a mixed-case entry such as `healthCareFacility` never matches. This generator
  matches `health_care_facility`.
- `in-context-generated-parents`: `inContext` is set wherever the parent comes from. EHRbase sets it only on the
  children of nodes the OPT constrains, and on an action's `ism_transition` only when the OPT constrains it, so a
  generated `context`'s `start_time` and `setting` and a generated `ism_transition` with its `current_state` and
  `transition` are not marked there. The specification example marks `start_time` and `setting`.
- `instruction-details`: `ACTION.instruction_details` is optional in the RM, so without an OPT constraint an action has
  no node for it (see Synthetic RM attribute nodes). EHRbase writes its two RM-mandatory attributes as
  `instruction_details/activity_id` (`STRING`) and `instruction_details/instruction_id` (`LOCATABLE_REF`), both `min` 1,
  directly under the action.
- `cardinalities`: `cardinalities` are written only for multiple attributes with a non-trivial cardinality, with `min`,
  `max` and `ids`; there is no `excludeFromWebTemplate` and no entry for an optional single attribute.
- `quantity-unit-details`: quantity `UnitsSystem`, `UnitsDisplayName` and the precision of an assumed value have no
  place in the input shape and are not written.
- `coded-defaults`: a coded text and an ordinal default is applied to the code only (the value and terminology leaves
  are not representable), so it is warned; see Template default values.
- `empty-name-id`: an empty or all-punctuation name gives the id `id` (EHRbase fails).
- `id-alphabet`: ids use the Unicode-alphabetic approximation described under Ids; it can differ from Java's
  `\p{IsAlphabetic}` for characters at the edges of the property (for example other symbols or marks).
- `same-path-elements`: two OPT `ELEMENT`s with the same node id and the same name in one attribute (for example a coded
  and a text alternative of the same data point) get the same `aqlPath` with a name predicate and ids that differ only
  by suffix; the path alone does not tell them apart.
- `malformed-xsi-namespace`: `cache/case.opt` and `cache/case2.opt` declare the `xsi` namespace without its colon
  (`http //www.w3.org/...`). The template parser accepts that (see the Templates README), so this generator reads the
  whole template; EHRbase reads none of its typed constraints and returns a web template with only the composition's
  RM attribute nodes and unconstrained `category` and `context`. Only the differences that follow from that are
  accepted, each pinned on both sides: the nested archetype roots EHRbase dropped and everything below them (EHRbase
  has no node at the root's path); a coded text the OPT constrains with a code list (EHRbase's inputs are those of an
  unconstrained `DV_CODED_TEXT`, ours the OPT's terminology and codes); the `min` of a node below the root (EHRbase's
  is the RM default of its attribute, ours the OPT object's lower occurrence bound); and `inContext` on RM attribute
  nodes under a node below the root that the OPT constrains. Any other difference in these captures, the root's
  `min` and `max` included, is unclassified.

Differences of the FLAT and STRUCTURED formats from the Simplified Formats specification (1.1.0) and from EHRbase
2.39.0. The ids that classify composition oracle differences, or name a measured capture shape, are used by
`Oracle/composition-differences.json` and `Oracle/CompositionOracleShapeTests`:

- `sdt-strict-fields`: every field must bind; an unknown key, suffix, root or context field refuses the whole read
  (EHRbase also refuses unconsumed parts). Names match as supplied: no re-slugging, case folding or trailing-digit
  stripping beyond `sdt-second-id`.
- `sdt-root`: both root spellings are read, this package's web template root id (`Tree.Id`, named after the template
  id as in the specification example) and EHRbase's (the root archetype's term id, such as `minimal` for
  `minimal_observation.en.v1`), one per document; writes always use `Tree.Id`. Every captured readback uses EHRbase's
  spelling (46 of 46 on stack A, 12 of 12 on stack C).
- `sdt-context`: EHRbase writes context fields at the root (`<root>/start_time`, `<root>/setting|…`,
  `<root>/_participation:i|…`) and cannot read them back. They are read, only at the root, only where the template
  admits them, and only into EVENT_CONTEXT (never into entries' `other_participations`); writes use the `context/…`
  route of the web template. Measured: 43 of 46 stack A readbacks (12 of 12 on C) carry root start time and setting,
  37 (11) carry root participations.
- `sdt-second-id`: EHRbase spells the second of two same-base siblings `minimal2` where the generated id is
  `minimal_1` (see `id-suffix`). The spelling is read under EHRbase's root prefix only, for exactly two same-base
  siblings whose generated names prove the collision and when no literal child owns the spelling; anything else is
  `ambiguous-route` or `unknown-key`. Never written. Three stack A readbacks use it.
- `sdt-structured-value`: STRUCTURED is read in both the specification's `id:i` form and EHRbase's position-indexed
  arrays (`"_link": [a, b]`); `|value` beside sibling parts carries a bare value (a proportion's quotient, a timing's
  text) and is normalized before duplicates are checked. Writes use `id:i` singleton arrays. Measured on stack A
  STRUCTURED: 16 `|value` carriers, 4 multi-item position arrays (stack C: 7 carriers).
- `sdt-party-ref`: EHRbase writes a composer reference as `|id` and `|id_namespace` without its type or id class. The
  read builds `HIER_OBJECT_ID` with the exact id and namespace, invents no scheme, and infers `PARTY_REF.type` by role
  (`PERSON`) with an `assumed-reference` warning. EHRbase's own parser instead requires a `GENERIC_ID` scheme and
  refuses its own output (vendor README, "Re-ingest"). All 46 (12) captured composers read back equal.
- `sdt-related`: a participation's `/relationship` (the specification's performer relationship) makes the performer
  `PARTY_RELATED`; it is never collapsed into `PARTY_IDENTIFIED`, which EHRbase's parser does. 37 (11) captured.
- `sdt-mode`: a participation `|mode` text resolves to its code only through a caller terminology row (see
  Terminology rows); without one the read is refused `unresolved-term`, never given an invented code. EHRbase bundles
  the openEHR terminology and re-derives `193` from `not specified`. 37 (11) captured modes.
- `sdt-history-origin`: neither EHRbase emitter carries `HISTORY.origin`; a read without `history_origin` derives it
  from the earliest event time of that history (design section 5) with a `defaulted-time` warning. Where the source
  origin was not the earliest event time, the read differs from EHRbase's canonical: 17 of 46 stack A cases. This
  package always writes `history_origin`.
- `sdt-rm-version`: neither emitter carries archetype details; a read derives `rm_version` `1.1.0`
  (`RmRelease.Version`), where EHRbase's canonical keeps the source release (`1.0.2`): 103 values on stack A, 24 on C.
  A write carries any other release in `_archetype_details|raw`, so this package's own documents keep it.
- `sdt-child-template`: EHRbase's canonical repeats the template id on archetyped nodes below the root; the read
  derives a template id below the root only from a nested OPT template id: 57 values on stack A, 12 on C. The root's
  template id always matches.
- `sdt-source-archetype`: four stack A sources declare the composition's archetype id in an entry's archetype details;
  the read derives the entry's own archetype id, which is its unchanged node id.
- `sdt-ordinal-term`: FLAT carries no ordinal symbol terminology; it comes from the template's ordinal list, else
  `local` with an `assumed-terminology` warning. 7 captured ordinals carry none on stack A (4 on C); the two in
  `nested.en.v1` cases have the external `com.cabolabs.openehr.opt` in EHRbase's canonical and read as `local`.
- `sdt-media-term`: FLAT carries no media type terminology; the read uses `IANA_media-types` (the RM's), equal to
  EHRbase's canonical for both captured values. Other terminologies need `|raw`.
- `sdt-implied-identity`: locatable names and node ids the wire does not carry (253 names and 264 node ids over stack
  A) are derived from the web template and the OPT; every one matches EHRbase's canonical. An explicit `_name`
  overrides (11 captured), `_uid` is kept verbatim (46).
- `sdt-value-ordinal`: `|value|ordinal` and other nested suffix pipelines are refused; the specification's section 5.28
  ordinal is `|ordinal`, `|code`, `|value` of one occurrence.
- `sdt-ctx-namespace`: reference namespaces come from `ctx/id_namespace` (section 6.2), not the stray `ctx/namespace`
  of section 6.4, which is `unknown-context`.
- `sdt-entry-territory`: there is no ENTRY `territory` field although the chapter tables list one: the RM has no such
  attribute.
- `sdt-optional-context`: EVENT_CONTEXT and INSTRUCTION `expiry_time` are optional (RM), despite required columns in
  sections 5.1 and 5.3.
- `sdt-feeder-audit-details`: `originating_system_audit` and `feeder_system_audit` are FEEDER_AUDIT_DETAILS (`|system_id`,
  …), not PARTY_IDENTIFIED as one table row suggests.
- `sdt-quantity-scalars`: section 5.33 reverses the scalar kinds of quantity parts; the examples and the BMM are
  followed (`|magnitude` real, `|precision` integer).
- `sdt-interval-included`: an absent included flag is true on a bounded side (the specification's default) but false
  on an unbounded side (the RM invariant); writes emit every false flag.
- `sdt-proportion-quotient`: the proportion's bare value is the calculated quotient: written when finite, checked
  against numerator / denominator on read, never used to replace them.
- `sdt-temporal-verbatim`: dates, times, date times and durations keep their original ISO 8601 text (basic or extended
  form, precision, offset); nothing is normalized.
- `sdt-raw-fragment`: `|raw` (section 4.2.6) holds a typed canonical object only, at the smallest addressable RM
  object slot, never the root; it is checked against the template like ordinary fields.
- `sdt-archetype-details`: `_archetype_details` is a fragment only, admitted only at an archetype root and only with
  the route's archetype id and the composition's (or a nested) template id.
- `sdt-instruction-details`: `ACTION/_instruction_details` (`|composition_uid`, `|path`, `|activity_id`, section 4.2.5)
  is read and written without a web template node (see `instruction-details`).
- `sdt-uid-type`: a `_uid` with three `::` parts is an `OBJECT_VERSION_ID`, otherwise a `HIER_OBJECT_ID`; a
  version-like hierarchical id (CNF `composition_evaluation_test__full`) is written as `_uid|raw`.
- `sdt-link-meaning`: a LINK meaning reads as `|meaning` text or the section 4.2.5 coded form `|meaning|code`, …;
  a coded meaning is written in that form.
- `sdt-compact-identifiers`: the compact `ctx/participation_identifiers` form is read, never written.
- `sdt-list-order`: FLAT orders one RM list by template order; a composition whose `content` interleaves template
  siblings differently cannot be written (`unrepresentable`), since the root is never a fragment (CNF
  `clinical_content_validation__full`).
- `sdt-null-flavour`: `_null_flavour` admits only the four openEHR codes (253, 271, 272, 273), on read and on write.

## EHRbase oracle comparison

`test/Ignixa.OpenEhr.Sdt.Tests/Oracle` compares this generator's web template (default options) with the one EHRbase
2.39.0 returned for the same CNF OPT, for each of the 30 captures in
`vendor/ehrbase-oracle/captures/templates/web-templates` (26 primary templates and 4 duplicate-id variants, paired with
their OPT through the capture's `uploads.json`; EHRbase refused the other two valid templates). The captures are
evidence of what one implementation does, not a specification; agreement is not conformance.

- **What is compared.** JSON structure, not bytes: member order inside an object is ignored, everything else counts,
  including the order of children, inputs and list items. Nodes are aligned by RM type and `aqlPath`, never by id; both
  name predicate forms are read, an EHRbase path that only adds name predicates aligns with ours, and nodes with equal
  keys pair in document order. A collapsed element's value node and each choice child carry their own RM type at the
  element path plus `/value`, so they need no special case. Inputs are matched by suffix, list items by value and the
  entries of `localizedNames`, `termBindings` and the other maps by key.
- **The table.** `Oracle/oracle-differences.json` holds narrow rules. Each names a divergence id from the list above,
  the members and changes it covers and a condition in `Oracle/OraclePredicates.cs` that checks the exact shape the
  divergence describes (the id rule, for example, accepts only `base_N` against `base` followed by N+1). Every
  difference must be classified by exactly one rule. A rule that names an id missing from the Divergences section, or
  that classifies nothing, fails the tests. The test output lists the count of each rule per capture.
- **Reading a failure.** Each unclassified difference is reported as
  `<capture> '<aqlPath>' (<rmType>) <member>: <change>; ours <value>, EHRbase <value>`, followed by why no rule took it:
  no rule covers that member and change, a covering rule's condition was false, or several rules matched. Members are
  written like `inputs[code].list[433].label` (keys in brackets); `#node` is a node only one side has, `#parent` a node
  aligned under different parents, `#children-order` and `#order` a different order. A new difference is either a
  generator change to correct, or a divergence to add to the list above with its rationale and then classify with a
  narrow rule.

The golden snapshots in the test project (`test/Ignixa.OpenEhr.Sdt.Tests/Golden`) guard against unintended change
and are not evidence of agreement with another implementation; the oracle comparison is. They are regenerated with
`IGNIXA_SDT_UPDATE_GOLDEN=1`, which also makes the run fail so a regeneration is never green.

## EHRbase composition oracle comparison

`test/Ignixa.OpenEhr.Sdt.Tests/Oracle/CompositionOracleTests` reads every FLAT and STRUCTURED composition EHRbase
2.39.0 returned (`vendor/ehrbase-oracle/captures/compositions`, stack A: 72 fixtures, 46 readback triples, 26 refused on
create; `captures/variants/compositions`, stack C: 15 fixtures, 12 triples, 3 refused) through the public `Read` with
the web template of the OPT that held the case's template id (stack A: the primary upload of `templates/uploads.json`;
stack C: the case's exact `template_opt` in `variants/uploads.json`; SHA-256 and generated template id confirmed), and
compares each result with EHRbase's canonical readback of the same case. 116 reads, none refused. The captures are
evidence of what one implementation does, not a specification.

- **What is compared.** Both sides are typed: EHRbase's canonical JSON is deserialized as an RM composition with
  `OpenEhrJson` (its normalized placeholder UIDs stay strings) and serialized like ours. Objects are compared member by
  member, every leaf and metadata included; list items align by archetype node id and name with an occurrence ordinal
  among equal keys (other items by position), so a missing or extra node is its own difference, a runtime type change
  shows as a differing `_type`, and a reordered list is an `order` difference. The FLAT and STRUCTURED reads of each
  case must decode to the same composition with the same warnings. The read supplies one caller terminology row,
  participation mode `193` "not specified" (openEHR terminology), the only mode the captures use; the vendor README
  ("Emitter omissions") measures that the wire carries only its text.
- **The table.** `Oracle/composition-differences.json` holds one narrow rule per divergence id above: the stacks and
  formats it applies to, the RM type and member it covers, the change, a predicate in
  `Oracle/CompositionOraclePredicates.cs` that checks both sides and the wire (the history origin rule, for example,
  requires that the wire has no `history_origin`, does not carry EHRbase's origin anywhere, and that ours is the
  earliest event time with a `defaulted-time` warning there), and its pinned count per stack and format. Every
  difference must be classified by exactly one rule; a rule that classifies nothing in a scope, an id missing from the
  Divergences section, or a count that moves fails the tests.

  | Rule | A FLAT | A STRUCTURED | C FLAT | C STRUCTURED |
  |---|---|---|---|---|
  | `sdt-rm-version` | 103 | 103 | 24 | 24 |
  | `sdt-child-template` | 57 | 57 | 12 | 12 |
  | `sdt-source-archetype` | 4 | 4 | | |
  | `sdt-history-origin` | 17 | 17 | | |
  | `sdt-ordinal-term` | 2 | 2 | | |
- **Shapes.** `Oracle/CompositionOracleShapeTests` pins what the wire carries that binds without a canonical difference
  (alternate root, root context fields, the `minimal2` alias, STRUCTURED carriers and arrays, composer references,
  related performers, mode texts, ordinals and media types without terminology, derived names and node ids), each under
  its divergence id, and checks what the read made of it.
- **Reading a failure.** An unclassified difference is reported as `<stack> <case> <format> '<RM path>' (<owner RM
  type>) <change>` with its candidate rules and why each predicate was false; values are never printed. A new difference
  is either a defect to correct in the owning area, or a divergence to add above with its rationale and a narrow rule.
  Read failures are never waived.
