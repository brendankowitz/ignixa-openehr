# Ignixa openEHR Web host

## SQL Server readiness

With `OpenEhr:Storage:Provider` set to `SqlServer`, the host is live (`/health/live` returns 200) as soon as it starts, and `/health/ready` returns 503 with `Retry-After: 1` until the database schema is compatible with this binary and the template authority, protection reconciliation, and FHIR Connect bootstrap have succeeded. After `ApplicationStarted` the host runs a read-only schema probe (one 5 second attempt, retried every second) before it takes the authority or bootstraps anything. By default (`ApplySchemaOnStartup: false`) the host never writes the schema; deploy it out of band and the same host becomes ready without a restart. With `ApplySchemaOnStartup: true` the deployment still runs first, during startup, and a failure stops the host. `/health/ready` reports a fixed reason: database unreachable, ledger missing, ledger empty, schema older than required, ledger lacking the required version (it records only newer versions), or ledger unreadable (the runtime login needs `SELECT` on `dbo.SchemaVersion`). API requests receive the generic "SQL storage is not ready." Every 503 from this readiness gate carries `Retry-After: 1` and `Cache-Control: no-store`. The reason is cached, so a health request does no SQL I/O. The in-memory provider is unaffected. See the SQL Server data layer README for the probe and the grant.

A runtime login that holds permissions per object needs one new grant for the probe: `GRANT SELECT ON OBJECT::dbo.SchemaVersion TO [runtime_role];`. Without it the host stays live but not ready ("ledger unreadable").

## Physical delete and purge keys

The Web host reads `OpenEhr:PurgeKeys` once, at startup. Omit the entire section to
leave purge keys unconfigured (physical delete returns 501). A present but empty,
partial, or malformed section stops startup. Keys do not grant permissions: the
caller still needs tenant-admin authorization and a stable `oid` or `sub` claim, and
the storage provider must support physical delete. An unsupported provider still
returns 501 even with keys configured.
LocalDemo does not supply an attributable actor or an automatic ephemeral key.

Supply the ring via your deployment's protected .NET configuration source. For
example, an environment-injection integration would populate these fields (the
right-hand sides below describe values; they are not shell commands):

| Environment variable | Example value |
| --- | --- |
| `OpenEhr__PurgeKeys__CurrentKeyId` | `deployment:2026-12` |
| `OpenEhr__PurgeKeys__Keys__0__Id` | `deployment:2026-12` |
| `OpenEhr__PurgeKeys__Keys__0__Material` | Base64 value supplied by the secret manager |

For JSON-style providers the same fields are `OpenEhr:PurgeKeys:CurrentKeyId`
and `OpenEhr:PurgeKeys:Keys:<index>:{Id,Material}`, where `Keys` is an array.
IDs are case-sensitive, 1–64 characters, and may contain ASCII letters, digits,
`.`, `_`, `-`, and `:`. Each ID must be unique and the current ID must match an
entry exactly. The ring is shared by all tenants in the deployment: one leaked
key affects every tenant on that ring. Secret/configuration providers overlay
**individual fields**, not the whole ring or list: a later
provider can change an ID without changing its material, and omitted indexes
from a later provider can survive from an earlier one. Keep the entire ring in
one authoritative protected source and check for stale fields in all other sources.

Generate at least 32 bytes with a cryptographic RNG, then Base64-encode them. Use
your secret manager's generator if it supports that format. Otherwise, on a trusted
workstation with clipboard history and sync off and no shell transcription, this
PowerShell command generates 32 bytes without echoing the value or putting it in
shell history. Paste into the secret manager's protected value field and clear
the clipboard immediately. Do not put material in shell arguments, settings
files, source control, or operational tickets.

```powershell
$bytes = [System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
try { Set-Clipboard -Value ([Convert]::ToBase64String($bytes)) }
finally { [Array]::Clear($bytes) }
# After pasting into the secret manager:
Set-Clipboard -Value ''
```

### Rotate and recover

This procedure is for a durable store that supports physical delete. Restarting
with a volatile store discards its data, tombstones, and sync checkpoints; the
key ring does not preserve them.

1. Add a new entry with a **new ID** and new material. Keep the old entry and
   leave it current. Roll out that expanded ring and restart **all** instances
   that share data before making any instance write digests with the new key.
2. Set `CurrentKeyId` to the new ID and roll out/restart again. Mixed old-current
   and new-current instances can read both keys during this phase. A running
   host does not reload the ring when its configuration changes.
3. Retain exact earlier ID/material pairs as long as any live or restorable
   tombstone refers to them. Never replace material under a reused ID: existing
   tombstone digests will no longer match, and ingestion may admit an erased source
   without a missing-key error.

Startup validates the configured ring but does not check whether it covers all
stored tombstone digests. A missing retained key is detected when ingestion checks
those digests. Look for these safe runtime signals:

- `$commit` returns HTTP 500 with a trace ID. Use that ID to find the request log
  with exception type `PurgeKeyUnavailableException`.
- A background sync run fails without advancing its checkpoint.
  `FhirSyncHostedService` logs Error event 3 with exception type
  `PurgeKeyUnavailableException` and retries after its configured interval.

Restore the **original ID and original bytes** from the secret backup to the
ring on every affected instance, then restart. The restored key need not be
current. Retry `$commit` or let sync retry from its unchanged checkpoint. Do
not regenerate a missing key, bypass the check, or delete tombstones.

The startup Information event `PurgeKeyPosture` reports only configured status
and key count (zero when absent). Validation reports fixed configuration guidance,
not IDs or values. Health endpoints do not expose the ring. Use the posture event
to check rollout configuration without dumping configuration into logs.
