# Contributing to Ignixa openEHR

Thank you for your interest in contributing. [`AGENTS.md`](AGENTS.md) is the development guide for architecture, coding standards and validation, and [ADR 2612](docs/adr/adr-2612-ignixa-openehr-architecture.md) is the design.

## Getting Started

1. Fork and clone the repository.
2. Create a branch for your change (for example `feature/fhir-connect-loader` or `fix/path-parser`).
3. Make the change test-first.

## Development Environment

- **SDK**: .NET SDK 10.0.401 or a later compatible SDK selected by `global.json`.
- **IDE**: Visual Studio, VS Code or Rider.
- **Docker**: needed only for integration and E2E suites that run SQL Server or the compose deployment (Ignixa FHIR, SQL Server, Ignixa openEHR server). The openEHR conformance runner under `test/conformance` is not .NET and has its own instructions.

## Building and Testing

```bash
dotnet restore All.slnx
dotnet build All.slnx -warnaserror
dotnet test All.slnx --filter "Category!=Integration&Category!=E2E"
```

CI runs the same commands. The repo guards in `test/Ignixa.OpenEhr.RepoGuards.Tests` check four mechanical rules (conventions such as naming and package versions are reviewed, not checked):

- every vendored source has a `LICENSE` and `SOURCE.md`;
- every `src` library has a matching `.Tests` project;
- every project is listed in `All.slnx`;
- `.gitignore` keeps openEHR operational templates (`*.opt`) committable under `vendor/`, `test/` and `deploy/`, while `*.opt` under `bin/` and `packages/` (other than `packages/build/`) and at the repo root stay ignored. Keep the `*.opt` exceptions ahead of the `bin/` and `packages/` rules.

New projects and new package versions go through the scaffold owner (contract C-REPO@2).

## Vendoring third-party material

Put it under `vendor/<source>/` with the upstream `LICENSE` and a `SOURCE.md` listing each file's upstream repository, commit, path, license and any modification. The per-source `LICENSE` and `SOURCE.md` are authoritative; the root `NOTICE` need not be updated for each source. Do not vendor unlicensed sources or the CC BY-SA AQL grammar. See `AGENTS.md`.

## Pull Request Process

1. Ensure the build and tests pass locally.
2. Update documentation when behavior changes.
3. Open a pull request against `main` and fill in the template (intent, acceptance-criteria evidence, invariants, risks and tests run).

## Code Style

- Warnings are errors; analyzers run at `latest-All`.
- Follow the conventions in `AGENTS.md` and `.editorconfig` (file-scoped namespaces, one type per file, `_camelCase` private fields, the Ignixa file header).

## License

By contributing, you agree that your contributions will be licensed under the MIT License.
