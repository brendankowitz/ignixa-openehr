---
title: Client
description: A typed openEHR REST API 1.1 client over HttpClient.
---

`Ignixa.OpenEhr.Client` is a typed client for the openEHR REST API 1.1 over `HttpClient`. It covers system options,
ADL 1.4 templates (and tenant-admin template replace and delete), EHR, EHR_STATUS, compositions, the EHR directory,
contributions, item tags, ad-hoc AQL and stored queries, and the tenant-admin physical delete of an EHR or a
composition. It exchanges RM types from `Ignixa.OpenEhr.Rm` as canonical JSON, or canonical XML
on request, through `Ignixa.OpenEhr.Serialization`, uses no reflection and has no other
package dependencies. Compositions can also be read and written in the FLAT and STRUCTURED simplified formats, with Web
Templates and template examples. The repository's end-to-end tests (`test/Ignixa.OpenEhr.E2ETests`) drive the compose stack
through it; see [Getting Started](/ignixa-openehr/getting-started/).

Full reference: [Ignixa.OpenEhr.Client README](/ignixa-openehr/reference/client/).

```csharp
var client = new OpenEhrClient(
    httpClient,                                                    // typically from IHttpClientFactory; not disposed by the client
    OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org/api"), tenantId: 7),
    accessTokenProvider: ct => tokens.GetAsync(ct));               // optional

OpenEhrWriteResponse<Ehr> created = await client.CreateEhrAsync();
string ehrId = created.ETag!;

OpenEhrWriteResponse<Composition> stored = await client.CreateCompositionAsync(ehrId, composition);
string versionUid = stored.ETag!;                                  // {object_id}::{system}::{n}

OpenEhrResponse<OpenEhrResultSet> rows = await client.ExecuteAqlAsync(
    new OpenEhrAqlQuery("SELECT c/uid/value FROM EHR e CONTAINS COMPOSITION c WHERE e/ehr_id/value = $ehr")
    {
        Parameters = new Dictionary<string, object> { ["ehr"] = ehrId },
        Fetch = 20,
    });
```

