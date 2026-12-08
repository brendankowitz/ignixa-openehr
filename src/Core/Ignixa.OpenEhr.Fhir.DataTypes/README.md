# Ignixa.OpenEhr.Fhir.DataTypes

Converters between openEHR `DV_*` data values and FHIR data types, following the field tables of the HL7 openEHR data-type mapping IG. Every conversion returns a `ConversionResult` with a fidelity and a list of issues; each issue gives a FHIR path, a severity and the ledger row it relates to.

## Number fidelity (FHIR to openEHR)

A FHIR JSON number is arbitrary-precision decimal text. The RM holds some numbers as `double` (`DV_QUANTITY.magnitude`, `DV_QUANTITY.accuracy`, Money amounts, `DV_DURATION.accuracy`) and the duration value as a `decimal`. Every such read compares the exact decimal value of the JSON text with the value the target holds:

- **Only the value counts.** Trailing zeros, scale and exponent form are not significant: `1.50`, `1.5e0`, `15E-1` and `0.00150e3` all read as `1.5` with no issue. The decimal scale of the JSON text is not kept in a `double`, and is not reported as a loss.
- **The held value is read back exactly.** A `double` is compared through its shortest round-trip text (`0.1` holds `0.1`, not the binary expansion of the nearest double), and a `decimal` through its full text.
- **Nonzero rounding is a warning.** When the values differ, the number is kept as rounded and a warning is reported at `<path>[rounded]`. For example, `9007199254740993` becomes `9007199254740992` in a `double`, and a duration of `0.12345678901234567890123456789` seconds is rounded to 28 decimal places.
- **Lost meaning is fatal.** A nonzero number that rounds to zero, or whose sign changes, is refused with a fatal issue at `<path>[rounded]`. Examples are `1e-400` in a `double` and a duration of `1e-29` seconds. A number beyond the range of the target is refused with a fatal issue at `<path>`. This applies to accuracy as well as value, and a fatal issue makes the whole conversion unmapped. An accuracy's number is read before its unit is checked, so an unreadable accuracy is fatal even if its unit means it would not be carried.
- **Non-finite numbers are fatal.** JSON has no NaN or infinity, but a `JsonNode` built in code can hold a non-finite `double`, `float` or `Half`. Any number read, whether a value, accuracy, precision, count or size, refuses one with a fatal issue at its path. It is never serialized, so no exception is thrown.
- **Negative zero** (`-0`) is the same value as zero and reads with no issue.

Whole numbers (`Count`, `integer`, precision, attachment size) are read exactly and are not rounded.

## FHIR `code` (local addition)

The IG has no row for a bare FHIR `code` primitive, so `code` ↔ `CODE_PHRASE` and `code` ↔ `DV_CODED_TEXT` are a local, additive mapping (for example the KDS Laborbericht `DiagnosticReport.status`). Its issues carry no ledger row, except the raw-code warning below, which reuses the existing `DV_CODED_TEXT.value` row.

- **To FHIR** writes the actual `code_string`. It must be a valid FHIR code: non-empty, no leading or trailing whitespace, and only single ASCII spaces between tokens; anything else is fatal. A `code` holds nothing else, so each of the terminology id, preferred term, `DV_CODED_TEXT.value`, mappings and the other text attributes that is present is its own warning. The result is lossless only when the code was all there was. The terminology id is dropped whole, whatever `TerminologyIdVersionFormat` is.
- **To openEHR** needs the terminology from the caller, since a `code` has no system: `ConversionOptions.TemplateTerminologyId` is used verbatim as `terminology_id` (never split by `TerminologyIdVersionFormat`). Without it the conversion is unmapped; one is never supplied. For `DV_CODED_TEXT`, `ConversionOptions.PrimitiveCodeText` is the `value`; when it is null or empty the code is written as the text and reported, as for a Coding. `CODE_PHRASE` ignores it. A non-string JSON value or an invalid code is fatal, and a primitive's `id` and `extension` are warned as not carried.
- **Out of scope:** the Laborbericht value table between FHIR status codes (`final`, ...) and the template's local `atNNNN` codes. Supply the openEHR code or text through the options and the FHIR code as given.

