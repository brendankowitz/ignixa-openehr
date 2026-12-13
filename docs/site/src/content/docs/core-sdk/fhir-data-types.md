---
title: FHIR data types
description: Converters between openEHR DV_* values and FHIR data types, following the HL7 openEHR data-type mapping IG.
---

`Ignixa.OpenEhr.Fhir.DataTypes` converts single data values between the openEHR RM (`DV_*` and related types) and FHIR
data types, following the field tables of the HL7 openEHR data-type mapping IG. Every conversion returns its fidelity and
issues. Contract: C-DT@1. For the fidelity model and the number rules, see
[Data-type mapping](/ignixa-openehr/fhir-integration/data-types/).

Full reference: [Ignixa.OpenEhr.Fhir.DataTypes README](/ignixa-openehr/reference/fhir-data-types/).

```csharp
IDataTypeConverter converter = new DataTypeConverter();

ConversionResult<FhirValue> toFhir = converter.ToFhir(quantity, "Quantity", ConversionOptions.Default);
if (toFhir.Fidelity != Fidelity.Unmapped)
{
    JsonNode json = toFhir.Value!.Value;
}

var fhir = new FhirValue("Quantity", FhirVersion.R4, quantityJson, primitiveElement: null);
ConversionResult<object> toRm = converter.ToOpenEhr(fhir, "DV_QUANTITY", ConversionOptions.Default);
foreach (ConversionIssue issue in toRm.Issues)
{
    // issue.Path, issue.Severity, issue.LedgerRow, issue.Message
}
```

## API

| Type | What it is |
| --- | --- |
| `IDataTypeConverter` | `ToFhir(object dv, string targetFhirType, ConversionOptions options)` and `ToOpenEhr(FhirValue value, string targetRmType, ConversionOptions options)`. |
| `DataTypeConverter` | The implementation. Stateless and safe for concurrent use. |
| `FhirValue` | One FHIR value in JSON form: `FhirType`, `FhirVersion` (from `Ignixa.Abstractions`), `Value` (a `JsonNode`) and, for a primitive, `PrimitiveElement` (its `_name` sibling with `id` and `extension`). Holds the JSON by reference. |
| `ConversionResult<T>` | `Value`, `Fidelity` and `Issues`. The constructor enforces the IG's fidelity rules. |
| `ConversionIssue` | `Path`, `Severity` (`Fatal` or `Warning`), `LedgerRow` and `Message`. |
| `ConversionOptions` | The policy for choices the IG leaves open. Immutable; derive variants with `with`. |
| `NullFlavour` | Wraps an `ELEMENT.null_flavour` `DvCodedText`, so `ToFhir` maps it to data-absent-reason. |

Mapping problems (no mapping for the pair, malformed input, information that cannot be carried) are reported in the
result, never thrown. Only caller errors, such as null arguments, throw.

## Implemented mappings

Type names are the FHIR type names and RM type names the methods take.