:::note
The client works against any openEHR REST 1.1 server. The Ignixa openEHR server implements the endpoints it covers, with
two conditions: the AQL methods need the server's AQL endpoints enabled and its SQL Server store, and stored queries
need a store that supports them (see [Stored queries](#stored-queries)). See [REST API](/ignixa-openehr/server/rest-api/).
:::

## Operations

| Area | Methods |
| --- | --- |
| System | `GetSystemOptionsAsync` |
| Templates | `UploadTemplateAsync`, `ListTemplatesAsync`, `GetTemplateAsync` |
| EHR | `CreateEhrAsync`, `CreateEhrWithIdAsync`, `GetEhrAsync`, `GetEhrBySubjectAsync` |
| EHR_STATUS | `GetEhrStatusAsync`, `GetEhrStatusByVersionAsync`, `UpdateEhrStatusAsync`, `GetVersionedEhrStatusAsync`, `GetEhrStatusRevisionHistoryAsync`, `GetEhrStatusVersionAsync`, `GetEhrStatusVersionByIdAsync` |
| Compositions | `CreateCompositionAsync`, `GetCompositionAsync`, `UpdateCompositionAsync`, `DeleteCompositionAsync`, `GetVersionedCompositionAsync`, `GetCompositionRevisionHistoryAsync`, `GetCompositionVersionAsync`, `GetCompositionVersionByIdAsync` |
| Directory | `CreateDirectoryAsync`, `UpdateDirectoryAsync`, `DeleteDirectoryAsync`, `GetDirectoryAsync`, `GetDirectoryByVersionAsync` |
| Contributions | `CreateContributionAsync`, `GetContributionAsync` |
| Simplified formats | `GetWebTemplateAsync`, `GetTemplateExampleAsync` (canonical, or FLAT/STRUCTURED), `GetSimplifiedCompositionAsync`, `CreateSimplifiedCompositionAsync`, `UpdateSimplifiedCompositionAsync`, `CreateSimplifiedContributionAsync` |
| AQL | `ExecuteAqlAsync` (POST), `ExecuteAqlWithGetAsync` (GET) |
| Stored queries | `StoreQueryAsync`, `ListStoredQueriesAsync`, `GetStoredQueryAsync`, `ExecuteStoredQueryAsync` (POST), `ExecuteStoredQueryWithGetAsync` (GET) |
| Item tags | `ListEhrTagsAsync`, and for a composition or an EHR_STATUS `Get...TagsAsync`, `Set...TagsAsync`, `Delete...TagsAsync` |
| Template administration | `ReplaceTemplateAsync`, `DeleteTemplateAsync` |
| Physical delete (admin) | `PurgeEhrAsync`, `PurgeCompositionAsync` |

Every method takes a `CancellationToken`. Each call sends exactly one request, with no retries; put resilience in the
`HttpClient` pipeline.

Simplified writes send the template id in the `openehr-template-id` header. The client sends only printable-ASCII template
ids, because `HttpClient` refuses non-ASCII header values by default; this is a client limit, not the server's. See
[Simplified formats](/ignixa-openehr/reference/client/#simplified-formats).

## Canonical XML

RM objects travel as canonical JSON by default. Pass `OpenEhrClientOptions` to use canonical XML instead:

```csharp
var client = new OpenEhrClient(httpClient, address, options: new OpenEhrClientOptions
{
    Format = OpenEhrContentFormat.Xml,          // default: Json
    XmlNamespace = OpenEhrXmlNamespace.V1,      // default: V2 (http://schemas.openehr.org/v2)
});
```

With `Xml`, the EHR_STATUS, COMPOSITION and FOLDER bodies of creates and updates are sent as `application/xml` in the chosen
namespace, and RM reads (and writes that ask for a representation) send `Accept: application/xml, application/json;q=0.1`.
Identifier answers, system options, the template list, item tags, AQL, stored queries and error bodies stay JSON;
templates are XML in either format. Every response body is decoded by its `Content-Type`, so a server that answers in
the other format is still read, and `OpenEhrResponse.MediaType` reports what was actually received.

- A contribution's commit body stays JSON in either format.
- Writes with `OpenEhrReturn.Identifier` or `Minimal` keep `Accept: application/json`, because an identifier answer is
  JSON.
- XML 1.0 cannot hold every string JSON can. Both formats refuse an unpaired surrogate before anything is sent
  (`OpenEhrJsonException` with `Json`, `OpenEhrXmlException` with `Xml`). Only `Xml` also refuses a control character
  other than tab, line feed or carriage return, or U+FFFE or U+FFFF: the write throws `OpenEhrXmlException`, where JSON
  sends it escaped.

## Stored queries

A stored query is AQL the server keeps under a qualified name and a version. Definitions and executions are JSON in
either format.

```csharp
await client.StoreQueryAsync("org.example::vitals", "SELECT e/ehr_id/value FROM EHR e", version: "1.0.0");
OpenEhrResponse<OpenEhrStoredQuery> latest = await client.GetStoredQueryAsync("org.example::vitals", "1");   // partial version

OpenEhrResponse<OpenEhrResultSet> rows = await client.ExecuteStoredQueryAsync(
    new OpenEhrStoredQueryRequest("org.example::vitals") { Version = "1", Fetch = 20 });
```

- `StoreQueryAsync` without a version, or with a partial one, lets the server assign the next; the assigned version is
  read from the response's `Location` into `OpenEhrStoredQueryVersion`. An existing exact version is a 409.
- A partial version resolves to the highest match, for `GetStoredQueryAsync` and for execution.
- `ExecuteStoredQueryAsync` (POST) requires `Fetch`; `ExecuteStoredQueryWithGetAsync` leaves paging to the server.
  Parameters and `EhrId` are validated like those of `OpenEhrAqlQuery`.

On the Ignixa server, storing and reading definitions needs a store with stored-query support, and executing one also
needs AQL enabled with an executor. SQL Server with schema `0006` or later supports both; `InMemory` supports definitions but
does not execute AQL. See the [stored-query walkthrough](/ignixa-openehr/core-sdk/aql/#register-and-run-a-stored-query).

## Unsupported AQL features

A query the server refuses is an `OpenEhrApiException` with status 400. When the error body names the unsupported AQL
feature in its `unsupportedFeature` string, it is exposed as `OpenEhrApiException.UnsupportedFeature`; otherwise it is
null. The Ignixa server currently names no feature, so it is null on its 400s.

## Item tags

The item-tag routes tag a COMPOSITION or an EHR_STATUS and are JSON only. `Set...TagsAsync` replaces the target's whole
list (an empty list clears it) and answers 204 by default, or the stored tags with `OpenEhrReturn.Representation`.
`Delete...TagsAsync` removes every tag with exactly that key and is a 404 for a key the target does not have.
`ListEhrTagsAsync` lists an EHR's tags across targets, with optional exact `key`, `value` and `targetPath` filters; a null
or empty filter is omitted from the request. `OpenEhrReturn.Identifier` is refused with `ArgumentException` for tag
writes, because the server defines no identifier for tags.

```csharp
await client.SetCompositionTagsAsync(ehrId, versionedObjectUid,
    [new OpenEhrItemTagUpdate("follow-up", value: "check BP", targetPath: "/content[1]/name/value")]);
OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> tags = await client.ListEhrTagsAsync(ehrId, key: "follow-up");
```

A versioned object uid and a version uid address separate tag lists. A server without item-tag storage answers 501.

## Template administration

`ReplaceTemplateAsync(templateId, templateXml)` and `DeleteTemplateAsync(templateId)` call the Ignixa tenant-admin routes
`PUT` and `DELETE {root}/tenant/{tenantId}/admin/definition/template/adl1.4/{template_id}`. They need an address from
`OpenEhrServiceAddress.ForTenant` and a caller who is an administrator of the tenant; 401 and 403 are `Rejected`
exceptions. Both answer the template's `OpenEhrTemplateMetadata`. Replacing or deleting a template that stored
compositions use is a 409; an identical replace is a no-op.

## Directory

An EHR has one versioned directory, a FOLDER tree. `CreateDirectoryAsync` creates it (a second create is a 409, even
after a deletion), `UpdateDirectoryAsync` commits a new version with `If-Match`, and `DeleteDirectoryAsync` records a
deletion version. Passing the deletion version's uid (its `ETag`) to `UpdateDirectoryAsync` restores the directory.
`GetDirectoryAsync(ehrId, path?, versionAtTime?)` reads the latest version, or the one current at a time, and its
`Value` is null on the 204 the server answers when the selected version is a deletion. `GetDirectoryByVersionAsync`
reads one exact version; a deleted one is a 404. FOLDERs travel as canonical JSON or, with `Format = Xml`, canonical XML.

```csharp
OpenEhrWriteResponse<Folder> created = await client.CreateDirectoryAsync(ehrId, root);
OpenEhrResponse<Folder?> sub = await client.GetDirectoryAsync(ehrId, path: "Encounters/2024");
OpenEhrWriteResponse<Folder> updated = await client.UpdateDirectoryAsync(ehrId, created.ETag!, root);
```

The `path` is sent verbatim as one escaped `path` query value and the server owns its grammar and limits; a null or empty
path selects the root. A stale `If-Match` is a 412 whose `OpenEhrApiException.ETag` is the latest version.

### Directory by contribution

A contribution can also create, update or delete the directory, alone or with compositions. A version whose data is a
FOLDER creates it (change type 249, no preceding version) or updates it (250, 251 or 252, with the directory's latest
version uid as the preceding version; after a deletion this restores it). A delete (523) may carry the FOLDER or no data:
`OpenEhrUpdateVersion.Delete(precedingVersionUid, lifecycleState, commitAudit)` builds one without data, and the
preceding version's stored kind then decides whether the directory or a composition is deleted. A contribution may hold
at most one FOLDER version: a second is an `ArgumentException` for `versions`, thrown by the `OpenEhrNewContribution`
constructor before anything is sent, with the server's own text. A delete without data that turns out to target the
directory can only be recognized by the server, which still answers 400 for a second directory change. The server
answers 501 when its storage has no directory support, and 409 when a FOLDER creation meets an EHR that already has a
directory, even a deleted one. The commit body stays JSON.

The change type and lifecycle state codes of a delete without data sit in RM objects the caller still owns, so they are
checked again when the contribution is written: a code changed after `Delete` is an `ArgumentException` (parameter
`contribution`) before anything is sent. `OpenEhrNewContribution.Versions` is a read-only snapshot of the versions
checked by the constructor.

## Physical delete (admin)

Both shipped stores support physical delete: `InMemory` and `SqlServer` (from schema `0008`). Both need a current
[purge key](/ignixa-openehr/server/configuration/#purge-keys). SQL Server keeps audit tombstones across restarts;
`InMemory` does not.

`PurgeEhrAsync(ehrId, reason?)` and `PurgeCompositionAsync(ehrId, versionedObjectUid, reason?)` call the Ignixa
tenant-admin routes `DELETE {root}/tenant/{tenantId}/admin/ehr/{ehr_id}` and `.../composition/{uid}`, which remove the
data and its version history from the live store. See the [limits of physical delete](/ignixa-openehr/server/rest-api/#what-physical-delete-removes).
The `OpenEhrPurgeReason` is `GdprErasure` (the default) or
`AdministrativeCorrection`, and is always sent. They need an address from `OpenEhrServiceAddress.ForTenant` and an
administrator of the tenant whose token carries an `oid` or `sub`; 403 covers a caller without either. `ehrId` must be the
EHR's UUID in its canonical hyphenated form, and a composition uid must be one too, not a version uid; anything else is
an `ArgumentException` before anything is sent. This also keeps `all` out: the server's bulk route
`DELETE .../admin/ehr/all` is not reachable through the client. The only success is 204; 404, 409 (a pending ingestion
receipt or a purge over the synchronous limit) and 501 (current purge key unavailable, or unsupported storage capability)
are `Rejected` exceptions. There is no undo or bulk method. If a transport failure leaves the outcome unknown, retrying
a completed purge returns 204 while its tombstone is retained.

## Addressing

| Factory | Base address |
| --- | --- |
| `OpenEhrServiceAddress.SingleTenant(root)` | `{root}/openehr/v1/` |
| `OpenEhrServiceAddress.ForTenant(root, tenantId)` | `{root}/tenant/{tenantId}/openehr/v1/`, the layout this server uses |

The root must be an absolute `http` or `https` URI without user info, query or fragment, and a tenant id must be
positive. `HttpClient.BaseAddress` is ignored. Every identifier is escaped as a single path segment.

## Authentication

The optional token provider runs before every request. Its token is sent as a bearer token only over HTTPS: over plain
`http` a non-null token throws `InvalidOperationException` before anything is sent. For local development or a private
network only, `allowInsecureCredentialTransport: true` sends it over HTTP anyway. Headers set on the `HttpClient` itself
are the caller's and are not inspected.

## Writes, `Prefer` and versions

- Each write except `DeleteCompositionAsync` and `DeleteDirectoryAsync` takes an `OpenEhrReturn`: `Minimal` (the default,
  `Prefer: return=minimal`), `Representation` or `Identifier`. The two deletes take no preference and send no
  `Prefer` header, because the response to a delete has no body.
- `ETag` is unwrapped (no `W/` prefix or quotes). For versioned resources it is the version uid to pass as
  `precedingVersionUid` on the next update, which is sent as `If-Match`.
- `OpenEhrCommitMetadata` fills the `openehr-version` and `openehr-audit-details` request headers. For multi-version
  commits, use `CreateContributionAsync` with an `OpenEhrNewContribution`.
- Responses expose the same two headers unparsed as `OpenEhrVersion` and `OpenEhrAuditDetails`; the legacy
  `openEHR-AUDIT_DETAILS` name is read when the new one is absent.
- `Location` is exposed on 201 Created and on the stored-query PUT's 200.

## Errors

Once response headers arrive, the client reads the body (bounded by `HttpClient.MaxResponseContentBufferSize`) and then
checks the response in this order. The first failing check throws `OpenEhrApiException` with `StatusCode`, `ETag` (on
412, the current version) and a `Reason`:

| Order | `OpenEhrFailureReason` | Meaning |
| --- | --- | --- |
| 1 | `BodyTooLarge` | The body exceeds `HttpClient.MaxResponseContentBufferSize`, whatever the status. No error details are read. |
| 2 | `Rejected` | Any other non-2xx status. `ServerMessage`, `Code`, `Errors` and `UnsupportedFeature` are filled from an openEHR error body when there is one. |
| 3 | `UnexpectedStatus` | A 2xx status the request does not allow, such as 204 to a read. |
| 4 | `UnreadableBody` | The body is not the expected representation. |

The exception `Message` contains only the method, status and reason. URIs, identifiers, tokens and server text are kept
out of it because they can carry patient data or secrets.

Failures without a usable response are not `OpenEhrApiException`:

- **Transport.** A failure to send, or to get headers, is the `HttpRequestException` from `HttpClient`. A body that fails
  mid-read is wrapped as an `HttpRequestException` too, as `HttpClient` reports it when it buffers.
- **Cancellation.** Cancelling the caller's token throws `OperationCanceledException`.
- **Timeout.** `HttpClient.Timeout` covers the body as well as the headers. Expiring throws `TaskCanceledException` with
  an inner `TimeoutException`, as `HttpClient` does.
