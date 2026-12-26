---
title: SQL Server operations
description: Upgrade the SQL Server schema, check readiness, and roll back safely.
---

Use [Configuration](/ignixa-openehr/server/configuration/#storage) to select SQL Server and configure the connection.
For features that depend on the storage provider, see the [capability matrix](/ignixa-openehr/server/overview/#storage-providers).

## Upgrade to schema 0006

Migration `0006` adds stored query definitions, item tags, template lifecycle and reference tracking, and the
database-backed authority lease.

1. Stop all pre-`0006` writers and take a verified backup before migrating. Do not let an older binary write to the
   upgraded database: it would record compositions without their template references.
2. Apply the schema before admitting traffic. With `OpenEhr:Storage:SqlServer:ApplySchemaOnStartup=false` (the default),
   run `SchemaDeployer.DeployAsync` out of band with a principal permitted to apply DDL. If you opt in to startup
   deployment, the first new host needs DDL permissions and applies pending migrations before attempting to acquire
   authority. Keep that host out of rotation until the grants and readiness checks below are complete.
3. Grant the runtime principal the permissions for the new tables before sending traffic to the upgraded host.
   See the [migration grants](/ignixa-openehr/reference/sqlserver/#schema-first-upgrade-and-rollback) and
   [authority grants and lease settings](/ignixa-openehr/reference/sqlserver/#hosted-template-protection-authority)
   in the SQL Server data layer README.
4. Start the new host (if not running already) and check `/health/ready` for `200` before directing API traffic to it.

## Upgrade to schema 0007

Migration `0007` adds versioned EHR directory storage and needs no new runtime grants. Schedule a maintenance window,
stop the service, and take a verified backup before applying the migration out of band. Apply it before starting
the new version. A host on schema `0006` cannot create a directory because the old kind constraint rejects `FOLDER`.

The migration waits for active statements and open write transactions using `dbo.VersionedObject`. New statements
that touch the table queue behind it. Once it acquires the schema-modification lock, the migration blocks every read
and write that touches the table, including reads under `READ_COMMITTED_SNAPSHOT`, until it commits or rolls back.
Check `/health/ready` before restoring traffic.

## Readiness and standby

Only one host is active per database, even when serving multiple tenants. A standby is live (`/health/live`) but
not ready: `/health/ready` and API requests return `503` with `Retry-After` while it cannot take authority. The new
holder admits traffic only after acquiring authority, reconciling template protection, and completing FHIR Connect
bootstrap for configured tenants. An unclean stop can delay takeover until the previous holder's recorded deadline.
Use readiness, not liveness, to route traffic.

## Roll back

There is no schema downgrade. Stop upgraded writers, restore the pre-upgrade database backup, then restart the older
binary against the restored database. A restore returns data to the backup's point in time; it does not retain
post-backup writes.

## Population AQL

Eligible numeric population counts can use the numeric path index when `READ_COMMITTED_SNAPSHOT` is on and the
session is at `READ COMMITTED`; otherwise they use the JSON evaluator. Large-scale population-query performance has
not been measured. See [numeric population counts](/ignixa-openehr/reference/sqlserver/#numeric-population-counts-schema-5)
for the qualifying query shape and conditions for fallback.
