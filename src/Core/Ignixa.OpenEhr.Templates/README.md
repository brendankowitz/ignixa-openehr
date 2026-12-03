# Ignixa.OpenEhr.Templates

Parses openEHR operational templates (OPT 1.4, ITS-XML `Template.xsd`) into an immutable constraint
model (ADR 2612, contract C-OPT@1). Template validation is not part of this library.

```csharp
using var stream = File.OpenRead("vital_signs.opt");
OperationalTemplate template = OperationalTemplateParser.Parse(stream); // stream is left open

IReadOnlyList<CObject> nodes = template.FindByPath(
    "/content[openEHR-EHR-OBSERVATION.blood_pressure.v1]/data[at0001]/events[at0006]");
string? text = template.TermText(bloodPressureRoot, "at0004", "en"); // "Systolic"
```

## Model

The model mirrors AOM 1.4. Every type is immutable and safe to share across threads.

| Type | AOM 1.4 |
|---|---|
| `OperationalTemplate` | `OPERATIONAL_TEMPLATE`: `TemplateId`, `Concept`, `Language`, `Definition`, `Ontology`, `ComponentOntologies` |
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
- A predicate matches the `ArchetypeId` of a `CArchetypeRoot`, or the at-code (`NodeId`) of any other
  node.
- Comparisons are ordinal. Results are in document order, and alternatives sharing a path are all
  returned.
- `ArchetypeInternalRef` targets are not followed.

A path that does not start with `/` throws `FormatException`. So does a path with an empty segment
(including a trailing `/`), an empty name or predicate, or text after `]`. A well-formed path that
matches nothing returns an empty list.

## Terms

`TermText(root, code, language)` resolves a code in the scope of one archetype root. The same at-code
means different things in different archetypes, so callers must pass the root that owns the node.

1. If `language` is the template language, the code is looked up in the root's own `TermDefinitions`.
2. Otherwise, the code is looked up in the `Ontology`, then the `ComponentOntologies`, whose
   `ArchetypeId` equals the root's, for that language.
3. Otherwise the result is `null`. Text is never invented and never borrowed from another language.

## Parsing and errors

Syntax errors throw `OperationalTemplateParseException` with a `Reason` and a 1-based `LineNumber` and
`LinePosition`. Malformed XML is wrapped with its `XmlException` as the inner exception. The parser
rejects:

- a root other than `template` in the `http://schemas.openehr.org/v1` or `/v2` namespace
- unknown elements, and stray text
- a repeated single-valued element. It never picks the first.
- missing required elements, and empty identifiers
- unknown or non-openEHR `xsi:type`s
- malformed numbers, booleans, interval bounds and ISO 8601 values
- duplicate term codes, term items or ontology languages

DTDs are prohibited, and no external resource is resolved. Semantic rules are left to template
validation, for example a non-empty `concept` or occurrences within cardinality. Element order is not
enforced.

Non-fatal findings are listed in `OperationalTemplate.Issues`, a read-only list in document order that
is empty for most templates. Each `OperationalTemplateIssue` has:

- `Severity`: currently always `Warning`
- a stable `Code`
- a `Message`
- the 1-based `LineNumber` and `LinePosition` of the affected element
- the `NodeId` of the enclosing constraint object

A warning means the parsed tree is incomplete. Errors are never reported here; they are thrown. The
only code today is `unaddressable-children`.

Known tolerances and gaps:

- **Malformed namespace.** `xsi:type` in the namespace `http //www.w3.org/2001/XMLSchema-instance`
  (missing colon) is accepted, because CNF valid templates declare it.
- **Optional language.** `language` is optional, so `Language` may be `null`.
- **Stray children.** A `children` element placed directly inside a `C_COMPLEX_OBJECT` or
  `C_ARCHETYPE_ROOT`, without a `C_ATTRIBUTE`, names no RM attribute and so cannot be addressed by path.
  It is dropped from `Definition` and reported in `Issues` as a warning (see below). One CNF valid
  template has this: `clinical_content_validation.opt`, line 382.
- **Skipped content.**
  - Template metadata (`description`, `annotations`, `constraints`, `view` and similar) is skipped.
  - Ontology `constraint_definitions`, `term_bindings` and `constraint_bindings` are skipped. Bindings
    on each `CArchetypeRoot` are kept.
- **Unsupported types.** `C_DV_SCALE` and `C_DV_STATE` are rejected as unsupported constraint types.
- **XML attributes.** Unknown XML attributes are ignored.
