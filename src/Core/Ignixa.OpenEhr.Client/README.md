# Ignixa.OpenEhr.Client

A typed client for the openEHR REST API 1.1 over `HttpClient`. It covers system options, ADL 1.4 templates, EHR, EHR_STATUS, compositions, contributions and ad-hoc AQL. Requests and responses use canonical JSON from `Ignixa.OpenEhr.Serialization` and RM types from `Ignixa.OpenEhr.Rm`. The client has no reflection and no package dependencies beyond those projects.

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

## Address

`OpenEhrServiceAddress.SingleTenant(root)` targets `{root}/openehr/v1/`. `ForTenant(root, id)` targets `{root}/tenant/{id}/openehr/v1/`, the multi-tenant layout this repository's server uses. The root must be an absolute `http` or `https` URI without user info, query or fragment, and a tenant id must be positive. `HttpClient.BaseAddress` is ignored.

Every identifier is escaped as a single path segment. Empty, `.` and `..` segments are refused, because URI normalisation would otherwise silently address a different resource.

## Authentication

The token provider runs before every request and receives the caller's cancellation token, so it can refresh or cache tokens as it sees fit. A null token sends no `Authorization` header. A token that is not visible ASCII (empty, or containing spaces or control characters) throws `InvalidOperationException` before anything is sent, and the token is not included in the message.

## Writes, `Prefer` and versions

Each write takes an `OpenEhrReturn`. The default, `Minimal`, sends `Prefer: return=minimal`. The response's `Representation` or `Identifier` is set according to what the server actually returned, and at most one of them is set. `ETag` is unwrapped, losing its `W/` prefix and its quotes. For versioned resources it is the version uid to pass as `precedingVersionUid` on the next update, which is sent as `If-Match: "{uid}"`.

`OpenEhrCommitMetadata` fills the `openehr-version` and `openehr-audit-details` headers. Every value is checked to be printable ASCII when it is set, so a header cannot be split or injected. For multi-version commits, use `CreateContributionAsync` with an `OpenEhrNewContribution`.

## Errors

- A non-2xx status throws `OpenEhrApiException` with `StatusCode`, `ETag` (on 412, the current version) and whatever the body yields:
  - `ServerMessage` and `Code` from an openEHR error body;
  - `Errors` from its coded `errors` and plain `validationErrors`.

  A body that is not openEHR JSON yields no details.
- An unexpected 2xx status also throws `OpenEhrApiException`, for example a 204 from a read or a 200 from a create. So does a body that does not parse; in that case the parse failure is the `InnerException`.
- `Message` contains only the method and status. URIs, identifiers, tokens and server text can carry patient data or secrets, so they are kept out of `Message` and `ToString()`.
- Transport failures (`HttpRequestException`) and cancellation propagate unchanged.
- Each call sends exactly one request, with no retries. Resilience belongs in the `HttpClient` pipeline.

## Interpretations of the specification

- `Location` is exposed only on 201 Created, the one status where the specification defines it. Relative values are resolved against the request URI.
- The client reads only the `openehr-uri` metadata header (matched case-insensitively), not the older spellings.
- POST AQL sends `ehr_id` as the `openehr-ehr-id` header. GET AQL sends it as a query parameter, followed by each parameter as its own query field. A parameter named `q`, `ehr_id`, `offset` or `fetch` cannot be told apart on GET, so it is refused.
- AQL parameter values are limited to `string`, `bool`, `int`, `long`, finite `double`, `decimal` and `Guid`. These are the types with an unambiguous JSON and query-string form.
- `DeleteCompositionAsync` sends no `Prefer` header, because the response to a delete has no body.
- The template list has no filters. Contribution `uid` is left to the server.
- Bearer tokens are checked as visible ASCII rather than against the full `token68` grammar.
