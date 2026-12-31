# Ignixa.OpenEhr.Api

The openEHR REST API host pieces: Minimal API routing, tenancy, authentication and authorization, error bodies and
content negotiation. `Ignixa.OpenEhr.Web` is the host that wires it (`AddOpenEhrApi`, `OpenEhrApiModule`,
`UseOpenEhrApi`, `MapOpenEhrApi`).

## Configuration

Everything is bound from the `OpenEhr` section and validated at host start; an invalid value fails startup.

```json
"OpenEhr": {
  "Storage": { "Provider": "InMemory" },
  "Application": {
    "DefaultSystemId": "ignixa-openehr",
    "TenantSystemIds": { "2": "tenant-two.example" },
    "DefaultCommitterName": "Ignixa openEHR",
    "TemplateValidationMaxWorkUnitsPerComposition": 100000,
    "TemplateCatalogMaxEntries": 256,
    "TemplateIdMaxUtf8Bytes": 256
  },
  "Api": {
    "MaxTemplateUploadBytes": 16777216, "MaxContributionVersions": 500, "MaxJsonBodyBytes": 10485760,
    "MaxFhirConnectBodyBytes": 8388608,
    "Aql": { "Enabled": false, "MaxQueryLength": 16384, "MaxQueryParameters": 64, "MaxQueryParameterValueLength": 4096 },
    "Compatibility": { "EmbedEhrStatusInEhr": false },
    "CanonicalXmlNamespace": "V2"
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
  "Authentication": {
    "Mode": "JwtBearer",
    "Authority": null,
    "Audience": null,
    "RequireHttpsMetadata": true,
    "TenantClaim": "tenant_id",
    "AdminRoleClaim": "roles",
    "AdminRole": "openehr.admin"
  }
}
```

