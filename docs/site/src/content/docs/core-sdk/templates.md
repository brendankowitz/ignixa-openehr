---
title: Templates
description: The OPT 1.4 parser, the immutable constraint model and the composition-vs-template validator.
---

`Ignixa.OpenEhr.Templates` parses openEHR operational templates (OPT 1.4, ITS-XML `Template.xsd`) into an immutable
constraint model, and validates typed RM compositions against them. Contract: C-OPT@1.

Full reference: [Ignixa.OpenEhr.Templates README](/ignixa-openehr/reference/templates/).

```csharp
using var stream = File.OpenRead("vital_signs.opt");
OperationalTemplate template = OperationalTemplateParser.Parse(stream); // the stream is left open

IReadOnlyList<CObject> nodes = template.FindByPath(
    "/content[openEHR-EHR-OBSERVATION.blood_pressure.v1]/data[at0001]/events[at0006]");
string? text = template.TermText(bloodPressureRoot, "at0004", "en"); // "Systolic"

IReadOnlyList<TemplateValidationIssue> issues = TemplateValidator.Validate(composition, template);
```

## Parsing

`OperationalTemplateParser.Parse(stream)` accepts a `template` root in the `http://schemas.openehr.org/v1` or `/v2`
namespace.

- **Errors throw.** Syntax errors throw `OperationalTemplateParseException` with a `Reason` and a 1-based `LineNumber`
  and `LinePosition`. The parser rejects unknown elements, repeated single-valued elements, missing required elements,
  unknown `xsi:type`s, malformed values, non-finite reals, and surrounding whitespace in `template_id/value`.
- **Safe for untrusted input.** DTDs are prohibited and no external resource is resolved. Every input is bounded by the
  limits below; exceeding one throws `OperationalTemplateParseException`.
- **Warnings are listed.** Non-fatal findings are in `OperationalTemplate.Issues` (`OperationalTemplateIssue`, codes
  `unaddressable-children` and `unapplied-template-constraint`). A warning means the parsed result is incomplete.

| Limit | Value |
| --- | --- |
| Document size | `OperationalTemplateParser.DefaultMaxCharactersInDocument`: 50 Mi characters. `Parse(stream, maxCharactersInDocument)` sets another positive cap; there is no unlimited setting. |
| XML element depth | `OperationalTemplateParser.MaxElementDepth`: 512 levels, counting the root element as level 1. It applies anywhere in the document, skipped metadata included. The streaming reader rejects the first start element past it before adding it to the XML tree. |
| Constraint objects and assertion expressions | 64 levels each, counted separately. |
| Template `default_value` data | 64 elements deep. |

Not supported: `C_DV_SCALE` and `C_DV_STATE` (rejected), template metadata and ontology bindings other than those on
each archetype root (skipped). Template-level default values are kept in `OperationalTemplate.DefaultValues` as XML and
are not applied to `Definition`.

## Model

The model mirrors AOM 1.4. Every type is immutable and safe to share across threads.

| Type | AOM 1.4 |
| --- | --- |
| `OperationalTemplate` | `OPERATIONAL_TEMPLATE`: `TemplateId`, `Concept`, `Language`, `Definition`, `Ontology`, `ComponentOntologies`, plus `Issues` and `DefaultValues`. |
| `CObject` | `C_OBJECT`: `RmTypeName`, `NodeId`, `Occurrences`, `Children` (its `CAttribute`s). |
| `CComplexObject`, `CArchetypeRoot` | `C_COMPLEX_OBJECT`, `C_ARCHETYPE_ROOT` (adds `ArchetypeId`, `TemplateId`, `TermDefinitions`, `TermBindings`). |
| `ArchetypeSlot`, `ArchetypeInternalRef`, `ConstraintRef` | `ARCHETYPE_SLOT`, `ARCHETYPE_INTERNAL_REF`, `CONSTRAINT_REF`. |
| `CPrimitiveObject` | `C_PRIMITIVE_OBJECT` with a `CString`, `CInteger`, `CReal`, `CBoolean`, `CDate`, `CDateTime`, `CTime` or `CDuration`. |
| `CCodePhrase`, `CDvQuantity`, `CDvOrdinal` | `C_CODE_PHRASE`, `C_DV_QUANTITY`, `C_DV_ORDINAL`. |
| `CAttribute` | `C_SINGLE_ATTRIBUTE` / `C_MULTIPLE_ATTRIBUTE`: `IsMultiple`, `Cardinality`, `Existence`, `Children`. |

## Lookups

- **`FindByPath(path)`** takes `/` or `/name[predicate]` segments from `Definition`. A predicate is a single at-code or
  archetype id. It returns every alternative at the path, in document order. Name and positional predicates are not
  supported and throw `ArgumentException`; a malformed path throws `FormatException`. `ArchetypeInternalRef` targets are
  not followed.
- **`TermText(root, code, language)`** resolves a code in the scope of one archetype root, from its term definitions or
  the ontologies for that language. It returns `null` rather than inventing text or borrowing another language.

## Validation

