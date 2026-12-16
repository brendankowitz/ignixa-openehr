---
title: Configuration
description: Every setting of the Ignixa openEHR server, with defaults and ranges.
---

The server reads its settings from the `OpenEhr` section of the ASP.NET Core configuration (`appsettings.json`,
environment variables, the command line) and validates them at host start: an invalid value fails startup with an
`OptionsValidationException`. The `Storage`, `Application`, `Api:Aql`, `Api:Compatibility`, `FhirIntegration` and `FhirSync` sections are read key by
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
| `TemplateIdMaxUtf8Bytes` | 256 | The most UTF-8 bytes of a template id, on upload and on the get route alike. Lowering it makes stored templates with longer ids unreadable by id. |
| `TemplateCatalogMaxEntries` | 256 | The most parsed templates the template catalog keeps, across all tenants. The least recently used is evicted and parsed again when next needed. |
| `TemplateValidationMaxWorkUnitsPerComposition` | 100000 | Validator work for one COMPOSITION. A COMPOSITION that needs more fails with 422 (400 in a contribution). |
| `TemplateValidationMaxWorkUnitsPerCommand` | 1000000 | Validator work shared by every COMPOSITION of one request (a direct write or a contribution). |
| `TemplateValidationMaxFindingsPerCommand` | 1000 | Template findings one request reports. |
| `TemplateValidationMaxFindingCharactersPerCommand` | 262144 | Characters of template findings one request reports. |
| `TemplateValidationMaxTemplatesPerCommand` | 16 | Distinct template ids one request looks up. |

Reaching a per-request template limit ends the check: the request is 422 (400 for a contribution) and nothing is
committed.

The template catalog caches each tenant's parsed templates by template id. A stored template never changes, so an entry
never goes stale; an unknown id is not cached, so a template uploaded later is found. An upload hands its parsed template
to the catalog.

## Api

| Setting | Default | Range | Meaning |
| --- | --- | --- | --- |
| `Api:MaxTemplateUploadBytes` | 16777216 (16 MiB) | 1 to 209,715,200 | Largest template upload; over it, 413. Keep it below `Kestrel:Limits:MaxRequestBodySize`, so the template-specific 413 applies. |
| `Api:MaxContributionVersions` | 500 | 1 to 10,000 | Most versions in one contribution; over it, 400. |
| `Api:MaxJsonBodyBytes` | 10485760 (10 MiB) | 1 to 104,857,600 | Largest canonical JSON request body (EHR_STATUS, COMPOSITION, contribution, AQL `POST`), or the server's request body limit if that is lower; over it, 413. |
| `Api:MaxFhirConnectBodyBytes` | 8388608 (8 MiB) | 1 to 104,857,600 | Largest FHIR Connect request body (`$toopenehr`, `$commit`, `$tofhir`), or the server's request body limit if that is lower; over it, 413. `$tofhir` is also bounded by `Api:MaxJsonBodyBytes`. The default is the engine's own bound, so raising it does not let the engine read more. |
| `Api:Aql:Enabled` | `false` | `true` or `false` | Maps the `/query/aql` endpoints; see [AQL queries](/ignixa-openehr/server/rest-api/#aql-queries). |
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

`OpenEhr:FhirSync` configures the [sync job](/ignixa-openehr/fhir-integration/operations/#sync-job) per tenant. Without
the section no tenant is synced. Each entry's `TenantId` must be a tenant this host serves and a tenant of
`OpenEhr:FhirIntegration`, whose `SourceBaseUrl` must then use `https` unless its host is loopback. A disabled entry is
validated like any other. A value that breaks a rule fails startup as `OpenEhr:FhirSync:Tenants[i].Field: <rule>` (or
`Tenants[i].Auth.Field`), never quoting the value: the bearer token and the client secret are named by key only.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Tenants:{i}:TenantId` | none | The tenant to sync; positive, each at most once. |
| `Tenants:{i}:Enabled` | `true` | Whether this host runs the job for the tenant. With several instances, `true` on exactly one of them; see [One runner per tenant](/ignixa-openehr/fhir-integration/operations/#one-runner-per-tenant). |
| `Tenants:{i}:Interval` | `00:01:00` | The wait after a run ends before the next one starts. At least one second, at most 49 days. |
| `Tenants:{i}:Overlap` | `00:05:00` | 0 to 1 day: a window starts this long before the checkpoint. |
| `Tenants:{i}:Skew` | `00:00:30` | 0 to 1 day: a window ends this long before now. |
| `Tenants:{i}:InitialStart` | none (required) | Where the first window starts when the tenant has no checkpoint, so how much history the first run reads is the operator's decision. Ignored once a checkpoint exists. |
| `Tenants:{i}:PageSize` | 100 | 1 to 1000: the history page size (`_count`), and the most entries a page may hold. |
| `Tenants:{i}:MaxPagesPerRun` | 100 | Positive: the most pages one walk of a window reads. |
| `Tenants:{i}:MaxResponseBytes` | 8388608 (8 MiB) | Positive: the largest response body the job reads. |
| `Tenants:{i}:MaxWindowBytes` | 67108864 (64 MiB) | Positive: the most bytes of history pages one walk reads in all, which bounds a run's memory. |
| `Tenants:{i}:RequestTimeout` | `00:00:30` | Positive, at most 49 days. |
| `Tenants:{i}:RunTimeout` | `00:10:00` | Positive, at most 49 days, and at least `RequestTimeout`. |
| `Tenants:{i}:MaxAttempts` | 5 | Positive: the failed attempts after which a source version is failed for good. |
| `Tenants:{i}:DeleteMode` | `Ignore` | `Ignore` skips FHIR deletions; `Delete` gives the associated composition a deleted version. |
| `Tenants:{i}:TemplateId` | none (required) | The one template the tenant's FHIR sources convert to. Not blank; each run checks that the engine maps to it. |
| `Tenants:{i}:Auth:Mode` | `None` | `None`, `Bearer` or `ClientCredentials`; only the fields of the configured mode are checked. |
| `Tenants:{i}:Auth:BearerToken` | none | `Bearer`: the static token. A secret. |
| `Tenants:{i}:Auth:TokenEndpoint`, `ClientId`, `ClientSecret`, `Scope` | none | `ClientCredentials`: an absolute `https` token endpoint (`http` only for a loopback host), a client id and secret (not blank; the secret is a secret), and an optional scope. |

Values are read strictly: time spans as `[d.]hh:mm:ss[.fffffff]` (`00:01:00`, not `60` or `PT30S`), `InitialStart`
with a required offset (`2026-12-01T00:00:00Z`), `Enabled` as `true` or `false`, and `DeleteMode` and `Auth:Mode` as a
name in any case, never a number. The
[Application reference](/ignixa-openehr/reference/application/#configuration-openehrfhirsync) has every rule, and the
[Api reference](/ignixa-openehr/reference/api/#configuration) the accepted forms.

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
| `OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION` | Turns off the redaction of query values in traces. Do not set it. |
| `Logging:LogLevel:*` | Levels and providers only. No level brings redacted request data back; see [Logging and redaction](/ignixa-openehr/server/overview/#logging-and-redaction). |
