# Ignixa.OpenEhr.Client

A typed client for the openEHR REST API 1.1 over `HttpClient`. It covers system options, ADL 1.4 templates, EHR, EHR_STATUS, compositions, contributions, ad-hoc AQL and stored queries. RM objects travel as canonical JSON by default, or canonical XML on request (see [Formats](#formats)), using `Ignixa.OpenEhr.Serialization` and RM types from `Ignixa.OpenEhr.Rm`. The client has no reflection and no package dependencies beyond those projects.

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

`OpenEhrServiceAddress.SingleTenant(root)` targets `{root}/openehr/v1/`. `ForTenant(root, id)` targets `{root}/tenant/{id}/openehr/v1/`, the multi-tenant layout this repository's server uses. The root must be an absolute `http` or `https` URI without user info, query or fragment, and a tenant id must be positive. `SingleTenant` refuses a root with a `tenant` path segment (in any case, escaped or not): pass the root above it to `ForTenant`. `HttpClient.BaseAddress` is ignored.

Every identifier is escaped as a single path segment. Empty, `.` and `..` segments are refused, because URI normalisation would otherwise silently address a different resource.

## Authentication

The token provider runs before every request and receives the caller's cancellation token, so it can refresh or cache tokens as it sees fit. A non-null token takes precedence over `HttpClient.DefaultRequestHeaders.Authorization`. A null token adds no `Authorization` header, but it does not remove one either: an `Authorization` in `HttpClient.DefaultRequestHeaders`, or one added by a handler, is still sent. A token that is not visible ASCII (empty, or containing spaces or control characters) throws `InvalidOperationException` before anything is sent, and the token is not included in the message.

The provider's token is only sent over HTTPS. If the request URI is plain `http`, a non-null token throws `InvalidOperationException` before anything is sent, and neither the token nor the URI is in the message. A provider that returns null, or no provider, still works over HTTP. For local development or a private network such as a Docker Compose network only, pass `allowInsecureCredentialTransport: true` to send the token over HTTP anyway; anyone who can see that traffic can replay the token. The rule covers only the provider's token. An `Authorization` header set on the `HttpClient`'s default headers or by its handlers belongs to the caller and is not inspected, and redirects are left to the `HttpClient`.

## Writes, `Prefer` and versions

Each write takes an `OpenEhrReturn`. The default, `Minimal`, sends `Prefer: return=minimal`. The response's `Representation` or `Identifier` is set according to what the server actually returned, and at most one of them is set. `ETag` is unwrapped, losing its `W/` prefix and its quotes. For versioned resources it is the version uid to pass as `precedingVersionUid` on the next update, which is sent as `If-Match: "{uid}"`.

`OpenEhrCommitMetadata` fills the `openehr-version` and `openehr-audit-details` request headers. Every value is checked to be printable ASCII when it is set, so a header cannot be split or injected. For multi-version commits, use `CreateContributionAsync` with an `OpenEhrNewContribution`.

Every successful response exposes the same two headers, unparsed, as `OpenEhrVersion` and `OpenEhrAuditDetails`. Header names are case-insensitive, so `openEHR-VERSION` is read too. The legacy `openEHR-AUDIT_DETAILS` (with an underscore) is read only when `openehr-audit-details` is absent.

## Formats

RM objects are exchanged as canonical JSON unless the client is given `OpenEhrClientOptions`:

```csharp
var client = new OpenEhrClient(httpClient, address, options: new OpenEhrClientOptions
{
    Format = OpenEhrContentFormat.Xml,          // default: Json
    XmlNamespace = OpenEhrXmlNamespace.V1,      // default: V2 (http://schemas.openehr.org/v2)
});
```

An undefined `Format` or `XmlNamespace` value throws `ArgumentOutOfRangeException` when the options are created. With `Xml`:

- The EHR_STATUS of `CreateEhrAsync`, `CreateEhrWithIdAsync` and `UpdateEhrStatusAsync`, and the COMPOSITION of `CreateCompositionAsync` and `UpdateCompositionAsync`, are sent as canonical XML in the chosen namespace with `Content-Type: application/xml`.
- RM reads (EHR, EHR_STATUS, VERSIONED_EHR_STATUS, revision histories, versions, COMPOSITION, VERSIONED_COMPOSITION, CONTRIBUTION) and writes with `OpenEhrReturn.Representation` send `Accept: application/xml, application/json;q=0.1`. A server that cannot write a type as XML may answer in JSON, and the client reads it.
- Writes with `OpenEhrReturn.Identifier` or `Minimal` keep `Accept: application/json`: an identifier answer is JSON.
- The contribution commit body stays JSON. Its shape is the REST API's own, with no canonical XML form; the contribution's representation and `GetContributionAsync` follow `Format`.
- System options, the template list, AQL, stored queries and error bodies are JSON in either format. Templates are XML in either format.

XML 1.0 cannot carry every string JSON can: with `Xml`, an RM object holding a control character other than tab, line feed and carriage return, U+FFFE, U+FFFF or an unpaired surrogate makes those five writes throw `OpenEhrXmlException` before anything is sent, where JSON would send it.

Every success body is decoded by its `Content-Type` media type, whatever the client asked for: `application/json` or any `+json` type as JSON; `application/xml`, `text/xml` or any `+xml` type as canonical XML in either namespace. So a JSON-format client that receives canonical XML reads it too. XML is decoded by its byte order mark, else the `charset` parameter, else strict UTF-8, and read with DTDs refused and nothing resolved. A `charset` this runtime does not support, UTF-7 included, makes the body `UnreadableBody`. The XML reader's size budget is set to `HttpClient.MaxResponseContentBufferSize` as a backstop only: the byte limit (see [Errors](#errors)) is applied first, and no decoding of that many bytes yields more characters, so an oversize body is always `BodyTooLarge`. A body with any other or no media type, including a JSON body without a JSON media type, is `UnreadableBody`. Shapes that exist only as JSON (system options, template list, AQL result sets, stored-query definitions, identifiers) are read only from a JSON media type. `OpenEhrResponse.MediaType` is the media type actually received, lower case and without parameters, or null when there was no body or no valid `Content-Type`.

## Stored queries

A stored query is AQL the server keeps under a qualified name and a version. Definitions and executions are JSON only, in either `Format`.

```csharp
OpenEhrResponse<OpenEhrStoredQueryVersion> stored = await client.StoreQueryAsync(
    "org.example::vitals", "SELECT e/ehr_id/value FROM EHR e", version: "1.0.0");   // stored.Value.Version == "1.0.0"

OpenEhrResponse<IReadOnlyList<OpenEhrStoredQuery>> all = await client.ListStoredQueriesAsync("org.example");
OpenEhrResponse<OpenEhrStoredQuery> latest = await client.GetStoredQueryAsync("org.example::vitals", "1");   // partial version

OpenEhrResponse<OpenEhrResultSet> rows = await client.ExecuteStoredQueryAsync(
    new OpenEhrStoredQueryRequest("org.example::vitals") { Version = "1", Fetch = 20 });
```

| Call | Request |
| --- | --- |
| `StoreQueryAsync(name, aql, version?)` | `PUT definition/query/{name}[/{version}]?query_type=AQL`, body the AQL as `text/plain; charset=utf-8`, `Accept: application/json`. The success is a bodyless 200. Without a version, or with a partial one, the server assigns the next; an existing exact version is a 409 `OpenEhrApiException`. |
| `ListStoredQueriesAsync(namePattern?)` | `GET definition/query[/{pattern}]`: a JSON array of every matching version. |
| `GetStoredQueryAsync(name, version)` | `GET definition/query/{name}/{version}`: one definition. The version is required; a partial one (`1`, `1.2`) resolves to the highest match, and `OpenEhrStoredQuery.Version` is the one found. A 404 is a `Rejected` exception. |
| `ExecuteStoredQueryAsync(request)` | `POST query/{name}[/{version}]` with JSON `{"offset":..,"fetch":..,"query_parameters":{..}}` and the `openehr-ehr-id` header for `EhrId`. |
| `ExecuteStoredQueryWithGetAsync(request)` | `GET query/{name}[/{version}]` with `ehr_id`, `offset`, `fetch` and each parameter as its own query field. |

- A definition has `Name`, `Type`, `Version`, `Saved` and `Query` (`q`); all five are required, and a definition missing one, or with a `saved` that is not an RFC 3339 date-time with an explicit offset (`Z` or `±hh:mm`; a date alone or a time without an offset would take the machine's own offset), makes the whole body `UnreadableBody`. A list is checked whole.
- `OpenEhrStoredQueryRequest` mirrors `OpenEhrAqlQuery`: the same checks on `EhrId`, `Offset`, `Fetch` and `Parameters`, with the same allowed value types, and the same refusal, before anything is sent, of a GET parameter named `q`, `ehr_id`, `offset` or `fetch`. The comparison ignores case, because the server reads query keys that way. `q` is reserved here too: a stored query has no `q`, and the server refuses it on GET. The result is the same `OpenEhrResultSet`, with `Name` set.
- The server requires all three of `offset`, `fetch` and `query_parameters`, non-null, on POST. The client sends `offset` 0 when `Offset` is unset (the same as none) and `{}` when there are no parameters, but it cannot invent a `fetch`: a POST without `Fetch` throws `ArgumentException` before anything is sent. Use GET to leave paging to the server.
- A name, version or pattern is checked only as a safe single path segment: not blank, not `.` or `..`, and escaped as one segment (`org.example::vitals` is `org.example%3A%3Avitals`). The server's name and version grammar is left to the server. As route safety, executing a query named `aql` (any case) with no `Version` throws `ArgumentException` before anything is sent: `query/aql` is the server's ad-hoc AQL endpoint, so the request would run ad-hoc AQL instead of the stored query. With a version, or under a namespace (`org.example::aql`), the route is unambiguous. The definition calls have no such route, so they send the name as given. The AQL for `StoreQueryAsync` must be nonblank and valid Unicode; it is sent as strict UTF-8, never with replacement characters, and a rejected query is not quoted in the exception.
- `StoreQueryAsync` exposes the 200's `Location` as `OpenEhrResponse.Location`. `OpenEhrStoredQueryVersion.Name` and `Version` are read from it only when it, resolved against the request URI, has this client's own scheme, host and port, no query or fragment, and the path `{address}definition/query/{name}/{version}`, compared segment by segment after unescaping, with the name as requested and exactly one nonempty segment after it. Anything else, or no `Location`, leaves both `null` (the `Value` itself is never null); the raw `Location` is still there for the caller to judge.

## Errors

- A non-2xx status throws `OpenEhrApiException` with `StatusCode`, `ETag` (on 412, the current version) and whatever the body yields:
  - `ServerMessage` and `Code` from an openEHR error body;
  - `Errors` from its coded `errors` and plain `validationErrors`;
  - `UnsupportedFeature` from its top-level `unsupportedFeature` string, the name of the AQL feature a rejected query uses. It is null when the body has none or the value is not a string, and, as with `ServerMessage` and `Code`, a non-string value drops only itself.

  A body that is not openEHR JSON, or that has a string which is not valid Unicode (`unsupportedFeature` included), yields no details at all, never a partial set. `StatusCode`, `ETag` and `Reason` are kept. None of the details is in `Message` or `ToString()`.
- Error bodies depend on the write's `Prefer`. Under `return=minimal` or no `Prefer`, servers commonly answer a failed write with a status and an empty body, so a status-only exception with no `ServerMessage`, `Code` or `Errors` is ordinary and not a client fault. Sending `OpenEhrReturn.Representation` on a write may elicit the typed error body. The client does not change its `Minimal` default to get one.
- An unexpected 2xx status also throws `OpenEhrApiException`, for example a 204 from a read or a 200 from a create. So does a body that cannot be read as the expected representation, or that is labelled with a media type it cannot be read from (see [Formats](#formats)). `Reason` tells these cases apart: `Rejected`, `UnexpectedStatus` or `UnreadableBody`, plus `BodyTooLarge` below. An AQL result set is checked whole before any of it is returned: a string or property name anywhere in `meta`, `columns` or `rows` that is not valid Unicode makes it `UnreadableBody`, so the exposed `JsonElement`s never throw when read.
- `Message` contains only the method, the status and the reason. URIs, identifiers, tokens and server text can carry patient data or secrets, so they are kept out of `Message` and `ToString()`. That is why an unreadable body has no `InnerException`: the parser's message quotes the server's property names and values.
- A body is read only after the status and headers, and at most `HttpClient.MaxResponseContentBufferSize` bytes of it, whether or not `Content-Length` is sent. A longer body throws `OpenEhrApiException` with `Reason` `BodyTooLarge`, the actual `StatusCode` and `ETag`, and no error details, whatever the status. Raise the limit on the `HttpClient` to accept larger bodies.
- Transport failures (`HttpRequestException`) and cancellation propagate unchanged. `HttpClient.Timeout` covers reading the body as well as the headers, and expiring throws `TaskCanceledException` with an inner `TimeoutException`, as `HttpClient` does.
- Each call sends exactly one request, with no retries. Resilience belongs in the `HttpClient` pipeline.

## Interpretations of the specification

- `Location` is exposed on 201 Created and on the stored-query PUT's 200, the statuses where the specification defines it, and on no other. Relative values are resolved against the request URI.
- The client reads the `openehr-uri` header case-insensitively, which also covers the legacy `openEHR-uri`.
- POST AQL sends `ehr_id` as the `openehr-ehr-id` header. GET AQL sends it as a query parameter, followed by each parameter as its own query field. A parameter named `q`, `ehr_id`, `offset` or `fetch`, in any case, cannot be told apart on GET, so it is refused.
- AQL parameter values are limited to `string`, `bool`, `int`, `long`, finite `double`, `decimal` and `Guid`. These are the types with an unambiguous JSON and query-string form.
- `DeleteCompositionAsync` sends no `Prefer` header, because the response to a delete has no body.
- The template list has no filters. Contribution `uid` is left to the server.
- A template (from `GetTemplateAsync`, or an upload with `Representation`) must be a nonempty body with an XML media type: `application/xml`, `text/xml` or `+xml`. It is decoded by its byte order mark, else the `charset` parameter, else UTF-8, following RFC 7303. The `encoding` in the XML declaration is not consulted. It must also be one well-formed XML document without a DTD. Anything else, including bytes the encoding cannot decode, is `UnreadableBody`, with no parser text. The XML is returned as text.
- `UploadTemplateAsync` checks the template the same way before sending: one well-formed document, no DTD. Otherwise it throws `ArgumentException` without quoting the template, and nothing is sent. The template is sent as strict UTF-8 bytes; an `encoding` in its XML declaration does not change that.
- Bearer tokens are checked as visible ASCII rather than against the full `token68` grammar.
