<div align="center">
  <img src="docs/assets/ignixa-openehr-icon.svg" alt="Ignixa openEHR Logo" width="220"/>
  <h1>Ignixa openEHR</h1>
  <p>
    <b>High-Performance, Multi-Tenant, Cloud-Native openEHR Server for dotnet</b>
  </p>

[![dotnet](https://img.shields.io/badge/dotnet-10.0-512BD4)](https://dotnet.microsoft.com/)
[![openEHR](https://img.shields.io/badge/openEHR-RM%201.1%20%7C%20REST%201.1%20%7C%20OPT%201.4-orange)](https://openehr.org/)
[![FHIR](https://img.shields.io/badge/FHIR-Connect-blue)](https://github.com/brendankowitz/ignixa-fhir)
[![License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Docs](https://img.shields.io/badge/Docs-ADR%202612-blue)](docs/adr/adr-2612-ignixa-openehr-architecture.md)

</div>

---

> **Project Status:** Early scaffold. The repository conventions, build configuration and repo guards are in place; the libraries and the server described in the ADR are not implemented yet. This project heavily uses the most advanced coding AI agents (with manual validation and code reviews) to implement and iterate quickly.

---

## Overview

**Ignixa openEHR** is a modular, high-performance openEHR ecosystem built on **.NET**, designed as the openEHR counterpart to [Ignixa FHIR](https://github.com/brendankowitz/ignixa-fhir).

It serves as both a **Reference Server** and a suite of **Standalone Tools**, providing a robust foundation for clinician-defined, long-lived clinical data repositories with native FHIR interoperability.

Designed for the cloud, Ignixa openEHR supports multi-tenancy out of the box, with data isolation and configurable storage backends (currently SQL Server).

## ✨ Key Features

### 🏥 Core openEHR Capabilities

* **Native openEHR Server**: openEHR REST 1.1 under `/tenant/{tenantId}/openehr/v1`, with no dependency on EHRbase or openFHIR.
* **Reference Model 1.1.0**: Full support for openEHR RM classes, compositions, and data types.
* **Templates & Archetypes**: OPT 1.4 operational templates, archetype paths, and clinician-defined models.
* **AQL Support**: Archetype Query Language parser and evaluation for rich clinical queries.
* **Canonical JSON**: High-performance serialization and validation of openEHR content.

### 🔌 FHIR Integration

* **FHIR Connect Mappings**: Convert between FHIR resources and openEHR compositions.
* **One-way Sync**: Sync from an Ignixa FHIR server into openEHR.
* **On-demand Conversion**: `$tofhir` operation to convert openEHR content back to FHIR.

### ⚡ Performance & Scalability

* **Streaming-First**: Designed for efficient handling of large clinical datasets.
* **High Throughput**: Built on ASP.NET Core Minimal APIs.
* **Clean Architecture**: Strict separation of concerns (Domain, Application, Infrastructure, API) using CQRS with Medino.

### 🏢 Enterprise Ready

* **Multi-Tenancy**: Built-in tenant isolation.
* **Production Storage**: SQL Server provider with optimized indexing (InMemory available for development).
* **Cloud Native**: Container-ready with Docker Compose reference deployment.
* **Reusable Libraries**: `Ignixa.OpenEhr.*` packages for RM, serialization, AQL, templates, and FHIR Connect.

## 📦 Deployment

### Docker Compose (Reference)

A complete reference deployment is provided in the `deploy/` directory.

```bash
cd deploy
docker compose up -d
```

See [deploy/README.md](deploy/README.md) for full details.

## 🛠️ Quick Start (Local Development)

### Prerequisites

* [.NET SDK](https://dotnet.microsoft.com/) matching `global.json` (10.0.401 or later feature band)

### Build & Test

```bash
# 1. Clone the repository
git clone https://github.com/brendankowitz/ignixa-openehr.git
cd ignixa-openehr

# 2. Restore and build
dotnet restore All.slnx
dotnet build All.slnx -warnaserror

# 3. Run tests
dotnet test All.slnx
```

## 💻 Developer Tools & Libraries

The project ships reusable libraries under `Ignixa.OpenEhr.*`:

| Library | Description |
|---------|-------------|
| **Ignixa.OpenEhr.Rm** | openEHR Reference Model 1.1.0 classes |
| **Ignixa.OpenEhr.Serialization** | Canonical JSON and content handling |
| **Ignixa.OpenEhr.Templates** | OPT 1.4 template support |
| **Ignixa.OpenEhr.Aql** | Archetype Query Language parser |
| **Ignixa.OpenEhr.FhirConnect** | FHIR ↔ openEHR conversion engine |
| **Ignixa.OpenEhr.Client** | Typed openEHR REST client |

## 🏗️ Architecture

Ignixa openEHR follows a strict **Clean Architecture** pattern using **CQRS** with **[Medino](https://github.com/brendankowitz/Medino)**.

The full design and rationale are documented in **[ADR 2612 — Ignixa openEHR Architecture](docs/adr/adr-2612-ignixa-openehr-architecture.md)**.

### Repository Map

| Path | Contents |
|------|----------|
| `src/Core`, `src/Application`, `src/DataLayer` | Libraries, the server (Domain, Application, Api, Web) and its stores (InMemory, SqlServer) |
| `test/` | xUnit suites, E2E tests, repo guards, and `test/conformance` |
| `codegen/` | Code generators (including BMM-based RM generation) |
| `deploy/` | Docker Compose reference deployment |
| `vendor/<source>/` | Vendored third-party specs and fixtures (with LICENSE and SOURCE.md) |
| `docs/adr`, `docs/guides` | Architecture decisions and guides |

## 🤝 Contributing

We welcome contributions! Please see our [Contributing Guidelines](CONTRIBUTING.md) and the [Developer Guide](AGENTS.md) for details on setting up your environment and submitting PRs.

## 📄 License

This project is licensed under the MIT License — see the [LICENSE](LICENSE) file for details.

Vendored third-party material keeps its own licenses; see [NOTICE](NOTICE).

## 🙏 Acknowledgments

Ignixa openEHR is inspired by and builds upon:

* [Ignixa FHIR](https://github.com/brendankowitz/ignixa-fhir)
* The openEHR specifications and community
* [Medino](https://github.com/brendankowitz/Medino)

---

<p align="center">
  <b>Ignixa</b> — Intelligent Gateway for Next-generation Interoperability and eXtensible APIs.
</p>
