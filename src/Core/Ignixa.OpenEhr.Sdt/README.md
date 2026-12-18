# Ignixa.OpenEhr.Sdt

Generates the openEHR web template (`application/openehr.wt+json`) from a parsed operational template
(ADR 2612, contract C-SDT@1 part 1). The web template describes, for every field of a composition, a
simple id, the archetype path, the occurrence limits, localized names and the inputs a form needs. This
package contains the generator and the JSON writer, and the FLAT and STRUCTURED data formats that use the web
template ids and paths (C-SDT@1 part 2, see [FLAT and STRUCTURED compositions](#flat-and-structured-compositions)).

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

- Depth counts removed levels and expanded references too, so a level that does not appear in the JSON still
  uses depth.
- Nodes counts every node created (removed and synthetic ones too) and every input list item.
- Work counts one unit per constraint object or attribute visited, reference step, term lookup, listed name or
  code of an explicit name constraint, sibling id assignment and binding; for indexing the ontologies when generation starts, one per
  ontology, one per language of each ontology and, when an ontology repeats an archetype id and language already
  indexed, one per term it merges plus, on the first such merge, one per term already indexed (copied once); for
  indexing the template defaults by path when generation starts, one per default plus one per character of its
  differential path and RM attribute name; one per default examined at each node on its path (a default
  that cannot be mapped is still charged at every matching node); one per KiB of default value XML, plus one, for
  each default once; and for an action's `careflow_step`, one per listed step, one per current state code of each transition
  and one per current state given to each step, so a long step list times a long state list is refused rather
  than built.
- Term binding keys are hashed only once charged: besides its unit, a binding costs one more per KiB of its code
  when its archetype's bindings are indexed by code, and per KiB of its terminology when it is read, and looking a
  code up costs one per KiB of the code. Keys shorter than 1 KiB add nothing.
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

The template parser has its own limits (see the Templates README); they are separate from these.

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

`FlatFormat` and `StructuredFormat` (C-SDT@1 part 2) read a composition from, and write it to, the FLAT and STRUCTURED
JSON forms of a web template generated by this package. Both are stateless and thread-safe.

```csharp
var flat = new FlatFormat();
SdtReadResult read = flat.Read(document.RootElement, webTemplate, options);   // bound size and depth before parsing
if (read.IsSuccess) { Composition composition = read.Composition; /* read.Issues: warnings */ }
JsonElement written = flat.Write(composition, webTemplate);                   // throws SdtWriteException on refusal
```

* A read returns the composition and its warnings, or exactly one error and no composition. It checks mandatory RM
  attributes only: run `RmValidator.Validate` and `TemplateValidator.Validate` against the source OPT before persisting.
* A write returns an owned JSON value whose read restores the same canonical composition, or throws with one fixed
  issue and returns nothing. Values the fields cannot carry go into the smallest addressable typed fragment (`|raw`);
  where none is legal the write is refused `unrepresentable`. An occurrence with nothing but derived identity (an empty
  section) is written with its `_name`, so reading restores it.
* A fragment is no way around the template or a field's check, in either direction. Every locatable on a web template
  route keeps its route's node id and archetype identity. One no route reaches must be admitted by the operational
  template, and its subtree is checked against what admits it: the one child constraint of its node id (same-id
  siblings no route tells apart by name refuse it), a slot whose
  `archetype_id/value matches {/pattern/}` assertions include and do not exclude its archetype id (any other assertion
  form is `unsupported-template`), or an attribute the template leaves open. Below an open attribute or a slot filler
  no archetype root may claim a template or an archetype id other than its own node id. Identity changes are
  `template-mismatch`; unadmitted objects are `template-mismatch` on read and `unrepresentable` on write. An
  `ELEMENT.null_flavour` outside the four openEHR codes is `invalid-value` on read and `unrepresentable` on write, as
  its `_null_flavour` field is.
* Fields on the node generated for an event's `offset` are unknown (`unknown-key`): the offset is derived from the
  event time and the history origin, not an RM attribute. An event composition (`433`) without context is refused on
  write (`unrepresentable`): reading would create one.
* An explicit coded field whose terminology is taken from a template list that names none is read as `local` with an
  `assumed-terminology` warning, as context defaults are.

**Identity restatement (decision 1a, option A).** ADR 2613 intends the formats to reuse the Paths composition builder;
its identity helpers are internal to Paths and the builder is not a faithful deserializer (design section 1), so reading
is a route-based deserializer. Locatable names come from this package's web template nodes (a collapsed level's from the
OPT terms of its owning archetype), and the openEHR RM rules for `archetype_node_id`, `ARCHETYPED` (use-site archetype id;
the template id on the composition, below only a nonblank nested template id; `rm_version` = `RmRelease.Version`) and the
`ELEMENT.null_flavour` codes (openehr 253, 271, 272, 273) are short restatements in `Formats/Construction`. A parity test
builds an instance of every corpus template with the Paths `CompositionBuilder`, writes and reads it here, and requires
equal identity at every locatable. Follow-up **M1-F28**: public `LocatableIdentity`/`NullFlavourCodes` helpers in Paths,
with both Sdt and the composition builder delegating to them.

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
