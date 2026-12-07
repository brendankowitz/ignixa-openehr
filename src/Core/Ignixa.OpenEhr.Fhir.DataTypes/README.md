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
