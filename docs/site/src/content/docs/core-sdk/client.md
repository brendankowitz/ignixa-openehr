---
title: Client
description: A typed openEHR REST API 1.1 client over HttpClient.
---

`Ignixa.OpenEhr.Client` is a typed client for the openEHR REST API 1.1 over `HttpClient`. It covers system options,
ADL 1.4 templates, EHR, EHR_STATUS, compositions, contributions and ad-hoc AQL. It exchanges RM types from
`Ignixa.OpenEhr.Rm` as canonical JSON through `Ignixa.OpenEhr.Serialization`, uses no reflection and has no other
package dependencies. The repository's end-to-end tests (`test/Ignixa.OpenEhr.E2ETests`) drive the compose stack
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
The client works against any openEHR REST 1.1 server. The Ignixa openEHR server implements every endpoint it covers;
the AQL methods need the server's AQL endpoints enabled and its SQL Server store. See
[REST API](/ignixa-openehr/server/rest-api/).
:::

## Operations

| Area | Methods |
| --- | --- |
| System | `GetSystemOptionsAsync` |
| Templates | `UploadTemplateAsync`, `ListTemplatesAsync`, `GetTemplateAsync` |
| EHR | `CreateEhrAsync`, `CreateEhrWithIdAsync`, `GetEhrAsync`, `GetEhrBySubjectAsync` |
| EHR_STATUS | `GetEhrStatusAsync`, `GetEhrStatusByVersionAsync`, `UpdateEhrStatusAsync`, `GetVersionedEhrStatusAsync`, `GetEhrStatusRevisionHistoryAsync`, `GetEhrStatusVersionAsync`, `GetEhrStatusVersionByIdAsync` |
| Compositions | `CreateCompositionAsync`, `GetCompositionAsync`, `UpdateCompositionAsync`, `DeleteCompositionAsync`, `GetVersionedCompositionAsync`, `GetCompositionRevisionHistoryAsync`, `GetCompositionVersionAsync`, `GetCompositionVersionByIdAsync` |
| Contributions | `CreateContributionAsync`, `GetContributionAsync` |
| AQL | `ExecuteAqlAsync` (POST), `ExecuteAqlWithGetAsync` (GET) |

Every method takes a `CancellationToken`. Each call sends exactly one request, with no retries; put resilience in the
`HttpClient` pipeline.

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

- Each write except `DeleteCompositionAsync` takes an `OpenEhrReturn`: `Minimal` (the default,
  `Prefer: return=minimal`), `Representation` or `Identifier`. `DeleteCompositionAsync` takes no preference and sends no
  `Prefer` header, because the response to a delete has no body.
- `ETag` is unwrapped (no `W/` prefix or quotes). For versioned resources it is the version uid to pass as
  `precedingVersionUid` on the next update, which is sent as `If-Match`.
- `OpenEhrCommitMetadata` fills the `openehr-version` and `openehr-audit-details` request headers. For multi-version
  commits, use `CreateContributionAsync` with an `OpenEhrNewContribution`.
- Responses expose the same two headers unparsed as `OpenEhrVersion` and `OpenEhrAuditDetails`; the legacy
  `openEHR-AUDIT_DETAILS` name is read when the new one is absent.
- `Location` is exposed only on 201 Created.

## Errors

Once response headers arrive, the client reads the body (bounded by `HttpClient.MaxResponseContentBufferSize`) and then
checks the response in this order. The first failing check throws `OpenEhrApiException` with `StatusCode`, `ETag` (on
412, the current version) and a `Reason`:

| Order | `OpenEhrFailureReason` | Meaning |
| --- | --- | --- |
| 1 | `BodyTooLarge` | The body exceeds `HttpClient.MaxResponseContentBufferSize`, whatever the status. No error details are read. |
| 2 | `Rejected` | Any other non-2xx status. `ServerMessage`, `Code` and `Errors` are filled from an openEHR error body when there is one. |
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
