# Ignixa openEHR Development Guide

This is the single source of repository guidance for coding agents and contributors.

## Project Overview

Ignixa openEHR is an openEHR server built on [Ignixa](https://github.com/brendankowitz/ignixa-fhir), with built-in FHIR integration, for .NET. It stores openEHR data natively in SQL Server, serves the openEHR REST API, and converts between FHIR resources and openEHR compositions using the FHIR Connect mapping format.

The design is [ADR 2612](docs/adr/adr-2612-ignixa-openehr-architecture.md) (revision 2, which supersedes the earlier bridge design). Read it before changing structure. In short:

- **The server is the openEHR system of record; Ignixa FHIR stays the FHIR system of record.** There is no EHRbase and no openFHIR deployment. The server owns openEHR storage, and the FHIR Connect engine and the FHIR integration are built in.
- **Sync is one-way, FHIR to openEHR**, with `$tofhir` available on demand. Nothing changes in ignixa-fhir.
- **Tenancy.** openEHR routes live under `/tenant/{tenantId}/openehr/v1` (`/openehr/v1` is also accepted in single-tenant mode). Tenant 0 is reserved and never exposed.
- **Mappings are lossy.** Every conversion reports fidelity and issues.

### Repository layout

```text
src/Core/            reusable NuGet-packable libraries (Ignixa.OpenEhr.*): Rm, Serialization, Templates,
                     Paths, Aql, Fhir.DataTypes, FhirConnect, Client
src/Application/     the server: Ignixa.OpenEhr.Domain, Application (Medino CQRS), Api, Web
src/DataLayer/       Ignixa.OpenEhr.DataLayer.InMemory, Ignixa.OpenEhr.DataLayer.SqlServer
codegen/             Ignixa.OpenEhr.Rm.Generator (BMM -> C# into Generated/, committed)
test/                Ignixa.OpenEhr.<Project>.Tests, Ignixa.OpenEhr.E2ETests, the repo guards, and
                     test/conformance (the non-.NET openEHR CNF Robot runner; it has no csproj)
vendor/<source>/     third-party specs, schemas and fixtures (see "Vendored sources")
probe/m2/            file-based C# programs that observe FHIR servers and the IPS validator for M2 (m2-probe.yml runs them;
                     not in All.slnx, not product code)
deploy/              docker compose reference deployment: Ignixa FHIR, SQL Server, Ignixa openEHR server
docs/adr, docs/guides
```

The server layering mirrors ignixa-fhir: `Api -> Application -> Domain <- DataLayer`. The projects listed above are added by their owners and `All.slnx` is the authority on what exists today; `DataLayer.SqlServer`, `E2ETests`, `test/conformance` and `deploy/` are not present yet.
## Build, Test, and Run

- Restore with `dotnet restore All.slnx`.
- Build with `dotnet build All.slnx -warnaserror`. Warnings are errors, analyzers run at `latest-All`, and NuGet audit (including transitive packages) is on, so a vulnerable dependency fails the build.
- Run all tests with `dotnet test All.slnx`.
- Run what CI runs: `dotnet test All.slnx --filter "Category!=Integration&Category!=E2E"`. Mark tests that need SQL Server, containers or a running stack with `[Trait("Category", "Integration")]` or `[Trait("Category", "E2E")]`.
- Run one project with `dotnet test test/<Project>/<Project>.csproj`.
- SQL Server integration tests run locally against your own SQL Server by setting `IGNIXA_OPENEHR_SQLSERVER_TEST_CONNECTION` to a connection string, then `dotnet test test/Ignixa.OpenEhr.DataLayer.SqlServer.Tests/Ignixa.OpenEhr.DataLayer.SqlServer.Tests.csproj --filter Category=Integration`. CI does this in the reusable `sqlserver-integration.yml` workflow, called by both `ci.yml` (push to `main`) and `pr-build.yml` (pull requests), against a SQL Server 2022 service container published on `127.0.0.1:1433`. A cheap guard job checks the test project exists and, until it does, emits a notice and skips the SQL job so no service container is provisioned.

Use the smallest command that covers a change, then escalate. Do not add build or test tooling the task does not need.

## Contract C-REPO@2 (repository conventions)

- Namespaces are `Ignixa.OpenEhr.*`; the target framework is `net11.0` (default in `Directory.Build.props`).
- `Directory.Packages.props` pre-declares every planned package version (central package management, transitive pinning on). Add or bump a version only through the scaffold owner. Reference packages in a csproj without a `Version`.
- `All.slnx` is owned by the scaffold owner. Each new project is added through a change request.
- Every library `src/**/Ignixa.OpenEhr.<Lib>.csproj` has `test/Ignixa.OpenEhr.<Lib>.Tests/Ignixa.OpenEhr.<Lib>.Tests.csproj`.
- Vendored files live under `vendor/<source>/` with `LICENSE` and `SOURCE.md`.
- Tests use xUnit, Shouldly and NSubstitute, named `GivenContext_WhenAction_ThenResult`.

### Repo guards

`test/Ignixa.OpenEhr.RepoGuards.Tests` checks four mechanical parts of C-REPO@2 on every test run (it runs only when that project is built and tested). The other conventions, such as naming, package versions and test naming, are not checked by it and rely on review:

1. Every `vendor/<source>/` has a non-empty `LICENSE` and a `SOURCE.md`.
2. Every `src/**/Ignixa.OpenEhr.<Name>.csproj` has its matching `.Tests` project.
3. Every csproj under `src/`, `test/` and `codegen/` is listed in `All.slnx`.
4. Actual Git checks that `.opt` fixture paths under `vendor/`, `test/` and `deploy/` are not ignored; root Visual Studio `*.opt` files remain ignored.

The project checks look only at `*.csproj` files, so non-.NET content such as `test/conformance` is outside those checks; guard 4 separately checks ignore behavior with actual Git. A new project fails guard 3 until it is in `All.slnx`; that is intended.

## Vendored sources

Third-party specs, schemas and fixtures live in `vendor/<source>/`, one folder per upstream source. Each folder contains:

- `LICENSE`: the upstream license text (and any upstream `NOTICE`).
- `SOURCE.md`: for every vendored file, its upstream repository, commit, path, license, and any modification (state "none" if unmodified).

Rules:

- Pin an upstream commit; never vendor a moving branch.
- Do not edit vendored files. If a change is unavoidable, record it in `SOURCE.md` under modifications.
- The per-source `LICENSE` and `SOURCE.md` are authoritative for licensing; the root `NOTICE` only summarizes license types and need not be updated for each source.
- **Never vendor** mapping-lib `projects/**/resources`, sources with no license (such as `ppazos/openehr-conformance-verification`), or the CC BY-SA AQL grammar.
- Files that carry their own notices (for example CC BY-SA CKM-derived OPTs) keep the notice, and `SOURCE.md` records the license that applies to derivatives.
- Generated C# (from the BMM) sits under `Generated/` and is committed; it is MIT.

## Versioning

`Directory.Build.props` sets a static `VersionPrefix` of `0.1.0`. GitVersion.MsBuild, named in revision 1 of ADR 2612, was attempted in this repository during scaffolding and is **not shipped**, because this repository uses the git `sha256` object format, which GitVersion does not support:

- GitVersion.MsBuild 6.5.1: `LibGit2Sharp.LibGit2SharpException: unknown object format 'sha256'`, then `MSB3073` from `GitVersion.MsBuild.targets`.
- GitVersion.MsBuild 7.0.1: `Repositories using the 'sha256' object format are not supported yet.`, then `MSB3073`.

Neither the package, its `PackageVersion`, nor `GitVersion.yml` is present. GitVersion can be reintroduced by the scaffold owner if the repository stops using SHA-256.

The same limitation affects Source Link. The SDK's Source Link rejects 64-character SHA-256 commit ids ("not a valid commit hash"), including for GitHub Actions builds (the GitHub remote advertises SHA-256), so `Directory.Build.props` sets `EnableSourceLink` to `false` unconditionally. Remove that property when the SDK accepts SHA-256 revision ids. `ContinuousIntegrationBuild` (set for GitHub Actions) and the reproducible-builds package stay on.
## Architecture Rules

- **Layer boundaries.** `Api -> Application -> Domain <- DataLayer`. Domain has no references to Application, Api or DataLayer; the DataLayer implements Domain ports (stores, `IAqlExecutor`); Web is the host. Core libraries (`src/Core`) depend on nothing under `src/Application` or `src/DataLayer`.
- **Minimal APIs.** Business logic stays out of API endpoints. Use Minimal APIs in `*Endpoints.cs`; do not add MVC controllers. Endpoints call Medino requests only.
- **Medino.** Application features use immutable command/query records and separate Medino `IRequestHandler` types. Register services through Autofac.
- **CancellationToken.** Every asynchronous API accepts a `CancellationToken` named `cancellationToken` and passes it through.
- Application and DataLayer depend on Ignixa abstractions, not `Hl7.Fhir.*` packages. Prefer FHIRPath (`Ignixa.FhirPath`) for FHIR navigation over direct JSON traversal.
- Every mapping conversion reports fidelity and issues; never drop data silently.
- Tenant 0 is reserved: no route, token or configuration may address it.
## Coding Conventions

Carried over from ignixa-fhir:

- 4 spaces, no tabs, file-scoped namespaces, one type per file, no `#region`.
- System usings first and outside namespaces.
- `_camelCase` for private and internal fields (static ones included); PascalCase for constants and static readonly members. No `s_` prefix.
- Language keywords (`int`, not `Int32`); explicit types unless the right-hand side makes the type obvious.
- Nullable reference types enabled. Prefer primary constructors, collection expressions, pattern matching, and `ArgumentNullException.ThrowIfNull`.
- Every `.cs` file starts with the header required by `.editorconfig`; IDE0073 is part of the shared `NoWarn` baseline, so header compliance is enforced in review.
- Focused, self-documenting methods; avoid deep nesting and nested loops. Comments explain non-obvious invariants or reasons, not what the code does.
- Suppress an analyzer only with a reason, in the narrowest scope (per project, not the global `NoWarn`, which holds only the baseline shared with the sibling Ignixa repositories).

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

Use `.github/pull_request_template.md`: intent, acceptance-criteria evidence, invariants, seams, trusted-not-verified, and risks/tests run. CI (`pr-build.yml` on pull requests, `ci.yml` on push to `main`) restores, builds with `-warnaserror`, and runs unit tests excluding `Category=Integration` and `Category=E2E`. Both also call the reusable `sqlserver-integration.yml` workflow (`Category=Integration` tests of the SqlServer data layer against a SQL Server service container, skipped with a notice until that test project exists). `Category=E2E` tests run in `e2e.yml` against the compose stack, on push to `main`, on manual start, and on pull requests that change what the job uses (`src/`, `deploy/`, the E2E tests, the build files and fixtures in its `paths` filter); there a skipped test fails the job.
