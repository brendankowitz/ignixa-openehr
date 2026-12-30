---
title: Configuration
description: Every setting of the Ignixa openEHR server, with defaults and ranges.
---

The server reads its settings from the `OpenEhr` section of the ASP.NET Core configuration (`appsettings.json`,
environment variables, the command line) and validates them at host start: an invalid value fails startup with a
configuration validation error. The `Storage`, `Application`, `Api:Aql`, `Api:Compatibility`, `FhirIntegration` and `FhirSync` sections are read key by
key, so an unknown key fails too, and their errors name the key, never the value. Environment variables use double underscores, for
example `OpenEhr__Storage__Provider=SqlServer`. The [Api reference](/ignixa-openehr/reference/api/#configuration) has the
validation rules of every key.

```json
{
  "OpenEhr": {
    "Storage": { "Provider": "InMemory" },
    "Application": { "DefaultSystemId": "ignixa-openehr", "TenantSystemIds": { "2": "tenant-two.example" } },
    "Api": {
      "MaxTemplateUploadBytes": 16777216, "MaxContributionVersions": 500, "MaxJsonBodyBytes": 10485760,
      "MaxFhirConnectBodyBytes": 8388608,
      "Aql": { "Enabled": false }
    },
    "Tenancy": { "Mode": "SingleTenant", "Tenants": [ { "TenantId": 1 } ] },
    "FhirIntegration": {
      "BootstrapPath": "/etc/ignixa-openehr/fhir-connect",
      "Tenants": [ { "TenantId": 1, "SourceBaseUrl": "https://fhir.example.org/r4" } ]
    },
    "FhirSync": {
      "Tenants": [
        {
          "TenantId": 1, "Enabled": true, "Interval": "00:01:00", "InitialStart": "2026-12-01T00:00:00Z",
          "TemplateId": "Blood Pressure", "Auth": { "Mode": "None" }
        }
      ]
    },
    "Authentication": { "Mode": "JwtBearer", "Authority": null, "Audience": null, "TenantClaim": "tenant_id" }
  }
}
```

## Storage

`OpenEhr:Storage` selects and configures the data layer; see [Storage providers](/ignixa-openehr/server/overview/#storage-providers).
An unknown key, a provider other than the two below, or a setting of the wrong shape fails startup. The `SqlServer`
section is read only when the provider is `SqlServer`.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Provider` | `InMemory` | `InMemory` or `SqlServer`, case-insensitive. |
| `SqlServer:ConnectionString` | none | Required for `SqlServer`. A secret: supply it from a secret store or an environment variable. A malformed string fails startup with a fixed message that does not quote it. |
| `SqlServer:ApplySchemaOnStartup` | `false` | `true` applies pending schema migrations before the host serves requests; `false` leaves the schema to an out-of-band deployment. Only `true` or `false`, in any case. |
| `SqlServer:Aql:*` | | The AQL executor's limits; see [AQL limits](/ignixa-openehr/server/rest-api/#aql-limits). |
| `SqlServer:Lease:LifetimeSeconds` | `30` | Hosted SQL authority lease lifetime, from 4 to 300 seconds. |
| `SqlServer:Lease:RenewalIntervalSeconds` | `5` | Positive whole seconds, strictly less than one third of the lifetime. |
| `SqlServer:Lease:SafetyMarginSeconds` | `5` | Positive whole seconds, at least one renewal interval. The margin plus two renewal intervals must be strictly less than the lifetime. |

These settings apply only to `SqlServer`. For schema upgrades, least-privilege grants, and how to check readiness, see
[SQL Server operations](/ignixa-openehr/server/sql-server-operations/). Only one host is active per database. The host
stops admitting requests and starting sync turns when renewal fails or the local lifetime minus the safety margin elapses.
After an unclean loss, takeover waits until the database-recorded expiry plus the previous holder's lifetime and
connection-string `Command Timeout`. The lease requires a positive `Command Timeout`; omitting it keeps the SQL client
default (30 seconds). This timeout applies per SQL command, not to an entire request or sync turn.

Eligible population AQL counts use the numeric path index only when `READ_COMMITTED_SNAPSHOT` is on. Azure SQL Database enables it by default. On SQL Server, stop the service and close other connections to the target database, then run `ALTER DATABASE [YourDatabase] SET READ_COMMITTED_SNAPSHOT ON;` from a connection to `master`. The server does not change this setting: when it is off, population queries use the JSON evaluator.

## Purge keys

The host reads `OpenEhr:PurgeKeys` once, at startup. The ring is shared by all tenants in the deployment. Supply the
entire ring through one protected configuration source. .NET configuration providers overlay individual fields, so
remove stale fields from other sources.

Set `OpenEhr:PurgeKeys:CurrentKeyId` to the exact ID of an entry in the `Keys` array. Each entry has `Id` and
`Material` fields. IDs are unique and case-sensitive, use 1–64 characters, and may contain ASCII letters, digits,
`.`, `_`, `-`, and `:`. For each new key, generate at least 32 bytes with a cryptographic random number generator
and Base64-encode them. Store the material in your secret manager; do not put it in settings files, shell arguments,
source control, or logs. For environment injection, use `OpenEhr__PurgeKeys__CurrentKeyId` and the indexed fields
`OpenEhr__PurgeKeys__Keys__0__Id` and `OpenEhr__PurgeKeys__Keys__0__Material` for the first entry.

Omit the entire section to leave purge keys unconfigured. A present but empty, partial, or malformed section stops
startup. Both shipped providers support [physical delete](/ignixa-openehr/server/rest-api/#physical-delete-tenant-admin)
with a current key: `InMemory` and `SqlServer` from schema `0008`. An unavailable current key or an unsupported
storage capability returns HTTP 501 on an otherwise authorized request. Keys do not grant access to the admin routes.

### Rotate and recover keys

SQL Server tombstones survive restarts. The following rotation keeps them usable; the same key ring cannot preserve
`InMemory` data, tombstones, or sync checkpoints across a restart.

1. Add a key with a new ID and new material, leaving the old ID current. Roll out the expanded ring and restart
   every instance that shares the database before any instance writes digests with the new key.
2. Set `CurrentKeyId` to the new ID, then roll out and restart again. Both keys remain readable during this rollout.
3. Retain the original ID and material for every key that a live or restorable tombstone references. **Never reuse
   an ID with different material:** a digest can stop matching and let an erased source back in without a
   missing-key error.

If an ingestion check encounters a missing retained key, it fails closed. `$commit` returns HTTP 500 with a trace ID;
use it to find `PurgeKeyUnavailableException` in the request logs. Background sync logs the same exception
(`FhirSyncHostedService`, Error event 3) and retries without advancing its checkpoint.

Restore the original material from the secret backup under its original ID on every affected host, then restart.
The restored key need not be current. Retry `$commit` or let sync retry from the unchanged checkpoint. Do not
generate a replacement for the missing material or delete tombstones to bypass the check.

## Application

`OpenEhr:Application` configures the Application layer (`OpenEhrApplicationOptions`). Startup fails on an unknown key,
on a setting of the wrong shape (child keys under a single-valued setting, or a non-empty value on the
`TenantSystemIds` map itself; an empty scalar value there is ignored, and any child entries configured under the map,
from any configuration provider, still apply), on a `TenantSystemIds` key that is not a
tenant number, and on an integer setting that is not a positive integer.

| Setting | Default | Meaning |
| --- | --- | --- |
| `DefaultSystemId` | `ignixa-openehr` | The system id of tenants without their own: the `system_id` of every version uid the server mints. A UID with no `::` extension, at most 255 characters. |
| `TenantSystemIds:{tenant}` | none | A tenant's own system id, by tenant number, with the same rule. |
| `DefaultCommitterName` | `Ignixa openEHR` | The committer recorded when a commit names none. Not blank. |
| `TemplateIdMaxUtf8Bytes` | 256 | The most UTF-8 bytes of a template id on upload, on the get route, and in the template header on a simplified write. Lowering it makes stored templates with longer ids unreadable by id. |
| `TemplateCatalogMaxEntries` | 256 | The most parsed templates the template catalog keeps, across all tenants. The least recently used is evicted and parsed again when next needed. |
| `TemplateValidationMaxWorkUnitsPerComposition` | 100000 | Validator work for one COMPOSITION. A COMPOSITION that needs more fails with 422 (400 in a contribution). |
| `TemplateValidationMaxWorkUnitsPerCommand` | 1000000 | Validator work shared by every COMPOSITION of one request (a direct write or a contribution). |
| `TemplateValidationMaxFindingsPerCommand` | 1000 | Template findings one request reports. |
| `TemplateValidationMaxFindingCharactersPerCommand` | 262144 | Characters of template findings one request reports. |
| `TemplateValidationMaxTemplatesPerCommand` | 16 | Distinct template ids one request looks up. |

Reaching a per-request template limit ends the check: the request is 422 (400 for a contribution) and nothing is
committed.

Template pattern checks have fixed limits in addition to these settings. See
[String and slot patterns](/ignixa-openehr/core-sdk/templates/#string-and-slot-patterns) for the pattern length,
per-match timeout and shared pattern-time allowance. An exhausted allowance refuses the write even if the data
would otherwise validate.

The template catalog caches each tenant's parsed templates by template id. A stored template never changes, so an entry
never goes stale; an unknown id is not cached, so a template uploaded later is found. An upload hands its parsed template
to the catalog.

### Application guardrails and template reupload

These settings are under `OpenEhr:Application`. Omit a setting to keep its default. Each subsection rejects unknown
keys and non-empty scalar values, and each setting must be a scalar with no child keys. Integer values must be positive
32-bit integers. `Reupload` accepts either policy name, case-insensitively.

| Setting | Default | Meaning |
| --- | --- | --- |
| `AqlGuardrails:DefaultFetch` | unset | Fetch to apply to an ad-hoc or stored query when the request has no `fetch` and the query has no `LIMIT`. |
| `AqlGuardrails:MaxFetch` | unset | Largest explicit `fetch` a query request may ask for. |
| `AqlGuardrails:MaxLimit` | unset | Largest `LIMIT` a query may specify. |
| `TemplateUpload:Reupload` | `Reject` | `Reject` answers 409 to any upload of an existing `template_id`, as the ITS-REST 1.1.0 ADL 1.4 template upload does. `ReplaceUnreferenced` opts in to a deviation from it: identical reuploads succeed without changes; different content can replace a template only if it is unreferenced, not needed by FHIR Connect bootstrap, and storage supports replacement. |
| `DirectoryGuardrails:MaxDepth` | 32 | Maximum DIRECTORY nesting depth; the root folder is depth 1. |
| `DirectoryGuardrails:MaxItemsPerFolder` | 1000 | Maximum item references in any one DIRECTORY folder. |
| `DirectoryGuardrails:MaxFolders` | 1000 | Maximum total folders in one DIRECTORY, including the root. |

When both `AqlGuardrails:DefaultFetch` and `AqlGuardrails:MaxFetch` are set, `DefaultFetch` must not exceed `MaxFetch`;
otherwise the host fails to start. An unset AQL guardrail imposes no application limit of its own.

### Simplified data formats

These settings are read at startup under `OpenEhr:Application:Sdt`. Restart the host to apply changes.

| Setting | Default | Meaning |
| --- | --- | --- |
| `MaxElapsedTime` | `00:00:30` | A `TimeSpan` in `[d.]hh:mm:ss[.fffffff]` form, greater than zero and less than `TimeSpan.MaxValue`. Invalid settings fail startup without echoing the configured value. |
| `TerminologyRows` | Empty | Operator-supplied code and display mappings, keyed by group and language. No terminology is bundled. Use these rows for text-only context terms, including participation mode. See the [Application reference](/ignixa-openehr/reference/application/) for row validation. |

The elapsed-time limit is checked cooperatively, not enforced by interrupting running work. A simplified write
attempt shares one window across Web Template generation, all payload decodes, and any FLAT or STRUCTURED response
rendering before commit. A retry starts a new attempt with a fresh window. A template example shares one window
across Web Template generation, example generation and any FLAT or STRUCTURED rendering. A Web Template read gets
its own generation window; a simplified composition read gives generation and rendering separate windows.
These are format-work limits, not a timeout on the HTTP request or on canonical serialization. See
[Simplified formats](/ignixa-openehr/server/rest-api/#simplified-formats) for the failure statuses.

## Api

| Setting | Default | Range | Meaning |
| --- | --- | --- | --- |
| `Api:MaxTemplateUploadBytes` | 16777216 (16 MiB) | 1 to 209,715,200 | Largest template upload; over it, 413. Keep it below `Kestrel:Limits:MaxRequestBodySize`, so the template-specific 413 applies. |
| `Api:MaxContributionVersions` | 500 | 1 to 10,000 | Most versions in one contribution; over it, 400. |
| `Api:MaxJsonBodyBytes` | 10485760 (10 MiB) | 1 to 104,857,600 | Caps canonical JSON request bodies (including AQL `POST`), canonical XML on supported RM routes, and `text/plain` stored-query definition `PUT` bodies. A lower server request-body limit takes precedence; over the effective limit, 413. |
| `Api:MaxFhirConnectBodyBytes` | 8388608 (8 MiB) | 1 to 104,857,600 | Largest FHIR Connect request body (`$toopenehr`, `$commit`, `$tofhir`), or the server's request body limit if that is lower; over it, 413. `$tofhir` is also bounded by `Api:MaxJsonBodyBytes`. The default is the engine's own bound, so raising it does not let the engine read more. |
| `Api:Aql:Enabled` | `false` | `true` or `false` | Maps both ad-hoc and stored query execution routes under `/query`. Stored query definition routes under `/definition/query` are unaffected. See [AQL queries](/ignixa-openehr/server/rest-api/#aql-queries). |
| `Api:Aql:MaxQueryLength`, `MaxQueryParameters`, `MaxQueryParameterValueLength` | 16384, 64, 4096 | | The AQL request bounds; see [AQL limits](/ignixa-openehr/server/rest-api/#aql-limits). |
| `Api:Compatibility:EmbedEhrStatusInEhr` | `false` | `true` or `false` | Interoperability testing only, not for production. When `true`, EHR answers carry the current EHR_STATUS as `ehr_status` instead of the OBJECT_REF; see [Deviations from the specification](/ignixa-openehr/server/rest-api/#deviations-from-the-specification). |

`OpenEhr:Api:Aql` is read key by key, like `Application` and `Storage`: an unknown key or a value on `Aql` itself fails
startup. `OpenEhr:Api:Compatibility` is read the same way: a bad value, an unknown key, child keys under the setting or a
non-empty value on `Compatibility` itself fails startup naming the key, never the value.

## FHIR integration

`OpenEhr:FhirIntegration` configures the built-in FHIR integration per tenant; see
[Operations](/ignixa-openehr/fhir-integration/operations/). The defaults serve no tenant. A value that breaks a rule fails
startup as `OpenEhr:FhirIntegration:Tenants[i].Field: <rule>`, never quoting the value, and so does a tenant the host
does not serve.

| Setting | Default | Meaning |
| --- | --- | --- |
| `BootstrapPath` | none | The folder the tenants' templates and mappings are bootstrapped from, `{BootstrapPath}/{tenantId}/templates` and `.../mappings`. Not blank when set. Operator-owned: writable only by the operator. |
| `Tenants:{i}:TenantId` | none | A tenant this host serves; positive, each at most once. |
| `Tenants:{i}:SourceBaseUrl` | none (required) | The tenant's FHIR source: an absolute `http` or `https` URL in its canonical form without a final slash, with no user information, query, fragment or percent-encoding, for example `https://fhir.example.org/r4`. It is the receipt endpoint and the EHR subject namespace, and relative Patient references resolve against it. |
| `Tenants:{i}:CarriedSecurityLabels:{k}` | none | The FHIR security labels the tenant's records carry, each `system\|code`, matched exactly. With none, a resource that has a security label is not converted. |
| `Tenants:{i}:ComposerName` | `Ignixa openEHR FHIR integration` | The composer of every composition the integration builds. Not blank. |
| `Tenants:{i}:Language` | `en` | The compositions' language: ISO 639-1, two lower-case letters; one the templates lack fails each conversion. |
| `Tenants:{i}:Territory` | `US` | The compositions' territory: ISO 3166-1 alpha-2, two upper-case letters. |
| `Tenants:{i}:Setting` | `238` (other care) | The openEHR `setting` code: `225` or `227` to `238`. |

The [Application reference](/ignixa-openehr/reference/application/#configuration-openehrfhirintegration) has the full
`SourceBaseUrl` rule.

## FHIR sync job

`OpenEhr:FhirSync:Tenants` configures the [sync job](/ignixa-openehr/fhir-integration/operations/#sync-job) per
tenant; without the section no tenant is synced. Each entry has `TenantId`, `Enabled`, `Interval`, `Overlap`, `Skew`,
`InitialStart`, `PageSize`, `MaxPagesPerRun`, `MaxResponseBytes`, `MaxWindowBytes`, `RequestTimeout`, `RunTimeout`,
`MaxAttempts`, `DeleteMode`, `TemplateId` and `Auth` (`Mode`, `BearerToken`, `TokenEndpoint`, `ClientId`,
`ClientSecret`, `Scope`). What matters most: `InitialStart` and `TemplateId` are required, `TenantId` must also be an
`OpenEhr:FhirIntegration` tenant, and with several instances `Enabled` is `true` on exactly one of them (see
[One runner per tenant](/ignixa-openehr/fhir-integration/operations/#one-runner-per-tenant)). A broken rule fails
startup naming the key, never the value. The
[Application reference](/ignixa-openehr/reference/application/#configuration-openehrfhirsync) has every default and
rule, and the [Api reference](/ignixa-openehr/reference/api/#configuration) the accepted forms.

## Tenancy and authentication

| Section | Settings | Page |
| --- | --- | --- |
| `OpenEhr:Tenancy` | `Mode`, `Tenants` | [Tenancy](/ignixa-openehr/server/tenancy/#configuration) |
| `OpenEhr:Authentication` | `Mode`, `Authority`, `Audience`, `RequireHttpsMetadata`, `TenantClaim`, `AdminRoleClaim`, `AdminRole` | [Authentication](/ignixa-openehr/server/authentication/#jwtbearer-configuration) |

## Host

| Setting | Meaning |
| --- | --- |
| `Kestrel:Limits:*` | Bound whole to Kestrel. `appsettings.json` sets `MaxRequestBodySize` to 30,000,000 bytes; other limits keep Kestrel's defaults. |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Enables the OTLP exporter for logs, metrics and traces. Unset, nothing is exported. |
| `OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION`, `OTEL_DOTNET_EXPERIMENTAL_HTTPCLIENT_DISABLE_URL_QUERY_REDACTION` | OpenTelemetry's settings to stop redacting query values in traces. The server refuses to start with one set to `true`. |
| `DOTNET_SYSTEM_NET_HTTP_DISABLEURIREDACTION` | No effect: the server keeps the redaction of .NET's HTTP client on. |
| `Logging:LogLevel:*` | Levels and providers only. No level brings redacted request data back; see [Logging and redaction](/ignixa-openehr/server/overview/#logging-and-redaction). |