`TemplateValidator.Validate(composition, template)` returns `TemplateValidationIssue` values, each with a `Path`, a
`Code` and a `Message`. An empty result means the supported constraints pass. It does not change the composition and
does not call terminology services; a host can supply a pinned code-set membership port instead (see
[Code references](#code-references)). The overload `Validate(composition, template, options, cancellationToken)` takes a
`TemplateValidationOptions`:

| Option | Default | Meaning |
| --- | --- | --- |
| `MaxWorkUnits` | 100,000 | Work allowed for one validation. Over it, validation stops with one `unsupported-constraint` finding. |
| `CodeReferenceMembership` | `null` | The host's `ICodeReferenceMembership` for `C_CODE_REFERENCE` constraints. |
| `ValueSetMembershipPolicy` | `RequireProvider` | What a value-set reference does without a membership provider. |

It checks:

- archetype-root identity and metadata, RM type conformance, existence, cardinality and occurrences;
- names, codes, quantities, ordinals and primitive constraints (strings, integers, reals, booleans, dates, times,
  date-times and durations), including `ARCHETYPE_INTERNAL_REF` targets;
- external code references (`C_CODE_REFERENCE`) in the two recognized forms below;
- archetype slots, including supported `archetype_id/value matches` assertions;
- parse warnings, reported as findings at `/`, so an incomplete OPT cannot pass silently.

Constraints it cannot evaluate (a code reference in an unrecognized form, negated attributes, unsupported assertions,
constrained keyed containers, and some uniqueness and temporal comparisons) produce an `unsupported-constraint` issue
rather than passing.

### String and slot patterns

Authors can use a pattern of up to 4,096 UTF-16 code units. It must be a valid standalone .NET regular expression
and support whole-value matching under the .NET nonbacktracking engine. The validator checks those conditions when
it reaches a value, not when the OPT is uploaded: an overlong, invalid or unsupported pattern produces an
`unsupported-constraint` finding.

Each match has a one-second timeout. Each validation attempt also has a cumulative ten-second allowance for pattern
lookup, construction, cache waits and matching, separate from the validator's work-unit limits. A standalone
validation starts with its own allowance; validations that share a batch budget (such as compositions in one
contribution attempt) share the allowance. Other validation work and I/O do not count toward it.

The time limits are cooperative, not a wall-clock deadline for the request. A running match or synchronous pattern
construction can cross the cumulative limit before the validator checks elapsed time again. A timeout or exhausted
allowance refuses the validation rather than reporting a mismatch, so even a valid value can be refused if it is
too costly to check. Keep patterns simple and test them against representative values before provisioning a template.

### Code references

A `C_CODE_REFERENCE` is a `CCodePhrase` whose `ReferenceSetUri` is set. The parser reads its text once into
`CCodePhrase.Reference`, a `CodeReference` with `Text`, `Name` and `IsValueSet`. Two forms are recognized:

| Reference text | `Name` | `IsValueSet` |
| --- | --- | --- |
| `terminology:{id}`, for example `terminology:SNOMED-CT` | `{id}` | `false` |
| `ValueSet/$expand?url={canonical}` | `{canonical}` | `true` |

Any other text (a value-set URL with a `|` version or extra query parameters included) leaves `Reference` `null`, and
every code that reaches the constraint is `unsupported-constraint`.

For a recognized reference, a value-set reference with no membership provider under `RequireProvider` (the default
`ValueSetMembershipPolicy`, below) is `unsupported-constraint` at once, before any of the checks that follow. Otherwise
the validator checks, in order, stopping at the first failure:

1. the ordinary code-phrase checks (non-empty `terminology_id` and `code_string`, and any terminology or code list on the
   constraint);
2. the terminology: `terminology_id` must equal `Name` ordinally; for a value set the full reference text is accepted
   too;
3. the code syntax: `code_string` must be a well-formed FHIR code;
4. membership, when a provider is configured: `ICodeReferenceMembership.Contains(reference, terminologyId, codeString)`
   returns `CodeMembership.Member` (passes), `NotMember` (a `code-phrase` finding) or `Unknown` (`unsupported-constraint`).
   Unknown and any undefined value fail closed.

A `terminology:{id}` reference is fully checked by steps 1 to 3 when no provider is configured. A value-set reference
fails closed instead:

| `ValueSetMembershipPolicy` | Value-set reference without a provider |
| --- | --- |
| `RequireProvider` (default) | `unsupported-constraint`, before step 1; membership cannot be shown. |
| `LexicalOnly` | Steps 1 to 3 only. This does not establish membership; use it only where terminology and syntax checks are enough, such as during conversion. |

A configured provider is used under either policy. It must be deterministic, pinned to a local snapshot, must not use
the network, and must bound its own work; its exceptions propagate to the caller.

:::note
Run `RmValidator.Validate` separately for general RM invariants. The server runs both validators on every composition
it commits and answers 422 on any finding, including `unsupported-constraint` (400 in a contribution). It configures no
membership provider, so a template with a value-set reference makes every composition that reaches the reference fail
with that status. See
[REST API](/ignixa-openehr/server/rest-api/#versioning-and-contributions).
:::

The [reference page](/ignixa-openehr/reference/templates/) also records the CNF fixtures the validator is tested against,
the work and diagnostic text budgets, and the known parser tolerances.
