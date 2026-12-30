# Ignixa.OpenEhr.Templates

Parses openEHR operational templates (OPT 1.4, ITS-XML `Template.xsd`) into an immutable constraint
model and validates typed RM compositions (ADR 2612, contract C-OPT@1).

```csharp
using var stream = File.OpenRead("vital_signs.opt");
OperationalTemplate template = OperationalTemplateParser.Parse(stream); // stream is left open

IReadOnlyList<CObject> nodes = template.FindByPath(
    "/content[openEHR-EHR-OBSERVATION.blood_pressure.v1]/data[at0001]/events[at0006]");
string? text = template.TermText(bloodPressureRoot, "at0004", "en"); // "Systolic"
```

## Composition validation

```csharp
IReadOnlyList<TemplateValidationIssue> issues = TemplateValidator.Validate(composition, template);
```

Call this after construction or deserialization. It does not construct, serialize or change the
composition, and it does not call terminology services (a host can supply a pinned code-set membership
port; see [Code references](#code-references-c_code_reference)). Keep the mutable RM graph unchanged until
the call returns. The composition builder still checks construction and does not run template
validation. Use `RmValidator.CheckMandatory` separately for general RM invariants.

An empty result means the supported constraints pass. Check `Code` in program logic and use
`Message` for diagnostics. `Path` uses RM attribute names; it qualifies locatables by node id when
possible and uses 1-based positions within the same-id siblings for repeated ids, or within the
whole collection for members without an id. Collection-level
issues use the attribute path. Parse warnings are findings at `/`, with the original warning code
and OPT line and column; an incomplete OPT cannot pass silently.

### Diagnostic text limits (Templates and Paths)

Each parse, validation or composition build has a **256 Ki UTF-16 code-unit allowance** for
diagnostic text. An input field (attribute, node id, quoted value, type, target, etc.) contributes
at most 128 code units, including `...` when clipped. A cut does not split a surrogate pair.
Path segments are measured separately: a long path made up of ordinary short fields is not
clipped to 128. Excerpts do not change the stored OPT, parsed path text, predicate values or spans.

The producer measures the path, code, message and optional warning node id before rendering any
of them. A propagated parser warning is charged in full, with its position prefix, to the receiving
operation. The validator reserves text when a finding reaches the result, not when it tries an
alternative. Each match keeps structured findings for the current candidate and, until one
matches, the closest failure so far. Candidate and attribute visits and collection traversal
spend work units, bounding the number of speculative findings. Nested failures stay structured
until adopted; discarded alternatives spend no text. Each `Finalize()` starts with a snapshot of
staging findings **and their debits**; planning, copying and mandatory checks share the remainder. Diagnostics
are not refunded on deduplication. Mandatory checks use registry metadata during the build rather
than collecting an unbounded RM issue list and clipping it afterwards.

160 code units of the allowance are reserved for termination (including the parse exception's
position prefix). On the first finding that will not fit, validation returns a final
`diagnostic-limit` at `/`; build returns a final issue at `/` and no composition. The fixed message
is `The diagnostic text limit was exceeded.` The OPT parser instead throws with that reason at
the triggering XML node. Parse errors account for both `Reason` and its copy in `Message`, and any
retained inner message. XML reader error text is opaque and treated as one field; this contract
does not govern the framework's own allocation of an exception before the parser catches it.

Each validation allows 100,000 work units by default, shared across constraint attributes,
collection traversal, alternative match attempts, occurrence assignment (setup, graph
allocation, and searches), structural uniqueness, slot assertions, quantity rows, and scans of
caller-supplied exact-membership lists. Text work adds one unit per 64 UTF-16 code units (rounded up)
for text lookups, comparisons and lexical checks, including node and archetype metadata, quantity units,
temporal values and structural uniqueness. Parsed lists avoid a scan: string and code lookups pay for the
submitted text once; sorted ordinal rows pay for both symbol fields at the binary-search comparison
ceiling. Caller-supplied lists pay text work per comparison in addition to the per-entry charge.
Before each regex match, the validator charges one unit plus one per 64 UTF-16 code units of input
(rounded up), for both primitive values and slot assertions. The work-unit charge is unchanged and
separate from a 10-second cumulative monotonic pattern allowance. That allowance covers pattern
lookup, synchronous construction, waits for another caller's construction, and matching. It excludes
unrelated validation work and I/O. Each standalone `Validate` starts fresh; calls sharing a
`TemplateValidationWorkBudget` share the time allowance as well as the existing batch work-unit limit.
Time exhaustion or a match timeout produces the fixed `WorkBudgetExceeded` refusal rather than a
validation answer; it is neither a mismatch nor a syntax finding. Caller cancellation remains distinct.
The 10-second limit is cooperative: cache waits are cancellable and time limited, but one synchronous
construction (about 0.5 seconds observed, not a strict maximum) or one match (one-second regex timeout)
may run past the allowance before elapsed time and cancellation are checked. Ordinary commits make at
most two attempts, and FHIR source commits at most three; these are attempt limits, not wall-clock limits.

Import prepares temporal component masks, range bounds and their fractional precision,
exact-membership indexes, and internal reference path segments under the parser's admission limits.
Validation does not reparse those masks, bounds, or paths. String and slot patterns are prepared only
when a value reaches them. Separately,
RM conformance uses prepared type metadata, and RM attribute lookup uses canonical registry names.
Units, terminology identifiers, and literal exceptions use ordinal comparisons bounded by the metered submitted text.
Assumed values are retained in the model but are not consulted by validation. Traversal still pays for
the template declarations it visits, and diagnostic excerpts remain bounded separately.

Reference preflight and on-demand resolution use the same limit:
one unit per declaration visited in preflight, reference followed, target path step, and
candidate attribute or child inspected. The existing debit of one unit per target path character is
retained even though the lexical path is parsed only at import. Internal lookup uses document-local
attribute and node ID keys, not ordinal comparisons of the original path text against candidates.
Attribute descent uses the selected declaration directly; by-name descent uses an immutable
attribute index and inspects only declarations for that name. Alternatives under those
declarations still require scanning.
Override the limit using
`TemplateValidationOptions.MaxWorkUnits`. If the limit is exceeded, validation stops and returns
one `unsupported-constraint` finding instead of partial findings. This replacement can use the
entire text allowance, including the terminal reserve, because earlier findings have not been
rendered. It reports the affected path, or `/` if that path would put the replacement over the
allowance. The options overload also accepts a cancellation token; cancellation propagates as
`OperationCanceledException`.
For a batch, pass the same `TemplateValidationWorkBudget` to each sequential validation. That
budget adds a cumulative limit without removing the per-composition limit.
Use `TemplateValidationIssue.LimitReason` to distinguish work-budget exhaustion and diagnostic
truncation from ordinary validation findings without comparing display messages.

- Validation covers archetype-root identity and metadata, RM type conformance, existence,
  cardinality size and occurrences. An attribute not mentioned in the OPT remains unrestricted;
  an explicit `0..0` existence prohibits it. A null attribute is absent; a non-null empty list is
  present and subject to cardinality. Every list member must fit one alternative, and all
  alternatives' occurrence bounds must admit the same assignment. A failed alternative does not
  contribute issues when another alternative validates the member.
- Type, name, code, quantity, ordinal and primitive checks are scoped to the node selected by the
  constraint tree, including applicable `ARCHETYPE_INTERNAL_REF` targets. Reference preflight reports
  broken declarations even when the corresponding RM value is absent. Reference resolution is limited
  to 32 hops and 4096 characters per target path; that length limit does not apply to `FindByPath`.
  Hop-limit findings point to the starting declaration, not the reference where the budget ran out.
  Non-locatable nodes such as `ISM_TRANSITION` match by RM type and nested constraints, not OPT node id.
  `REAL` checks require CLR `double` storage and do not widen `float`.
  Archetype slots also require the class encoded in the archetype id to match the actual RM class.
  Slots enforce supported `archetype_id/value matches` assertions. A catch-all exclusion closes a
  specific include list but does not override it; a specific exclusion still denies a match,
  including under a catch-all inclusion. Slots cannot check the filling archetype's own definition.
- String patterns must be at most 4,096 UTF-16 code units, valid as standalone .NET regexes, and supported
  by the nonbacktracking engine when wrapped for whole-value matching. Longer text still loads as part of
  an admitted OPT; when validation reaches a value, it reports `unsupported-constraint`, as it does for
  malformed or unsupported patterns. Nonbacktracking construction is only a support check; the result
  is discarded. All values use the wrapped pattern with the .NET interpreter and a one-second match
  timeout. Matching uses a span so the cached interpreter does not retain the submitted string.
  Concurrent requests for the same pattern text share synchronous construction on one caller. The
  process-wide cache retains completed results (one interpreter or a deterministic unsupported outcome
  for length-admitted patterns) under a 16 MiB byte-weight budget. Weight includes a fixed bookkeeping
  charge, the UTF-16 key length, and same-thread allocations during interpreter construction and matching.
  Support-check allocations are not charged; unsupported outcomes incur only the key and bookkeeping charges.
  The cache evicts least-recently looked-up results to stay within budget and drops any result that
  exceeds 256 KiB of its own weight, including after matching. Eviction is not a refusal and does not
  invalidate work already using that result. Unexpected faults are not cached, and pending
  constructions do not count toward the budget. Cumulative allocation is an accounting estimate,
  not a measurement of retained memory or a process memory ceiling: temporary allocations are
  charged, and in-flight work and evicted results still in use can hold additional state.
  On .NET 10.0.16, interpreter construction for 30 distinct fixture patterns allocated 4,050 B on
  average (9,192 B maximum). With seven benign first matches per pattern and cache bookkeeping,
  measured weights averaged 5,481 B (11,658 B maximum), enough for about 1,439 such entries at the
  observed maximum under 16 MiB. The two engines agreed on all 210 measured matches.
  Only `ACTIVITY.action_archetype_id`
  also accepts the exact `C_STRING` pattern text (ordinal equality), for CNF data that stores the
  escaped pattern rather than the archetype id it matches. Any string list constraint still applies.
  List membership is ordinal (case-sensitive, empty entries count, `list_open` accepts unlisted values) on
  both the primitive and archetype-slot paths. Every parsed exact-membership list (`C_STRING`, `C_INTEGER`,
  `C_REAL`, `C_CODE_PHRASE` code lists and `C_DV_ORDINAL` rows) is read-only, keeps document order,
  duplicates and empty entries, and is indexed once at parse time, so each checked value costs one lookup
  rather than a scan of the entries: a hash lookup for strings and code lists, and a binary search over
  a private sorted copy for integers, reals and ordinal rows (at most floor(log2 n) + 1 comparisons;
  the list a caller sees is never reordered). Reals use `double.Equals` (`-0.0` equals `0.0`, `NaN` is
  rejected earlier); an ordinal matches only when value, terminology and code all equal a row. A list that a
  caller constructs keeps its supplied list and is scanned as supplied, one work unit per entry examined.
  Quantity rows are ranges and are scanned, one unit per row examined, and each slot assertion evaluated costs
  one unit. The duplicate-temporal-finding scan costs one unit per finding the branch already holds.
  Temporal checks use the RM ISO 8601 profile, including component patterns and timezone validity.
  OPT loading prepares both bounds of each date, date-time, time and duration range once, under
  the existing XML admission limits, while retaining the original lexical bounds. Validation
  reports `unsupported-constraint` only if it reaches a bound that the RM parser could not interpret.
  Manually constructed constraints still accept lexical bounds and interpret them during validation.
  Temporal ranges compare partial values from the beginning of their stated precision and normalize
  explicit offsets. If only one
  operand has an offset, the comparison reports `unsupported-constraint`: a date-time without a time
  component has no offset, and the validator does not assume UTC or a local zone for it. This applies
  whether the value or the bound is partial. Time and date-time constraints accept second `60`,
  but not `61` or hour `24`. Range comparisons order the leap second (including fractions) after
  `:59` and before the next minute's `:00`, including across midnight for date-times. For `C_TIME`,
  if normalizing the value or either bound to UTC moves it to another day, the range reports
  `unsupported-constraint` rather than assuming a date or wrapping the clock. A leap second
  belongs to its containing minute. Year `0000` is valid ISO 8601, so a template with a year-`0000`
  bound loads; but if the value or a bound it is compared with is in year `0000`, the range
  reports `unsupported-constraint`. Duration ranges use nominal openEHR magnitudes.
- Unsupported applicable forms produce `unsupported-constraint`, including external constraint or
  terminology-set references in a form the validator does not recognize (see
  [Code references](#code-references-c_code_reference)), negated attributes, unsupported assertion expressions, constrained
  keyed containers, and uniqueness comparisons that cannot be completed. Unique collections compare
  RM attributes structurally, including nested ordered lists and maps by ordinal string key regardless
  of insertion order. Numbers use exact, same-type CLR value equality, with no tolerance or coercion.
  Compatible interval storage closures compare by their actual bounds and flags when a bound is present.
  Uniqueness comparison is local to the collection: it stops at depth 128, at 100,000 comparison work
  units, or when separate cycles prevent establishing equality. Each comparison (including every prior
  member it is compared against, each nested object, RM attribute and list element) and each map entry
  also spends one walk work unit at the collection path, so it counts against `MaxWorkUnits`, a shared
  `TemplateValidationWorkBudget` and cancellation; the local 100,000 limit and its finding are
  unchanged and take precedence: a map's entry count is debited to the shared budget only after the
  local limit has admitted it. Outside a uniqueness check, unrelated
  RM fields are not visited; cycles or excessive depth in constrained data are reported.
- An OPT can constrain an RM *function* as if it were an attribute. A stored attribute of the same name is used
  first (`DV_QUANTITY.magnitude`). See [RM functions](#rm-functions).

### RM functions

`DV_PROPORTION.is_integral` is the only function the validator evaluates. The value then goes through the same
existence, scalar and budget checks as a stored Boolean. The rules are those of RM 1.1.0 `DV_PROPORTION`
(`vendor/openehr-bmm/openehr_rm_1.1.0.bmm.json`: `precision`, `is_integral`, and the invariants
`Is_integral_validity`, `Fraction_validity` and `Precision_validity`):

| Kind | `precision` | `is_integral` | Operands must be whole |
|---|---|---|---|
| `pk_fraction`, `pk_integer_fraction` | any | true | yes |
| other | `0` | true | yes |
| other | absent or `-1` (no limit) | true exactly when both operands are whole | no |
| other | any other value | false | no |

When operands that must be whole are not, no Boolean is correct, so the result is `rm-invariant` whatever the OPT permits.

For registered RM types, any other function that RM 1.1.0 or BASE 1.2.0 declares for the type, inherited ones
included, reports `unsupported-rm-function` and never passes. A name that is neither stored nor a function reports
`unknown-attribute`. Constraints on function names for scalar values instead report `unsupported-constraint`.
The function names are a static table; a test compares them with the vendored BMM, which is not read at run time.

### Code references (`C_CODE_REFERENCE`)

A `C_CODE_REFERENCE` is a `CCodePhrase` whose `ReferenceSetUri` is set. The OPT loader prepares the
text once into `CCodePhrase.Reference` (a `CodeReference` with `Text`, `Name` and `IsValueSet`); validation
does not reparse it. Two shapes are recognized, and the name must be
non-empty with no whitespace, control character, `?`, `&`, `#` or `|`:

| Reference text | `Name` | `IsValueSet` |
|---|---|---|
| `terminology:{id}` (CNF: `terminology:SNOMED-CT`) | `{id}` | `false` |
| `ValueSet/$expand?url={canonical}` (KDS) | `{canonical}` | `true` |

Any other text (including a value-set URL with a version `|` or extra query parameters) cannot be interpreted:
`Reference` is `null` and every code reaching the constraint gets `unsupported-constraint`, with or without a host.
Nothing is guessed from it.

**No-provider policy.** By default (`ValueSetMembershipPolicy.RequireProvider`), an applicable value-set
reference without a membership provider reports `unsupported-constraint`. Callers that deliberately
need terminology and syntax checks only (for example, during conversion) can set
`TemplateValidationOptions.ValueSetMembershipPolicy` to `ValueSetMembershipPolicy.LexicalOnly`.
That check does not establish set membership. A configured provider is used under either policy;
`terminology:{id}` references are unaffected by this policy.

For a supported reference and an `RM` `CODE_PHRASE`, the checks run in this order and stop at the first failure:

1. Existing code-phrase checks: non-empty `terminology_id` and `code_string`, plus any explicit
   `TerminologyId` or code list on the constraint (`code-phrase`).
2. Terminology: the instance `terminology_id` must equal `Name` ordinally. For a value-set reference the verbatim
   `Text` (`ValueSet/$expand?url=...`) is also accepted, because the KDS goldens store that full string; the
   canonical URL alone is accepted too. Otherwise `code-phrase`, "terminology does not match".
3. Code syntax: `code_string` must follow the repository's FHIR code convention (the same rule as the FHIR
   converter): non-empty, no leading, trailing or repeated spaces, single U+0020 as the only whitespace, and no
   control characters. Otherwise `code-phrase`, "not a well-formed code".
4. Membership: if a host provider is configured, it must affirm membership.

A value of any other RM type is reported as an incompatible specialized constraint, as for other specialized constraints.

**Host membership port.** Set the init-only `TemplateValidationOptions.CodeReferenceMembership` to an
`ICodeReferenceMembership`. `Contains(CodeReference reference, string terminologyId, string codeString)`
returns `CodeMembership.Member` (passes), `NotMember` (`code-phrase`, "not a member of the code reference
set") or `Unknown` (`unsupported-constraint`, "membership could not be determined"). Unknown and any
undefined value fail closed. The host is called only after the terminology and syntax checks pass, once per
checked code. Implementations must be deterministic, pinned by the host to a fixed local snapshot, must not
use the network, and must bound their own work. Host exceptions propagate to the caller.

**Budget.** The terminology comparison and the code syntax scan are debited before they run (one unit per 64
characters of the text read). Before a host call the validator debits `1 +` units of the reference text, the
terminology id and the code string, because the host reads all three; a budget one unit short means the host is
not called and a single work-limit finding is reported. The reference is parsed at OPT load, not per instance.

Diagnostic messages are generic and contain no instance or reference values; use `Path` to locate the node.

### CNF evidence

Canonical JSON is deserialized only in tests. The matching `nested.en.v1`, `persistent_minimal.en.v1`
and `composition_evaluation_test` pairs pass, including the supplied no-links variants for the first
two. Deliberate category mutations fail at `/category/defining_code`. The unchanged
`nested.en.v1__invalid_opt_doesnt_exist` fixture fails template identity; the unchanged
`cardinality_of_section__full` fixture has ten sections against an OPT whose `content` cardinality
allows one.

The matching `clinical_content_validation` pair produces no parser warning and **nine findings**. Four are genuine `name/value` mismatches
against the OPT's closed `C_STRING` lists on the top-level
`openEHR-EHR-EVALUATION.validation_evaliation_test` entries:

| Version | Composition name | Only allowed OPT name |
|---|---|---|
| `v0` | `Evaluation #2 with single element structure` | `Validation evaluation wth single` |
| `v2` | `Evaluation #3 test with tree structure` | `Validation evaluation test with tree` |
| `v1` | `Evaluation #4 with list structure` | `Validation evaliation test with list` |
| `v3` | `Evaluation #5 test with table structure` | `Validation evaluation test with table` |

The other five are not name mismatches: the `v0` OPT constrains its `ITEM_SINGLE` to the element
`at0005` and the fixture holds `at0002` (`node-id`; see "Stray children"), the `v3` OPT constrains `ITEM_TABLE.rotated`, which is not an
RM attribute (`unknown-attribute`), and the top-level instruction, action and observation have
archetype node ids that differ from their respective OPT archetype ids (`node-id`).

The matching query fixtures `minimal_evaluation_1`–`4`, `minimal_admin_1`–`3`, `minimal_action2_1`–`3`,
and `minimal_observation_1`–`4` pass unchanged. Each uses its corresponding minimal OPT
(`minimal_action_2.opt` for `minimal_action2_*`). Mutating each entry's `archetype_details.archetype_id`
produces an `archetype-id` finding at that entry's path.

All four `minimal_instruction` query fixtures pass unchanged: the activity's `action_archetype_id`
stores the exact escaped pattern (`openEHR-EHR-ACTION\.minimal\.v1`). The corresponding unescaped
archetype id also passes by regex match; an unrelated id fails at that attribute.

`minimal_action_2_with_proportion_is_integral.opt` permits only `is_integral = false`, and only kinds 3 and 4
(fraction and integer fraction), which the RM defines as integral. No proportion can satisfy both. The proportion is
optional, so a composition that omits it passes this OPT; one that includes it is refused. EHRbase accepts seven captured
compositions (`vendor/ehrbase-oracle/captures/variants/compositions/minimal_action*`) that hold whole-number
fractions, six with precision 1 and one with none. This validator refuses all seven with one `primitive` finding at
`is_integral`: strict RM gives true where the OPT requires false. This difference from EHRbase is deliberate.

The `all_types` query fixture against `Test_all_types.opt` accepts the count, quantity, and date-time
interval bounds and the action's `ISM_TRANSITION`. The `terminology:SNOMED-CT` reference on the observation's
`at0006` code holds (the instance uses terminology `SNOMED-CT`), so the unchanged pair has one finding: the instruction
description's `at0003` date (`2021-10-18` includes a day prohibited by `yyyy-??-XX`). Correcting the date in
memory leaves no findings. `all_types_v2` against `Test_all_types_v2.opt`
has exactly the same single date finding.
No vendored fixtures are changed.

The two `__invalid_wrong_structure` files in the canonical directory are malformed JSON and cannot
be handed to a typed validator. Other CNF composition fixtures supplied only as XML (including the
minimal entry combinations), or without a supported matching canonical JSON/OPT pair, are not
positive validator evidence. The runtime validator has no serialization dependency.

**Quantity property audit:** Scanning XML nodes typed `C_DV_QUANTITY` in every tracked vendored
`.opt` found no property without explicit unit rows. The 32 valid CNF OPTs contained 23 declarations:
16 with property and rows, two with rows only, and five with neither. The other 18 CNF OPTs contained
none (two are intentionally empty and could not be parsed as XML). The pinned OpenFHIR blood-pressure
OPT contained ten, all with property and rows. The two first-party test OPTs were also checked:
the Templates fixture had one with property and rows; `BloodPressurePosition.opt` had none.
This scan includes the OPT side of the paired CNF and pinned composition tests; there is no
property-only declaration to pair or infer a units mapping from. On an applicable property-only
constraint, the validator reports `unsupported-constraint` at the quantity path instead.

R7 does not cover F26 (unconstrained lexical validation), F27 (server responses) or F28
(`int[,]` uniqueness, generic slots and partial-vs-zoned temporal comparisons). F5 remains open:
there is no Laborbericht artifact at the pinned baseline.

## Model

The model mirrors AOM 1.4. Every type is immutable and safe to share across threads. Every collection the
parser returns, nested ones included, is a `ReadOnlyCollection<T>` or a `FrozenDictionary`, so casting it
back to a mutable interface and writing to it throws `NotSupportedException`.

| Type | AOM 1.4 |
|---|---|
| `OperationalTemplate` | `OPERATIONAL_TEMPLATE`: `TemplateId`, `Concept`, `Language`, `Definition`, `Ontology`, `ComponentOntologies`; plus parser `Issues` and template-level `DefaultValues` |
| `CObject` | `C_OBJECT`: `RmTypeName`, `NodeId` (`null` when empty), `Occurrences`, `Children` (its `CAttribute`s) |
| `CComplexObject`, `CArchetypeRoot` | `C_COMPLEX_OBJECT`, `C_ARCHETYPE_ROOT` (adds `ArchetypeId`, `TemplateId`, `TermDefinitions`, `TermBindings`) |
| `ArchetypeSlot`, `ArchetypeInternalRef`, `ConstraintRef` | `ARCHETYPE_SLOT` (with `Assertion`s), `ARCHETYPE_INTERNAL_REF`, `CONSTRAINT_REF` |
| `CPrimitiveObject` | `C_PRIMITIVE_OBJECT` with a `CPrimitive` item: `CString`, `CInteger`, `CReal`, `CBoolean`, `CDate`, `CDateTime`, `CTime`, `CDuration` |
| `CCodePhrase`, `CDvQuantity`, `CDvOrdinal` | `C_CODE_PHRASE` / `C_CODE_REFERENCE`, `C_DV_QUANTITY`, `C_DV_ORDINAL` |
| `CAttribute` | `C_SINGLE_ATTRIBUTE` / `C_MULTIPLE_ATTRIBUTE` (`IsMultiple`, `Cardinality`), `Existence`, `Children` |
| `Interval<T>`, `Iso8601Interval` | `IntervalOfInteger` / `IntervalOfReal`; date, time and duration ranges. A `null` bound is unbounded. |

ISO 8601 bounds and assumed values are kept as the text written in the OPT, after a lexical check.
Constraint patterns such as `yyyy-mm-??` are kept as written. Code strings are not reinterpreted: a
legacy binding such as `[SNOMED-CT(2003)::364090009]` is returned exactly as written.

## Paths

`FindByPath` takes `/` or a sequence of `/name` and `/name[predicate]` segments, starting at
`Definition`:

- `name` selects the RM attributes with that name.
- Without a predicate, every child object of that attribute matches.
- A predicate is a single at-code (`at0001`, or a specialised `at0001.1`) or archetype id
  (`openEHR-EHR-OBSERVATION.blood_pressure.v1`, optionally with a dotted version such as `.v1.0.2`),
  written exactly, without spaces. An archetype id may carry a namespace, as in
  `org.openehr::openEHR-EHR-OBSERVATION.blood_pressure.v1`. It matches the `ArchetypeId` of a
  `CArchetypeRoot`, or the at-code (`NodeId`) of any other node. A namespaced predicate matches only an
  `ArchetypeId` written with the same namespace, and an un-namespaced one only an un-namespaced id.
- Comparisons are ordinal. Results are in document order, and alternatives sharing a path are all
  returned.
- `ArchetypeInternalRef` targets are not followed.

A path that does not start with `/` throws `FormatException`. So does a path with an empty segment
(including a trailing `/`), an empty name or predicate, or text after `]`. A well-formed path whose
predicate has any other form throws `ArgumentException` rather than returning an empty list. These are
not supported:

- name predicates: `[at0001,'Systolic']`, `[at0001, 'Systolic']`, `[name/value='Systolic']`,
  `[at0001 and name/value='Systolic']`, and an archetype id with a name
- positional or other expressions, such as `[1]`, and bare words that are neither form

The whole path is checked before matching, so an unsupported predicate throws even after a segment
that matches nothing. A supported path that matches nothing returns an empty list.

## Terms

`TermText(root, code, language)` resolves a code in the scope of one archetype root. The same at-code
means different things in different archetypes, so callers must pass the root that owns the node.

1. If `language` is the template language, the code is looked up in the root's own `TermDefinitions`.
2. Otherwise, the code is looked up in the `Ontology`, then the `ComponentOntologies`, whose
   `ArchetypeId` equals the root's, for that language.
3. Otherwise the result is `null`. Text is never invented and never borrowed from another language.

## Template default values

The template-level `constraints` section (ITS-XML `T_CONSTRAINT`) is kept in
`OperationalTemplate.DefaultValues`, in document order, and is **not** applied to `Definition`. Each
`TemplateDefaultValue` has:

- `DifferentialPath`: verbatim from the OPT. It is prefixed by the root archetype-id predicate (for
  example `[openEHR-EHR-COMPOSITION.encounter.v1]/content[...]/items[at0006]`), so it is not a
  `FindByPath` path.
- `RmAttributeName`: the RM attribute the default is for, such as `value`.
- `RmTypeName`: the default value's `xsi:type`, such as `DV_PROPORTION`.
- `Xml`: the `default_value` element as self-contained XML (ancestor namespace declarations copied on,
  nearest ancestor first; the parser resolves prefixes, including `xsi:type`, from a namespace index built in
  a single pass over the document. Each element keeps only its own declarations and a pointer to the nearest
  ancestor scope that declares any, so the index uses memory proportional to the elements plus the
  declarations, copies no inherited declarations, and a prefix lookup probes one dictionary per declaring
  ancestor);
  the parser does not materialize it as an RM value. Line breaks are written as character references
  where needed, so text containing a carriage return (written in the OPT as `&#xD;`) reads back exactly.

The parser allows at most 128 in-scope namespace declarations per retained default (distinct
prefixes, with the nearest declaration of a prefix winning, and one element declaring more than 128
is over the limit too) and at most 4 Mi characters of serialized default XML in total (or the document character limit, if lower).
Declarations are read from the scope chain only, nearest first and in attribute order within an element,
and reading stops as soon as more than 128 distinct ones are in scope.
Exceeding either limit raises a positioned parse exception. The parser retains up to 1,024
warnings across both the definition and the override section. Text from the OPT in warning
messages and warning node IDs follows the diagnostic text limits above. A warning beyond the
count limit raises a positioned parse exception.

Each `children` element there is a `T_COMPLEX_OBJECT` override. Its `xsi:type` may be omitted or name
`T_COMPLEX_OBJECT` (in an openEHR namespace); any other type, including the base `C_COMPLEX_OBJECT`, is
a syntax error at the `children` element. Two forms are accepted:

- **Schema form.** `Template.xsd` derives `T_COMPLEX_OBJECT` from `C_COMPLEX_OBJECT`: the header
  (`rm_type_name`, `occurrences`, `node_id`), repeatable `attributes`, and an optional `default_value`.
  The header and attributes are read with the same syntax checks as the definition, so malformed ones
  throw. Only the default is kept. Each top-level `attributes` element is reported as an
  `unapplied-template-constraint` warning (see below), because overrides are not merged into
  `Definition`; header occurrences are checked but not reported. A header-only override (no
  `attributes` and no `default_value`) has no effect: it yields no default and is reported as one
  `unapplied-template-constraint` warning at its `children` element.
- **Legacy form.** The CNF corpus (`ehrn_vital_signs.v2.opt`) writes only `default_value`. With no
  header field or attribute, `default_value` is required.

A `default_value` nested more than 64 elements deep (counting `default_value` as 1) is rejected before it
is copied.

## Parsing and errors

Syntax errors throw `OperationalTemplateParseException` with a `Reason` and a 1-based `LineNumber` and
`LinePosition`. Malformed XML is wrapped with its `XmlException` as the inner exception. The parser
rejects:

- a root other than `template` in the `http://schemas.openehr.org/v1` or `/v2` namespace
- an XML element nested more than `OperationalTemplateParser.MaxElementDepth` (512) levels deep
  (the root is level 1), anywhere in the document,
  including skipped metadata. The streaming reader rejects the first start element past the bound
  before adding it to the XML tree or interpreting template syntax. The CNF corpus reaches 26.
- unknown elements, and stray text
- a repeated single-valued element. It never picks the first.
- missing required elements, and empty identifiers
- surrounding whitespace in `template_id/value`, including inside the definition and nested archetype
  roots. Archetype and terminology identifiers still have surrounding whitespace trimmed.
- unknown or non-openEHR `xsi:type`s, and malformed `xsi:type` QNames (an empty prefix or local name,
  or more than one colon)
- constraint objects or assertion expressions nested more than 64 levels deep (counted separately), and
  template `default_value` data more than 64 elements deep. The CNF corpus reaches 12 and 2.
- malformed numbers, booleans, interval bounds and ISO 8601 values. Both `lower_included` and
  `upper_included`, when present, must be XML booleans even on an unbounded side (where they are then
  ignored, since an unbounded side is never included).
- non-finite reals: `INF`, `-INF`, `NaN`, and literals too large for a double such as `1e400`, in
  `C_REAL` lists, ranges and assumed values and in `C_DV_QUANTITY` magnitudes. An unbounded side is
  written with `*_unbounded`, not an infinite bound.
- duplicate term codes, term items or ontology languages
- an `rm_type_name` or `rm_attribute_name` longer than 256 characters as written (surrounding whitespace included; the CNF corpus's longest is 25), including a template default value's `rm_attribute_name` and its `xsi:type` (its RM type name), refused at its element (attribute, for `xsi:type`) with a reason that does not quote it, before it is trimmed, copied or hashed. Upload, canonical validation and every other use parse the template, so they refuse such a template too, and a template already stored with such a name can no longer be loaded.
- an identifier longer than 256 UTF-16 code units as written, by the same rule and with the same fixed reason (`'<field>' exceeds the maximum length of 256 characters`, naming the element or attribute, never its value): a `node_id`; an `archetype_id` value (a nested root's or the definition's) and an ontology's or component ontology's `archetype_id` attribute; a `CONSTRAINT_REF`'s `reference`; every `CODE_PHRASE`'s `code_string` and `terminology_id` value (the template language, assumed values, a quantity's `property`, ordinal symbols written either way, term binding values), a `C_CODE_PHRASE`'s `terminology_id` and each `code_list` entry; a term's `code` and each of its items' `id` (not the item text); a term binding set's `terminology` and each binding's `code`; a term definition set's `language`; in a template default value, every `code_string` and `terminology_id/value` (its other text is not bounded); and each attribute name and predicate of an `ARCHETYPE_INTERNAL_REF`'s `target_path` (`'target_path segment'`), counted as written (padding included) from the element's text nodes before the path is joined, trimmed, split or matched, so it is refused even in a path the resolver would report as malformed or over its 4096-character limit; a path whose parts fit keeps that resolver behaviour. Text is counted as decoded: an entity or a CDATA section counts as the characters it stands for, a surrogate pair as two. 256 is a local resource policy, not a standards rule: the largest identifiers in the vendored corpora are 66 (an archetype id) and 28 (a code). Free text (term text and descriptions, `concept`, names, units, patterns, URIs) and whole paths are not bounded by it, nor is `template_id`, which the Application limits in UTF-8 bytes. As for names, upload refuses such a template and one already stored can no longer be loaded.

DTDs are prohibited, and no external resource is resolved. Input is capped at
`OperationalTemplateParser.DefaultMaxCharactersInDocument` (50 Mi characters; the largest CNF template
is about 0.3 Mi) so memory use is bounded for untrusted input. `Parse(stream, maxCharactersInDocument)`
sets another positive cap; there is no unlimited setting. Input over the cap throws
`OperationalTemplateParseException` wrapping the `XmlException`, with `LineNumber` and `LinePosition` 0.
Semantic rules are left to template validation, for example a non-empty `concept` or occurrences within
cardinality. Element order is not enforced.

Names from template documents are not retained. The parser does not use LINQ to XML and keeps no name
from a document (element, attribute or namespace prefix) in any state shared across parses: it reads the
document with an `XmlReader` into an XML tree of its own, which is local to the call to `Parse` and is
collectable with it, whether the template is accepted or refused. The returned `OperationalTemplate`
holds only strings and model objects, no XML-layer object (reader, name table or XML tree); default values
are kept as serialized XML strings. This holds whatever other parses run at the same time and whatever
other components of the host keep.

Non-fatal findings are listed in `OperationalTemplate.Issues`, a read-only list in document order that
is empty for most templates. Each `OperationalTemplateIssue` has:

- `Severity`: currently always `Warning`
- a stable `Code`
- a `Message`
- the 1-based `LineNumber` and `LinePosition` of the affected element
- the `NodeId` of the affected constraint object. For `unaddressable-children` this is the dropped
  object; the object that contains it is named in the `Message`. For `unapplied-template-constraint`
  this is the override's `node_id`, and the `Message` names the attribute (when the warning is for an
  attribute), the override's RM type and its `DifferentialPath`.

A warning means the parsed result is incomplete. Errors are never reported here; they are thrown. The
codes are `unaddressable-children` and `unapplied-template-constraint`.

Known tolerances and gaps:

- **Malformed namespace.** `xsi:type` in the namespace `http //www.w3.org/2001/XMLSchema-instance`
  (missing colon) is accepted, because CNF valid templates declare it.
- **Malformed leaf type.** The same export defect writes `xsi:type="xs string"` (a space for the
  colon) on assertion-expression leaf items in `valid_templates/cache/case*.opt`. A single space is
  accepted as the prefix separator on `EXPR_LEAF` items only, and the value is kept as written in
  `ItemTypeName`. Elsewhere such a type is a syntax error.
- **Optional language.** `language` is optional, so `Language` may be `null`.
- **Stray children.** A `children` element placed directly inside a `C_COMPLEX_OBJECT` or
  `C_ARCHETYPE_ROOT`, without a `C_ATTRIBUTE`, names no RM attribute and so cannot be addressed by path.
  It is still parsed, so its syntax errors are thrown, but it is dropped from `Definition` and reported
  in `Issues` as a warning. The one exception is an `ITEM_SINGLE` that has a single such child, an `ELEMENT`,
  and no `attributes`: `ITEM_SINGLE` has no other attribute that can hold an `ELEMENT`, so the child is read
  as the constraint of its mandatory `item` (existence 1..1), enforced like any other, and not reported. One
  CNF valid template has this: `clinical_content_validation.opt`, line 382.
- **Skipped content.**
  - Template metadata (`description`, `annotations`, `view` and similar) is skipped.
  - Ontology `constraint_definitions`, `term_bindings` and `constraint_bindings` are skipped. Bindings
    on each `CArchetypeRoot` are kept.
- **Unsupported types.** `C_DV_SCALE` and `C_DV_STATE` are rejected as unsupported constraint types.
- **XML attributes.** Unknown XML attributes are ignored.
