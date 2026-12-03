# Ignixa openEHR

An openEHR server built on [Ignixa](https://github.com/brendankowitz/ignixa-fhir), with FHIR integration, for .NET.

[![License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

> **Project status:** early scaffold. The repository conventions, build configuration and repo guards are in place; the libraries and the server described in the ADR are not implemented yet.

## What this is

- A native openEHR server: openEHR REST 1.1 under `/tenant/{tenantId}/openehr/v1`, with storage in SQL Server. There is no EHRbase or openFHIR deployment.
- Built-in FHIR integration: converts between FHIR resources and openEHR compositions using FHIR Connect mappings, syncs one way from an Ignixa FHIR server to openEHR, and converts back on demand (`$tofhir`).
- Ships reusable libraries (`Ignixa.OpenEhr.*`): openEHR RM 1.1.0 classes, canonical JSON, OPT 1.4 templates, archetype paths, an AQL parser, data-type converters, a FHIR Connect engine, and a typed openEHR REST client.

The design and its rationale are in [ADR 2612](docs/adr/adr-2612-ignixa-openehr-architecture.md).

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
| `src/Core`, `src/Application`, `src/DataLayer` | Libraries, the server (Domain, Application, Api, Web) and its stores (InMemory, SqlServer), added per the ADR |
| `test/` | xUnit suites, one per library, E2E tests, the repo guards, and `test/conformance` (non-.NET openEHR conformance runner) |
| `codegen/` | Code generators |
| `deploy/` | Docker compose reference deployment |
| `vendor/<source>/` | Vendored third-party specs and fixtures, each with `LICENSE` and `SOURCE.md` |
| `docs/adr`, `docs/guides` | Architecture decisions and guides |

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) and [AGENTS.md](AGENTS.md).

## License

MIT, see [LICENSE](LICENSE). Vendored third-party material keeps its own licenses; see [NOTICE](NOTICE).