| openEHR | To FHIR | From FHIR |
| --- | --- | --- |
| `DV_BOOLEAN` | `boolean` | `boolean` |
| `DV_TEXT` | `string`, `markdown`, `Identifier` | `string`, `markdown`, `Coding`, `CodeableConcept` |
| `DV_CODED_TEXT` | `CodeableConcept`, `Coding`, `code`, `Identifier` | `CodeableConcept`, `Coding`, `code`, `Identifier` |
| `CODE_PHRASE` | `Coding`, `code` | `Coding`, `code` |
| `TERM_MAPPING` | `Coding` | `Coding` |
| Null flavour (`NULL_FLAVOUR`) | `CodeableConcept`, `Extension` | `CodeableConcept`, `Extension` |
| `DV_QUANTITY` | `Quantity`, `SimpleQuantity`, `Money` | `Quantity`, `SimpleQuantity`, `Money` |
| `DV_COUNT` | `Count` | `Count` |
| `Integer` | `integer`, `unsignedInt`, `positiveInt` | `integer`, `unsignedInt`, `positiveInt` |
| `DV_PROPORTION` | `Ratio` | `Ratio` |
| `DV_INTERVAL` | `Range`, `Period` | `Range` (to `DV_INTERVAL<DV_QUANTITY>` or `DV_INTERVAL<DV_COUNT>`), `Period` (to `DV_INTERVAL<DV_DATE_TIME>` or `DV_INTERVAL<DV_DATE>`) |
| `DV_DATE` | `date`, `dateTime` | `date`, `dateTime` |
| `DV_TIME` | `time` | `time` |
| `DV_DATE_TIME` | `dateTime`, `instant` | `date`, `dateTime`, `instant` |
| `DV_DURATION` | `Duration` | `Duration` |
| `DV_IDENTIFIER` | `Identifier` | `Identifier` |
| `DV_URI` | `uri`, `url`, `canonical`, `oid`, `uuid` | `uri`, `url`, `canonical`, `oid`, `uuid` |
| `DV_EHR_URI` | `uri` | `uri`, `url`, `canonical`, `oid`, `uuid` |
| `DV_MULTIMEDIA` | `Attachment` | `Attachment` |
| `DV_PARSABLE` | `string` | `string` |

Any other pair, such as `DV_STATE` or `LINK`, returns an `Unmapped` result with a fatal issue. `code` ↔ `CODE_PHRASE`
and `code` ↔ `DV_CODED_TEXT` are a local addition: the IG has no row for a bare FHIR `code`. So are `DV_CODED_TEXT` ↔
`Identifier` and `DV_TEXT` → `Identifier`, for a template that models an identifier as coded or plain text; `Identifier`
→ `DV_TEXT` is not mapped. `DV_IDENTIFIER` ↔ `Identifier` is the IG mapping. See
[Identifier from coded or plain text](/ignixa-openehr/fhir-integration/data-types/#identifier-from-coded-or-plain-text-local-addition).

## Options

| `ConversionOptions` member | Default | Meaning |
| --- | --- | --- |
| `FhirVersion` | `R4` | The FHIR version `ToFhir` writes. Only R4 and R5 are supported. |
| `TerminologyIdVersionFormat` | `None` | How `Coding.version` travels in `CODE_PHRASE.terminology_id`: `None` (dropped and reported), `Pipe`, `Parenthetical` or `Hash`. |
| `AbsentCodingSystem` | `Placeholder` | A Coding without a system: `Placeholder` writes terminology id `unknown` and reports it; `Refuse` makes it unmapped. |
| `TemplateTerminologyId` | none | The terminology the target template binds a `DV_CODED_TEXT` to. Prefers the matching coding; required to read a bare `code`. |
| `PrimitiveCodeText` | none | The `DV_CODED_TEXT.value` for a bare `code` or an `Identifier`. When empty, the code (or `Identifier.value`) is used as the text and reported. |
| `CodingDisplay` | `PreferredTermOnly` | A CodeableConcept's defining coding display: `PreferredTermOnly` (only `defining_code.preferred_term`) or `FallbackToValue` (without a preferred term, a non-empty `DV_CODED_TEXT.value`). |
| `QuantityUnit` | `DisplayNameOnly` | `Quantity.unit` for Quantity, SimpleQuantity and Range bounds: `DisplayNameOnly` (only `units_display_name`) or `FallbackToUnits` (without a non-blank display name, the coded `units`). Money is unaffected. |
| `AskedDeclinedNullFlavour` | `Masked` | The null flavour data-absent-reason `asked-declined` becomes. |
| `NotPermittedNullFlavour` | `Masked` | The null flavour data-absent-reason `not-permitted` becomes. |

`NullFlavourCode` values are the openEHR `null_flavours` codes: `Unknown` (253), `NoInformation` (271), `Masked` (272)
and `NotApplicable` (273).

## Tests

The vendored HL7 reference-implementation fixture pairs (`vendor/hl7-openehr-datatype-ri`) run as golden tests in both
directions, checking the fidelity, the issue shape and the whole produced value.
