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

## Policy options

Where the IG leaves a choice open, `ConversionOptions` makes it configurable: how a `Coding.version` is carried, what a
Coding without a system becomes, which coding becomes the `defining_code`, and which null flavour some
data-absent-reason codes become. Defaults are listed on the
[library page](/ignixa-openehr/core-sdk/fhir-data-types/#options).
