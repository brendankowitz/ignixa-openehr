# Ignixa openEHR Development Guide

This is the single source of repository guidance for coding agents and contributors.

## Project Overview

Ignixa openEHR is a FHIR-openEHR bridge built on [Ignixa](https://github.com/brendankowitz/ignixa-fhir). It converts in both directions between FHIR resources and openEHR compositions using the FHIR Connect mapping format, and syncs an Ignixa FHIR server with an openEHR CDR (EHRbase).

The design is [ADR 2612](docs/adr/adr-2612-openehr-fhir-bridge-architecture.md). Read it before changing structure. In short:

- **EHRbase is the openEHR system of record; Ignixa stays the FHIR system of record.** The bridge is a standalone .NET service that calls Ignixa over FHIR REST and EHRbase over openEHR REST 1.1. Nothing changes in ignixa-fhir.
- **The bridge reaches the CDR through the `ICdrGateway` port.** Today the REST client implements it; a future local CDR would implement the same port.
- **Mappings are lossy.** Every conversion reports fidelity and issues.

### Repository layout

```text
src/Core/            reusable NuGet-packable libraries (Ignixa.OpenEhr.*): Rm, Serialization,
                     Templates, Paths, Fhir.DataTypes, FhirConnect, Client
src/Application/     bridge service: Bridge.Domain, Bridge.Application (Medino CQRS), Bridge.Api, Bridge.Web
src/DataLayer/       Bridge.DataLayer.InMemory, Bridge.DataLayer.SqlServer (EF Core)
codegen/             Ignixa.OpenEhr.Rm.Generator (BMM -> C# into Generated/, committed)
test/                Ignixa.OpenEhr.<Project>.Tests, E2E tests, and the repo guards
vendor/<source>/     third-party specs, schemas and fixtures (see "Vendored sources")
deploy/              docker compose reference deployments
docs/adr, docs/guides
```

Bridge layering mirrors ignixa-fhir: `API -> Application -> Domain <- DataLayer`. Only the scaffold (build configuration, repo guards, docs, CI) exists so far; the projects above are added by their owners.

## Build, Test, and Run

- Restore with `dotnet restore All.slnx`.
- Build with `dotnet build All.slnx -warnaserror`. Warnings are errors, analyzers run at `latest-All`, and NuGet audit (including transitive packages) is on, so a vulnerable dependency fails the build.
- Run all tests with `dotnet test All.slnx`.
- Run what CI runs: `dotnet test All.slnx --filter "Category!=Integration&Category!=E2E"`. Mark tests that need SQL Server, containers or a running stack with `[Trait("Category", "Integration")]` or `[Trait("Category", "E2E")]`.
- Run one project with `dotnet test test/<Project>/<Project>.csproj`.

Use the smallest command that covers a change, then escalate. Do not add build or test tooling the task does not need.

## Contract C-REPO@1 (repository conventions)

- Namespaces are `Ignixa.OpenEhr.*`; the target framework is `net10.0` (default in `Directory.Build.props`).
- `Directory.Packages.props` pre-declares every planned package version (central package management, transitive pinning on). Add or bump a version only through the scaffold owner. Reference packages in a csproj without a `Version`.
- `All.slnx` is owned by the scaffold owner. Each new project is added through a change request.
- Every library `src/**/Ignixa.OpenEhr.<Lib>.csproj` has `test/Ignixa.OpenEhr.<Lib>.Tests/Ignixa.OpenEhr.<Lib>.Tests.csproj`.
- Vendored files live under `vendor/<source>/` with `LICENSE` and `SOURCE.md`.
- Tests use xUnit, Shouldly and NSubstitute, named `GivenContext_WhenAction_ThenResult`.

### Repo guards

`test/Ignixa.OpenEhr.RepoGuards.Tests` enforces the mechanical parts of C-REPO@1 on every test run:

1. Every `vendor/<source>/` has a non-empty `LICENSE` and a `SOURCE.md`.
2. Every `src/**/Ignixa.OpenEhr.<Name>.csproj` has its matching `.Tests` project.
3. Every csproj under `src/`, `test/` and `codegen/` is listed in `All.slnx`.

A new project fails guard 3 until it is in `All.slnx`; that is intended.

## Vendored sources

Third-party specs, schemas and fixtures live in `vendor/<source>/`, one folder per upstream source. Each folder contains:

- `LICENSE`: the upstream license text (and any upstream `NOTICE`).
- `SOURCE.md`: for every vendored file, its upstream repository, commit, path, license, and any modification (state "none" if unmodified).

Rules:

- Pin an upstream commit; never vendor a moving branch.
- Do not edit vendored files. If a change is unavoidable, record it in `SOURCE.md` under modifications.
- Add the source and its license to `NOTICE`.
- **Never vendor** mapping-lib `projects/**/resources`, sources with no license (such as `ppazos/openehr-conformance-verification`), or the CC BY-SA AQL grammar.
- Files that carry their own notices (for example CC BY-SA CKM-derived OPTs) keep the notice, and `SOURCE.md` records the license that applies to derivatives.
- Generated C# (from the BMM) sits under `Generated/` and is committed; it is MIT.

## Versioning

`Directory.Build.props` sets a static `VersionPrefix` of `0.1.0`. ADR 2612 names GitVersion, but GitVersion.MsBuild was attempted in this repository during scaffolding and is **not shipped**, because this repository uses the git `sha256` object format, which GitVersion does not support:

- GitVersion.MsBuild 6.5.1: `LibGit2Sharp.LibGit2SharpException: unknown object format 'sha256'`, then `MSB3073` from `GitVersion.MsBuild.targets`.
- GitVersion.MsBuild 7.0.1: `Repositories using the 'sha256' object format are not supported yet.`, then `MSB3073`.

Neither the package, its `PackageVersion`, nor `GitVersion.yml` is present. If the repository is ever built from a SHA-1 clone, GitVersion can be reintroduced by the scaffold owner.

Related: the SDK's Source Link rejects SHA-256 commit ids ("not a valid commit hash"), so `Directory.Build.props` enables Source Link only for CI builds (`ContinuousIntegrationBuild`), which build from GitHub's SHA-1 repository.

## Architecture Rules

- Business logic stays out of API endpoints. Use Minimal APIs in `*Endpoints.cs`; do not add MVC controllers.
- Application features use immutable command/query records and separate Medino `IRequestHandler` types. Register services through Autofac.
- Application and DataLayer depend on Ignixa abstractions, not `Hl7.Fhir.*` packages.
- Prefer FHIRPath (`Ignixa.FhirPath`) for FHIR navigation over direct JSON traversal.
- Every asynchronous API accepts a `CancellationToken` named `cancellationToken`.
- Every mapping conversion reports fidelity and issues; never drop data silently.

## Coding Conventions

Carried over from ignixa-fhir:

- 4 spaces, no tabs, file-scoped namespaces, one type per file, no `#region`.
- System usings first and outside namespaces.
- `_camelCase` for private and internal fields (static ones included); PascalCase for constants and static readonly members. No `s_` prefix.
- Language keywords (`int`, not `Int32`); explicit types unless the right-hand side makes the type obvious.
- Nullable reference types enabled. Prefer primary constructors, collection expressions, target-typed `new`, pattern matching, and `ArgumentNullException.ThrowIfNull`.
- Every `.cs` file starts with the header required by `.editorconfig` (IDE0073 is a warning, so a missing header fails the build).
- Focused, self-documenting methods; avoid deep nesting and nested loops. Comments explain non-obvious invariants or reasons, not what the code does.
- Suppress an analyzer only with a reason, in the narrowest scope (per project, not the global `NoWarn`).

## Error Handling and Security

- Never swallow exceptions or add success-shaped fallbacks. Handle expected failures at boundaries.
- Fail fast for programmer errors; keep execution deterministic and degraded states observable.
- Never expose or log secrets or patient data. Prefer Managed Identity and untracked local `appsettings.*.json` overrides.
- Do not hide real dependency vulnerabilities (`NuGetAudit` is on). Fix by upgrading or pinning a patched transitive version in `Directory.Packages.props` with a comment.

## Testing

- xUnit, Shouldly, NSubstitute; Arrange, Act, Assert; names `GivenContext_WhenAction_ThenResult`.
- Test behavior through public contracts, with literal expectations.
- Write the failing test first and watch it fail for the right reason.
- Call a test a regression only if it fails at the base commit; an unchanged-behavior pin is a guard.
- Mutation-check guards: break the behavior they pin, observe the failure, revert.
- Place tests in the matching `test/Ignixa.OpenEhr.<Project>.Tests` project.

## Pull Requests

Use `.github/pull_request_template.md`: intent, acceptance-criteria evidence, invariants, seams, trusted-not-verified, and risks/tests run. CI (`pr-build.yml` on pull requests, `ci.yml` on push to `main`) restores, builds with `-warnaserror`, and runs unit tests excluding `Category=Integration` and `Category=E2E`.