| Setting | Meaning |
| --- | --- |
| `Storage:*` | `Provider` is `InMemory` (the default) or `SqlServer`, case-insensitive; see [Storage](#storage). |
| `Application:*` | `OpenEhrApplicationOptions`, bound setting by setting: the five `TemplateValidationMax*` limits, `TemplateCatalogMaxEntries` and `TemplateIdMaxUtf8Bytes` (positive integers), `DefaultSystemId` and `TenantSystemIds:{tenant}` (UIDs without `::`, at most 255 characters each; tenant keys are positive integers), `DefaultCommitterName` (not blank). A bad value or an unknown key fails startup with an `OptionsValidationException` naming the key, never the value; so does a setting of the wrong shape: a non-empty value on `Application` itself (e.g. `OpenEhr__Application=x`) or on `TenantSystemIds` itself (e.g. `OpenEhr__Application__TenantSystemIds=x`, which would otherwise leave every tenant on `DefaultSystemId`) or child keys under a single-valued setting. `TemplateCatalogMaxEntries` (default 256) bounds the parsed templates the catalog keeps across all tenants; the least recently used one is evicted and parsed again when next needed. `TemplateIdMaxUtf8Bytes` (default 256) is the most UTF-8 bytes of a template id, for upload and for the get route alike (see [Definition endpoints](#definition-endpoints)). |
| `FhirIntegration:*` | `FhirIntegrationOptions`, the built-in FHIR integration: `BootstrapPath` and `Tenants:{i}` with `TenantId`, `SourceBaseUrl`, `CarriedSecurityLabels:{k}`, `ComposerName`, `Language`, `Territory` and `Setting`. The rules on the values are the Application's ([Configuration](../Ignixa.OpenEhr.Application/README.md#configuration-openehrfhirintegration)); the defaults serve no tenant. Bound setting by setting like `Application:*`: an unknown key, a `TenantId` that is not an integer, a non-empty value on `FhirIntegration`, on a list or on a tenant entry, child keys under a single value, or list keys that are not the indices 0 to n-1 (so `Tenants[i]` in a failure is `Tenants:i` in the configuration) fail startup naming the key; a value that breaks an Application rule fails it as `OpenEhr:FhirIntegration:Tenants[i].Field: <rule>`. Each `TenantId` must also be a tenant this host serves (`Tenancy:*`; in `SingleTenant` mode its one tenant), or startup fails with `OpenEhr:FhirIntegration:Tenants[i].TenantId: the tenant is not served by this host.` before anything is bootstrapped (see the FHIR Connect bootstrap note under [Configuration](#configuration)). None of these failures ever quotes a value. |
| `FhirSync:*` | `FhirSyncOptions`, the FHIR sync job (see [FHIR sync job](#fhir-sync-job)): `Tenants:{i}` with `TenantId`, `Enabled`, `Interval`, `Overlap`, `Skew`, `InitialStart`, `PageSize`, `MaxPagesPerRun`, `MaxResponseBytes`, `MaxWindowBytes`, `RequestTimeout`, `RunTimeout`, `MaxAttempts`, `DeleteMode`, `TemplateId` and `Auth` (`Mode`, `BearerToken`, `TokenEndpoint`, `ClientId`, `ClientSecret`, `Scope`). The defaults, rules and the meaning of each field are the Application's ([Configuration](../Ignixa.OpenEhr.Application/README.md#configuration-openehrfhirsync)); without the section no tenant is synced and the host starts. Bound setting by setting like `FhirIntegration:*` (unknown keys, values on the section, a list, a tenant entry or `Auth`, child keys under a single value, list keys other than 0 to n-1 fail startup naming the key), and each value is read strictly: integers as an optional sign and ASCII digits (`MaxWindowBytes` within 64 bits, the others within 32); `Enabled` exactly `true` or `false` in any case; the time spans as `[d.]hh:mm:ss[.fffffff]` (`00:01:00`, `1.00:00:00`; not `60`, `0:05` or `PT30S`, and never negative); `InitialStart` as `yyyy-MM-ddTHH:mm:ss[.fffffff]` with a required offset, `Z` or `+hh:mm`/`-hh:mm` (`2026-12-01T00:00:00Z`; a value without an offset, a date alone or `+0000` is refused, so the instant never depends on the host's time zone); `DeleteMode` (`Ignore`, `Delete`) and `Auth:Mode` (`None`, `Bearer`, `ClientCredentials`) as a name in any case, never a number. A value that breaks an Application rule fails as `OpenEhr:FhirSync:Tenants[i].Field: <rule>` (or `Tenants[i].Auth.Field`). A `TenantId` this host does not serve fails with `OpenEhr:FhirSync:Tenants[i].TenantId: the tenant is not served by this host.` alone (it is never a FHIR integration tenant either, whose rule is then not repeated); one the host serves but the FHIR integration does not fails with the Application's rule. The host also requires `Interval` to be at least one second (`OpenEhr:FhirSync:Tenants[i].Interval: the interval must be at least 00:00:01.`; an interval that is not positive gets the Application's rule instead): a shorter delay can complete at once, and a run skipped at once (the EventSource guard) would spin the tenant's loop. No failure quotes a value: the bearer token and the client secret are credentials, and are named by key only even when malformed. |
| `Api:MaxTemplateUploadBytes` | Largest template upload, 1 to 209,715,200 bytes (the template parser's 50 Mi characters at four bytes each). Default 16 MiB: real OPTs are far smaller, an upload is held several times over while it is decoded and parsed, and it stays below the 30,000,000-byte Kestrel body limit so oversized templates get the template-specific 413. Raise `Kestrel:Limits:MaxRequestBodySize` too when raising it above that; doing so does not raise `Api:MaxJsonBodyBytes`. |
| `Api:MaxContributionVersions` | Most versions in one contribution, 1 to 10,000. Default 500: a contribution groups the versions of one clinical event or migration step, and each version is read, validated and committed in one transaction. The body is first buffered within `Api:MaxJsonBodyBytes`, then the `versions` array is counted over the buffered body before the envelope is parsed; a longer one is 400 `versions has more than N items.` (N this setting) and nothing reaches the Application. |
| `Api:MaxJsonBodyBytes` | Largest RM request body, canonical JSON or canonical XML (EHR_STATUS, COMPOSITION, FOLDER, contribution), 1 to 104,857,600 bytes (100 MiB). Default 10 MiB: a COMPOSITION is typically tens of KB, so a contribution of hundreds still fits, while a body is buffered whole and then held as an RM object graph several times its size (an XML body is also bounded by its own length as the document budget of `OpenEhrXml`). The effective limit is the lower of this and the server's request body limit when the server reports one (none, or a limit that is off, leaves this one), so raising the Kestrel limit for template uploads does not raise it. It is applied before anything is buffered: a declared `Content-Length` over it is refused unread, otherwise at most the limit plus one byte is read. Over it: 413 `Payload Too Large` (the server's own fixed answer), before the contribution versions count and before anything reaches the Application. Independent of `Api:MaxTemplateUploadBytes`. |
| `Api:MaxFhirConnectBodyBytes` | Largest FHIR Connect request body (`$toopenehr`, `$commit`, `$tofhir`; see [FHIR Connect](#fhir-connect)), 1 to 104,857,600 bytes (100 MiB). Default 8 MiB (8,388,608), the FHIR Connect engine's own raw bound on a source (8 MiB including formatting, 4 MiB written compactly), so a body the engine could read is never refused by the transport. Enforced at the transport, before anything is buffered: when the server lets it be changed, the server's request body limit for the request is lowered to it (Kestrel then stops a longer chunked body itself), a declared `Content-Length` over it is refused unread, and at most the limit plus one byte is read otherwise. The effective limit is the lower of this and the server's own; `$tofhir` is also bounded by `Api:MaxJsonBodyBytes`, since its `Parameters` body is JSON the Api parses. Over it: 413 `Payload Too Large`, before anything reaches the Application. Raising it above 8 MiB does not let the engine read more: `$toopenehr` then answers 200 with a `limit` issue in its `outcome`, and `$commit` answers 422 (`The FHIR source was not admitted.`). |
| `Api:Aql:*` | The AQL endpoints: `Enabled` (default `false`) and their request bounds; see [AQL](#aql). |
| `Api:Compatibility:EmbedEhrStatusInEhr` | Default `false`; **interoperability testing only, not for production**. When `true`, every EHR resource answer (`POST /ehr` and `PUT /ehr/{ehr_id}` with `return=representation`, `GET /ehr/{ehr_id}`, `GET /ehr?subject_id=&subject_namespace=`) has the current EHR_STATUS itself as `ehr_status` (`_type` `EHR_STATUS`, `uid` its latest version uid, written exactly as `GET .../ehr_status` writes it) instead of the spec's OBJECT_REF; every other property keeps its value and place. This departs from ITS-REST 1.1 (see [Deviations](#deviations-from-the-specification)). `false` leaves the answer byte for byte as without the setting. `OpenEhr:Api:Compatibility` is read setting by setting like `Api:Aql`: the value must be exactly `true` or `false` (any case; no surrounding whitespace or NULs), and a bad value, an unknown key under `Compatibility`, child keys under the setting or a non-empty value on `Compatibility` itself fails startup naming the key, never the value. With canonical XML the embedded status is the `ehr_status` element with `xsi:type="EHR_STATUS"`, the same XML attributes and children as the root of `GET .../ehr_status` in XML, in the reference's place. |
| `Api:CanonicalXmlNamespace` | The namespace of every canonical XML answer (see [Representations](#representations)): `V2` (the default), `http://schemas.openehr.org/v2`, the ITS-XML Release-2.0.0 namespace, or `V1`, `http://schemas.openehr.org/v1`, the namespace EHRbase, Archie and the openEHR conformance fixtures use. A deployment setting for clients that require v1; it does not affect input, which is read in either namespace. Read strictly at startup: exactly `V1` or `V2` in any case; anything else (a number, whitespace, another name) or child keys under the setting fails startup with an `OptionsValidationException` naming `OpenEhr:Api:CanonicalXmlNamespace`, never the value. |
| `Tenancy:Mode` | `SingleTenant` (exactly one tenant) or `MultiTenant`. |
| `Tenancy:Tenants` | Served tenant ids. At least one, all greater than 0, no duplicates. Tenant 0 is reserved. A non-empty value on `Tenants` itself (e.g. `OpenEhr__Tenancy__Tenants=2`, which the binder would otherwise ignore) fails startup with `OpenEhr:Tenancy:Tenants must be a list of tenants.`; an empty one is no list and is ignored. |
| `Authentication:Mode` | `JwtBearer` (production) or `LocalDemo`. |
| `Authentication:Authority` | OIDC authority (issuer). While it is empty every bearer token is rejected. |
| `Authentication:Audience` | Expected audience. Required when an Authority is set. |
| `Authentication:RequireHttpsMetadata` | Must be `true` outside Development. |
| `Authentication:TenantClaim` | Token claim type that lists the caller's tenants (default `tenant_id`). Required in `JwtBearer` mode. |
| `Authentication:AdminRoleClaim` | Token claim type that lists the caller's roles (default `roles`), read for the admin endpoints (`OpenEhrAdmin`, see [Authentication](#authentication-and-tenant-authorization)). The claim may repeat and each value may hold a space-separated list. Must not be blank in `JwtBearer` mode. |
| `Authentication:AdminRole` | The role a caller needs for the admin endpoints (default `openehr.admin`), compared as an exact string with each listed role. One value without white space in `JwtBearer` mode (a role holding a space could never be listed); the failure never quotes it. |

- The whole `Kestrel:Limits` section is bound to Kestrel (body size, header sizes, HTTP/2 limits, ...).
- Logging request URIs: query strings carry patient and query data. `GET /ehr?subject_id=&subject_namespace=` puts a
  patient identifier there, `GET /query/aql` the AQL query text and parameter values, and both `/query/aql` endpoints
  accept `ehr_id` there; the RESULT_SET's `_href` repeats the query string. The Web host redacts them in code: its
  `ILoggerFactory` (`Ignixa.OpenEhr.Web.Logging`) wraps the loggers of the framework categories that log them, so an
  event is redacted before any level filter or provider (console, OpenTelemetry, any other) sees it. Configuration
  chooses levels and providers, not the factory, so no setting (`Logging:LogLevel:*` at `Trace` included) brings the
  query string back:
  - `Microsoft.AspNetCore.Hosting.Diagnostics`, Request starting (event 1) and Request finished (event 2): the events
    keep their level, event id, `{OriginalFormat}` and other properties; a non-empty `QueryString` becomes
    `?[redacted]`, in the structured property and in the message. The message is then rendered from the template and
    the redacted properties (a null value reads `(null)`, where the framework writes `-`). A request without a query
    string is logged unchanged. The request scope (`RequestPath`, `RequestId`) carries no query string.
  - `Microsoft.AspNetCore.Server.Kestrel.BadRequests`, `.Http2` and `.Http3`: when `Microsoft.AspNetCore.Server.Kestrel`
    is enabled at `Information`, Kestrel's parser quotes the rejected request line, target or header, or HTTP/2 and
    HTTP/3 `:path` (up to 128 bytes, query included), in the exception it logs, and the bad-request event (BadRequests
    event 17) repeats that message as a property. Every string property is cut at its first single quote
    (`Invalid request line: '[redacted]'`) and an exception whose text contains one is not logged with the event.
  - With every category at `Trace`, the Web tests send these requests (and a request line Kestrel rejects) and check
    every message, exception text, structured value and scope; no other category logs the query string. Paths are not
    redacted: route values such as `/ehr/{ehr_id}` stay in request logs. Minimal API parameter binding logs a value it
    cannot bind (`Microsoft.AspNetCore.Http.RequestDelegateFactory`, event 3, `Debug`), and no redaction covers it: the
    endpoints read query parameters from `Request.Query` and bind none, and a new endpoint must keep it that way.
  - `appsettings.json` keeps `Microsoft.AspNetCore` and `Microsoft.AspNetCore.Hosting.Diagnostics` at `Warning` as
    defense in depth.
- OpenTelemetry (F110): the host exports nothing unless `OTEL_EXPORTER_OTLP_ENDPOINT` is configured; then `UseOtlpExporter`
  exports logs, metrics and traces over OTLP, and nothing else. Exported logs go through the redacting factory above.
  On traces, ASP.NET Core instrumentation (OpenTelemetry.Instrumentation.AspNetCore 1.21.0) records `url.path` and
  `url.query` with every query value replaced by `Redacted` (`?subject_id=Redacted&subject_namespace=Redacted`);
  parameter names are kept, including AQL parameter names, which the client chooses. No
  setting turns that off, nor the same redaction on requests it sends: the host overrides
  `OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION` and
  `OTEL_DOTNET_EXPERIMENTAL_HTTPCLIENT_DISABLE_URL_QUERY_REDACTION` with `false` (`Program.cs`), and its
  `runtimeconfig.json` overrides `DOTNET_SYSTEM_NET_HTTP_DISABLEURIREDACTION`, which .NET's HTTP client reads.
- Logging a database failure: SqlClient's messages can name the server, the database and the login (`Login failed for
  user '...'`), and an exception wrapping one often repeats its message. A request whose failure has a `DbException`
  anywhere in its chain (inner and aggregated exceptions included) is answered with the generic 500 and logged at Error
  as one fixed line, `A database operation failed; trace id <id>. Exception types: <every type in the chain, outermost
  first>. Database error numbers: <numbers>.`, without its message, the exception object, its inner exceptions or its
  stack. The numbers are each `SqlException`'s SQL Server error numbers (the Web host registers a SqlClient
  `IDatabaseErrorDescriber`; without one the Api logs `DbException.ErrorCode`). Once the response has started, the
  same line says `after the response started` and the request is aborted; after a client abort the request is aborted
  as for any failure then (see below). The schema deployment logs its failures with the same description (`ExceptionDescription`).
- Logging an AQL query stopped at the store's time limit (`CommandTimeout`): it is answered 408, not as a failure, so the
  query endpoints log it themselves, once per query, at Warning (category `Ignixa.OpenEhr.Api.Endpoints.QueryEndpoints`):
  `The store stopped an AQL query at its time limit; trace id <id>.` The line never holds the
  query, its name, its parameters, the EHR id or SQL text.
- Logging any other unexpected exception: its message and its inner exceptions' messages can carry file-system paths
  and request data, and a provider given the exception renders them all, with source file names when symbols are
  deployed. It is answered with its fixed 500 and logged at Error as `Unhandled exception; trace id <id>. Exception
  types: <every type in the chain, outermost first>. Stack frames:` followed, for each exception in the chain, by its
  type and its frames as method signatures (`   at Type.Method(ParameterType name)`, no file names or line numbers);
  a stored template that no longer reads is logged the same way, starting `A stored template could not be read`
  (for `StoredTemplateUnparseableException`, also `Tenant id: <tenant>. Template id: <template_id>.`: a template id is
  unique only within its tenant, and the tenant is the one the request resolved to, or `unresolved` when it resolved
  none. The id is client-supplied text, so it is logged bounded and escaped: at most its first 128 characters (never
  half a surrogate pair), then `...[truncated, N characters, sha256 H]` when it was longer (a store can hold ids from
  before the length limit), `H` being the first 16 hex digits of the SHA-256 of the whole id's UTF-16 code units, so
  two long ids with the same start and length log apart; read as Unicode scalars, every backslash, control, format
  (also outside the Basic Multilingual Plane, such as a language tag), line-separator and paragraph-separator scalar,
  and every unpaired surrogate, is written as `\uXXXX` per code unit, so no line break can split or forge a log line
  and nothing invisible hides in it). No
  message, exception object or inner exception is logged. Once the response has started, the line starts `Unhandled
  exception after the response started` and the request is aborted.
- A failure that no error body can answer: no exception leaves the middleware, not even a fresh one of fixed text.
  Kestrel (event 13), the developer exception page in Development (which logs before it checks whether the response
  has started) and the host's `Microsoft.AspNetCore` diagnostic listener (`Microsoft.AspNetCore.Hosting.UnhandledException`,
  which telemetry SDKs can record with its stack) would each record it with its stack, whose frames name source files
  (the symbols are embedded). The middleware calls `HttpContext.Abort()` instead: Kestrel resets an HTTP/1.1
  connection (an RST before the response ends) and an HTTP/2 stream (`RST_STREAM` with `INTERNAL_ERROR`), so a client
  never takes a truncated response for a complete one. Once the response has started, it does so after the Error line
  above. When writing the error body itself fails (the response body stream fails, the connection drops mid-write), it
  logs, after the failure's own line, `Writing the error response failed; trace id <id>. Exception types: <every type
  in the write failure's chain>. Stack frames:` with the write failure's frames as above, at Error and without the
  exception, and aborts; only the write is guarded, and a client abort during it is handled as below. After a client
  abort, whatever the failure (database, cancellation or other), it writes no body, sets the
  status to 499 if nothing was sent, logs at Debug only `The request was aborted during a failure; trace id <id>.
  Exception types: <every type in the chain>.` and aborts. The host then sees an aborted request without an exception:
  its request log records the status the response had (`200` once a 200 has started, `499` after a client abort before
  anything was sent); the middleware's line, with the trace id, is the record of the failure.
- Metrics and traces of a handled failure: since no exception reaches the host, the middleware itself tags the request
  with the failure's type, the full type name only (never a message), as `error.type`: on hosting's request metrics
  (`http.server.request.duration`, through `IHttpMetricsTagsFeature`) and on the current activity, whose status it sets
  to Error without a description. It does so for every failure that ends the request in a 500 or an abort: the
  generic or stored-template 500, a database failure, a failure after the response started, a client abort and a
  failure writing the error body. The first failure handled names the request (a 500 whose body then fails to write
  keeps the original type; a 4xx whose body fails to write gets the write failure's). A malformed request answered with
  its 4xx is not tagged. Where a missing `error.type` would otherwise come from: for a 5xx, hosting (from .NET 11) and the
  OpenTelemetry ASP.NET Core instrumentation the Web host registers (`AddAspNetCoreInstrumentation`, 1.21) tag the
  metric with the status (`500`), and the instrumentation's trace listener tags the activity with it; all only when no
  `error.type` is there yet, so the middleware's type wins. On the activity, hosting's own .NET 11 tags would replace the
  type with the status, so the Web host turns them off (the `AppContext` switch
  `Microsoft.AspNetCore.Hosting.SuppressActivityOpenTelemetryData`) and the instrumentation stays the only writer of the
  HTTP tags, `url.query` redaction included. An abort
  answered `200` or `499` would carry no `error.type` at all.
- What the middleware does not cover: it keeps exception messages, inner exceptions and file-aware stacks out of the
  logs and the responses for the failures it handles, those thrown by the Api pipeline inside it. It does not sanitize
  request data. The host's request logs are redacted only as described above (query strings, by the Web host's logger
  factory), and the diagnostic listener's events still hand the `HttpContext`, path and query included, to any
  subscriber.
- The Web host registers the Application layer and the data layer in one place (`OpenEhrServerModule`); the bound
  `OpenEhrApplicationOptions` instance is the one the Application layer uses.
- FHIR Connect bootstrap: before the host serves requests (a lifecycle service's `StartingAsync`, after the SQL Server
  schema deployment when that is on), it sends `BootstrapFhirConnectCommand` for every tenant of
  `OpenEhr:FhirIntegration:Tenants`, in tenant order, and logs each result's counts at Information. Every one of those
  tenants must be served by this host (`OpenEhr:Tenancy`, as the tenant registry reports it; in `SingleTenant` mode only
  its one tenant): one that is not fails startup, when the options are first read and before anything is sent or
  provisioned, with `OpenEhr:FhirIntegration:Tenants[i].TenantId: the tenant is not served by this host.` (its routes
  would never resolve). The host starts its
  services one after another in registration order: the Web host forces `HostOptions.ServicesStartConcurrently` to
  `false` whatever the configuration says (`servicesStartConcurrently` is ignored), because the bootstrap provisions
  templates and must not overlap the schema deployment. Any problem fails
  startup with `FHIR Connect bootstrap of tenant <id> failed; the host will not start.` followed by the problem's fixed
  sentences (files named relative to the tenant's folder, never the bootstrap path). An exception from the bootstrap
  (the store, the file system) fails startup too, with `FHIR Connect bootstrap of tenant <id> failed; the host will not
  start.` and no inner exception, and is logged at Error as that line followed by `Exception types: <every type in the
  chain>.` and either `Stack frames:` (method signatures) or, for a database failure, `Database error numbers: <numbers>.`
  (as the schema deployment and the exception middleware describe a failure): its messages, which can carry operational
  paths, reach no log. Like the schema deployment's, the failure's exception is never thrown in this repository's code,
  so the host's `Hosting failed to start` entry carries no source file, build path or line of ours (see
  [Startup failures](#startup-failures)). Without a `BootstrapPath`, or
  without a tenant's folder, the tenant has no engine and its FHIR Connect routes answer 501. No tenants: nothing is
  sent. A later change of the folder is applied per tenant with the admin reload (see [FHIR Connect](#fhir-connect)).

- `OpenEhr:Authentication` is the only source of JwtBearer settings. The framework's `Authentication:Schemes:Bearer`
  section is ignored (its keys, issuers and audiences cannot widen trust). Claim types are the raw JWT names
  (`MapInboundClaims` is off).
- `LocalDemo` authenticates every request as a fixed `local-demo` principal and is allowed **only in the Development
  environment**; any other environment fails startup. Never put it in an appsettings file; use the `LocalDemo` launch profile.

### Startup failures

A failing lifecycle service (the schema deployment, the FHIR Connect bootstrap) hands the host a task faulted with an
`InvalidOperationException` of fixed text and no inner exception that no code of this repository throws. The host logs
it at Error (`Microsoft.Extensions.Hosting.Internal.Host`, event 11, `Hosting failed to start`) with a stack that holds
only the host's own frame (`Host.ForeachService`), so no log entry names a source file, build path or line of ours.
Stopping the host while one runs (Ctrl+C, SIGTERM) cancels the start token: the service then hands the host a fresh
cancellation of that token, never the one thrown in its own code, and the host logs it under the same event with a
stack of its own frames only. A fault of the service's own error handling (a log provider that throws, say) fails
startup with a fixed text, its message unlogged: the schema deployment's usual failure text, or for the bootstrap
`FHIR Connect bootstrap failed; the host will not start.`, which names no tenant. The fault is logged at Error by the
service's category (event 4) as `Starting faulted unexpectedly; the host will not start. Exception types: <every type
in it>.`; if logging that fails too, the second failure is dropped and startup still fails with the fixed text. A start
that ends canceled although the host did not ask it to stop (a cancellation of some other token escaping it) is such a
fault too: it fails startup with the same fixed text and is logged as event 5, `Starting was canceled although the host
did not ask it to stop; the host will not start. Exception types: <every type in it>.`

Residual: run as a process (`dotnet Ignixa.OpenEhr.Web.dll`), the host's exception then leaves the entry point, and the
runtime writes it to stderr as an unhandled exception (exit code `0xE0434352` on Windows, `134` on Linux), whose stack
ends with the entry point's frames: the top-level statements' `Program.<Main>$(String[] args) in <build
path>/Program.cs:line <n>`, then, because they are asynchronous, the synthesized `Program.<Main>(String[] args)`, which
has no file. A bootstrap failure, for example, prints (the build path shortened here):

```text
Unhandled exception. System.InvalidOperationException: FHIR Connect bootstrap of tenant 1 failed; the host will not start. The FHIR integration bootstrap path does not exist.
   at Microsoft.Extensions.Hosting.Internal.Host.ForeachService[T](IEnumerable`1 services, CancellationToken token, Boolean concurrent, Boolean abortOnFirstException, List`1 exceptions, Func`3 operation)
   at Microsoft.Extensions.Hosting.Internal.Host.StartAsync(CancellationToken cancellationToken)
   at Microsoft.Extensions.Hosting.HostingAbstractionsHostExtensions.RunAsync(IHost host, CancellationToken token)
   at Microsoft.Extensions.Hosting.HostingAbstractionsHostExtensions.RunAsync(IHost host, CancellationToken token)
   at Program.<Main>$(String[] args) in <build path>\src\Application\Ignixa.OpenEhr.Web\Program.cs:line <n>
   at Program.<Main>(String[] args)
```

Every startup
failure that leaves the entry point does so, an `OptionsValidationException` from the options validation `Program.cs`
runs included; its message carries no configured value (for a lifecycle service, it is the fixed text the host
logged). It is not caught: an in-process host such as
`WebApplicationFactory` (`DeferredHostBuilder`) takes a normal return from the entry point for a successful start, so
catching it and returning an exit code would hide the failure from it. A build that maps source paths (`PathMap`)
shows the mapped path instead.

## Storage

The Web host selects the data layer from `OpenEhr:Storage:Provider` in one place (`OpenEhrServerModule`):

| Provider | Store | AQL |
| --- | --- | --- |
| `InMemory` (default) | `InMemoryOpenEhrStore`: not durable, for development and tests. The host logs a Warning at startup. | Every query is answered `NotSupported`. |
| `SqlServer` | `SqlServerOpenEhrStore`, one instance registered as every Domain storage port. | `SqlServerAqlExecutor`. |

`OpenEhr:Storage` is bound setting by setting: an unknown key, a provider other than the two above (compared
case-insensitively), or a setting of the wrong shape fails startup with an `OptionsValidationException` that names the
key, never the value. The `SqlServer` section is read only when the provider is `SqlServer`; with `InMemory` it is
ignored, even when invalid.

```json
"Storage": {
  "Provider": "SqlServer",
  "SqlServer": {
    "ConnectionString": "<from a secret store, never a committed file>",
    "ApplySchemaOnStartup": false,
    "Aql": { "MaxRows": 1000, "CommandTimeout": "00:00:30" }
  }
}
```

| Setting | Meaning |
| --- | --- |
| `Storage:SqlServer:ConnectionString` | Required for `SqlServer` (missing or blank fails startup). It is parsed at startup (`SqlConnectionStringBuilder`, then the keyword cross-checks a `SqlConnection` makes, without opening it); a malformed one fails startup with the fixed `OpenEhr:Storage:SqlServer:ConnectionString is not a well-formed SQL Server connection string.`, because SqlClient's own messages quote parts of the string. |
| `Storage:SqlServer:ApplySchemaOnStartup` | `true` or `false` (default), in any case and nothing else: no surrounding whitespace, NUL or other form (`1`, `yes`), which fail startup naming the key. See [Schema deployment](#schema-deployment). |
| `Storage:SqlServer:Aql:*` | The AQL executor's limits; see [AQL limits](#aql-limits). |

- The connection string is a secret. It is never logged or echoed; supply it from a secret store or an environment
  variable (`OpenEhr__Storage__SqlServer__ConnectionString`), not from a committed appsettings file. Prefer Managed
  Identity (`Authentication=Active Directory Managed Identity`) over a password.
- Keep the connection encrypted: `Encrypt=True` (the default) or `Encrypt=Strict`, never `Encrypt=False`. Patient data
  crosses it.
- Every tenant uses the one configured database; the store binds the tenant into every statement, so tenants share it
  safely. Per-tenant connection strings (the store and executor already resolve one per tenant) are future work.

### Schema deployment

The database must be provisioned (and at compatibility level 130 or higher); the server never creates one. Its schema
is the embedded, ordered migrations of `Ignixa.OpenEhr.DataLayer.SqlServer` (`SchemaDeployer`), applied in one
transaction under a database-wide lock, so concurrent deployers run one after another.

- `ApplySchemaOnStartup: true` applies the pending migrations once while the host starts, before the web server starts
  (it runs in `IHostedLifecycleService.StartingAsync`), so no request is served against an old schema. Stopping the
  host while it starts cancels the deployment. A failure is logged at Error as a fixed message with the type of every
  exception in its chain and the error numbers of any database exception in it, as the request path logs a database
  failure (`... failed with Microsoft.Data.SqlClient.SqlException (SQL Server
  error numbers: 53); ...`), never its message or stack (SqlClient's messages can name the server, database or user),
  and the host fails to start with an `InvalidOperationException` of fixed text and no inner exception, since the host
  logs whatever a starting service fails with. A database at a newer schema version than this build fails startup the
  same way. That exception is never thrown in this repository's code (the service hands the host a task already faulted
  with it), so the stack the host logs with it (`Hosting failed to start`) holds only the host's own frames, never a
  source file, build path or line of ours; see [Startup failures](#startup-failures) for what the process itself prints.
- With `false` (the default) the server never changes the schema: deploy it out of band, for example from a release
  step that calls `SchemaDeployer.DeployAsync`, with a principal allowed DDL that the server itself need not have.

### AQL limits

`OpenEhr:Storage:SqlServer:Aql` sets `SqlServerAqlOptions` setting by setting for the server instance's
`SqlServerAqlExecutor`. Each server instance enforces these caps independently; they are not cluster-wide. An absent
setting keeps its default; a bad value or an unknown key fails startup naming the key. Integers are invariant-culture
digits; time spans are `[d.]hh:mm:ss[.fffffff]`. A result that would exceed a result limit is refused with 400
(`The result of the AQL query is above this server's row or size limit; select fewer or smaller values, or page with a
smaller LIMIT or fetch.`), never truncated.

| Setting | Default | Meaning |
| --- | --- | --- |
| `MaxConcurrentQueries` | 16 | Concurrent AQL calls across all tenants on this server instance (positive). |
| `MaxConcurrentQueriesPerTenant` | 4 | Concurrent AQL calls of one tenant on this server instance (positive). |
| `AdmissionWaitTimeout` | `00:00:00.250` | How long a call waits for admission before it is answered busy (positive). |
| `MaxContainmentNodes` | 48 | FROM nodes, Boolean groups included (positive). |
| `MaxJoinUnits` | 128 | Estimated containment and path joins (positive). |
| `MaxProjectedPaths` | 32 | SELECT columns plus ORDER BY paths (positive). |
| `MaxPredicateTerms` | 64 | Predicate terms, Boolean nodes and MATCHES values included (positive). |
| `MaxRows` | 1000 | Rows one execution returns; a larger fetch, or a larger result without one, is not supported (positive, below 2147483647). |
| `MaxResultBytes` | 8388608 | Bytes of returned values one execution reads (positive). A whole object, such as `SELECT c`, counts as its UTF-8 text plus 64 bytes. |
| `CommandTimeout` | `00:00:30` | SQL command timeout, rounded up to whole seconds (positive, at most 2147483647 seconds). |

## Routes and tenants

- `/tenant/{tenantId}/openehr/v1` is always mapped. `/openehr/v1` is mapped only in `SingleTenant` mode and addresses the
  single tenant.
- The FHIR Connect operations (`/tenant/{tenantId}/fhir-connect/...`), their admin operation
  (`/tenant/{tenantId}/admin/fhir-connect/...`) and the FHIR sync admin operation (`/tenant/{tenantId}/admin/fhir-sync/...`)
  are mapped tenant-qualified only, in every mode: the FHIR integration is
  configured per tenant, and these routes are not part of the openEHR REST API that `/openehr/v1` stands in for. They use
  the same tenant scope (see [FHIR Connect](#fhir-connect) and [FHIR sync job](#fhir-sync-job)).
- The [template admin extension](#template-admin-extension) and [physical delete admin routes](#physical-delete)
  also use that tenant scope and have no unqualified alias, even in `SingleTenant` mode.
- `tenantId` must be a canonical positive integer (ASCII digits, no leading zero, at least 1). `/tenant/0/...`,
  `/tenant/00/...`, `/tenant/-1/...` and `/tenant/abc/...` match no route (404 for an authenticated caller; 401 without a
  token, as for any unmatched route); tenant 0 is never addressable.
- Tenant-scoped groups are built with `WithOpenEhrTenantScope(routeQualified)`, which applies the tenant policy, tenant
  resolution and content negotiation; endpoints added to a group inherit all three. Content negotiation answers a request
  body of a type the endpoint does not consume 415 `The request content type is not supported; this resource consumes
  <types>.`, and any request body sent to an endpoint that declares no request content type (the reads, `DELETE`
  composition, the FHIR Connect reload) 415 `This resource accepts no request body.`
- `OPTIONS /` (the system information document) is anonymous (`security: []` in the spec) and tenant-agnostic: it is
  served without a token and returns the same document for every route-valid tenant id, whether or not the tenant exists.
  It is answered through Medino (`GetSystemInfoQuery`, an Api query) and lists only the mapped groups
  (`OpenEhrSystemInfo`): `/definition`, `/ehr` and `/admin` plus selected mapped template, DIRECTORY, item tag and
  tenant-qualified admin route templates, including FHIR Connect reload and FHIR sync failed receipts.
  Stored query definition routes are always listed; `/query` and its execution
  routes are listed only when `OpenEhr:Api:Aql:Enabled` is `true` (see [AQL](#aql)). These entries do not imply tenant authorization
  or backend capability.
  The additive `media_types` property is an Ignixa extension to ITS-REST 1.1.0, listing canonical JSON and XML,
  Web Template, FLAT and STRUCTURED for applicable resources; the OPTIONS response itself remains JSON only.
- Every endpoint calls Medino requests only, with the request's `CancellationToken`, and passes the resolved
  `TenantContext.TenantId` (the Domain `TenantId`) on every request.
- **Patient data is never cached.** Every answer of the EHR, EHR status, composition, directory, contribution, item tag
  and query execution routes, the FHIR Connect operations and physical delete, successful or not, carries exactly one
  `Cache-Control: no-store`; `ETag` and `Last-Modified` are unchanged. `MapOpenEhrApi` maps them on groups carrying
  `OpenEhrNoStoreMetadata`, so a route added there inherits it. A step right after routing sets the header when the
  response starts, so it covers the refusals of authorization and content negotiation and survives the exception
  middleware clearing a failed response's headers. Template and stored query definitions are not patient data and are
  not marked (the template example route, and the FHIR Connect and FHIR sync admin operations, ask for `no-store`
  themselves); an unmatched request is not marked either.

## Definition endpoints

| Endpoint | Answer |
| --- | --- |
| `POST /definition/template/adl1.4` (`application/xml`) | 201, `Location` to the template, body per `Prefer`: none (`return=minimal`, default), `{"template_id": "..."}` (`return=identifier`, JSON) or the OPT (`return=representation`, XML). No `ETag`. 400 not a valid OPT or undecodable, or a template id over `Application:TemplateIdMaxUtf8Bytes` UTF-8 bytes or not usable as one path segment (see below), 406 when `Accept` refuses the preferred body (checked before anything is stored), 409 template id taken, 413 over `MaxTemplateUploadBytes`, 415 another content type. |
| `GET /definition/template/adl1.4` | 200, JSON array of `{template_id, concept, archetype_id, created_timestamp}` in template id order (`created_timestamp` UTC with milliseconds; a value the store did not record is omitted). |
| `GET /definition/template/adl1.4/{template_id}` | 200, the OPT as `application/xml` by default (see the encoding rules), or Web Template as `application/openehr.wt+json`. 400 a `template_id` over `Application:TemplateIdMaxUtf8Bytes` UTF-8 bytes (default 256; `template_id exceeds N UTF-8 bytes.` with N the setting, checked before Medino, counted in bytes, not characters), 404 unknown id, 406 when neither media type is acceptable, 422 when the template cannot be expressed as a Web Template. |
| `GET /definition/template/adl1.4/{template_id}/example` | Generates an input example without storing it. `type=input` and `detail_level=required` are the defaults and the only supported values. Returns 200 with canonical JSON by default; negotiate XML, FLAT or STRUCTURED with `Accept`. Repeated or unsupported selectors, or an example that cannot be constructed or validated, return 400 (including when a required term has no display in the template or configured terminology). Unknown template returns 404; an unsupported representation returns 406. Responses from the route carry `Cache-Control: no-store`. Successful responses can include `OpenEhr-Sdt-Warnings`. |

Upload and read share one template id bound (F84), `Application:TemplateIdMaxUtf8Bytes`: upload refuses a longer id
(400, `The template id is longer than the server accepts.`) before anything is stored, and the get route reads the same
registered `OpenEhrApplicationOptions` instance, so upload and read agree for the current configuration. Lowering the
setting after templates were stored makes the stored templates whose ids are now too long unreadable by id (400) until
it is raised again. Upload also refuses (400, `The template id cannot be used as a single URL path segment.`) an id the
get route could not address reliably: one containing `/` (ASP.NET Core keeps `%2F` encoded in route values), `\` or a
control character, or one that is `.` or `..`.

Template upload is authenticated and tenant-authorized like every tenant route; it is never anonymous.

The list ignores the spec's optional filter and paging query parameters (`template_id`, `concept`,
`version`, `offset`, `fetch` in the pinned OpenAPI): they are not supported yet, and the full list of the
tenant's templates is returned whatever they say. Supporting them is a tracked follow-up.

### Template encoding

- **Upload.** The body is read as bytes, at most `MaxTemplateUploadBytes` + 1 (a larger body is 413 and is never
  buffered whole), then decoded strictly: a byte order mark first (UTF-8, UTF-16, UTF-32; not kept in the text), else the
  `charset` of `Content-Type`, else the encoding the XML declaration names (read as ASCII; an encoding that could not
  have written that declaration is refused), else UTF-8. Invalid bytes, or an unknown or unsupported encoding (only
  .NET's built-in UTF-8/16/32, US-ASCII and ISO-8859-1 are supported), are 400 with a fixed message. Only then is the
  text handed to `UploadTemplateCommand`, which stores it exactly. The declaration is looked for only at the start of
  the body and only within its first 1,024 bytes (a real one is a few dozen); one whose encoding name ends later, after
  that much whitespace, is not seen, so the body is read as UTF-8 and bytes that are not UTF-8 are 400.
- **Read** (and `return=representation`). The stored text is served in the encoding its XML declaration names, with the
  encoding's standard name in the declaration and as the `charset` (an alias such as `latin1` or `ucs-2` is rewritten to
  `iso-8859-1` or `utf-16`; a standard name keeps its spelling). UTF-16 and UTF-32 in either byte order (`UTF-16BE`,
  `unicode`, ...) are named `utf-16` or `utf-32` and are the only ones served with a byte order mark, which states the
  byte order; a stored leading U+FEFF is never emitted otherwise. No declaration, or none naming an encoding, is UTF-8.
  An encoding .NET does not support, or one that cannot encode the text (a character ISO-8859-1 lacks), has its
  declaration rewritten to `encoding="UTF-8"` and is served as UTF-8. So the declaration, the `charset` and the bytes
  always agree.

### Template admin extension

These are Ignixa extensions, not openEHR ITS-REST template lifecycle routes. [ADR 2613](../../../docs/adr/adr-2613-competitive-cdr-fhir-bridge.md)
limits replacement and deletion to unreferenced templates; [EHRbase Admin REST](https://docs.ehrbase.org/docs/EHRbase/Explore/Admin-REST)
is precedent for exposing template management as an admin operation, not a compatibility guarantee.
Both methods require tenant access and the `OpenEhrAdmin` policy.
Under the opt-in `ReplaceUnreferenced` policy, ordinary POST re-upload is intentionally not admin-gated, as described in
ADR 2613. The policy deviates from ITS-REST 1.1.0, whose ADL 1.4 template upload answers 409 when a template with the
same `template_id` already exists; the default, `Reject`, does that.

| Endpoint | Answer |
| --- | --- |
| `PUT /tenant/{tenantId}/admin/definition/template/adl1.4/{template_id}` | Replaces an existing OPT. The `application/xml` body uses the same byte limit and strict decoding as POST; the OPT must be valid and name the same id as the route. Returns 200 with the current `TemplateMetadata`. Identical decoded XML is a no-op, even for an in-use template, and keeps its timestamp. |
| `DELETE /tenant/{tenantId}/admin/definition/template/adl1.4/{template_id}` | Takes no body. Returns 200 with the deleted template's `TemplateMetadata`. It does not delete EHRs, compositions, or their histories. |

Both return one `application/json` object using the Definition list projection (`template_id`, `concept`, `archetype_id`,
`created_timestamp`). JSON must be acceptable before dispatch (406 otherwise); `Prefer` does not change the response.
An actual change to a template referenced by a stored composition or protected by FHIR Connect bootstrap returns 409.
An unknown template returns 404; storage without safe template lifecycle support returns 501. Invalid PUT input
returns 400, an oversized OPT returns 413, and an unsupported request media type or a DELETE body returns 415.

## Physical delete

These routes are tenant-qualified only and are separate from logical deletion, which records a new deleted version.

| Route | Behavior |
| --- | --- |
| `DELETE /tenant/{tenantId}/admin/ehr/{ehr_id}` | Physically deletes the EHR and its associated data and version history. |
| `DELETE /tenant/{tenantId}/admin/ehr/{ehr_id}/composition/{uid}` | Extension: physically deletes one composition and its history. `uid` is the versioned-object UUID, not a version UID. |
| `DELETE /tenant/{tenantId}/admin/ehr/all` | Bulk delete is not supported. An authorized, attributable admin gets 405, even with an `ehr_id` query. |

Both deletion routes accept one optional `reason` query value: exactly `GdprErasure` (the default when omitted) or
`AdministrativeCorrection`. Empty, repeated and unknown values return 400. The request body is ignored and `Accept`
does not affect the response. A completed purge and a repeat both return 204 with no body. An unknown target returns
404; a pending ingestion receipt or a purge over the synchronous limit returns 409 without deleting anything.

The routes require tenant access, `OpenEhrAdmin`, and an authenticated identity with a nonblank `oid` or, failing that,
`sub`. A caller admitted by policy without such an identity gets 403, including the name-only `LocalDemo` identity. A purge leaves
an audit tombstone but exposes neither it nor its counts in the response; there is no tombstone endpoint.

The host must supply a tenant purge key, and the store must support physical delete; otherwise the operation returns
501. The API does not generate keys. A key error returned as `NotSupported` by the purge handler also returns 501;
a key exception that escapes application handling returns a sanitized 500.

## EHR endpoints

Canonical JSON (`application/json`, the default) and canonical XML (`application/xml`) in and out; see
[Representations](#representations). `DELETE` composition does not check `Accept`: its 204 has no body and the spec
gives it no `Accept` parameter (its errors are JSON, as every error is). Every endpoint below is under both tenant bases with the tenant policy, and
every write but a contribution takes the `openehr-version` and `openehr-audit-details` headers as its audit (see
[Headers](#headers)); a contribution's audits are in its body and those headers are ignored there. Problems follow the
table on `OpenEhrProblem` through `OpenEhrProblemResults`, except that a content error (`Unprocessable`: the EHR_STATUS
breaks an RM rule or has an incomplete subject `external_ref`, or a contribution version's content breaks an RM rule or
its template) is 400, not 422, on the four endpoints whose response set lists no 422: `POST /ehr` and
`PUT /ehr/{ehr_id}` (`ehr_create`, `ehr_create_with_id`: 201, 400, 409), `PUT /ehr/{ehr_id}/ehr_status`
(`ehr_status_update`: 200, 204, 400, 404, 412) and `POST /ehr/{ehr_id}/contribution` (`contribution_create`: 201, 400,
404, 409), per `ehr-validation.openapi.yaml` at
specifications-ITS-REST commit `9d25ea783f790512e05f908ef743626b4f7e8d2c`. The composition create and update list 422
and keep it. A supplied EHR_STATUS without a `subject` is a request error, 400, on every EHR_STATUS write path:
`POST /ehr`, `PUT /ehr/{ehr_id}`, `PUT /ehr/{ehr_id}/ehr_status` and an EHR_STATUS version in a contribution (no
EHR_STATUS body on an EHR create still gets the default status). See [Problem mapping](#problem-mapping).

| Endpoint | Answer |
| --- | --- |
| `POST /ehr`, `PUT /ehr/{ehr_id}` | Optional EHR_STATUS body (none: the default status). 201, `Location` `ehr/{ehr_id}`, `ETag` the EHR id, `Last-Modified` its creation; body per `Prefer`: none, `{"uid": ehr_id}` or the EHR resource. An EHR_STATUS that is not acceptable content is 400 (not 422) with the content message and its `errors[]`. |
| `GET /ehr/{ehr_id}`, `GET /ehr?subject_id=&subject_namespace=` | 200, the EHR resource. Both subject parameters are required, once each and not empty (else 400). |
| `GET /ehr/{ehr_id}/ehr_status[?version_at_time=]`, `.../ehr_status/{version_uid}` | 200, the EHR_STATUS; `ETag` its version uid, `Last-Modified` its commit time. |
| `PUT /ehr/{ehr_id}/ehr_status` | `If-Match` required. 204 (`return=minimal`, the default) or 200 with `{"uid": version uid}` or the committed EHR_STATUS; `ETag`, `Location` (`ehr/{ehr_id}/ehr_status/{version_uid}`) and `Last-Modified` of the new version. Stale `If-Match`: 412 with the latest version as `ETag`. A subject that another EHR already has: 409 without `ETag` (see [Deviations](#deviations-from-the-specification)). An EHR_STATUS that is not acceptable content is 400 (not 422) with the content message and its `errors[]`. |
| `GET /ehr/{ehr_id}/versioned_ehr_status`, `.../revision_history` | 200, the VERSIONED_EHR_STATUS (`uid`, `owner_id`, `time_created`) or the REVISION_HISTORY (`items[]`, each with its commit audit). |
| `GET /ehr/{ehr_id}/versioned_ehr_status/version[?version_at_time=]`, `.../version/{version_uid}` | 200, the ORIGINAL_VERSION, with `ETag` and `Last-Modified`. |
| `POST /ehr/{ehr_id}/composition` | 201, `Location` `ehr/{ehr_id}/composition/{version_uid}`, `ETag` the version uid, `Last-Modified`; body per `Prefer`: none, `{"uid": version uid}` or the committed COMPOSITION. |
| `GET /ehr/{ehr_id}/composition/{uid_based_id}[?version_at_time=]` | A version uid reads that version; a versioned object uid the latest or the one at the time. 200 with `ETag` and `Last-Modified`; a deleted version is 204 with no body and no headers. |
| `PUT /ehr/{ehr_id}/composition/{versioned_object_uid}` | `If-Match` required; as the EHR_STATUS update (204 or 200, 412 when stale), `Location` `ehr/{ehr_id}/composition/{version_uid}`. Updating a deleted composition restores it. |
| `DELETE /ehr/{ehr_id}/composition/{preceding_version_uid}` | 204 with the deletion's version uid as `ETag`, no `Location`. Not the latest version: 409 with the latest as `ETag`; already deleted: 400. |
| `GET /ehr/{ehr_id}/versioned_composition/{versioned_object_uid}`, `.../revision_history`, `.../version[?version_at_time=]`, `.../version/{version_uid}` | 200, as for the EHR_STATUS; a deleted version is 200 here (lifecycle state `523`, no `data`). |
| `POST /ehr/{ehr_id}/contribution` | A CONTRIBUTION body (see [Contributions](#contributions)), committed all or nothing. 201, `Location` `ehr/{ehr_id}/contribution/{uid}`, `ETag` the contribution uid, no `Last-Modified`; body per `Prefer`: none, `{"uid": contribution uid}` or the CONTRIBUTION. Errors are as [Commit errors](#commit-errors) states: a request error is 400 with the request message (including an EHR_STATUS version without a `subject`), and a content error (a version's content breaks an RM rule or its template) 400 too (not 422: `contribution_create` lists none) with the content message; a uid already used in the tenant, a stale `preceding_version_uid` (update or delete), an EHR that is not modifiable and a FOLDER create in an EHR that already has a directory are 409 without `ETag`; a FOLDER version on storage without directory support is 501 `This server's storage does not support the EHR directory.`. |
| `GET /ehr/{ehr_id}/contribution/{contribution_uid}` | 200, the CONTRIBUTION, without `ETag` or `Last-Modified` (the spec defines none). 404 when the EHR, or a contribution of that EHR with the uid, does not exist. |

- **Resources.** Answers are generated RM objects written by `OpenEhrJson` (`OpenEhrRmResources`): `EHR`,
  `ORIGINAL_VERSION` (its `contribution` an OBJECT_REF to the CONTRIBUTION, `lifecycle_state` coded in the openEHR
  terminology), `VERSIONED_COMPOSITION`, `VERSIONED_EHR_STATUS`, `REVISION_HISTORY` and `CONTRIBUTION` (`uid`,
  `versions` as OBJECT_REFs whose `id` is the version's OBJECT_VERSION_ID and whose `type` is `COMPOSITION`,
  `EHR_STATUS` or `FOLDER`, and the committed `audit`). Every OBJECT_REF is in the
  `local` namespace. The EHR resource has `system_id`, `ehr_id`, `ehr_status` (an OBJECT_REF whose id is the latest
  EHR_STATUS version uid, as the spec's 1.1 schema has it) and `time_created`; `Api:Compatibility:EmbedEhrStatusInEhr`
  embeds the current EHR_STATUS there instead (see [Configuration](#configuration)). Only the `return=identifier` body
  (`ResourceIdentifier`, the spec's `Identifier` schema) is not an RM type.
- **Route identifiers.** `ehr_id`, a versioned object uid (`PUT` composition, `versioned_composition`) and a
  `contribution_uid` must be a UUID in its canonical hyphenated form with nothing around it: 8-4-4-4-12 ASCII
  hexadecimal digits (either case) and nothing else, so no braces, no `0x` prefix or sign within a group, and no
  surrounding whitespace (`%20` before or after it is refused too); else 400, naming the parameter. On the
  `versioned_ehr_status` and `versioned_composition` GETs, a malformed `ehr_id` instead returns 404, and on the
  `versioned_composition` GETs so does a malformed `versioned_object_uid` (see
  [Deviations](#deviations-from-the-specification)).
  A version uid
  (`ehr_status/{version_uid}`, `version/{version_uid}`, `DELETE`) must be an OBJECT_VERSION_ID (else 400).
  `uid_based_id` on the composition read is passed on as text for the Application to read as either form, but first
  the same strict rule applies: no surrounding whitespace, and a value without `::` (a versioned object uid) must be a
  UUID in its canonical hyphenated form, so braces, parentheses and the undelimited 32-digit form are refused (400,
  before anything reaches Medino). A version uid (`uuid::system_id::version`) is read as before.
- **Order of checks.** The content negotiation filter runs before the endpoint: an `Accept` that allows no
  representation the route produces (406) and a request body of a content type the route does not consume (415) are
  answered first. For COMPOSITION POST and PUT, the filter negotiates `Accept` only with `return=representation`.
  A 415 is given before the `return=identifier` 406 below, whatever `Prefer` and `Accept` say. Then
  for RM writes, a `return=identifier` that `Accept` refuses (406), then for a CONTRIBUTION a `return=representation`
  whose `Accept` leaves no representation (see [Simplified formats](#simplified-formats); 406), then route identifiers,
  then
  `If-Match`, then the audit headers, then the body
  (over `Api:MaxJsonBodyBytes`: 413); the first that fails is the answer (400 otherwise), before
  anything reaches Medino. On versioned COMPOSITION GETs, a malformed `versioned_object_uid` is handled before the
  version selector. If `ehr_id` is well formed, the endpoint checks whether the caller can see that EHR before choosing
  the fixed EHR or COMPOSITION 404. `version_at_time` is read only where the spec declares it: on
  `/ehr_status/{version_uid}` a version uid given with it is 400 (the Application's answer);
  `/version/{version_uid}` declares none, so there the uid alone selects and `version_at_time` is ignored.
- **Times.** `Last-Modified` is the version's commit time (the EHR's creation for an EHR create); `time_created` and
  `time_committed` are written to the millisecond with their offset. A composition's first commit is always strictly
  after its EHR's creation, so the two never share an instant.

### EHR directory

These routes are available under the same authenticated tenant bases as the other EHR routes. Each EHR can have only
one versioned directory. The request and response representation is canonical FOLDER, JSON or XML (`folder` in either
openEHR namespace on input, and `Api:CanonicalXmlNamespace` on output). Negotiation uses `Vary: Accept`; unsupported
media returns 406 (`Accept`) or 415 (`Content-Type`). Write representations are negotiated before committing. `DELETE`
accepts no body and does not check `Accept`.

| Route | Success |
| --- | --- |
| `POST /ehr/{ehr_id}/directory` | 201. Default or `return=minimal`: no body. `return=representation`: committed FOLDER. `return=identifier`: JSON `{"uid":"…"}`. |
| `PUT /ehr/{ehr_id}/directory` | 204 for default or `return=minimal`; 200 for `return=representation` or `return=identifier` with the same body rules as POST. |
| `DELETE /ehr/{ehr_id}/directory` | 204 with the deletion version's weak `ETag` and no `Location`. |
| `GET /ehr/{ehr_id}/directory[?version_at_time=…&path=…]` | 200 for the latest version or the one at the given time. If that version is a deletion, 204 even when `path` is supplied. |
| `GET /ehr/{ehr_id}/directory/{version_uid}[?path=…]` | 200 for the exact version. A deletion or a version outside this EHR's directory is 404. |

POST and PUT return the committed version's weak `ETag`, `Last-Modified`, and a `Location` under the requested base
pointing to the exact version. A 200 GET uses the selected directory version's `ETag` and `Last-Modified`, even for a
subfolder, and has no `Location`. An absent, empty or `/` path selects the root; otherwise use slash-separated folder
names matched case-sensitively. The decoded `path` is limited to 1024 UTF-8 bytes and
`OpenEhr:Application:DirectoryGuardrails:MaxDepth` segments (excluding one optional slash at each end).
A repeated or over-limit `path` is 400; a missing EHR, directory, version or path is 404.

PUT and DELETE require a single version UID in `If-Match` (400 if missing or malformed). A stale or wrong-object value
returns 412 with the latest weak `ETag` and no `Location`. DELETE of an already deleted directory is 400; PUT with the
deletion version's `ETag` restores the same directory. POST returns 409 `The EHR already has a directory.` even after
deletion. A non-modifiable EHR returns 409 `The EHR is not modifiable, so its directory cannot be changed.`

The transport byte limit (`Api:MaxJsonBodyBytes` or the server's lower limit) applies before parsing JSON or XML, including
streamed bodies (413). Separately, Application enforces `OpenEhr:Application:DirectoryGuardrails` (default `MaxDepth=32`,
`MaxItemsPerFolder=1000`, `MaxFolders=1000`) and the FOLDER rules (400). A storage provider without the required
directory capability returns 501 `This server's storage does not support the EHR directory.` The in-memory and
SQL Server providers support DIRECTORY (SQL Server from schema migration `0007`).
A CONTRIBUTION can also create, update or delete the directory (a `VERSION<FOLDER>`, at most one per contribution)
with the same rules, guardrails and texts as the directory routes, and CONTRIBUTION reads render its FOLDER versions,
deletions included.

### Item tags

The experimental ITS-REST 1.1.0 ITEM_TAG routes (`ehr-validation.openapi.yaml`, specifications-ITS-REST
`9d25ea783f790512e05f908ef743626b4f7e8d2c`) are available under the same authenticated tenant bases as the other EHR
routes. They use JSON only and require a store that implements item tags (otherwise 501).

| Endpoint | Answer |
| --- | --- |
| `GET /ehr/{ehr_id}/tags` | 200 with the EHR's tags across targets, or `[]`. The optional filters `tag_key`, `tag_value`, and `tag_target_path` can be combined; each may appear at most once (400 otherwise). |
| `GET /ehr/{ehr_id}/{composition\|ehr_status}/{uid_based_id}/tags` | 200 with the target's tags, or `[]` for an existing target with none. A container UUID and a version UID address separate tag lists. |
| `PUT /ehr/{ehr_id}/{composition\|ehr_status}/{uid_based_id}/tags` | Replaces the target's whole list; `[]` clears it. Default or `return=minimal`: bodyless 204. `return=representation`: 200 with the stored `ITEM_TAG[]`, and `Accept` is checked before any write. `return=identifier` falls back to 204 without `Preference-Applied`; explicit supported return preferences are acknowledged. |
| `DELETE /ehr/{ehr_id}/{composition\|ehr_status}/{uid_based_id}/tags/{key}` | Removes every tag with that exact key on the target, regardless of `target_path`, and returns bodyless 204. A missing key returns 404. |

PUT accepts an array of up to 100 `UPDATE_ITEM_TAG` objects, each with a string `key` and optional strings `value` and
`target_path`. The JSON byte limit (`Api:MaxJsonBodyBytes` or the server's lower limit) applies. Unknown or repeated
properties, nulls and wrong JSON types return 400; the server supplies `target` and `owner_id` in responses. Both are
references in the `local` namespace. The target id identifies the container (`HIER_OBJECT_ID`) or version
(`OBJECT_VERSION_ID`); the owner id is the EHR's `HIER_OBJECT_ID`. Absent `value` and `target_path` are omitted.
Tag keys are case-sensitive. DELETE returns 400 if the bound key contains literal `%2F` (either case): routing
preserves encoded slashes, so the key is ambiguous and is not decoded again. These tags can still be stored, replaced,
or removed using whole-list PUT. RM read/write tag headers are not part of this feature.

### Representations

The EHR API's RM resources are served as canonical JSON or canonical XML (ITS-REST 1.1.0 Overview, "Data
representation"; the EHR, EHR_STATUS, COMPOSITION and CONTRIBUTION pages at specifications-ITS-REST commit
`9d25ea783f790512e05f908ef743626b4f7e8d2c`), chosen by headers only (there is no `format` query parameter), through
`OpenEhrRmContent`:

- **Answers.** Every RM answer above: the EHR (by id, by subject, and a create's `return=representation`), the
  EHR_STATUS (latest, at a time, by version, and an update's representation), the COMPOSITION (read, and a create's or
  update's representation), FOLDER (directory reads and write representations), VERSIONED_EHR_STATUS,
  VERSIONED_COMPOSITION, REVISION_HISTORY, the ORIGINAL_VERSIONs, and the
  CONTRIBUTION (read, and a commit's representation). `Accept` selects the representation: when absent or empty, JSON;
  otherwise the media type with the highest `q`, then the one a more specific range matched (so `application/xml, */*`
  is XML, while `application/xml;q=0.5, */*` is JSON), then JSON. A malformed comma-separated member is ignored whole;
  other members still apply. A weight uses `q=` with no spaces or tabs around `=`, followed by an unquoted RFC 9110
  qvalue between 0 and 1 with at most three fractional digits. A repeated weight invalidates the member. A valid
  specific `q=0` still excludes its media type even if a wildcard allows it.
  An `Accept` with no valid range allowing either type (`text/xml`, `application/*;q=0`, or just malformed weights)
  is 406 `The requested media type is not supported; this resource
  produces application/json, application/xml.` JSON is `application/json; charset=utf-8` from `OpenEhrJson`; XML is
  `application/xml; charset=utf-8` from `OpenEhrXml` (UTF-8 with a declaration, no indentation, in the namespace
  `Api:CanonicalXmlNamespace` names; `V2` by default). `ETag`, `Last-Modified`, `Location` and `Preference-Applied` are
  the same in either representation.
- **Request bodies.** The optional EHR_STATUS of `POST /ehr` and `PUT /ehr/{ehr_id}`, the EHR_STATUS of
  `PUT .../ehr_status`, the COMPOSITION of a composition create or update, the FOLDER of a directory create or update,
  and the `NewContribution` of
  `POST /ehr/{ehr_id}/contribution` (see [Contributions](#contributions)) are read as their `Content-Type`
  says: `application/xml` (any case, parameters ignored) as canonical XML in either namespace (`v1` or `v2`),
  anything the route also consumes (`application/json`) as canonical JSON; any other content type is 415. The
  request and the answer are negotiated independently: an XML body may ask for a JSON answer and the reverse. An XML
  body is read within `Api:MaxJsonBodyBytes` (413 over it, which keeps the `Vary: Accept` of the negotiated route and no
  other header the handler had set) and then parsed by `OpenEhrXml` with that body's length as
  its document budget (DTDs refused, nothing resolved, the element, attribute and text budgets of
  `OpenEhrXmlReaderOptions`). Before that, the root element must be the RM type's canonical one (`ehr_status`,
  `composition` or `folder`) in one of the two openEHR namespaces; the rest of the document is not read for it. A body that is not
  canonical XML for the RM type (malformed, a DTD, another root, a foreign namespace, no namespace, blank) is 400 with
  the fixed item `The request body is not canonical XML for a <RM type>.`; it
  neither quotes nor locates the input. An empty body on an EHR create is no body, in XML too.
- **`return=identifier`.** The `{"uid": "..."}` body is JSON in either case, since it is not an RM type. A write with
  that preference whose `Accept` does not allow `application/json` is 406 `The requested media type is not supported;
  with this Prefer, this resource produces application/json.`, checked first, before any identifier, header or body is
  read and before anything is sent to the Application. `return=minimal` has no body and is unaffected.
- **Content XML cannot carry.** Canonical JSON admits strings XML 1.0 has no characters for (U+0000 and the other C0
  controls but tab, line feed and carriage return; U+FFFE and U+FFFF), so stored content can have a JSON form but no
  XML one. Every answer, the embedded EHR_STATUS of `EmbedEhrStatusInEhr` included, is written in full before the
  response starts, and `OpenEhrXml` reports content it cannot write as `OpenEhrXmlException`, the only exception this
  handles. Then:
  when the request also accepts `application/json` (`application/xml, application/json;q=0.5`, `application/xml, */*`),
  the answer is JSON with the same status and headers; otherwise a read is 406 `The requested media type is not
  supported; this resource has content canonical XML cannot carry, so it is produced as application/json only.`, without
  `ETag` or `Last-Modified`, and a write's `return=representation`, already committed, is answered minimal (201 for a
  create, 204 for an update) with its `ETag`, `Last-Modified` and `Location` but no `Preference-Applied`. Neither
  quotes the content. A lone surrogate has no XML form either, but canonical JSON refuses it both as input and as
  output, so it can reach an answer only from content stored some other way, and then only an XML-only `Accept` is
  answered as above; with JSON acceptable the JSON writer's own failure is unchanged.
- **Errors** are the JSON error body whatever `Accept` says.
- **Not XML.** The definition, query, system and FHIR Connect routes keep their own representations.
### Simplified formats

- **Web Template.** `GET /definition/template/adl1.4/{template_id}` returns the OPT as XML by default or
  `application/openehr.wt+json` by `Accept`.
- **COMPOSITION.** GET accepts `application/openehr.wt.flat+json` (FLAT) and
  `application/openehr.wt.structured+json` (STRUCTURED), in addition to canonical JSON/XML. POST and PUT accept both
  simplified input media types. With simplified input and `return=representation`, `Accept` can select any of the four
  formats. With canonical input, writes can return only canonical JSON or XML; a simplified-only `Accept` with
  `return=representation` is 406 before dispatch. To get simplified output after a canonical write, read the
  composition with GET and the desired `Accept`. `return=minimal` does not negotiate a body, and `return=identifier`
  remains JSON.
- **CONTRIBUTION.** With simplified input, the JSON envelope is unchanged and each `versions[i].data` is a simplified
  COMPOSITION in the indicated format; deletions omit `data`. POST representations and GET return only version
  references, which have no simplified form. A simplified `Accept` selects canonical JSON for those responses unless it
  rules JSON out (the most specific range matching `application/json` has `q=0`). Then the answer is canonical XML if
  `Accept` allows it, and otherwise 406 `The requested media type is not supported; this resource produces
  application/json, application/xml.`, which a POST with `return=representation` gets before anything is committed.
- **406 on writes.** A 406 from COMPOSITION create or update or CONTRIBUTION commit means nothing was committed.
  Representation negotiation and any required simplified rendering happen before commit.
- **Example negotiation.** The example route negotiates `Accept` before validating `type` and `detail_level`: if both
  the media type and a selector would be refused, the response is 406 rather than 400.
- **Template selection.** Simplified COMPOSITION and CONTRIBUTION writes require exactly one nonblank
  `openehr-template-id` value (or the deprecated `openEHR-TEMPLATE_ID` alias). Repeated values, both names, or a
  comma in either value return the same 400. HTTP intermediaries can coalesce repeated values with commas, so a
  stored template id containing a comma cannot be selected for FLAT or STRUCTURED writes; use canonical JSON or XML.
  Send non-ASCII header values as UTF-8. The shipped Kestrel host rejects invalid UTF-8 with 400 before the API runs.
  Some HTTP clients, including .NET's `HttpClient` by default, refuse to send non-ASCII header values, and intermediaries
  may alter them. HTTP also strips leading and trailing spaces from header values. Use canonical JSON or XML if the
  client cannot send the id intact or the stored id starts or ends with a space.
  The server uses the exact id subject to the configured UTF-8 length and template-id path rules. Neither `format`
  nor `templateId` query parameters select an input or output.
- **Warnings and terminology.** The non-standard `OpenEhr-Sdt-Warnings` response header can appear on successful
  simplified writes, FLAT or STRUCTURED composition GET 200 responses, Web Template reads, and template examples.
  It carries at most 14 `code=count` pairs, with unrecognized codes counted as `other`, and is omitted when there are
  no warnings. Canonical composition reads and deleted composition 204 reads omit it. No warning text or input is
  echoed. For interoperability with text-only context terms (including EHRbase participation mode),
  configure operator-owned `OpenEhr:Application:Sdt:TerminologyRows`; no terminology is bundled.

### Contributions

Except for the simplified input described above, the body is the spec's `NewContribution`, in canonical JSON or
canonical XML by its `Content-Type`, read as strictly as
`OpenEhrJson` and `OpenEhrXml` read RM objects (`ContributionRequest`). In JSON it is
a JSON object with only the spec's attributes, each at most once (`null` is absent), every RM value in it read by
`OpenEhrJson` at its static type; XML is described [below](#a-newcontribution-in-xml).

- `uid` (optional): a HIER_OBJECT_ID whose value is a bare UUID in the canonical form route identifiers take (else 400,
  `uid is not a contribution uid ...`, without the value); none, and the server mints one. `versions` and `audit` are
  required (400 when absent).
- **Versions bound.** More than `Api:MaxContributionVersions` versions is 400 `versions has more than N items.`, checked
  first once the body is read within `Api:MaxJsonBodyBytes` (an over-limit body is 413 and never counted): a single
  reader pass counts every root `versions` array (escaped or repeated names included) and stops at the
  first item past the bound, so neither the rest of the body nor any version is read.
- Each of `versions[]` (UPDATE_VERSION): `preceding_version_uid` (OBJECT_VERSION_ID), `lifecycle_state`
  (DV_CODED_TEXT), `data` (COMPOSITION, EHR_STATUS or FOLDER with its `_type`; none for a delete (a FOLDER there marks
  a delete of the directory; without data, the preceding version's stored kind decides)) and `commit_audit`. The
  `commit_audit.change_type` decides the operation (249 create, 250/251/252 update, 523 delete; the Application's
  rules). A `signature` or non-empty `attestations` is 400 (`versions[i].signature is not supported.`): the server does
  not keep them and will not drop them silently. Only on a version whose `_type` is `ORIGINAL_VERSION` (wherever the
  `_type` stands; under `UPDATE_VERSION` or with no `_type` they are 400, unknown attributes, even `null`), the
  ORIGINAL_VERSION `uid` and `contribution` are accepted; they must be a well-formed
  OBJECT_VERSION_ID and OBJECT_REF (canonical JSON, else 400 at their path; with every mandatory attribute and id in
  its BASE lexical form, else 400 `versions[i].uid is not a well-formed OBJECT_VERSION_ID.` or
  `versions[i].contribution is not a well-formed OBJECT_REF.`, without the value) and are then ignored: the server
  assigns both, and the stored version, the response (every `Prefer` form) and `Location` carry the server's values,
  never the client's. `other_input_version_uids` is 400 (unknown attribute).
- `audit` and each `commit_audit` (UPDATE_AUDIT): `change_type`, `description`, `committer`, and optionally
  `system_id` and `time_committed`.
- `_type` is optional; when given it must be `CONTRIBUTION`, `UPDATE_VERSION` or `ORIGINAL_VERSION`, and `UPDATE_AUDIT` or
  `AUDIT_DETAILS` for the audits (the spec asks servers to accept both).
- Anything else (malformed JSON, another JSON kind, an unknown or repeated attribute, a name or string that is not
  valid UTF-8 or escapes a lone surrogate, an RM value that is not canonical JSON) is 400
  `The request body is not canonical JSON for a CONTRIBUTION (at <path>).`, the path naming the attribute
  as `OpenEhrJsonContent` does (names and indices, never a value; for a name that does not decode, its object). The
  first problem found, after the versions bound, is the answer.
- **System ids (F44).** The server stamps the tenant's system id and the commit time on every audit. A client
  `system_id` (`audit.system_id`, `versions[i].commit_audit.system_id`) is checked at the boundary by the rule
  configured system ids follow (`ConfiguredSystemIdProvider`: a `HierObjectId` that parses, with no `::` extension, so
  a UUID, ISO OID or INTERNET_ID), through the same public Rm check. A malformed one is 400 naming the field
  (`audit.system_id is not a system id (a UID with no '::' extension).`), never the value; a well-formed id of another
  system is accepted and replaced by the tenant's. A client `time_committed` must be a canonical DV_DATE_TIME whose
  value is an openEHR ISO 8601 date-time (a possibly partial date, or a full date with `T` and a time; the Rm's
  `Iso8601DateTime`), else 400 naming the field (`audit.time_committed is not an ISO 8601 date-time.`,
  `versions[i].commit_audit.time_committed ...`), never the value; a valid one is replaced too.

#### A NewContribution in XML

The REST envelope is not an RM CONTRIBUTION and has no XSD, so the Api reads it as canonical XML writes the JSON form's
object tree (`ContributionRequest.ParseXml`): a root element `contribution` in either openEHR namespace (`v1` or `v2`),
every element in that namespace, each attribute an element of its name, one `versions` element per version, and a
`_type` an `xsi:type` (unprefixed, or with a prefix bound to that namespace, wherever it is declared). For example:

```xml
<contribution xmlns="http://schemas.openehr.org/v2" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
  <versions xsi:type="UPDATE_VERSION">
    <lifecycle_state><value>complete</value><defining_code>...</defining_code></lifecycle_state>
    <data xsi:type="COMPOSITION" archetype_node_id="...">...</data>
    <commit_audit><change_type>...</change_type><committer xsi:type="PARTY_IDENTIFIED">...</committer></commit_audit>
  </versions>
  <audit><change_type>...</change_type><committer xsi:type="PARTY_IDENTIFIED">...</committer></audit>
</contribution>
```

- The JSON form's attributes, checks and messages apply unchanged (uid, version bound, `signature`, ORIGINAL_VERSION
  `uid` and `contribution`, system ids, `time_committed`, audits). Every RM value is read by `OpenEhrXml` at its static
  type, as a document of its own in the envelope's namespace. An audit's `system_id` is text only. Only the root may
  carry `xsi:schemaLocation` or `xsi:noNamespaceSchemaLocation`, which are ignored and never resolved. Namespace
  declarations are allowed anywhere; any other XML attribute on an envelope element, and any text between its elements,
  is not canonical.
- XML cannot tell an absent list from an empty one, so no `versions` element is the empty list: 400
  `A contribution needs at least one version.`, as `"versions": []` is. Any `attestations` element is a non-empty list
  (400 `versions[i].attestations is not supported.`).
- **Bounds.** The body is read within `Api:MaxJsonBodyBytes` (413 over it) and then twice by the parser `OpenEhrXml`
  uses (DTDs refused, nothing resolved, no more characters than the body has bytes). The first pass checks
  well-formedness and the RM reader's budgets: the element, attribute and text node totals of
  `OpenEhrXmlReaderOptions.Default`, at most 64 XML attributes on an element, and no element deeper than the 256 levels
  an RM value may have below the envelope. It also counts the root's `versions` elements and stops at the first one past
  `Api:MaxContributionVersions`, which is then the answer (`versions has more than N items.`), whatever follows it and
  before any RM value is decoded. A body that is not well-formed or is over a budget before that point is the fixed
  error below. The second pass reads the envelope and decodes its RM values, one at a time. Each value is staged as a
  UTF-8 document of its own: the envelope's namespace and XML Schema's declared once on its root, element names without
  prefixes, text and XML attribute values escaped only where the body must have used a reference at least as long, and
  CDATA as it is. It holds no more characters than the value has in the body, and no character takes more than twice its
  bytes in UTF-8 in an encoding the reader supports (UTF-8, UTF-16, UTF-32, ASCII, ISO-8859-1), so the staging is capped
  at twice the body's bytes plus those declarations, a ceiling no such body reaches. The staging buffer grows with what is
  written (doubling, never past the cap), so a value about the body's size in UTF-8 takes about that much, and less than
  twice the cap while the buffer last grows. The RM reader's document budget is the staged length, and its other
  budgets refuse a value as before.
  An `xsi:type` must be a QName: an NCName, or two joined by one colon.
- Anything that is not a canonical XML envelope is 400 with the fixed item
  `The request body is not canonical XML for a CONTRIBUTION.`, which neither quotes nor locates the input. This covers
  malformed XML, a DTD, another root or namespace, an unknown, misplaced or repeated element, a foreign attribute, an
  unknown `xsi:type` and an RM value `OpenEhrXml` refuses. Otherwise the first problem in document order is the answer.

#### Commit errors

Every error above is the Api's, found while reading the body: one error, naming its field by its path in the body
(`versions[0].signature is not supported.`), 400 `The request is not valid.`. A body that reads is then judged by the
Application (`CommitContributionHandler`) in the phases below; the first phase that fails is the answer and nothing
is committed. An error the Application reports about one version starts with its label and a colon
(`versions[i]: `); errors about the contribution as a whole (its uid, its audit, a template limit) carry no version
label, and nor does any error found against the store (phase 5) except the labelled invariant findings of a composition
update (below).

1. **No versions.** `"versions": []` is 400 `The request is not valid.` with the one error
   `A contribution needs at least one version.`.
2. **Planning**, without reading the store. Every error it detects is listed, in this order: a nil contribution uid
   (`The nil UUID is not a valid contribution uid.`), the contribution audit's errors after `audit: `
   (`audit: change_type is not an openEHR audit change type.`), each version's request errors after its label
   (`versions[0]: A creation (change_type 249) has no preceding_version_uid.`), then each version's content errors after
   its label (`versions[1]: /name: Mandatory attribute 'name' of EHR_STATUS is missing.`). Any request error makes the
   answer 400 `The request is not valid.` with all of these; content errors alone are 400
   `The request content is not acceptable openEHR content.`. Two versions of one versioned object are a request error
   of the later one, after its other request errors:
   `versions[1]: its versioned object is already changed by versions[0]; a contribution holds one version per object.`,
   reported even when either version has other errors. Only a version whose object planning can tell is compared: one
   whose `preceding_version_uid` parses as an OBJECT_VERSION_ID with a UUID object id (a branch version included),
   unless its change type is a creation (an unknown change type still names its object). A creation that carries a
   `preceding_version_uid` (an error itself), a `preceding_version_uid` that does not parse or has no UUID object id,
   and a missing version name no object, so they are never reported as a second version of one. A second FOLDER
   version is a request error, listed once in version order right after the second FOLDER version's own request
   errors: `versions: a contribution can change the EHR's directory only once.`. When planning found no error and a
   version writes a FOLDER while the storage lacks the directory capability, the answer is 501
   `This server's storage does not support the EHR directory.`, before the templates and with nothing read.
3. **Templates**, only when planning found no error, so a template finding never accompanies a planning error. Each
   COMPOSITION a version creates or updates is validated against the template it names, as provisioned in the tenant
   (not an update whose preceding version is numbered the last a version can have, which never commits; step 5 answers
   it); findings are listed in version order after their label
   (`versions[0]: /archetype_details/template_id: The composition's template is not known.`), 400 with the content
   message. Two per-request limits on what is reported, the number of findings and their characters (labels
   included), end the check with one unlabelled finding in place of the one that would exceed them:
   `/: The template findings exceed the server's per-request limit; the remaining findings are not reported and the remaining versions are not checked.`
   The per-request template-count limit ends it with
   `/: The request names more templates than the server checks per request.`.
   By contrast, both work limits, per COMPOSITION and per request, end the check, and the work-limit finding takes the
   place of that version's other findings. If it fits within the per-request reporting limits, it is reported with that
   version's label; otherwise the unlabelled per-request limit finding replaces it:
   `versions[i]: /: The composition exceeds the server's template validation work limit. (unsupported-constraint)`.
   A COMPOSITION whose findings exceed the validator's diagnostic text limit for one COMPOSITION gets, after the
   findings that fit, a labelled diagnostic-limit finding. It does not itself stop later versions, but the per-request
   reporting limits still apply:
   `versions[i]: /: The findings exceed the diagnostic text limit; the remaining findings are not reported. (diagnostic-limit)`.
4. **The contribution uid.** A client uid already used in the tenant (by any EHR) is 409
   `The contribution uid is already used in the tenant.`. It is checked after the templates and before anything is
   read from the EHR, so it wins over every later error, the EHR's absence included; and when the commit then fails for
   any reason and the uid has been used since (a replay racing the request it replays), the answer is the same 409
   rather than the commit's failure.
5. **The store**, one error alone and unlabelled except for the one case below, the first that fails: the EHR (404 `The EHR was not found.`), its
   modifiability when a version writes a COMPOSITION or the directory (409; a contribution that only updates the
   EHR_STATUS is accepted), then each update or delete in version order: a delete without `data` whose preceding
   version is the directory, on storage without directory support (501
   `This server's storage does not support the EHR directory.`, since only this read shows its kind), a versioned
   object the EHR does not have (404, e.g. `The EHR has no composition with this uid.`), content of another kind than
   its preceding version (400 `The request is not valid.` with the one error
   `The version's content and its preceding version are of different kinds (EHR_STATUS, composition).`), a stale
   preceding version (409 `The preceding version is not the latest version of the versioned object.`, without `ETag`),
   a delete of a deleted composition or directory (400 `The request is not valid.` with the one error
   `The composition is already deleted.` or `The directory is already deleted.`), and a preceding version numbered the
   last a version can have (400 `The request is not valid.` with the one error
   `The preceding version is the last version a versioned object can have; no version can follow it.`). A composition
   update that changes its versioned object's archetype or persistence is refused, judged against the latest version
   with content of the object, with the content message `The request content is not acceptable openEHR content.` as 400
   here. This is the one store-phase failure that is labelled: the first failing version returns one or both findings,
   in this order, each as `versions[i]: The composition's archetype differs from that of its latest version with content: an update keeps the archetype.`
   or `versions[i]: The composition's category differs in persistence from that of its latest version with content: an update keeps a composition persistent, or keeps it not persistent.`;
   every other store-phase error stays unlabelled and alone.
   After these,
   when a delete without `data` proved to delete the directory and another version also changes it, 400 with
   `versions: a contribution can change the EHR's directory only once.`. Then the creates, in version order: a FOLDER
   create in an EHR that already has a directory, a deleted one included (409
   `The EHR already has a directory.`), checked before the reuse of an object uid. The commit repeats these checks
   atomically, so a concurrent commit to the same versioned object, or a status change that locks the EHR, between the
   checks and the commit is answered the same way (409), and nothing of the contribution is stored.

## AQL

### Enabling the AQL endpoints (F96)

`OpenEhr:Api:Aql:Enabled` is `false` by default. One AQL query can cost far more than any other request (it is
compiled to SQL over every composition the tenant has), and the SQL Server store shares one database across tenants,
so a tenant's queries compete with every other tenant's reads and writes. Running client queries is therefore a
deployment decision, taken once the workload is isolated (below), not a default.

- `false`: the `/query` routes are not mapped at all, so requests answer like any unmapped route (404
  for an authenticated caller, 401 without a token) and `OPTIONS /` does not list `/query`.
- `true`: ad-hoc and stored execution are mapped under both tenant bases, tenant-scoped like every other route, and
  `OPTIONS /` lists `/query`. With the `InMemory` store, every ad-hoc query that
  parses and whose `ehr_id` resolves is 501 (`This server's storage does not execute AQL queries.`); a parse error is
  400 and an unknown `ehr_id` is 404.

`OpenEhr:Api:Aql` is read setting by setting, like `Application` and `Storage`: an unknown key, an unreadable value, a
setting of the wrong shape or a non-empty value on `Aql` itself (`OpenEhr__Api__Aql=true`, which would otherwise be
ignored and leave AQL off) fails startup naming the key, never the value.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Enabled` | `false` | `true` or `false`, in any case and nothing else (no surrounding whitespace, NUL, `1` or `yes`: those fail startup naming the key); see above. |
| `MaxQueryLength` | 16384 | Most characters of `q`, 1 to 1,048,576. |
| `MaxQueryParameters` | 64 | Most query parameters one request binds, 0 to 1,024. On `GET` the query string may have at most this many keys plus four (`q`, `offset`, `fetch`, `ehr_id`); the count is checked before any key is interpreted. On `POST` it is checked before each parameter's name and value are decoded, so the first parameter over it is refused unread. |
| `MaxQueryParameterValueLength` | 4096 | Most characters of one string parameter value, 1 to 1,048,576. |

`GET`'s query string is parsed by the transport (ASP.NET Core builds `Request.Query` from the whole query string
before the endpoint runs), so what bounds a `GET` before anything is allocated is the server's request-line limit
(`Kestrel:Limits:MaxRequestLineSize`, 8 KiB by default) and, for the `openehr-ehr-id` header, its header limits. The
key count, `q` length and value length checks run after that parse, on the parsed collection. Long queries should use
`POST`.

`POST` reads the bounded body (`Api:MaxJsonBodyBytes`) without building a string over its bound: `q` and a parameter
value are measured by their decoded length (an escape such as `\u0041` is one character, an escaped surrogate pair
two) and refused over their bound before they are decoded, and an attribute name longer than `query_parameters` is
refused as unknown the same way. A string both over its bound and not decodable (not UTF-8, or escaping a lone
surrogate) is answered as undecodable. A parameter name is bounded only by the body.

The executor's own caps (`OpenEhr:Storage:SqlServer:Aql:*`, see [AQL limits](#aql-limits): admission, query shape,
rows, result bytes, command timeout) apply after these request bounds and stay in force.

### SQL workload isolation

When tenants that do not trust each other share one SQL Server, the executor's caps bound what one query asks for, but
not what SQL Server spends on it. Put the server's login in a Resource Governor workload group as well, and keep the
executor's caps. For example (in `master`, by a `sysadmin`; the login name is the one in the connection string):

```sql
CREATE RESOURCE POOL OpenEhrPool WITH (MAX_CPU_PERCENT = 60, MAX_MEMORY_PERCENT = 50);
CREATE WORKLOAD GROUP OpenEhr WITH (
    MAX_DOP = 2,                           -- no query takes the whole machine
    REQUEST_MAX_CPU_TIME_SEC = 30,         -- see the note below
    REQUEST_MAX_MEMORY_GRANT_PERCENT = 10, -- of the pool, per request
    GROUP_MAX_REQUESTS = 32                -- concurrent requests; more wait in SQL Server
) USING OpenEhrPool;
GO
CREATE FUNCTION dbo.OpenEhrClassifier() RETURNS sysname WITH SCHEMABINDING
AS
BEGIN
    RETURN CASE WHEN SUSER_SNAME() = N'ignixa_openehr' THEN N'OpenEhr' ELSE N'default' END;
END;
GO
ALTER RESOURCE GOVERNOR WITH (CLASSIFIER_FUNCTION = dbo.OpenEhrClassifier);
ALTER RESOURCE GOVERNOR RECONFIGURE;
```

- Resource Governor is not available in every SQL Server edition; check the edition in use. Azure SQL Database has no
  Resource Governor configuration; use elastic pool / service tier limits there.
- `REQUEST_MAX_CPU_TIME_SEC` only raises an event by default; SQL Server aborts such requests only with trace flag
  2422 on. `OpenEhr:Storage:SqlServer:Aql:CommandTimeout` is the hard per-query stop either way.
- The store's reads and writes use the same login and connection string as the executor, so the group caps them too.
  With N server instances sharing that login, SQL Server can see up to N ×
  `OpenEhr:Storage:SqlServer:Aql:MaxConcurrentQueries` concurrent AQL requests, plus store traffic; size the group so
  commits are not starved. A separate connection string (and login) for AQL, which would let queries have a group of
  their own, is future work.
- Size `GROUP_MAX_REQUESTS` above (number of server instances ×
  `OpenEhr:Storage:SqlServer:Aql:MaxConcurrentQueries`) plus expected concurrent store requests. This lets the
  executor's admission (answered 503 at once) refuse excess queries before SQL Server queues them.

### Ad-hoc query endpoints

| Endpoint | Request |
| --- | --- |
| `GET /query/aql?q=...[&offset=][&fetch=][&ehr_id=][&{name}={value}...]` | `q` the query text (required, not empty). `offset` and `fetch` non-negative 32-bit integers in at most ten ASCII digits (no sign, space, NUL, fraction or exponent). Every other key is a query parameter (the spec's `query_parameters`, `style: form`, `explode: true`) whose value is the string given, so `?systolic=140` binds the string `"140"`. Each key at most once. GET parameter values are strings, so a GET parameter compared with a number or Boolean matches no rows; use POST for typed values. |
| `POST /query/aql` (`application/json`) | The spec's `AdhocQueryExecute`: `{"q": "...", "offset": n, "fetch": n, "query_parameters": {"name": value, ...}}`. A JSON object with only those attributes, each at most once, `null` as absent; `q` a string, `offset`/`fetch` non-negative 32-bit integers, `query_parameters` an object whose values are strings, numbers, Booleans or `null` (an array or object is 400). A number is passed to the executor as its JSON element, so the exact lexeme is compared (no binary or decimal rounding). The body is read within `Api:MaxJsonBodyBytes` (413 over it). |

- **`ehr_id`** (both endpoints): the `ehr_id` query parameter or the `openehr-ehr-id` header, at most once between
  them (both, or either repeated, is 400 `ehr_id is given more than once.`), a UUID in the canonical form route
  identifiers take (else 400 `ehr_id is not a UUID.`). It scopes a query whose FROM starts with an EHR naming no EHR id
  to that EHR (the handler's rule; otherwise 400); an EHR the tenant does not have is 404.
- **Bounds.** Over a bound is 400 naming the field and the bound, never the value: `q is longer than N characters.`,
  `query_parameters has more than N items.`, `A query_parameters value is longer than N characters.`
- **Order of checks.** The request (query string, or body size then body), then `ehr_id`; the first that fails is the
  answer, and nothing reaches Medino before both pass. Every refusal is one fixed sentence that never quotes a value or
  a client's parameter name: `q is required.`, `q must be a string.`, `offset must be a non-negative integer.`,
  `q is given more than once.`, `A query parameter is given more than once.`, `A query parameter has no name.`,
  `query_parameters must be a JSON object.`, `query_parameters has a name more than once.`, and for the body as a
  whole `The request body is not a JSON object.` (malformed JSON, another root kind, trailing content, a name or
  string that is not UTF-8 or escapes a lone surrogate), `The request body has an attribute other than q, offset,
  fetch and query_parameters.` and `The request body has an attribute more than once.`
- **Answers.** 200 with the RESULT_SET; 400 (the request; a query that does not parse, named only by line and column:
  `The AQL query is not valid (line L, column C).`; `ehr_id` on a query it does not apply to; a query the store cannot
  execute: one fixed sentence per kind of construct, such as `The AQL query uses a path or variable that this server does
  not support.`, never the store's reason; "Refused constructs" in the
  [Application README](../Ignixa.OpenEhr.Application/README.md) lists them. That refusal adds `unsupportedFeature` to the
  error object, containing only the name of a defined `AqlFeature`, when the executor marks it as public. SQL Server does
  this for a feature it does not support at all, such as `PathComparison`, and when it refuses an operation on a whole
  object or structured value, such as `OrderBy` for `ORDER BY c` or `ORDER BY c/context`. For other refusals the field
  is omitted. A result above the store's row or byte limit
  has its own sentence, see [AQL limits](#aql-limits)); 404 the `ehr_id` EHR; 406 an `Accept` without JSON;
  413 and 415 (`POST`); 501 the store executes no AQL;
  408 the store stopped the query at the command timeout (`The server stopped the AQL query at its time limit; narrow the query, or retry later.`), without a
  `Retry-After`, because the same query would spend its whole time limit again;
  503 the store did not admit the query now (`The server cannot run the query now; retry later.`), with
  `Retry-After: 1`.
  Every request carries the route's tenant to Medino (`ExecuteAqlQuery`).
- **`Cache-Control: no-store`** on every answer of both endpoints, the RESULT_SET and every error alike, whichever
  component writes it: the handler, the content negotiation filter (406, 415), authorization (401, 403, the unknown
  tenant's 404) or the exception middleware (413, 500), as for every patient data route (see
  [Routes and tenants](#routes-and-tenants)). An unmatched route (AQL disabled, a method other than `GET`/`POST`) is
  not marked.

### RESULT_SET

`200` is `application/json; charset=utf-8`, the RESULT_SET the Application writes (`AqlResultSetJson`) with the meta
the Api owns added at the end of `meta`:

```json
{"meta":{"_type":"RESULT_SET","_created":"2026-12-11T01:02:03.004Z","_generator":"Ignixa openEHR",
  "fetch":2,"offset":1,"resultsize":2,"_href":"/openehr/v1/query/aql?q=...&offset=1&fetch=2","_schema_version":"1.1.0"},
 "q":"SELECT e/ehr_id/value AS id FROM EHR e","columns":[{"name":"id","path":"/ehr_id/value"}],"rows":[["a"],["b"]]}
```

- `_href` (GET only, as the spec says: "URL of the executed query (only for GET endpoint)"): the request's path and
  query string, as received, under the openEHR base the request used (`/tenant/{id}/openehr/v1` or `/openehr/v1`,
  after the server path base), never built from `Host`. It repeats the query string, parameter values included, to
  the caller who sent them.
- `_schema_version`: `1.1.0`, the ITS-REST release that defines the RESULT_SET and that `OPTIONS /` reports.
- `fetch` is the requested value or the configured default when applied (no request `fetch` and no AQL `LIMIT`);
  `offset` is written only when requested. `resultsize` is the number of rows returned. `_executed_aql` is not
  written; the top-level `name` is written only for stored execution (see `AqlResultSetJson`). The default
  `Utf8JsonWriter` encoder escapes HTML-sensitive characters as `\u0026`, `\u003C` and so on.
- Rows are never truncated: a result over the executor's row or byte caps is 400 (not executable).
- **Echoed request text, an exemption.** The RESULT_SET's `q` and `_href` are success metadata the spec defines: `q`
  echoes the query text, and `_href` (GET only) the query string with every parameter name and value. Both go only to
  the authenticated caller who sent them, in the answer to that same request. Nowhere else is a request value echoed,
  apart from the route's tenant number in the 404 `Tenant N was not found.`: every other error response (400, 404, 406,
  408, 413, 415, 501, 503) is fixed text (a parse error adds only its line and column) that never quotes the query, a
  parameter name or a value.

### Stored queries

| Route | Request and success |
| --- | --- |
| `PUT /definition/query/{name}[/{version}]` | UTF-8 `text/plain` AQL, with `query_type` defaulting to `AQL`. Returns a bodyless 200 with `Location` under the request's tenant base, using the concrete version assigned by the Application. An existing version is 409. As with other bodyless responses, success does not negotiate `Accept`. |
| `GET /definition/query[/{name pattern}]` | A bare JSON array of matching definitions. Without a pattern, lists every version in the tenant. |
| `GET /definition/query/{name}/{version}` | One JSON definition; a version prefix resolves to the highest matching version. Each definition has `name`, `type`, `version`, `saved`, and `q`. |
| `GET /query/{name}[/{version}]` | Optional `offset`, `fetch`, and exploded scalar parameters, as for ad-hoc execution, but no `q`. Returns a RESULT_SET with top-level `name` and GET-only `meta._href`. |
| `POST /query/{name}[/{version}]` | JSON with exactly `offset`, `fetch`, and `query_parameters`, all required and non-null. The parameter object may be empty; its values follow the ad-hoc scalar rules. No `q`. Returns the same RESULT_SET without `meta._href`. |

Definition PUT is bounded by the lower of `Api:MaxJsonBodyBytes` and the server body limit (413), and by
`Api:Aql:MaxQueryLength` after decoding (400). Both execution methods use the ad-hoc `ehr_id` checks and parameter
bounds and return `Cache-Control: no-store`, including refusals. The literal `/query/aql` remains ad-hoc. Disabling
AQL execution unmaps all `/query` routes but leaves `/definition/query` available.

The [Application stored-query contract](../Ignixa.OpenEhr.Application/README.md#stored-queries) owns tenant isolation,
name and version resolution, and capability refusals (501). End-to-end stored execution needs both the stored-query
port and a working AQL executor in the same deployment, with `OpenEhr:Api:Aql:Enabled` set to `true`. In-memory storage
supports definitions but does not execute AQL. SQL Server supports stored queries, item tags, and template lifecycle,
and executes supported AQL when enabled.

## FHIR Connect

The built-in FHIR integration (ADR 2612). The contract (Medino requests, outcomes, texts, configuration, bootstrap) is the
Application README's [FHIR Connect operations](../Ignixa.OpenEhr.Application/README.md#fhir-connect-operations-api-contract-for-bison-task-23);
this section is how the Api serves it (`FhirConnectEndpoints`, `FhirConnectAdminEndpoints`).

| Route | Medino request | Success |
| --- | --- | --- |
| `POST /tenant/{tenantId}/fhir-connect/$toopenehr?templateId=` | `ToOpenEhrCommand` | 200, Parameters (`FhirConnectParametersJson`) |
| `POST /tenant/{tenantId}/fhir-connect/$commit?templateId=` | `CommitFhirCommand` | 201 (`Created`, `Location` the composition version's openEHR URL, `/tenant/{tenantId}/openehr/v1/ehr/{ehr_id}/composition/{version_uid}`), 200 (`Updated`, `Replayed`); Parameters |
| `POST /tenant/{tenantId}/fhir-connect/$tofhir` | `ToFhirQuery` | 200, Bundle (`FhirConnectBundleJson`) |
| `POST /tenant/{tenantId}/admin/fhir-connect/$reload` | `BootstrapFhirConnectCommand` | 200, `application/json` counts (below) |

- **Tenancy.** The routes are tenant-qualified only, also in `SingleTenant` mode, and use the openEHR routes' tenant scope
  (`WithOpenEhrTenantScope`): canonical tenant ids (tenant 0 never matches), the `OpenEhrTenantAccess` policy, tenant
  resolution (404 for a tenant the host does not serve) and the media type filter. A served tenant without a FHIR Connect
  engine (not configured, no bootstrap folder) answers 501 `FHIR Connect is not configured for this tenant.` The Api
  admits to `$toopenehr` and `$commit` every caller that passes `OpenEhrTenantAccess` and treats it as the tenant's FHIR
  source at `SourceBaseUrl` (Application README, ruling 5), so who may call them depends on the tenancy and
  authentication modes (`OpenEhr:Tenancy:Mode`, `OpenEhr:Authentication:Mode`): with `JwtBearer` in `MultiTenant` mode,
  issue tokens with a tenant's claim only to callers that speak for that tenant's source; with `JwtBearer` in
  `SingleTenant` mode the tenant claim is not checked (see [Authentication](#authentication-and-tenant-authorization)),
  so every JWT this host accepts must belong to a caller that speaks for the source; `LocalDemo`, in either tenancy mode,
  admits every caller and is refused outside Development.
- **Content types.** Request bodies are `application/fhir+json` or `application/json` (R4 defines both as FHIR JSON media
  types; other types are 415 `The request content type is not supported; this resource consumes application/fhir+json,
  application/json.`). Success answers are `application/fhir+json; charset=utf-8` when `Accept` allows
  `application/fhir+json` (no `Accept`, `*/*` and `application/*` included, whatever the q-values of other types), and the
  same bytes as `application/json; charset=utf-8` when it allows `application/json` but not `application/fhir+json` (FHIR
  R4 treats `application/json` as a JSON format); an `Accept` that allows neither is 406 `The requested media type is not
  supported; this resource produces application/fhir+json, application/json.` The answer's content type carries no
  `fhirVersion` parameter either way. Errors are the openEHR error body (`application/json`). Every answer, the reload's
  included, is `Cache-Control: no-store`: they carry patient data.
- **FHIR version** (all three operations; the server is R4-only). Only R4 is accepted: no `fhirVersion` media type
  parameter, or `4.0`, `4.0.0` or `4.0.1` (quoted or not, every occurrence), is R4, and the `$toopenehr` and `$commit`
  sources are passed as `FhirVersion.R4`; any other value is 415 `The request content type names a FHIR version this
  server does not accept; only FHIR R4 (fhirVersion 4.0) is accepted.`, which never repeats the value. This is checked
  before the body is read; `$tofhir`'s body is a FHIR `Parameters` resource, so the rule applies to it as well.
- **Bodies.** Read within `Api:MaxFhirConnectBodyBytes` at the transport (see [Configuration](#configuration); 413
  `Payload Too Large`, chunked bodies included); `$tofhir` also within `Api:MaxJsonBodyBytes`, since the Api parses it.
  The bodies of `$toopenehr` and `$commit` reach the Application byte for byte (a byte order mark and formatting
  included): never parsed, validated or re-serialized here. The engine reads them within its own bounds (8 MiB raw,
  4 MiB compact, depth 64): a larger source is a `limit` issue in the `$toopenehr` Parameters (200) and a 422 on
  `$commit`, so raising the cap above 8 MiB does not let the engine read more.
- **`templateId`** is passed as given; absent or empty is the Application's 400 `The templateId parameter is required.`
  Given more than once it is 400 `The templateId parameter must be given at most once.`, before the body is read and
  before anything is sent.
- **`$tofhir` Parameters** (`ToFhirParameters`): a JSON object with `resourceType` `Parameters` and an optional
  `parameter` array of objects with a string `name`. `composition`, `ehr_id` and `uid` need a string `valueString`
  (`The {name} parameter must have a valueString.`); `ehr_id` is read as the openEHR routes read `{ehr_id}` (`ehr_id is
  not a UUID.`), `uid` is checked as the composition read's `{uid_based_id}` (`The uid parameter is neither a version uid
  (uuid::system_id::version) nor a versioned object uid (a UUID).`) and passed as text, and `patient` in any form sets
  `PatientSupplied`. An absent parameter is null. 400 with a fixed sentence: not JSON, duplicate member names included
  (`The request body is not valid JSON.`); text the read decodes that is not valid Unicode, such as a lone surrogate
  escape or a byte that is not UTF-8 (`The request body has text that is not valid Unicode.`). System.Text.Json decodes
  lazily, so only the text the read touches is checked: every escaped member name, anywhere (Parse's duplicate-name
  check), the member names it looks up, and the `resourceType`, `name` and `valueString` values. Text it never reads,
  such as `"meta":"\uD800"`, an unescaped member name with a byte that is not UTF-8, or a `valueReference` string, is
  accepted unread: it is neither echoed nor passed on, and never makes a 500. Then: not that
  shape (`The request body is not a FHIR Parameters resource.`); a name
  other than those four, compared exactly (`The Parameters resource has an unknown parameter.`, never naming it); a known
  one repeated (`The {name} parameter is repeated.`). Other members of the resource and of a parameter are not read. The
  Application decides the rest (exactly one source, `patient` not supported yet).
- **Answers.** The Application's writer writes the whole document into a buffer before anything is sent, so a writer
  failure (which the handlers' views never cause) is the generic 500, never a truncated document. Problems map as in
  [Problem mapping](#problem-mapping) without a context flag: `Unprocessable` is 422 and `NotSupported` 501 here.
- **Reload** (`POST /tenant/{tenantId}/admin/fhir-connect/$reload`, `OpenEhrAdmin` policy, see
  [Authentication](#authentication-and-tenant-authorization)) rebuilds the tenant's engine from its bootstrap folder
  and provisions new templates. It takes no body (a body is 415 `This resource accepts no request body.`) and answers
  200 `{"engineRegistered":true,"templatesProvisioned":0,"templatesUnchanged":1,"mappingDocumentsLoaded":3,"mappableTemplates":1,"warnings":0}`
  (`FhirConnectBootstrapView`, counts only). Validation and configuration problems keep the engine in place: 400 with the bootstrap's fixed sentences
  in `errors[]` (files named relative to the tenant's folder, never the bootstrap path), or 501 for a tenant the FHIR
  integration does not configure. Hosted SQL tenant-lock contention answers 503 with `Retry-After: 1` and
  `The server cannot reload FHIR Connect now; retry later.` If contention occurs after publication, the new engine
  (or its confirmed removal) remains in effect with the wider protection retained; retry reload to settle protection.
  Startup sends the same command for every configured tenant (see
  [Configuration](#configuration)).

## FHIR sync job

The built-in one-way sync from each tenant's FHIR source into openEHR. The contract (the window, the history walk,
entries, refusals, the run summary, metrics, receipts) is the Application README's
[FHIR sync job](../Ignixa.OpenEhr.Application/README.md#fhir-sync-job-apiweb-contract-for-bison-task-24): the Application
runs one window of one tenant per `RunFhirSyncCommand`. The Web host schedules the runs (`FhirSyncHostedService`) and
exports the metrics; the Api serves the failed-receipts listing (`FhirSyncAdminEndpoints`). Configuration is
`OpenEhr:FhirSync` (see [Configuration](#configuration)).

### Scheduling

- The job starts once the host has started (`IHostApplicationLifetime.ApplicationStarted`: after the schema deployment
  and the FHIR Connect bootstrap, with the server listening). It runs one loop per tenant of `OpenEhr:FhirSync:Tenants`
  whose `Enabled` is `true`, independently and concurrently: the first run at once, then each next run `Interval` after
  the previous one **ended**, on the registered `TimeProvider`. So the runs of one tenant never overlap in one process: a
  run longer than `Interval` is followed by the next one `Interval` after it ends. Each run sends `RunFhirSyncCommand`
  in a fresh DI scope.
- A disabled tenant never runs (its entry is still validated). With no enabled tenant the job does nothing and logs
  nothing.
- Stopping the host cancels a run in progress (the Application propagates the cancellation; the checkpoint moves last,
  so it has not moved, and receipts make the next run's re-read a no-op) and ends every loop without logging; so does a
  run that fails with any other exception once the stop is requested (a `SqlException` for a command the stop canceled).
- A refusal, a failed run, an exception and a skipped run (below) are each followed by the next run after `Interval`:
  none stops the host or another tenant's loop.

### Logging

Category `Ignixa.OpenEhr.Web.Composition.FhirSyncHostedService`. Nothing logged is a source value, and no exception
object or message is logged; every placeholder is also a structured state value.

| Event | Level | When | Message |
| --- | --- | --- | --- |
| 1 | Information | a run returned its summary (`Completed` or `Failed`) | `FHIR sync run of tenant <id>: <outcome>, window <start> to <end>, <n> pages read; <n> committed, <n> updated, <n> replayed, <n> deleted, <n> skipped, <n> failed, <n> poison, <n> deferred, <n> lossy; checkpoint advanced <True or False>. Reason: <reason> Foreign entry error: <error>`, the instants in the round-trip format, `Reason` and `Foreign entry error` the run view's fixed sentences or `(null)` |
| 2 | Warning | a refusal (a problem) | `The FHIR sync job did not run for tenant <id>; it tries again after its interval. <the problem's fixed text>` |
| 3 | Error | the run threw (a store failure, a bug) with neither a `DbException` nor an unreadable stored template in its chain | `The FHIR sync run of tenant <id> failed; it tries again after its interval. Exception types: <every type in the chain>. Stack frames:` then each exception's frames as method signatures (`ExceptionDescription`, as the exception middleware and the bootstrap log a failure) |
| 4 | Error | the run threw with a `DbException` but no unreadable stored template in its chain | the same line ending `Database error numbers: <numbers>.` instead of the frames |
| 5 | Error | a sensitive HTTP EventSource is enabled (below) | `The FHIR sync job did not run for tenant <id>: the <name> EventSource is enabled, and it would record the sync job's request URLs or headers. It tries again after its interval.` |
| 6 | Error | such an EventSource cannot be found to check (below) | `The FHIR sync job did not run for tenant <id>: the <name> EventSource could not be found to check that it is disabled. It tries again after its interval.` |
| 7 | Error | anything else the turn threw (a log sink that fails while the run is logged, say) | `The FHIR sync job's turn for tenant <id> faulted unexpectedly; it tries again after its interval. Exception types: <every type in the chain>. Stack frames:` then the frames as for event 3; a failure to log this is dropped, and the loop goes on either way |
| 8 | Error | the run threw with an unreadable stored template in its chain (`StoredTemplateUnparseableException`) | `The FHIR sync run of tenant <id> failed; it tries again after its interval. Template id: <escaped, bounded id>. Exception types: <every type in the chain>. Stack frames:` then the frames as for event 3, or, when a `DbException` is also present, `Database error numbers: <numbers>.` in place of `Stack frames:` and the frames |

A `Failed` run is a result, not a problem (the source misbehaved, or the run's bounds or time ran out), so it is event
1 with its `Reason`; alert on that or on the metrics. A foreign entry (`Foreign entry error`) leaves no receipt, so event 1
is its only durable record (Application README, Known limits).

The refusals are the Application's (Running the job): `This server's storage cannot run the FHIR sync job safely.`
(501); `FHIR Connect is not configured for this tenant.` (no engine: no bootstrap folder for the tenant, or a reload that
has not happened yet); `The templateId is not a template this tenant's FHIR Connect mappings convert to.` A bootstrap or
a reload may fix the last two; the next interval tries again. The first answers a store without the checkpoint and
receipt query ports or the whole subject link (Application README, Storage); both stores this host composes, SQL Server
and in-memory, implement them, so the job runs on either.

### HTTP EventSource guard (F172)

.NET writes every request to process-wide EventSources that no HTTP client can opt out of. Before each run the job checks
them; while one is enabled it **pauses, failing closed**: that run is skipped with one event 5 per tenant (the run of
that interval is its only one, and nothing else is logged), and the first interval after the session ends runs again.
This is the intended behaviour, not an outage to work around: a run would record the sync job's request paths (Patient
ids) or its credentials.

- `System.Net.Http` at any level: its `RequestStart` event (Informational, without keywords) carries the request's path
  (the query is redacted). Any session pauses the job, even one below `Informational`: EventSource merges its sessions
  into one level, the larger level number, and `LogAlways` is 0, so a `LogAlways` session (which receives `RequestStart`)
  beside a `Warning` one reads as not enabled at `Informational`, and no public API reports each session's level.
- `Private.InternalDiagnostics.System.Net.Http` at any level: the full URL and the headers, the bearer token included.
- `Private.InternalDiagnostics.System.Net.Sockets` at any level: the raw bytes sent (the request itself to a plaintext
  loopback source, only ciphertext over `https`).
- `Private.InternalDiagnostics.System.Net.Security` at any level: `SslStream` dumps the plaintext of every record it
  encrypts or decrypts (`NetEventSource.DumpBuffer`, up to 1024 bytes a record, at `Verbose` with its `Debug` keyword):
  over `https` the request line with the Patient path, the bearer token and a token request's `client_secret`.
- `Private.InternalDiagnostics.System.Net.Quic` at any level, as defence in depth: the client cannot reach HTTP/3 (its
  requests are HTTP/1.1 with `RequestVersionOrLower`, and `SocketsHttpHandler` tries QUIC only for a request of version
  3 or with `RequestVersionOrHigher`, so an `Alt-Svc` advertisement is never followed), but if it did, QUIC's
  diagnostics would see what TLS protects.

Not guarded, because what the client makes them write carries no path, header or body. Surveyed on .NET 11.0.1 with a
loopback TLS source, every `System.Net` EventSource enabled at `Verbose` with every keyword, a request with a bearer
token to `/r4/Patient/{id}` and a token request with a `client_secret`: only the guarded sources carried any of them
(`System.Net.Http`'s `RequestStart`, `Private.InternalDiagnostics.System.Net.Http`'s `HandlerMessage`,
`Private.InternalDiagnostics.System.Net.Security`'s `DumpBuffer`). Of the others, only `System.Net.NameResolution`
(host names), `System.Net.Sockets` (connect events: addresses and ports) and `System.Net.Security` (handshakes: the
target host name) wrote anything. `Private.InternalDiagnostics.System.Net.NameResolution` logs host names and addresses;
`Private.InternalDiagnostics.System.Net.Primitives` logs cookie containers and credential caches, which the client does
not use (cookies off, no credentials); `HttpListener`, `Mail`, `NetworkInformation`, `Requests` and `WebSockets` belong
to APIs it does not call.

`EventSource.IsEnabled` reflects every session: an in-process `EventListener`, EventPipe (`dotnet-trace` with these
providers, or a `DOTNET_EnableEventPipe` configuration) and ETW (PerfView). `dotnet-counters monitor` on `System.Net.Http`
pauses the job too: it enables the source to read its EventCounters (per its `MetricSourceConfiguration`); read the
`System.Net.Http` meter through the OpenTelemetry
export instead. The runtime creates these sources lazily, on the first request, and a session configured for a source
that does not exist yet enables it as it is created; so each check first creates them (by running the class constructors
of the runtime's internal types that own them). A source that cannot be found that way (a runtime that moved it) cannot
be shown to be disabled: every run is skipped with event 6 until the host is updated. The guard is best-effort: it is
checked once per run, before the run, so a session attached while a run is in progress sees the rest of that run
(time of check to time of use); keep these sources off where the job runs.

The host itself turns none of them on: it registers no `EventListener`, and the OpenTelemetry HttpClient instrumentation
`Program.cs` registers (`AddHttpClientInstrumentation`) uses `ActivitySource`, `DiagnosticListener` and the
`System.Net.Http` meter, not these EventSources. The sync job's client has no trace propagator either, so it starts no
`System.Net.Http` activity and raises no `DiagnosticListener` event (Application README, Outbound security).

### Metrics

`Program.cs` adds the job's meter, `Ignixa.OpenEhr.FhirSync` (`FhirSyncMetrics.MeterName`), to the OpenTelemetry
metrics pipeline (`AddMeter`), exported with the rest over OTLP when `OTEL_EXPORTER_OTLP_ENDPOINT` is set. The
instruments (`fhir_sync.items`, `fhir_sync.fidelity`, `fhir_sync.issues`, `fhir_sync.run.duration`) and their tags are
the Application's (Metrics); alert on `fhir_sync.items` with `outcome` `poison`, once per source version that failed for
good. A refused or skipped run records nothing.

### Failed receipts

| Route | Medino request | Success |
| --- | --- | --- |
| `GET /tenant/{tenantId}/admin/fhir-sync/failed-receipts?limit=&after=` | `ListFailedFhirReceiptsQuery` | 200, `application/json` page (below) |

- **Access.** The `OpenEhrAdmin` policy (see [Authentication](#authentication-and-tenant-authorization); `LocalDemo` in
  Development only), the tenant scope of the other routes (tenant-qualified only; 404 for a tenant the host does not
  serve), no request body (415), `application/json; charset=utf-8` (406 for an `Accept` that does not allow it), and
  `Cache-Control: no-store` on every answer.
- **`limit`**: optional, default 100, the most receipts in the page. ASCII digits from 1 to 1000 (leading zeros
  allowed); anything else is 400 `The limit must be from 1 to 1000.`, the Application's text and rule: a value that is
  not an integer is handed to the Application as out of range, so it is answered after the 501s below.
- **`after`**: optional, the previous page's `next`: `{resourceType}/{id}/_history/{versionId}`, the type a FHIR type name
  (`[A-Z][A-Za-z]{0,63}`) and the id and version FHIR ids (`[A-Za-z0-9\-.]{1,64}`), as the sync job reads them from the
  source. Anything else is 400 `The after parameter is not a FHIR resource version.`, which never echoes it. The Api keys
  it by the tenant's `SourceBaseUrl`, the receipts' endpoint.
- Each parameter at most once, its name compared ignoring case: 400 `The limit parameter must be given at most once.` or
  `The after parameter must be given at most once.` Other parameters are ignored.
- **Answer**, in key order (resource type, id, version id, each ordinal), written field by field:
  `{"receipts":[{"resourceType":"Observation","id":"bp","versionId":"3","attempts":5,"lastError":"The FHIR resource version could not be committed."}],"next":"Observation/bp/_history/3"}`.
  `lastError` is one of the job's fixed sentences (Application README, Entries). `next` is set when the page is full
  (there may be more; a last page that happens to be full is followed by an empty one) and `null` on the last page.
- **The keys are FHIR source identifiers**: the resource type, logical id and version id of a resource version of the
  tenant's FHIR source (a Patient's or a clinical resource's id); treat the answer as the source's data (it is
  `no-store`, behind the admin role). This listing is the only answer that lists receipts, and it never writes the
  source's base URL. The job's logs, metrics and run summary carry no source identifier. A composition the job (or
  `$commit`) committed carries its own source identity in its `FEEDER_AUDIT` (`system_id` the `SourceBaseUrl`, `id`
  `{type}/{id}/_history/{versionId}`), which every reader of the tenant sees through the composition routes.
- **Problems**: 501 `This server's storage cannot list FHIR ingestion receipts.` for an ingestion store without the
  receipt query (`IIngestionReceiptQuery`; both stores this host composes implement it), then 501 `FHIR Connect is not
  configured for this tenant.` for a tenant the FHIR integration does not serve; 400 as above. Entries with a foreign `fullUrl` leave no receipt and are never listed.

### Operator rules

1. **One runner per tenant across instances (F171).** The Application requires at most one sync run per tenant at a
   time across every instance of the server; the host guarantees it only within its process (the loop above), and there
   is no cross-instance lease (the SQL Server store would need one, a lease row or an application lock). This is an
   operator requirement: with several instances, run the job for a tenant on exactly one of them and set
   `OpenEhr:FhirSync:Tenants:{i}:Enabled` to `false` for that tenant on every other instance (the entry stays, so the
   configuration is validated alike everywhere). Concurrent runs of a tenant still deduplicate entries by receipt and
   move the checkpoint by compare-and-set, but they can apply a resource's versions out of order and a late run can
   commit a version another run had already failed for good (Application README, Running the job).
2. **Do not edit FHIR-synced compositions through the openEHR API (F179).** The job orders every update and deletion
   against the FHIR source version stored on the composition's latest version (its `FEEDER_AUDIT`), so that a
   resource's versions are applied in the order the source made them and an older one never overwrites a newer one. A
   composition API update changes what the job orders against: one that drops the `FEEDER_AUDIT` makes every later
   version of the resource fail as unorderable until it is poison; one that keeps the identifier but sets a later time
   makes genuine later source versions look not newer, so they are skipped with nothing recorded; a native deletion is
   ordered against the version it removed. The openEHR API cannot tell such compositions apart, so this is the
   operator's rule to keep (Application README,
   [Known limits and operator duties](../Ignixa.OpenEhr.Application/README.md#known-limits-and-operator-duties)).
3. **Keep the clocks in step** within `Skew + Overlap` (both synchronized by NTP, say): a window ends at the job host's
   clock less `Skew`, versions carry the source's (same section).

## Headers

Shared helpers (namespace `Ignixa.OpenEhr.Api.Headers`) used by every endpoint that needs them:

- `Prefer` (`OpenEhrPrefer`): the first `return=` preference (`minimal`, the default, `identifier`, `representation`;
  case-insensitive, quoted or not); other preferences, parameters and whitespace are tolerated. `Preference-Applied`
  is set only when the request asked for the preference that was honoured.
- `ETag` (`OpenEhrETag`): always weak, `W/"<uid>"`.
- `If-Match` (`OpenEhrIfMatch`): exactly one version uid as `"uid"`, `W/"uid"` or legacy unquoted `uid`; missing or
  malformed is 400.
- `Location` (`OpenEhrLocation`): on a 201, and on the 200 or 204 of an update (the new version); an absolute path
  under the base the request used (`/tenant/{id}/openehr/v1` or `/openehr/v1`, after the server path base), never built
  from `Host`. Reads, where the spec deprecates it, and deletes do not set it.
- `Last-Modified` (`OpenEhrLastModified`): RFC 1123 GMT from the version's `TimeCommitted`.
- `openehr-version` and `openehr-audit-details` (`OpenEhrAuditHeaders`; the legacy `openEHR-VERSION` and
  `openEHR-AUDIT_DETAILS` are accepted): comma-separated `key="value"` items over any number of lines, keys
  `lifecycle_state.code_string`; `change_type.code_string`, `description.value`, `committer.name`,
  `committer.external_ref.id` (a HIER_OBJECT_ID), `committer.external_ref.namespace`, `committer.external_ref.type`,
  `system_id` (accepted and ignored: the server stamps the tenant's system id). Unknown or repeated keys and malformed
  syntax are 400 with a fixed message that never quotes the header.
- `version_at_time` (`OpenEhrVersionAtTime`): extended ISO 8601 date-time (`2015-01-20T19:30:22.765+01:00`); the
  offset is `Z`, `±hh:mm`, `±hhmm` or `±hh`, and with no offset the time is interpreted as UTC (never the server's
  zone). Fractional seconds past the seventh digit are dropped. The basic format (`20150120T193022`) and anything
  else malformed is 400, on every route that reads it.
- Canonical JSON bodies (`OpenEhrJsonContent`): read within `Api:MaxJsonBodyBytes` (or the server's lower body limit;
  over it, 413 before anything is buffered); a body that is not canonical JSON of the expected RM type is 400 with a
  fixed message and the attribute path the serializer reports, never a value. Canonical XML bodies are read within the
  same limit and answer a fixed message without a path (see [Representations](#representations)).

## Problem mapping

`OpenEhrProblemResults.ToResult(problem, context)` is the one mapping from an Application `OpenEhrProblem` to the answer
(the full per-endpoint table is on `OpenEhrProblem`; the Api departs from it only for `Unprocessable` on the endpoints
below). The context (`OpenEhrProblemContext`, flags an endpoint combines) states what the endpoint asked of the store
and what its response set allows: `IfMatchUpdate`, `DirectDelete`, `UnprocessableAsBadRequest`, `DirectoryChange`.

| Problem | Answer |
| --- | --- |
| `EhrNotFound`, `NotFound` | 404 |
| `AlreadyExists`, `NotModifiable` | 409; `DirectoryChange` uses directory-specific `NotModifiable` wording |
| `VersionConflict` | 412 with `ETag` (latest version) on a direct `If-Match` update or a directory DELETE; 409 otherwise (a contribution) |
| `NotLatest` | 409; with `ETag` (latest version) on a direct `DELETE` |
| `Invalid` | 400, `errors[]` from the problem (bounded, below) |
| `Unprocessable` | 422, `errors[]` from the problem (bounded, below); 400 with the same message and `errors[]` (`UnprocessableAsBadRequest`) on `POST /ehr`, `PUT /ehr/{ehr_id}`, `PUT /ehr/{ehr_id}/ehr_status`, `POST /ehr/{ehr_id}/contribution`, and directory POST/PUT |
| `NotSupported` | 501 |
| `ServiceUnavailable` | 503 with `Retry-After: 1` (a short fixed back-off: the store refuses only after a brief admission wait) |
| `QueryTimeout` | 408, no `Retry-After` |
| `AqlUnsupported` | 400, one fixed `errors[]` item per reason code; `unsupportedFeature` only for a defined feature the executor marks as public, such as one SQL Server does not support at all, or a refused whole-object or structured operation |

Messages are fixed per kind, except `NotFound`, `AlreadyExists`, `VersionConflict`, `NotLatest`, `NotSupported`,
`ServiceUnavailable` and `QueryTimeout`, whose handler messages never quote client values. An `Unprocessable` answered 400 keeps its own
message (`The request content is not acceptable openEHR content.`), so a client can still tell a content error from a
request error (`The request is not valid.`). Each error is a `DV_CODED_TEXT` in the `local` terminology coded with the status.
`errors[]` is bounded whatever the request: at most the first 100 errors, and at most 64 KiB of their UTF-8 text, are
written, in order; when any is left out, one more item says `Further errors were omitted.` (a backstop: endpoints also
bound their input, such as a contribution's versions).

The FHIR Connect routes map with no context flag, so the table above is exactly the contract's (Application README,
"FHIR Connect operations"): `Invalid` 400, `EhrNotFound` and `NotFound` 404, `NotModifiable` and `AlreadyExists` 409,
`Unprocessable` 422 (never 400 there) and `NotSupported` 501.

## Authentication and tenant authorization

Every endpoint requires an authenticated caller (fallback policy) unless it opts out with `AllowAnonymous` (health,
`OPTIONS /`). Tenant-qualified routes additionally require the `OpenEhrTenantAccess` policy: the route's tenant id must
appear in the caller's `TenantClaim` values. The claim may repeat and each value may hold a space-separated list; ids are
compared as exact strings (no substring or number-format matching). The requirement is skipped in `SingleTenant` mode,
in `LocalDemo`, and for endpoints explicitly marked as not route-qualified (the unqualified single-tenant group); an
endpoint without the tenant scope marker is never exempt.

Order of outcomes for a tenant-qualified request:

1. **401** no or invalid token (with `WWW-Authenticate: Bearer`). This also applies to unmatched routes.
2. **403** authenticated, but the claim does not name the tenant. Unknown and known tenants are answered alike, so
   tenant existence is not revealed.
3. **404** `Tenant N was not found.` authorized, but the tenant is not served by this host.

**Admin endpoints** (the FHIR Connect reload, the FHIR sync failed-receipts listing,
[template replacement and deletion](#template-admin-extension), and [physical delete](#physical-delete)) additionally require the `OpenEhrAdmin` policy:
an authenticated caller who passes the tenant check above for the route's tenant and holds the admin role, `AdminRole` (default
`openehr.admin`) among the values of its `AdminRoleClaim` claims (default `roles`; the claim may repeat and each value
may hold a space-separated list; exact strings). Without the role the caller gets **403** with the fixed
`You are not authorized to access this resource.`, after the 401 and tenant-claim checks above. In `LocalDemo` the role is
not required: it is the anonymous local demo and starts only in the Development environment, and the policy's handler
grants it only when the environment is Development as well, so outside Development the policy is never met without the
role. Physical delete additionally requires a stable actor claim, so the name-only `LocalDemo` identity cannot use it.

**Committers are client-asserted.** A version's and a contribution's `committer` (a PARTY_PROXY) is what the client
sends, in `openehr-audit-details` or a contribution body's `audit` and `commit_audit`s, or `DefaultCommitterName` when it
sends none. It is not checked against, nor derived from, the authenticated principal, and the principal is not recorded
with the version: authorization decides who may write to a tenant, not who the audit trail says wrote. Treat
`committer` as the client's statement, and keep an access log of authenticated principals where attribution matters.

## Error body

Every error the host produces has the openEHR shape; messages are fixed and never carry exception details:

```json
{ "message": "Tenant 3 was not found.", "code": 404, "errors": [] }
```

`code` is the HTTP status; `errors` is always present and holds `DV_CODED_TEXT` items when there are any. Unhandled
exceptions answer 500 with `An unexpected error occurred. Trace id: <id>` and are logged server-side as their types,
trace id and stack frames, never their messages (a database failure as its types and error numbers only; see the
logging notes under [Configuration](#configuration)). A stored template
that no longer reads answers 500 with `A stored template could not be read. Trace id: <id>` and is logged at Error the
same way (for `StoredTemplateUnparseableException`, also with `Tenant id: <tenant>. Template id: <template_id>.`, escaped and
bounded as described under [Configuration](#configuration), so an operator can find the stored text); the
body never carries the reason, which would quote the OPT. Two exceptions, both with fixed messages, mean that:
the Application's `StoredTemplateUnparseableException` (the template catalog parses a stored OPT that is not
well-formed or not a valid OPT 1.4) and the Api's `StoredTemplateUnencodableException` (the template encoder of
`GET /definition/template/adl1.4/{template_id}` and upload `return=representation` meets text no encoding can write).
No other exception gets that answer: an `XmlException`, `EncoderFallbackException` or
`OperationalTemplateParseException` from anywhere else is an unexpected error (the generic 500). An endpoint that
parses client XML answers the client's errors itself (template upload: the Application reports an unparsable OPT as
`Invalid`, 400).

## Deviations from the specification

- `openehr-audit-details`: `committer.external_ref.id` must be a `HIER_OBJECT_ID` (a UID with an optional `::`
  extension). The RM types `PARTY_REF.id` as `OBJECT_ID`, which also admits `GENERIC_ID` and the other subtypes; any
  other id is 400.
- `GET /definition/template/adl1.4`: the optional query parameters `template_id`, `concept`, `version`, `offset`,
  and `fetch` are ignored. The spec's default of returning only the latest version of each template when `version`
  is absent is not applied either; every stored template is returned (see [Definition endpoints](#definition-endpoints)).
- Canonical COMPOSITION writes cannot return a simplified representation. See [Simplified formats](#simplified-formats).
- In canonical XML, the EHR resource's `ehr_status` with `Api:Compatibility:EmbedEhrStatusInEhr` carries
  `xsi:type="EHR_STATUS"`, which the XSD's OBJECT_REF does not admit; off by default.
- The EHR resource omits `ehr_access`, which the RM makes mandatory: this server has no EHR_ACCESS. The RM's optional
  `contributions`, `compositions`, `directory` and `folders` are not in the spec's schema and are omitted too.
- `Api:Compatibility:EmbedEhrStatusInEhr` (off by default; for interoperability testing only) departs from ITS-REST 1.1
  on purpose. The spec's `Ehr` schema (`ehr-validation.openapi.yaml`, specifications-ITS-REST commit
  `9d25ea783f790512e05f908ef743626b4f7e8d2c`) types `ehr_status` as an OBJECT_REF (`ObjectRefOfObjectVersionId`), as
  the RM's `EHR.ehr_status` is; with the setting on, the EHR resource carries the whole current EHR_STATUS there
  instead. It exists for the openEHR CNF conformance (Robot) suite, whose keywords (`create new EHR`, for one) read
  `ehr_status.uid.value` from an EHR answer, as EHRbase answers. Spec clients must leave it off.
- `return=identifier` answers `{"uid": "..."}`, the spec's `Identifier` schema (and the overview's "Prefer only
  identifier"), for every EHR API write but a composition `DELETE` (always 204, no body): the EHR id for an EHR create,
  the contribution uid for a contribution commit, the new version uid otherwise (EHR_STATUS update, composition create
  and update).
- A malformed `ehr_id` normally returns 400. For the four versioned EHR_STATUS GETs (`.../versioned_ehr_status`)
  and the four versioned COMPOSITION GETs (`.../versioned_composition/{versioned_object_uid}`), an `ehr_id` that
  cannot name an EHR instead returns the fixed EHR-not-found 404, as for a well-formed but unknown EHR id (NE-008
  for EHR_STATUS). This applies to metadata, revision history, version at time and version by id. The pinned ITS-REST
  1.1.0 EHR OpenAPI document defines 404 for a missing EHR and no 400 for `ehr_id` on these reads. On the four
  versioned COMPOSITION GETs, a `versioned_object_uid` that cannot name an object likewise returns the same fixed 404
  as an unknown one, once the EHR is found for the caller (else the EHR-not-found 404), whatever the `version_uid` or
  `version_at_time`. A malformed versioned object uid on `PUT` composition, a malformed version uid or
  `contribution_uid` still returns 400, as does a malformed `version_at_time` where it is read, even on routes whose
  OpenAPI response list omits 400.
- Standalone [item-tag routes](#item-tags) are supported, but RM reads and writes do not integrate the
  `openehr-item-tag` or `openehr-version-item-tag` headers; those request headers are ignored.
- `POST /ehr/{ehr_id}/contribution`: a version's `signature` and non-empty `attestations` are refused (400) rather
  than accepted, since the server keeps neither. A version's attributes are the spec's UPDATE_VERSION ones, also under
  `_type: ORIGINAL_VERSION`, where (and only where) the ORIGINAL_VERSION `uid` and `contribution` are also accepted;
  they must be a well-formed
  OBJECT_VERSION_ID and OBJECT_REF (400 otherwise) and are then not honoured: the server assigns the version uid and the
  contribution reference, so a client value is replaced, never stored or echoed. The ORIGINAL_VERSION-only
  `other_input_version_uids` is 400.
  The spec marks `lifecycle_state`, `commit_audit` and each audit's `change_type` and `committer` required; absent, they
  take the Application's defaults (lifecycle `532`, committer `DefaultCommitterName`, contribution change type `249`),
  except a version's change type, which decides the operation and is 400 when absent. A client `system_id` is
  validated, then replaced by the tenant's (the spec: "when provided, it will be validated").
- `GET /ehr/{ehr_id}` and `GET /ehr?subject_id=...` answer without `ETag` or `Last-Modified`, as their spec responses
  define none.
- The VERSIONED_COMPOSITION, VERSIONED_EHR_STATUS and REVISION_HISTORY reads (`versioned_*/{...}` and
  `.../revision_history`) answer without `ETag` or `Last-Modified` either: their spec responses (`200_VERSIONED_*`,
  `200_REVISION_HISTORY`) define only `Content-Type`. The ORIGINAL_VERSION reads (`.../version[/{version_uid}]`) carry
  both.
- A deleted ORIGINAL_VERSION (lifecycle state `523`) omits `data`, which the spec's `UMOriginalVersionOfComposition`
  schema lists as required. The RM's `ORIGINAL_VERSION.data` may be empty, and the Application contract
  (`VersionView.IsDeleted`: a deletion has no content) decides; a client must not expect `data` on a deleted version.
- `POST /query/aql`: `ehr_id` is not a body attribute (the spec's `AdhocQueryExecute` has `q`, `offset`, `fetch` and
  `query_parameters` only), so it is 400 like any unknown attribute; the spec's query docs give `ehr_id` to every
  query request as a query parameter or the `openehr-ehr-id` header, which both endpoints read.
- `GET /query/aql`: parameter values are strings (the query string has no types); `q`, `offset`, `fetch` and
  `ehr_id` cannot be AQL parameter names there. The reserved names are recognised case-insensitively, and so is a
  repeated key, because ASP.NET Core's query collection groups keys case-insensitively: `Q` is `q`, and two keys
  differing only in case are one parameter given twice (400). Binding is not: a parameter binds the `$name` it spells
  exactly (ordinal, case-sensitive), on `GET` and in `POST`'s `query_parameters` alike, so `?P=1` does not bind `$p`
  and, with the SQL Server store, a query that uses `$p` is then refused as not executable (400).
- The query `200` carries no `ETag` (the spec's `200_Query` describes one identifying the RESULT_SET; results are not
  cached or addressable).
- `PUT /ehr/{ehr_id}/ehr_status`: a new status whose `subject` another EHR of the tenant already has is 409
  (`The EHR_STATUS subject already has an EHR.`, no `ETag`, nothing committed), although `ehr_status_update` in
  `ehr-validation.openapi.yaml` (specifications-ITS-REST `9d25ea78`) lists 200, 204, 400, 404 and 412 only. The request
  is well formed and its precondition holds; it conflicts with another resource's state, which is what 409 says (and
  what `POST /ehr` and `PUT /ehr/{ehr_id}` answer for the same subject), so the server keeps it rather than folding it
  into 400 or 412.
- `_schema_version` is `1.1.0`, the implemented ITS-REST release; the spec fixes no value (its example has `1.0.0`).

## Known limitations

- **The `charset` of an XML request body is ignored.** Its encoding is the one its byte order mark or XML declaration
  names (UTF-8 by default), as `OpenEhrXml` reads streams; a `Content-Type` charset that disagrees is not refused.
- **Serialized RESULT_SETs are held while slow clients read them (F109).** A `200` from `/query/aql` is written whole
  into pooled buffers before it is sent (`AqlResultSetContent`: a cell that cannot be written fails before anything is
  sent, and the body gives `Content-Length`), and those buffers, with the executor's rows, are held until the client
  has read the response. The executor's admission limits (`OpenEhr:Storage:SqlServer:Aql:MaxConcurrentQueries` and
  `MaxConcurrentQueriesPerTenant`) cover running the query only: the lease is released when the rows are returned,
  before the answer is written. So many concurrent clients that read slowly can each hold a multiple of
  `OpenEhr:Storage:SqlServer:Aql:MaxResultBytes` (the rows and their serialized JSON) at once, bounded by the server's
  connection and request limits rather than by the AQL settings. Kestrel's minimum response data rate (by default 240
  bytes per second after a 5 second grace period) drops a reader that stalls, not one that reads just above it. Keep
  `MaxResultBytes` modest and bound connections at the server or a reverse proxy. For whole objects the buffers were
  measured at the default 8 MiB: 1.07 times the body for 100 objects of 30 KB, and about twice the body for objects just
  over 32 KB, of 64 KB, of 128 KB and of 4 MiB, because a raw value needs one contiguous span and the pool rents powers of
  two. Objects just over 64 KB alternating with tiny cells can reach about three times (an estimate). With its rows, such
  a response therefore holds about 24 MiB until it is sent, and up to about 32 MiB. Streaming the RESULT_SET, or holding
  admission until it is written, is future work; no code addresses this yet.