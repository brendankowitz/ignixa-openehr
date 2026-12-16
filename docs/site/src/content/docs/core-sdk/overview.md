---
title: Core SDK overview
description: The reusable Ignixa.OpenEhr libraries for openEHR and FHIR integration in .NET.
---

The Core SDK is a set of reusable .NET libraries under `src/Core`. The server is built on them, but they depend on
nothing in the server and can be used on their own. All target `net10.0`. Each library's README is published as a
[reference page](/ignixa-openehr/reference/); the pages here summarize them.

:::note[Not yet published]
Each library is a packable class library (version `0.1.0`), but none is published to NuGet yet. Reference the projects
from source until packages are released.
:::

## Libraries

| Library | Namespace | Purpose | Contract | Status |
| --- | --- | --- | --- | --- |
| [`Ignixa.OpenEhr.Rm`](/ignixa-openehr/core-sdk/rm/) | `Ignixa.OpenEhr.Rm` | RM 1.1.0 (with BASE 1.2.0 identifiers) generated from BMM; type registry; validator. | C-RM@1 | Implemented |
| [`Ignixa.OpenEhr.Serialization`](/ignixa-openehr/core-sdk/serialization/) | `Ignixa.OpenEhr.Serialization` | openEHR canonical JSON reader and writer. | C-JSON@1 | Implemented |
| [`Ignixa.OpenEhr.Templates`](/ignixa-openehr/core-sdk/templates/) | `Ignixa.OpenEhr.Templates` | OPT 1.4 parser, constraint model, composition-vs-template validator. | C-OPT@1 | Implemented |
| [`Ignixa.OpenEhr.Paths`](/ignixa-openehr/core-sdk/paths/) | `Ignixa.OpenEhr.Paths` | Archetype path parser and reader; template-driven composition builder. | C-PATH@1 | Implemented |
| [`Ignixa.OpenEhr.Aql`](/ignixa-openehr/core-sdk/aql/) | `Ignixa.OpenEhr.Aql` (`.Ast`, `.Parsing`) | AQL 1.1 subset parser producing an immutable AST. | C-AQL@1 | Implemented (the server's SQL Server store executes the AST) |
| [`Ignixa.OpenEhr.Client`](/ignixa-openehr/core-sdk/client/) | `Ignixa.OpenEhr.Client` | Typed openEHR REST API 1.1 client over `HttpClient`. | none | Implemented |
| [`Ignixa.OpenEhr.Fhir.DataTypes`](/ignixa-openehr/core-sdk/fhir-data-types/) | `Ignixa.OpenEhr.Fhir.DataTypes` | `DV_*` ↔ FHIR data-type converters (HL7 data-type mapping IG). | C-DT@1 | Implemented |
| [`Ignixa.OpenEhr.FhirConnect`](/ignixa-openehr/fhir-integration/overview/) | `Ignixa.OpenEhr.FhirConnect` (`.Model`, `.Writing`) | FHIR Connect v1.0.0 loader, validator and typed model; FHIR R4 target writer; mapping engine in both directions. | C-FC@1 | Implemented |

The contracts are defined in ADR 2612, Appendix A. They fix the public surface that other parts of the system rely on.

## Dependencies

From the project files:

| Library | Depends on |
| --- | --- |
| `Rm` | nothing |
| `Serialization` | `Rm` |
| `Templates` | `Rm` |
| `Paths` | `Rm`, `Templates` |
| `Aql` | nothing |
| `Client` | `Serialization` (and so `Rm`) |
| `Fhir.DataTypes` | `Rm`, `Ignixa.Abstractions` 0.6.108 |
| `FhirConnect` | `Rm`, `Paths`, `Templates`, `Fhir.DataTypes`, `YamlDotNet` 18.1.0, `JsonSchema.Net` 7.4.0, `Ignixa.Abstractions`, `Ignixa.FhirPath`, `Ignixa.Serialization` and `Ignixa.Specification` 0.6.108 |

The `Ignixa.*` packages are published to NuGet by [Ignixa FHIR](https://github.com/brendankowitz/ignixa-fhir):
`Ignixa.Abstractions` supplies the `FhirVersion` type, and `Ignixa.Specification` the R4 schema the FHIR target writer
checks writes against. `Rm`, `Serialization`, `Client` and `Fhir.DataTypes` are marked
`IsAotCompatible`, so the trimming and AOT analyzers run on every build.

## How they fit together

```text
canonical JSON ──Serialization──► typed RM (Rm) ◄──Paths: CompositionBuilder── values
                                       │
                    Templates: TemplateValidator, Rm: RmValidator
                                       │
FHIR data types ◄──Fhir.DataTypes──► DV_* values

FHIR Connect YAML ──FhirConnect──► resolved mapping contexts
typed RM (Rm) ──FhirConnect: FhirConnectEngine.ToFhir──► FHIR R4 Bundle
FHIR R4 JSON ──FhirConnect: FhirConnectEngine.ToOpenEhr──► COMPOSITION (Rm)
AQL text ──Aql──► AST ──► the server's SQL Server store executes it
REST ◄──Client──► openEHR server
```

`RmValidator` (RM rules) and `TemplateValidator` (against the OPT) are separate, and success from the composition builder
does not establish template validity. An SDK caller that needs a valid composition runs both validators itself.

The server runs both validators on every composition it commits, before storing it, and answers 422 on any finding (400
in a contribution).
