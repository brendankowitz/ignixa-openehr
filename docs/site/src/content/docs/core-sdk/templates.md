---
title: Templates
description: The OPT 1.4 parser, the immutable constraint model and the composition-vs-template validator.
---

`Ignixa.OpenEhr.Templates` parses openEHR operational templates (OPT 1.4, ITS-XML `Template.xsd`) into an immutable
constraint model, and validates typed RM compositions against them. Contract: C-OPT@1.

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
  unknown `xsi:type`s, malformed values and non-finite reals.
- **Safe for untrusted input.** DTDs are prohibited and no external resource is resolved. Input is capped at
  `OperationalTemplateParser.DefaultMaxCharactersInDocument` (50 Mi characters); `Parse(stream, maxCharactersInDocument)`
  sets another positive cap. Constraint and assertion nesting is limited to 64 levels.
- **Warnings are listed.** Non-fatal findings are in `OperationalTemplate.Issues` (`OperationalTemplateIssue`, codes
  `unaddressable-children` and `unapplied-template-constraint`). A warning means the parsed result is incomplete.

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
does not call terminology services.

It checks:

- archetype-root identity and metadata, RM type conformance, existence, cardinality and occurrences;
- names, codes, quantities, ordinals and primitive constraints (strings, integers, reals, booleans, dates, times,
  date-times and durations), including `ARCHETYPE_INTERNAL_REF` targets;
- archetype slots, including supported `archetype_id/value matches` assertions;
- parse warnings, reported as findings at `/`, so an incomplete OPT cannot pass silently.

Constraints it cannot evaluate (external terminology references, negated attributes, unsupported assertions,
constrained keyed containers, and some uniqueness and temporal comparisons) produce an `unsupported-constraint` issue
rather than passing.

:::note
Run `RmValidator.Validate` separately for general RM invariants. ADR 2612 requires every composition commit to run both
validators, and requires the planned server to reject a commit with HTTP 422 on any template issue, including
`unsupported-constraint`. The server endpoints are planned.
:::

The [package README](https://github.com/brendankowitz/ignixa-openehr/blob/main/src/Core/Ignixa.OpenEhr.Templates/README.md)
records the CNF fixtures the validator is tested against and the known parser tolerances.
