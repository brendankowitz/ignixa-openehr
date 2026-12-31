---
title: SQL Server operations
description: Upgrade the SQL Server schema, check readiness, and roll back safely.
---

Use [Configuration](/ignixa-openehr/server/configuration/#storage) to select SQL Server and configure the connection.
For features that depend on the storage provider, see the [capability matrix](/ignixa-openehr/server/overview/#storage-providers).

Before upgrading the server against an existing database, grant the runtime principal `SELECT` on
`dbo.SchemaVersion`. For a new database, grant it once the deployment creates the ledger and before putting the
host in rotation. This read permission is required even when a separate deployment principal applies all migrations.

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

## Upgrade to schema 0008

Migration `0008` adds the physical-delete audit tables (`dbo.PurgeTombstone`, `dbo.PurgedObject`, `dbo.PurgeDigest`),
the provenance table `dbo.ContributionSource`, and indexes on `dbo.IngestionReceipt` and `dbo.IngestionAssociation`.
It rewrites no existing rows.

1. Schedule a maintenance window, stop every pre-`0008` binary, and take a verified backup before applying `0008`.
   Apply the schema before starting the new binaries; their commits use the new tables. The foreign key from
   `dbo.ContributionSource` takes a schema-modification (Sch-M) lock on `dbo.Contribution`, blocking reads and
   writes, and the index builds block writes to
   `dbo.IngestionReceipt` and `dbo.IngestionAssociation`. These locks last until the deployment transaction ends.
2. Update grants before restoring traffic:
   - **Runtime, even without purges:** `SELECT` on the three audit tables, `INSERT` on `dbo.ContributionSource`,
     and `DELETE` on `dbo.IngestionReceipt`.
   - **Additional grants for purging:** `INSERT` on the audit tables and `SELECT` and `DELETE` on the tables the
     purge reads and removes rows from. No `UPDATE` or `DELETE` on audit tables is needed.

   See the [full grants and migration details](/ignixa-openehr/reference/sqlserver/#schema-first-upgrade-and-rollback).
3. Do not start a pre-`0008` binary again against this database. An older binary cannot record provenance for a
   source without a version ID or refuse erased IDs or sources.
4. Check `/health/ready` before restoring traffic.

## Upgrade to schema 0009

Migration `0009` adds what fast population counts read: `dbo.ObjectVersion.NumericFactsTrusted`, `dbo.Ehr.IsQueryable`,
an index and a trigger. It needs no new grants.

1. Schedule a maintenance window, stop every pre-`0009` binary, and take a verified backup. Apply the schema before
   starting the new binaries; their commits write the new columns. The migration reads all stored nodes and
   blocks every read and write of `dbo.Ehr` and `dbo.ObjectVersion` until the deployment commits.
2. If it fails with error 50103, the latest EHR_STATUS of an EHR is not valid JSON. The message gives the number of such
   documents and names the tenant, EHR, object and version of the first; with more than one, another may be the one that
   stopped the migration. The deployment has rolled back; repair every such document and deploy again.
3. Check `/health/ready` before restoring traffic.
4. If a pre-`0009` binary ran on the upgraded database, as in a rolling upgrade, stop the last one and then run the
   [repair statement](/ignixa-openehr/reference/sqlserver/#schema-first-upgrade-and-rollback) as the last step. The new
   service can run meanwhile: if the two deadlock, SQL Server ends the statement's current batch, which it then repeats,
   and not a commit.

:::caution[One composition from an old binary slows a whole tenant]
Until the repair, answers stay correct, but a single live composition that a pre-`0009` binary wrote moves every numeric
population count of its tenant from about 1 s to about 100 s, at 1,000,000 compositions. The default `CommandTimeout` of
30 s stops such a query first, and the client gets a 408. To see which tenants are affected, and whether the repair
helped, count their untrusted compositions; the result is normally empty:

```sql
SET QUOTED_IDENTIFIER ON; -- sqlcmd turns it off, and the filtered index needs it
SELECT v.TenantId, COUNT_BIG(*) AS UntrustedCompositions
FROM dbo.ObjectVersion AS v
JOIN dbo.VersionedObject AS o ON o.TenantId = v.TenantId AND o.EhrId = v.EhrId AND o.ObjectUid = v.ObjectUid
WHERE v.IsLatest = 1 AND v.DataJson IS NOT NULL AND v.NumericFactsTrusted = 0 AND o.Kind = 1
GROUP BY v.TenantId
ORDER BY v.TenantId;
```
:::

## Operate purge keys

Configure `OpenEhr:PurgeKeys` before enabling purges. Follow [Purge keys](/ignixa-openehr/server/configuration/#purge-keys)
to set up and rotate the key ring.
SQL Server keeps tombstones across restarts, so keep the keys needed to read live and restorable tombstones.
If an ingestion check encounters a missing retained key, it fails closed: `$commit` returns HTTP 500 and
background sync fails without advancing its checkpoint. Restore the original material under the original ID on
every affected host and restart. See [Rotate and recover keys](/ignixa-openehr/server/configuration/#rotate-and-recover-keys)
for the procedure.

Confirm the [limits of physical delete](/ignixa-openehr/server/rest-api/#what-physical-delete-removes) before using
it for an erasure request. Database purges do not erase copies outside the live store.

## Readiness and standby

After the process starts listening, it probes `dbo.SchemaVersion` using the runtime principal. It retries until the
ledger records the version required by the running binary (the latest migration embedded in that binary). A newer
ledger is accepted only if it also records the required version. Each probe attempt has a five-second deadline;
after an unsuccessful attempt the host waits a second before retrying. The probe never applies migrations. If
startup deployment is enabled, it runs before the probe. Health requests report the last probe result without
querying SQL Server.

Only one host is active per database, even when serving multiple tenants. After the schema probe succeeds, the host
must acquire authority, reconcile template protection, and complete FHIR Connect bootstrap for configured tenants
before it admits traffic. An unclean stop can delay takeover until the previous holder's recorded deadline.

- **Ready:** `/health/ready` returns `200` with the plain-text body `Healthy`.
- **Not ready:** `/health/ready` returns `503`, `Retry-After: 1` and `Content-Type: application/json; charset=utf-8`.
  The body has exactly three fields: `code` is `503`, `errors` is an empty array, and `message` is one of the fixed
  strings below. API requests blocked by the same gate always get the generic message.

| State | Readiness `message` |
| --- | --- |
| Before a probe result, or after success while the host is not admitting traffic (including standby) | `SQL storage is not ready.` |
| Missing ledger | `SQL storage is not ready: the schema ledger dbo.SchemaVersion does not exist.` |
| Empty ledger | `SQL storage is not ready: the schema ledger dbo.SchemaVersion is empty.` |
| Ledger older than required | `SQL storage is not ready: the schema is older than this server requires.` |
| Newer ledger missing the required version | `SQL storage is not ready: the schema ledger dbo.SchemaVersion does not record the version this server requires.` |
| Ledger unreadable | `SQL storage is not ready: the schema ledger dbo.SchemaVersion cannot be read; the runtime login needs SELECT on it.` |
| Database unreachable or probe timed out | `SQL storage is not ready: the database is unreachable.` |

The first successful probe ends schema checking for that process. Readiness is not a continuous schema check:
the probe does not detect later downgrades or ledger changes while the process runs. Losing authority stops the
host. A restarted host probes again before admitting traffic.
`/health/live` remains independent of SQL readiness. Use readiness, not liveness, to route traffic.

## Roll back

There is no schema downgrade. Stop upgraded writers, restore the pre-upgrade database backup, then restart the older
binary against the restored database. A restore returns data to the backup's point in time; it does not retain
post-backup writes. A backup taken before a purge can restore erased data and omit the tombstones that would
prevent re-ingestion. Account for those erasures before returning a restored database to service. Never roll back
by running pre-`0008` binaries against a database on which purges have run.

## Population AQL

Eligible numeric population counts can use the numeric path index when `READ_COMMITTED_SNAPSHOT` is on and the
session is at `READ COMMITTED`; otherwise they use the JSON evaluator, which is much slower on a large database.
See [numeric population counts](/ignixa-openehr/reference/sqlserver/#numeric-population-counts-schemas-5-and-9)
for the qualifying query shape and conditions for fallback.