## Coding display fallback (`ConversionOptions.CodingDisplay`)

By default (`PreferredTermOnly`) a CodeableConcept's defining coding has a `display` only when `defining_code.preferred_term` is present and non-empty. With `FallbackToValue`, a defining code without a preferred term takes a non-empty `DV_CODED_TEXT.value` as its `display`. For example, the KDS specimen type SNOMED CT `122555007` with value "Venous blood specimen (specimen)" gets that display.

- **The preferred term always wins.** When it is present and differs from `value`, it stays the display, and `value` is still carried as `CodeableConcept.text`.
- **No fidelity cost.** The fallback reports nothing, because `value` is also written to `CodeableConcept.text`. Converting back reads the display as `preferred_term`, which the source did not have.
- **Scope.** Mapping codings are never given a display. A bare `Coding` target already falls back to `value` under either policy, because it has nowhere else to keep the text. A preferred term that wins over a distinct `value` there is still reported at `DV_CODED_TEXT.value`.

## Quantity unit fallback (`ConversionOptions.QuantityUnit`)

By default (`DisplayNameOnly`) `Quantity.unit` is `units_display_name` and is absent without one. With `FallbackToUnits`, the coded `units` become the `unit` when `units_display_name` is absent or blank. For example, the KDS leukocyte count with units `/nL` gets `"unit":"/nL"`. A display name that is present always wins.

- **Where it applies.** It applies to Quantity, SimpleQuantity and every Range bound, which share one writer.
- **Where it does not.** Money has no `unit`, so it is unaffected.
- **No fidelity cost.** The fallback reports nothing, because the units stay in `code`. Converting back reads the unit as `units_display_name`.

## Identifier from coded or plain text (local addition)

The IG maps `DV_IDENTIFIER` ↔ `Identifier`, and that mapping is unchanged. A template may model an identifier, such as an accession number, as `DV_CODED_TEXT` or `DV_TEXT` instead. These pairs are a local addition: their issues carry no ledger row, except the raw-code warning, which reuses the `DV_CODED_TEXT.value` row.

- **`DV_CODED_TEXT` → `Identifier`**
  - `system` is the coding system of `terminology_id`, exactly as for a Coding: it is split by `TerminologyIdVersionFormat` and is otherwise verbatim. `value` is the actual `code_string`.
  - The conversion is unmapped without `defining_code`, a non-blank `code_string`, and a `terminology_id` that yields a non-blank system after any version split. A missing or blank system is fatal at `DV_CODED_TEXT.defining_code.terminology_id`.
  - Each of these that is present is its own warning: a dropped terminology version, a `value` that differs from the code, the preferred term, mappings, and the other text attributes.
- **`DV_TEXT` → `Identifier`**
  - The text is `value`, with no `system`. This is always lossy (`DV_TEXT[system-absent]`), because the identifier is then unscoped.
  - Mappings and the other text attributes are reported. A blank text is unmapped.
- **`Identifier` → `DV_CODED_TEXT`**
  - `system` and `value` are both required and are used verbatim as `terminology_id` and `code_string`. No placeholder is written, whatever `AbsentCodingSystem` says.
  - A system that the configured version format would split on outbound conversion is fatal at `Identifier.system`. For example, `Hash` rejects `https://lab.example.org/ids#accession`, while the default preserves the fragment.
  - `ConversionOptions.PrimitiveCodeText` is the text. When it is null or empty, the code is written as the text and reported at `Identifier.text[absent]`.
  - `use`, `type`, `period`, `assigner`, `extension` and any other member is each reported as not carried.
- **`Identifier` → `DV_TEXT`** is not mapped; the mapping is outbound only. The RM has nowhere to say that the system was dropped, and no IG row asks for this direction.
