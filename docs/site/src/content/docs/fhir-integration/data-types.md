---
title: Data type mapping
description: How single data values map between openEHR and FHIR, and how every conversion reports its fidelity and issues.
---

Single data values (a quantity, a coded text, a date) are converted by `Ignixa.OpenEhr.Fhir.DataTypes`, following the
field tables of the HL7 openEHR data-type mapping IG (`hl7.fhir.uv.openehr-data-type-mapping`, a CC0 draft). R4 is the
primary target; R5 is supported where the output differs.

For the API, the list of implemented type pairs and the options, see the
[FHIR data types library](/ignixa-openehr/core-sdk/fhir-data-types/).

## The fidelity model (C-DT@1)

Every conversion returns a `ConversionResult<T>` with three parts: `Value`, `Fidelity` and `Issues`. The constructor
enforces the IG's rules, so an inconsistent result cannot exist.

| `Fidelity` | Value | Issues |
| --- | --- | --- |
| `Lossless` | Present | None |
| `Lossy` | Present | At least one, all warnings. Each piece of information that was not carried has its own issue. |
| `Unmapped` | `null` | At least one fatal issue. |

Each `ConversionIssue` has:

| Member | Meaning |
| --- | --- |
| `Path` | The source field in the IG ledger's style: an RM path such as `DV_QUANTITY.accuracy` for an openEHR source, or a FHIR element path such as `Quantity.comparator` for a FHIR source. |
| `Severity` | `Fatal` (no value was produced because of it) or `Warning` (a value was produced, but this information was not carried). |
| `LedgerRow` | The IG mapping-ledger row as `{mapping id}#{row id}`, for example `dv-boolean-to-boolean#dv-boolean.value`. `null` when no ledger row covers the field. |
| `Message` | Why the information was not carried. |

Mapping problems are never thrown. A pair with no mapping, malformed input, or an unsupported FHIR version is an
`Unmapped` result.

## Number fidelity (FHIR to openEHR)

A FHIR JSON number is arbitrary-precision decimal text. The RM holds some numbers as `double` (`DV_QUANTITY.magnitude`
and `accuracy`, Money amounts, `DV_DURATION.accuracy`). A FHIR `Duration.value` is read as a `decimal` intermediate and
then written as ISO 8601 text, the RM's `DV_DURATION.value` (a string). Every such read compares the exact decimal value
of the JSON text with the decimal form of the value read: for a `double`, its shortest round-trip form (so `0.1` is
unchanged, although no `double` holds 0.1 exactly); for a `decimal`, its full form. Converting a duration from
milliseconds to seconds is checked the same way. The rules:

- **Only the value counts.** Trailing zeros, scale and exponent form are not significant: `1.50`, `1.5e0` and `15E-1`
  all read as `1.5` with no issue.
- **Nonzero rounding is a warning** at `<path>[rounded]`. For example `9007199254740993` becomes `9007199254740992` in
  a `double`.
- **Lost meaning is fatal.** A nonzero number that rounds to zero or changes sign is refused with a fatal issue at
  `<path>[rounded]`; a number beyond the target's range is refused at `<path>`. A fatal issue makes the whole
  conversion unmapped.
- **Non-finite numbers are fatal.** JSON cannot hold them, but a `JsonNode` built in code can.
- **Negative zero** is the same value as zero.

Whole numbers (counts, integers, precision, attachment size) are read exactly and never rounded.

## FHIR `code` (local addition)

The IG has no row for a bare FHIR `code`, so `code` ↔ `CODE_PHRASE` and `code` ↔ `DV_CODED_TEXT` are a local, additive
mapping. Its issues carry no ledger row, except one warning that reuses the `DV_CODED_TEXT.value` row.

- **To FHIR** writes the `code_string`, which must be a valid FHIR code. Everything else present (terminology id,
  preferred term, text, mappings) is a warning each, so the result is lossless only when the code was all there was.
- **To openEHR** needs the terminology from the caller, because a `code` has no system:
  `ConversionOptions.TemplateTerminologyId` is used verbatim. Without it the conversion is unmapped.
  `ConversionOptions.PrimitiveCodeText` supplies the `DV_CODED_TEXT` text.

## Identifier from coded or plain text (local addition)

The IG maps `DV_IDENTIFIER` ↔ `Identifier`, and that mapping is unchanged. A template may instead model an identifier,
such as an accession number, as `DV_CODED_TEXT` or `DV_TEXT`. These pairs are a local addition: their issues carry no
ledger row, except the raw-code warning, which reuses the `DV_CODED_TEXT.value` row.

- **`DV_CODED_TEXT` → `Identifier`.** `system` is the coding system of `terminology_id`, as for a Coding (split by
  `TerminologyIdVersionFormat`, otherwise verbatim), and `value` is the `code_string`. A missing `defining_code`, a
  missing or blank `code_string`, or no non-blank system after the version split is fatal; no system is invented.
  Each of these that is present is its own warning: a dropped terminology version, a `value` that differs from the
  code, the preferred term, the mappings, and the other text attributes. A coded text with nothing but the code (its
  `value` absent or equal to the code) converts losslessly.
- **`DV_TEXT` → `Identifier`.** The text is `value`, with no `system`. This is always lossy (a warning at
  `DV_TEXT[system-absent]`), because the identifier is then unscoped. Mappings and the other text attributes are
  reported; a blank text is fatal.
- **`Identifier` → `DV_CODED_TEXT`.** `system` and `value` are both required and become `terminology_id` and
  `code_string` verbatim; no placeholder is written, whatever `AbsentCodingSystem` says. A system that the configured
  `TerminologyIdVersionFormat` would split is fatal at `Identifier.system`. `ConversionOptions.PrimitiveCodeText` is the
  text; without it the code is the text, reported at `Identifier.text[absent]`. Every other member (`use`, `type`,
  `period`, `assigner`, `extension`, ...) is a warning each.
- **`Identifier` → `DV_TEXT`** is not mapped: the RM has nowhere to say that the system was dropped.

## Policy options

Where the IG leaves a choice open, `ConversionOptions` makes it configurable: how a `Coding.version` is carried, what a
Coding without a system becomes, which coding becomes the `defining_code`, and which null flavour some
data-absent-reason codes become. Defaults are listed on the
[library page](/ignixa-openehr/core-sdk/fhir-data-types/#options).

Two options fill a FHIR display field that would otherwise be absent:

- **`CodingDisplay`** (default `PreferredTermOnly`). With `FallbackToValue`, a CodeableConcept's defining coding
  without a preferred term takes a non-empty `DV_CODED_TEXT.value` as its `display`. A preferred term always wins.
  Mapping codings never get a fallback display; a mapping target's own preferred term is still carried as its
  `display`. A bare `Coding` target already falls back to `value` under either policy.
- **`QuantityUnit`** (default `DisplayNameOnly`). With `FallbackToUnits`, the coded `units` become `Quantity.unit` when
  `units_display_name` is absent or blank. It applies to Quantity, SimpleQuantity and Range bounds, not Money.

Neither fallback is reported, because nothing is lost: the value stays in `CodeableConcept.text`, and the units stay in
`Quantity.code`. Converting back reads the display as `preferred_term` and the unit as `units_display_name`, which the
source did not have.
