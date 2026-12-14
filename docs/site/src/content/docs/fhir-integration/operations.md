---
title: Operations
description: The planned FHIR operations ($toopenehr, $tofhir, $commit), subject linkage and the Ignixa FHIR sync job.
---

:::note[Planned]
The operations, subject linkage and the sync job are not implemented: no `/fhir-connect` route is mapped. This page
describes the design in ADR 2612, decision 10. Of what they build on, the Domain and Application layers, the SQL Server
store and the openEHR → FHIR direction of the [FHIR Connect engine](/ignixa-openehr/fhir-integration/overview/#the-engine)
exist, and so do the Domain's ingestion ports for receipts, associations and checkpoints (`IIngestionStore`), which both
stores implement but nothing calls yet. The FHIR → openEHR direction of the engine does not exist.
:::

## Operations

The operations live under `/tenant/{tenantId}/fhir-connect` and follow the `Parameters` and `Bundle` shapes of the FHIR
Connect RESTful IG 0.1.0 (draft, R4).

| Operation | What it does | Status |
| --- | --- | --- |
| `POST $toopenehr` | A pure transform from FHIR to an openEHR composition. Nothing is stored. | Planned |
| `POST $tofhir` | Transforms a composition to FHIR. The caller sends the composition, or a `uid` plus `ehr_id` that the server loads itself. | Planned |
| `POST $commit` | Transforms FHIR to a composition and stores it locally. | Planned |

Mappings and templates are loaded at startup from a configured bootstrap folder for each tenant, with an admin reload
endpoint. The endpoints require JWT bearer authentication unless `LocalDemo` is enabled (Development only).

## Subject linkage

- A FHIR Patient becomes `EHR_STATUS.subject.external_ref`, with `namespace` set to the configured FHIR source base URL
  plus the tenant, and `id` set to the Patient's logical id.
- `GET /ehr?subject_id&subject_namespace` resolves the EHR. When none exists, the transform creates one.
- A unique constraint on `(tenant, namespace, id)` guards the link; a create race is resolved by re-reading.
- A Bundle must have a single subject. A conflicting `context.patient` is rejected.

## Identity and exactly-once commit

- A **source version receipt** records `(SourceEndpoint, Tenant, ResourceType, LogicalId, VersionId)` with state
  `Committed` or `Failed`.
- An **association** maps the source logical identity to the composition's versioned-object uid.
- Compositions carry `FEEDER_AUDIT.originating_system_item_ids` with the source identity.
- Exported FHIR ids are deterministic hashes of the versioned-object uid, the mapping name and the occurrence key.
- `$commit` and the sync job store the composition version, contribution, node rows, receipt, association and
  checkpoint in one SQL transaction, which makes them exactly-once locally.

## Sync job

A background job polls a configured Ignixa FHIR server and ingests new FHIR data as compositions. Automatic sync is
one way only: nothing is written back to Ignixa FHIR.

| Aspect | Design |
| --- | --- |
| Window | `[checkpoint - overlap, now - skew)`, read with `_history?_since&_until&_count`. Every `next` page is consumed before the checkpoint advances. |
| Deduplication | Receipts deduplicate source versions, so a re-run creates no duplicates. |
| Update model | Latest aggregate: each source logical resource maps to one composition, and changes become new versions with `PUT` semantics. |
| Deletes | Configurable: `delete` or `ignore`. |
| References | Referenced Patients are hydrated by a read. |
| Failures | A receipt is marked `Failed` after N attempts and surfaced through metrics and an admin endpoint. |
| Credentials | Outbound credentials come from configuration and are never logged. |

Ignixa FHIR has no Subscriptions engine, so the job polls `_history`. Ignixa's `_since`/`_until` support is verified
before the job relies on it.
