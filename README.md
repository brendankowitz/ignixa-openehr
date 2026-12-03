# Ignixa openEHR

A FHIR-openEHR bridge built on [Ignixa](https://github.com/brendankowitz/ignixa-fhir) for .NET.

[![License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

> **Project status:** early scaffold. The repository conventions, build configuration and repo guards are in place; the libraries and the bridge service described in the ADR are not implemented yet.

## What this is

- Converts in both directions between FHIR resources and openEHR compositions using FHIR Connect mappings.
- Syncs an Ignixa FHIR server with an openEHR CDR ([EHRbase](https://ehrbase.org/)) through a standalone bridge service.
- Ships reusable libraries (`Ignixa.OpenEhr.*`): openEHR RM 1.1.0 classes, canonical JSON, OPT 1.4 templates, archetype paths, data-type converters, a FHIR Connect engine, and a typed openEHR REST client.

The design and its rationale are in [ADR 2612](docs/adr/adr-2612-openehr-fhir-bridge-architecture.md).

## Build and test

Requires the .NET SDK selected by [`global.json`](global.json) (10.0.401 or a later feature band).

```bash
dotnet restore All.slnx
dotnet build All.slnx -warnaserror
dotnet test All.slnx
```

## Repository map

| Path | Contents |
|---|---|
| `src/` | Libraries and the bridge service (added per the ADR) |
| `test/` | xUnit suites, one per library, plus the repo guards |
| `codegen/` | Code generators |
| `vendor/<source>/` | Vendored third-party specs and fixtures, each with `LICENSE` and `SOURCE.md` |
| `docs/adr`, `docs/guides` | Architecture decisions and guides |

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) and [AGENTS.md](AGENTS.md).

## License

MIT, see [LICENSE](LICENSE). Vendored third-party material keeps its own licenses; see [NOTICE](NOTICE).
