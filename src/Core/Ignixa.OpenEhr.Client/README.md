# Ignixa.OpenEhr.Client

A typed client for the openEHR REST API 1.1 over `HttpClient`. It covers system options, ADL 1.4 templates (and tenant-admin template replace and delete), EHR, EHR_STATUS, compositions, the EHR directory, contributions, item tags, ad-hoc AQL and stored queries, and the tenant-admin physical delete of an EHR or a composition. RM objects travel as canonical JSON by default, or canonical XML on request (see [Formats](#formats)), using `Ignixa.OpenEhr.Serialization` and RM types from `Ignixa.OpenEhr.Rm`; compositions can also be read and written in the FLAT and STRUCTURED simplified formats, with Web Templates and template examples (see [Simplified formats](#simplified-formats)). The client has no reflection and no package dependencies beyond those projects.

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

`OpenEhrServiceAddress.SingleTenant(root)` targets `{root}/openehr/v1/`. `ForTenant(root, id)` targets `{root}/tenant/{id}/openehr/v1/`, the multi-tenant layout this repository's server uses. The root must be an absolute `http` or `https` URI without user info, query or fragment, and a tenant id must be positive. `SingleTenant` refuses a root with a `tenant` path segment (in any case, escaped or not, with an encoded slash or backslash, `%2F` or `%5C`, counting as a separator): pass the root above it to `ForTenant`. `HttpClient.BaseAddress` is ignored. The tenant-admin routes are `{root}/tenant/{id}/admin/...`, beside the openEHR base, so only a `ForTenant` address can reach them (see [Template administration](#template-administration) and [Physical delete (admin)](#physical-delete-admin)).

Every identifier is escaped as a single path segment. Empty, `.` and `..` segments are refused, because URI normalisation would otherwise silently address a different resource. Unicode is checked everywhere text leaves the client, not only in identifiers. Every identifier, query value and parameter is refused with an `ArgumentException` when it holds an unpaired surrogate, because escaping or the JSON writer would send U+FFFD, a different identifier or value. That covers each path segment, the ad-hoc AQL text, a parameter name or string parameter value (GET and POST, ad-hoc and stored), the `subjectId` and `subjectNamespace` of `GetEhrBySubjectAsync`, and the `SystemId` of an `OpenEhrUpdateAudit` (refused when it is set, with the parameter name `value`, so no audit holding one exists to send); an `EhrId` is held to visible ASCII, which already excludes one. The exception names the parameter (`query` for an ad-hoc query, `request` for a stored one, the method's own parameter otherwise), has fixed text that never quotes the value, and is thrown before anything is sent.

## Authentication

The token provider runs before every request and receives the caller's cancellation token, so it can refresh or cache tokens as it sees fit. A non-null token takes precedence over `HttpClient.DefaultRequestHeaders.Authorization`. A null token adds no `Authorization` header, but it does not remove one either: an `Authorization` in `HttpClient.DefaultRequestHeaders`, or one added by a handler, is still sent. A token that is not visible ASCII (empty, or containing spaces or control characters) throws `InvalidOperationException` before anything is sent, and the token is not included in the message.

The provider's token is only sent over HTTPS. If the request URI is plain `http`, a non-null token throws `InvalidOperationException` before anything is sent, and neither the token nor the URI is in the message. A provider that returns null, or no provider, still works over HTTP. For local development or a private network such as a Docker Compose network only, pass `allowInsecureCredentialTransport: true` to send the token over HTTP anyway; anyone who can see that traffic can replay the token. The rule covers only the provider's token. An `Authorization` header set on the `HttpClient`'s default headers or by its handlers belongs to the caller and is not inspected, and redirects are left to the `HttpClient`.

The check looks at the request URI the client builds, before any handler runs. A handler that sends the request on over plain `http` (one that rewrites the URI for a sidecar, a service mesh or a test server, or follows a redirect itself) must remove the `Authorization` header first, or the token crosses that hop in the clear; the client cannot see that it happened.

## Dependency injection

Register the address, and the typed client resolves:

```csharp
services.AddSingleton(OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org/api"), tenantId: 7));
services.AddSingleton<Func<CancellationToken, ValueTask<string?>>>(ct => tokens.GetAsync(ct));   // optional
services.AddHttpClient<OpenEhrClient>();
```

A registered `OpenEhrClientOptions` is used too. `allowInsecureCredentialTransport` stays `false`; to set it, build the client in an `AddTypedClient` factory.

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

- The EHR_STATUS of `CreateEhrAsync`, `CreateEhrWithIdAsync` and `UpdateEhrStatusAsync`, the COMPOSITION of `CreateCompositionAsync` and `UpdateCompositionAsync`, and the FOLDER of `CreateDirectoryAsync` and `UpdateDirectoryAsync`, are sent as canonical XML in the chosen namespace with `Content-Type: application/xml`. The body is UTF-8 and its own XML declaration says `utf-8`, so no `charset` is needed (the server reads an RM XML body by its declaration, not by a `charset`).
- RM reads (EHR, EHR_STATUS, VERSIONED_EHR_STATUS, revision histories, versions, COMPOSITION, VERSIONED_COMPOSITION, FOLDER, CONTRIBUTION) and writes with `OpenEhrReturn.Representation` send `Accept: application/xml, application/json;q=0.1`. A server that cannot write a type as XML may answer in JSON, and the client reads it.
- Writes with `OpenEhrReturn.Identifier` or `Minimal` keep `Accept: application/json`: an identifier answer is JSON.
- The contribution commit body stays JSON. Its shape is the REST API's own, with no canonical XML form; the contribution's representation and `GetContributionAsync` follow `Format`.
- System options, the template list, item tags, template replace and delete responses, AQL, stored queries and error bodies are JSON in either format. Templates are XML in either format.

XML 1.0 cannot carry every string JSON can. Both formats refuse an unpaired surrogate before anything is sent (`OpenEhrJsonException` with `Json`, `OpenEhrXmlException` with `Xml`), because it has no faithful UTF-8 or XML form. Only `Xml` also refuses a control character other than tab, line feed and carriage return, or U+FFFE or U+FFFF: with `Xml`, an RM object holding one makes those seven writes throw `OpenEhrXmlException`, where JSON sends it escaped (U+0001 as `\u0001`).

Every success body is decoded by its `Content-Type` media type, whatever the client asked for: `application/json` or any `+json` type as JSON; `application/xml`, `text/xml` or any `+xml` type as canonical XML in either namespace. So a JSON-format client that receives canonical XML reads it too. XML is decoded by its byte order mark, else the `charset` parameter, else strict UTF-8, and read with DTDs refused and nothing resolved. A `charset` this runtime does not support, UTF-7 included, makes the body `UnreadableBody`. The XML reader's size budget is set to `HttpClient.MaxResponseContentBufferSize` as a backstop only: the byte limit (see [Errors](#errors)) is applied first, and no decoding of that many bytes yields more characters, so an oversize body is always `BodyTooLarge`. A body with any other or no media type, including a JSON body without a JSON media type, is `UnreadableBody`. Shapes that exist only as JSON (system options, template list, AQL result sets, stored-query definitions, identifiers) are read only from a JSON media type. `OpenEhrResponse.MediaType` is the media type actually received, lower case and without parameters, or null when there was no body or no valid `Content-Type`.

## Simplified formats

Compositions can also travel in the two simplified data template formats, FLAT (`application/openehr.wt.flat+json`) and STRUCTURED (`application/openehr.wt.structured+json`), read and written against a template's Web Template. The server converts them to and from canonical compositions; the client never interprets their keys or values.

```csharp
OpenEhrResponse<JsonElement> webTemplate = await client.GetWebTemplateAsync("Vital Signs.v1");
OpenEhrResponse<OpenEhrSimplifiedComposition> example = await client.GetTemplateExampleAsync("Vital Signs.v1", OpenEhrSimplifiedFormat.Flat);

var flat = OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, json);
OpenEhrWriteResponse<OpenEhrSimplifiedComposition> created = await client.CreateSimplifiedCompositionAsync(ehrId, "Vital Signs.v1", flat);
OpenEhrResponse<OpenEhrSimplifiedComposition?> read = await client.GetSimplifiedCompositionAsync(ehrId, created.ETag!, OpenEhrSimplifiedFormat.Structured);
```

| Call | Request |
| --- | --- |
| `GetWebTemplateAsync(templateId)` | `GET definition/template/adl1.4/{template_id}` with `Accept: application/openehr.wt+json`. 200 with the Web Template as a `JsonElement` object; 404 unknown template, 422 a template the server cannot express as a Web Template. |
| `GetTemplateExampleAsync(templateId)` | `GET definition/template/adl1.4/{template_id}/example`: a generated example COMPOSITION, not stored, in canonical JSON or, with `Format = Xml`, canonical XML, like every RM read. |
| `GetTemplateExampleAsync(templateId, format)` | The same route with the simplified format's `Accept`, returning an `OpenEhrSimplifiedComposition`. |
| `GetSimplifiedCompositionAsync(ehrId, uidBasedId, format, versionAtTime?)` | `GET ehr/{ehr_id}/composition/{uid_based_id}[?version_at_time=]` with the format's `Accept`. 200, or 204 for a deleted version, when `Value` is null. |
| `CreateSimplifiedCompositionAsync(ehrId, templateId, composition, commit?, returnPreference?)` | `POST ehr/{ehr_id}/composition`, body the snapshot's bytes with the format's `Content-Type`, and `openehr-template-id: {templateId}`. 201. |
| `UpdateSimplifiedCompositionAsync(ehrId, versionedObjectUid, precedingVersionUid, templateId, composition, commit?, returnPreference?)` | `PUT ehr/{ehr_id}/composition/{versioned_object_uid}` with `If-Match: "{precedingVersionUid}"`, as for the create. 204 under `Minimal`, 200 otherwise; a stale `If-Match` is a 412 whose `ETag` is the latest version. |
| `CreateSimplifiedContributionAsync(ehrId, templateId, contribution, returnPreference?)` | `POST ehr/{ehr_id}/contribution` with the contribution's format as `Content-Type` and one `openehr-template-id`. 201. |

- **`OpenEhrSimplifiedComposition`** is an immutable snapshot of the composition's UTF-8 JSON and its `Format`. Make one with `FromJson(format, string)` or `FromUtf8Json(format, bytes)`; read it with `ToJsonString()` or `ToJsonElement()` (a new detached element each call). The text is sent byte for byte as given (white space, escapes and property order included) and a later change to the caller's string or buffer cannot reach it. Creation refuses, with an `ArgumentException` (`json` or `utf8Json`) with fixed text that never quotes the JSON, anything but one well-formed JSON object in valid UTF-8, without comments, trailing commas or a byte order mark, nested at most 128 levels deep (the server's limit), whose strings and property names are all valid Unicode (no unpaired surrogate, typed or escaped). Duplicate properties are kept, because the server refuses them with a reason. An undefined `OpenEhrSimplifiedFormat` is an `ArgumentOutOfRangeException` (`format`) on every call that takes one, before anything is sent.
- **Media types.** Reads send the format's media type as `Accept` and read the body only from that exact media type (parameters such as `charset` aside), with the same object, depth and Unicode checks; canonical JSON, the other simplified format, a non-object or a malformed body is `UnreadableBody`. The Web Template is read only from `application/openehr.wt+json`, as one JSON object with the same UTF-8 and Unicode checks, so its `JsonElement` never throws when read; its depth limit is the server's own for a Web Template, 520 JSON levels (two for each of at most 256 tree levels, plus 8; the default 128 tree levels take about 264), not the 128 of a simplified composition. Writes ask for a representation in the format that was sent, whatever `Format` says, and keep `Accept: application/json` for `Minimal` and `Identifier`. A simplified write's answer is read as what `Prefer` asked for, from that answer's exact media type: a `Representation` only from the sent format's own media type, an `Identifier` only from `application/json` (not another `+json` type, and not the simplified type), and anything else is `UnreadableBody`. `Minimal` expects no body; one the server sends anyway is read as either answer, from those same exact types only. The canonical writes, including `CreateSimplifiedContributionAsync` whose answer is a canonical CONTRIBUTION, read their answers by shape. The example sends no `type` or `detail_level`: the server's defaults (`input`, `required`) are the only values it supports.
- **Template id.** Simplified writes name their template in the `openehr-template-id` header, which the server requires exactly once. Only that name is sent, never the deprecated alias `openEHR-TEMPLATE_ID`, since the server refuses both names together. The client refuses before anything is sent, with an `ArgumentException` for `templateId` with fixed text that does not quote the id, an id the server would refuse with its one 400 (`Supply exactly one valid openehr-template-id header value.`): blank, `.` or `..`, or holding a comma (intermediaries join repeated header values with commas, so the server cannot tell one from a list), `/`, `\` or a control character. It also refuses leading or trailing white space, which HTTP strips in transit, so the server would read another id. Interior spaces are sent as given. The server checks the length against its configured limit (256 UTF-8 bytes by default), so the client does not.
- **Non-ASCII template ids are a client limit.** The server accepts a UTF-8 template id in the header, but `HttpClient` refuses non-ASCII header values by default (unless the caller configures `SocketsHttpHandler.RequestHeaderEncodingSelector`), so this client sends only printable-ASCII template ids and refuses others with a distinct `ArgumentException` before anything is sent. Write compositions of such a template as canonical JSON or XML. Reads take the template id as a path segment (`GetWebTemplateAsync`, `GetTemplateExampleAsync`), escaped with the usual rules, so any valid Unicode id can be read.
- **Outcomes.** A body the format cannot read (malformed field names, an unknown field, a duplicate field) is a 400 with the message `The request is not valid.`, and one the template refuses (a missing required field, a wrong value) a 422 with the message `The request content is not acceptable openEHR content.` (400 for a contribution). Each reason is one item of `OpenEhrApiException.Errors`: a fixed sentence ending with the format's code in parentheses, such as `A field the template requires is missing. (missing-required)`, prefixed with `versions[i]: ` in a contribution. The item's `Code` is the HTTP status (`"400"` or `"422"`), not the format's code. **A 406 on a create, update or contribution means nothing was committed**: either the `Accept` could not be met before the request was handled (the message names the media types the endpoint produces) or the composition could not be represented as asked (the generic message `The requested media type is not supported.`). Neither has items in `Errors`. All are `Rejected`, and as always the server's text is never in `Message`.
- **Simplified contributions.** `OpenEhrNewSimplifiedContribution(format, versions, audit)` has one format and is sent with one template id: every composition is read against it. Its `Versions` is a read-only snapshot. Each `OpenEhrSimplifiedVersion` carries a composition (`new OpenEhrSimplifiedVersion(composition, lifecycle, audit)`, with `PrecedingVersionUid` for an update) or, made with `OpenEhrSimplifiedVersion.Delete(precedingVersionUid, lifecycle, audit)`, no data. Every simplified version requires a lifecycle state and a committer (through the commit audit), as the canonical contribution API does, although this server would default them: the RM makes `ORIGINAL_VERSION.lifecycle_state` and `AUDIT_DETAILS.committer` mandatory. A version whose composition is in another format than the contribution's is refused by the constructor (`ArgumentException` for `versions`), because the request has one `Content-Type`. A delete requires change type and lifecycle state 523 in the `openehr` terminology, at construction and again when the contribution is written, as `OpenEhrUpdateVersion.Delete` does (see [Directory by contribution](#directory-by-contribution)). The envelope is the canonical `NewContribution` JSON with each composition's JSON embedded as `data`, as JSON, not as a string. The contribution holds compositions only: a delete whose preceding version is the EHR's directory is the server's 400, which the client cannot know locally. `contribution_create` lists no 422, so a composition the format or template refuses is a 400 too, its errors prefixed with `versions[i]`. The response is the CONTRIBUTION's version references, which follow `Format` like `CreateContributionAsync`'s.
- **Warnings.** The server may send the non-standard `OpenEhr-Sdt-Warnings` header (`code=count` pairs, at most 14) on a successful simplified write, a FLAT or STRUCTURED read, a Web Template read or an example. Every response exposes it as `OpenEhrResponse.SdtWarnings`, null when it is absent: `Warnings` lists the `OpenEhrSdtWarning(Code, Count)` pairs in the order received, and `GetCount(code)` sums the counts of a code (0 when absent). `OpenEhrSdtWarningCodes` names the codes the server knows, including `other` for warnings it does not; an unknown code is kept verbatim. The header is advisory and read tolerantly: a pair without `=`, with an empty or non-token code, or with a count that is not a non-negative integer that fits a `long` is skipped, only pairs ending within the first 4,096 characters are read and at most 64 are kept (parsing bounds: repeated header lines are joined into one comma-separated value first, and the joined value is bounded by the HTTP handler's response-header limit (`MaxResponseHeadersLength`, 64 KiB by default for `SocketsHttpHandler`)), and nothing in it ever fails a response or appears in an exception. A header with no readable pair gives an empty `Warnings`, not null.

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
| `ExecuteStoredQueryWithGetAsync(request)` | `GET query/{name}[/{version}]` with `ehr_id`, `offset`, `fetch` and each parameter as its own query field. A parameter with an empty name, or two whose names differ only by case, throws `ArgumentException` (parameter `request`) before anything is sent; see below. |

- A definition has `Name`, `Type`, `Version`, `Saved` and `Query` (`q`); all five are required, and a definition missing one, or with a `saved` that is not an RFC 3339 date-time with an explicit offset (`Z` or `±hh:mm`; a date alone or a time without an offset would take the machine's own offset), makes the whole body `UnreadableBody`. A list is checked whole.
- `OpenEhrStoredQueryRequest` mirrors `OpenEhrAqlQuery`: the same checks on `EhrId`, `Offset`, `Fetch` and `Parameters`, with the same allowed value types, and the same refusals, before anything is sent, of a GET parameter named `q`, `ehr_id`, `offset` or `fetch`, of a GET parameter with an empty name, and of two GET parameters whose names differ only by case (`a` and `A`). The comparisons ignore case, because the server reads query keys that way and combines equal ones, which it refuses; the refusal is an `ArgumentException` for the `request` parameter with fixed text. `q` is reserved here too: a stored query has no `q`, and the server refuses it on GET. POST keeps parameter names case-sensitive, as the server reads them as distinct JSON members, so `a` and `A` are both sent; an empty name is refused on POST as well, because the server refuses it there. The result is the same `OpenEhrResultSet`, with `Name` set.
- The server requires all three of `offset`, `fetch` and `query_parameters`, non-null, on POST. The client sends `offset` 0 when `Offset` is unset (the same as none) and `{}` when there are no parameters, but it cannot invent a `fetch`: a POST without `Fetch` throws `ArgumentException` before anything is sent. Use GET to leave paging to the server.
- A name, version or pattern is checked only as a safe single path segment: not blank, not `.` or `..`, valid Unicode (no unpaired surrogate), and escaped as one segment (`org.example::vitals` is `org.example%3A%3Avitals`). The server's name and version grammar is left to the server. As route safety, executing a query named `aql` (any case) with no `Version` throws `ArgumentException` before anything is sent: `query/aql` is the server's ad-hoc AQL endpoint, so the request would run ad-hoc AQL instead of the stored query. With a version the route is unambiguous. The Ignixa server refuses a query name `aql` in any namespace, so a stored query of that name cannot exist there; this rule only keeps the client off the ad-hoc route. The definition calls have no such route, so they send the name as given. The AQL for `StoreQueryAsync` must be nonblank and valid Unicode; it is sent as strict UTF-8, never with replacement characters, and a rejected query is not quoted in the exception.
- `StoreQueryAsync` exposes the 200's `Location` as `OpenEhrResponse.Location`. `OpenEhrStoredQueryVersion.Name` and `Version` are read from it only when it, resolved against the request URI, has this client's own scheme, host and port, no query or fragment, and the path `{address}definition/query/{name}/{version}`, compared segment by segment after unescaping, with the name as requested and exactly one nonempty segment after it. Anything else, or no `Location`, leaves both `null` (the `Value` itself is never null); the raw `Location` is still there for the caller to judge.

## Directory

An EHR has one versioned directory: a FOLDER tree, read and written as canonical JSON or, with `Format = Xml`, canonical XML (see [Formats](#formats)). The routes are `ehr/{ehr_id}/directory` under the openEHR base.

```csharp
OpenEhrWriteResponse<Folder> created = await client.CreateDirectoryAsync(ehrId, root);
OpenEhrResponse<Folder?> sub = await client.GetDirectoryAsync(ehrId, path: "Encounters/2024");
OpenEhrWriteResponse<Folder> updated = await client.UpdateDirectoryAsync(ehrId, created.ETag!, root);
OpenEhrResponse deleted = await client.DeleteDirectoryAsync(ehrId, updated.ETag!);
await client.UpdateDirectoryAsync(ehrId, deleted.ETag!, root);     // restores it, matching the deletion version
```

| Call | Request |
| --- | --- |
| `CreateDirectoryAsync(ehrId, folder, commit?, returnPreference?)` | `POST ehr/{ehr_id}/directory`. 201 only; `Prefer` and the commit headers as for the other writes. The EHR can have only one directory, so a second create is a 409, even after a deletion. |
| `UpdateDirectoryAsync(ehrId, precedingVersionUid, folder, commit?, returnPreference?)` | `PUT` the same route with `If-Match: "{precedingVersionUid}"`. 204 under `Minimal`, 200 otherwise. Passing the deletion version's uid restores a deleted directory. |
| `DeleteDirectoryAsync(ehrId, precedingVersionUid, commit?)` | `DELETE` the same route with `If-Match`. 204 only, with the deletion version's uid as `ETag`. No `Prefer` is sent, as for `DeleteCompositionAsync`. Deleting an already deleted directory is a 400. |
| `GetDirectoryAsync(ehrId, path?, versionAtTime?)` | `GET ehr/{ehr_id}/directory[?version_at_time=&path=]`: the latest version, or the one current at the time. 200, or 204 when the selected version is a deletion (even with a `path`), when `Value` is null. |
| `GetDirectoryByVersionAsync(ehrId, versionUid, path?)` | `GET ehr/{ehr_id}/directory/{version_uid}[?path=]`. 200 only: a deleted version is the server's 404. |

- `path` is sent verbatim as the `path` query value, escaped as one value; the client has no path grammar, so what it means, its case sensitivity and its length and depth limits are the server's. Null and empty are not sent, which selects the root. A `path` with an unpaired surrogate is an `ArgumentException` before anything is sent, because escaping would send U+FFFD, a different path. `versionAtTime` is formatted as for `GetCompositionAsync`.
- `ehrId` and `versionUid` are each one escaped path segment (empty, `.`, `..` and an unpaired surrogate are refused before anything is sent), and a `precedingVersionUid` must be an `OBJECT_VERSION_ID` of visible ASCII without quotes or backslashes, as for `UpdateCompositionAsync`.
- A 412 from a stale `If-Match` is an `OpenEhrApiException` whose `ETag` is the directory's latest version uid. A write exposes `Location` on 201 as usual, unparsed.
- A 200 `GetDirectoryAsync` or `GetDirectoryByVersionAsync` has the selected version's `ETag`, even for a subfolder. The other statuses the server uses are 400 (an over-limit `path`: more than 1024 UTF-8 bytes or deeper than the server's MaxDepth), 404 (no EHR, directory, version or path), 409 (a second directory, or a non-modifiable EHR) and 501 (a store without directory support); they are `Rejected` with the server's message.
- An unlisted 2xx (for example a 200 from a create or a delete) is `UnexpectedStatus`.

### Directory by contribution

`CreateContributionAsync` can create, update or delete the directory too, alone or together with compositions and an EHR_STATUS. The change type of each version's `commit_audit` decides the operation, as for any contribution:

| Version | Change type | Directory change |
| --- | --- | --- |
| `new OpenEhrUpdateVersion(folder, lifecycle, audit)` with no `PrecedingVersionUid` | 249 creation | Creates the directory. |
| `new OpenEhrUpdateVersion(folder, lifecycle, audit) { PrecedingVersionUid = latest }` | 250, 251 or 252 | The next version; with the deletion version's uid it restores a deleted directory. |
| `OpenEhrUpdateVersion.Delete(latest, lifecycle, audit)` | 523 deleted | A logical delete with no `data`. The server takes the kind from the stored kind of the preceding version: a directory's version deletes the directory, a composition's deletes that composition. |
| `new OpenEhrUpdateVersion(folder, lifecycle, audit) { PrecedingVersionUid = latest }` | 523 deleted | The same delete of the directory; the FOLDER's content is not kept but names the kind. |

- **One FOLDER per contribution.** An `OpenEhrNewContribution` with a second version whose data is a `Folder` throws `ArgumentException` for `versions` from its constructor, with the server's text (`versions: a contribution can change the EHR's directory only once.`), so nothing is sent. Only versions that carry a FOLDER count: a delete without data whose target is the directory is known only to the server, which still answers 400 with the same text.
- **Outcomes.** 501 when the server's storage has no directory support (also for a delete without data whose preceding version is a directory), 409 when a creation meets an EHR that already has a directory, even a deleted one, and 400 for a FOLDER that breaks a content rule, a preceding version of another kind (a FOLDER against a composition's version, or the reverse) or a directory that is already deleted. They are `Rejected` with the server's message.
- The commit body stays JSON whatever the `Format`; only the representation the server returns follows it. Read the result with `GetDirectoryAsync`.
- `OpenEhrUpdateVersion.Data` is nullable: `null` for a delete built with `Delete`, which also requires change type 523 and lifecycle state 523, each coded in the `openehr` terminology as the server requires (`ArgumentException` otherwise). The codes sit in RM objects the caller still owns, so they are checked again when `CreateContributionAsync` writes the contribution; a code or terminology changed after `Delete` is an `ArgumentException` (parameter `contribution`) before anything is sent. `OpenEhrNewContribution.Versions` is a read-only snapshot of the versions checked at construction.

## Item tags

The experimental ITS-REST item-tag routes tag a COMPOSITION or an EHR_STATUS. They are JSON only, in either `Format`: the client sends `Accept: application/json` and a JSON body whatever `OpenEhrClientOptions` says. The server answers 501 when its storage has no item tags.

```csharp
await client.SetCompositionTagsAsync(ehrId, versionedObjectUid,
    [new OpenEhrItemTagUpdate("follow-up", value: "check BP", targetPath: "/content[1]/name/value")]);

OpenEhrResponse<IReadOnlyList<OpenEhrItemTag>> tags = await client.GetCompositionTagsAsync(ehrId, versionedObjectUid);
await client.DeleteCompositionTagsAsync(ehrId, versionedObjectUid, "follow-up");
```

| Call | Request |
| --- | --- |
| `Get{Composition,EhrStatus}TagsAsync(ehrId, uidBasedId)` | `GET ehr/{ehr_id}/{composition\|ehr_status}/{uid_based_id}/tags`: the target's tags, or an empty list. |
| `Set{Composition,EhrStatus}TagsAsync(ehrId, uidBasedId, tags, returnPreference?)` | `PUT` the same route with a JSON array of `{"key","value"?,"target_path"?}`. It replaces the target's whole list; an empty `tags` clears it. 204 by default (`Prefer: return=minimal`); with `OpenEhrReturn.Representation` the server answers 200 with the stored tags, in `OpenEhrWriteResponse.Representation`. |
| `Delete{Composition,EhrStatus}TagsAsync(ehrId, uidBasedId, key)` | `DELETE .../tags/{key}`: removes every tag with exactly that key, whatever its `target_path`, and answers 204. A key the target does not have is a 404. |
| `ListEhrTagsAsync(ehrId, key?, value?, targetPath?)` | `GET ehr/{ehr_id}/tags[?tag_key=&tag_value=&tag_target_path=]`: the EHR's tags across targets. The filters are exact matches and combine; a null or empty filter is not sent (the server treats an empty one as absent), and a filter with an unpaired surrogate is an `ArgumentException` before anything is sent. |

- `uidBasedId` is a versioned object uid or a version uid, and the two address separate tag lists. A tag set on the versioned object is not on a version.
- The server defines no `If-Match` or commit headers for tags, so the client sends none.
- An `OpenEhrItemTag` has `Key`, `Value` and `TargetPath` (null when absent or `null`), and `Target` and `OwnerId`, which are `OpenEhrObjectReference` values (`Id`, `IdType`, `Type`, `Namespace`): `Target.IdType` is `HIER_OBJECT_ID` for a versioned object and `OBJECT_VERSION_ID` for a version, and `OwnerId` is the EHR. `key`, `target` and `owner_id`, and every member of a reference, are required: a body missing one, or not an array, makes the whole response `UnreadableBody`. A tag list is read only from a JSON media type.
- An `OpenEhrItemTagUpdate` is the spec's `UPDATE_ITEM_TAG`: `Key`, and an optional `Value` and `TargetPath` that are left out of the body when null, because the server refuses a `null`. The server owns the key and value rules, including the limit of 100 tags per target, duplicate keys and `target_path` syntax; the client checks only that every string is valid Unicode (an unpaired surrogate would otherwise be sent as U+FFFD, a different tag) and that `Key` is not null. The text is not quoted in the exception.
- `OpenEhrReturn.Identifier` is refused with `ArgumentException` before anything is sent: the server defines no identifier for tags and falls back to 204, so the preference would promise something the response cannot hold.
- A 204 is the only success of `Delete...`. `Set...` accepts 204 or 200 whatever the preference, and a 200 body is read as the stored tags; an unlisted 2xx is `UnexpectedStatus`.
- The `ehrId`, `uidBasedId` and `key` are each one escaped path segment: empty, `.`, `..` and an unpaired surrogate are refused before anything is sent (escaping would send U+FFFD and could delete a different tag). The server cannot address, with `DELETE`, a key that contains `/` or a literal `%2F` (routing keeps an encoded slash encoded, so it answers 400): the client sends such a key as given and the server decides. Use `Set...` with the remaining tags to remove it.

## Template administration

`ReplaceTemplateAsync(templateId, templateXml)` and `DeleteTemplateAsync(templateId)` are Ignixa extensions, not openEHR ITS-REST routes, for managing the templates of one tenant:

| Call | Request |
| --- | --- |
| `ReplaceTemplateAsync(templateId, templateXml)` | `PUT {root}/tenant/{tenantId}/admin/definition/template/adl1.4/{template_id}`, body the OPT as `application/xml; charset=utf-8`, `Accept: application/json`. The OPT must be valid and name `templateId`; the server answers 200 with the template's `OpenEhrTemplateMetadata`. Identical XML is a no-op; replacing a template that stored compositions use, or that FHIR Connect needs, is a 409. |
| `DeleteTemplateAsync(templateId)` | The same route with `DELETE`: no body. 200 with the deleted template's metadata; EHRs and compositions are not deleted. A template that stored compositions use is a 409. |

- **These are tenant-admin operations.** The server requires the `OpenEhrAdmin` policy as well as access to the tenant, and 401 and 403 are `Rejected` exceptions. The client only sends the caller's token, as for every call; it decides nothing about authorization.
- The routes sit beside the openEHR base, under the tenant, so they need an address from `OpenEhrServiceAddress.ForTenant`, which builds the route from the same server root and tenant id. The server maps them tenant-qualified only, even in single-tenant mode, so a client made with `SingleTenant` throws `InvalidOperationException` before anything is sent. Against a single-tenant server, use `OpenEhrServiceAddress.ForTenant(root, <configured tenant id>)` for these calls: the server serves `/tenant/{id}/admin` for its configured tenant in that mode too.
- `ReplaceTemplateAsync` checks the template as `UploadTemplateAsync` does: one well-formed XML document without a DTD, of at most 50 Mi characters, else `ArgumentException` without quoting it, before anything is sent. It is sent as UTF-8 bytes with `Content-Type: application/xml; charset=utf-8` whatever the XML declaration says, whatever the `Format`: the server decodes by the `charset` before it consults the declaration, so a template that declares `ISO-8859-1` is not read as Latin-1 and stored garbled.
- Both read the response as JSON only. `template_id` and `created_timestamp` are required, and `version`, `concept` and `archetype_id` are optional, because the server omits a concept or archetype id it did not record (`OpenEhrTemplateMetadata.Concept` and `ArchetypeId` are then null). A body missing a required field, or any other media type, is `UnreadableBody`. A 200 is the only success; a 204, a 201 or any other 2xx is `UnexpectedStatus`. The error statuses the server uses (400, 404, 406, 409, 413, 415, 501) are `Rejected` with the server's message.
- The template id is one escaped path segment: empty, `.`, `..` and an unpaired surrogate (escaping would send U+FFFD and could replace or delete a different template) are refused before anything is sent. The server's length and character rules are left to it.

## Physical delete (admin)

`PurgeEhrAsync` and `PurgeCompositionAsync` are the Ignixa tenant-admin physical delete, separate from the logical deletes (`DeleteCompositionAsync`, `DeleteDirectoryAsync`), which record a deletion version and keep the history. A purge removes the data and its version history for good.

```csharp
await client.PurgeEhrAsync(ehrId);                                              // reason defaults to GdprErasure
await client.PurgeCompositionAsync(ehrId, versionedObjectUid, OpenEhrPurgeReason.AdministrativeCorrection);
```

| Call | Request |
| --- | --- |
| `PurgeEhrAsync(ehrId, reason?)` | `DELETE {root}/tenant/{tenantId}/admin/ehr/{ehr_id}?reason=...`: the EHR with its data and history. 204 only. |
| `PurgeCompositionAsync(ehrId, versionedObjectUid, reason?)` | `DELETE .../admin/ehr/{ehr_id}/composition/{uid}?reason=...`: one composition and its history. `versionedObjectUid` is the versioned object's UUID, not a version uid. 204 only. |

- **`OpenEhrPurgeReason`** is `GdprErasure` (the default) or `AdministrativeCorrection`. The client always sends `reason`, by exact name, so a request never depends on the server's default. An undefined enum value is an `ArgumentOutOfRangeException` for `reason` before anything is sent.
- **These are tenant-admin operations**, with the address rules of [Template administration](#template-administration): the address must come from `OpenEhrServiceAddress.ForTenant`, and a `SingleTenant` one throws `InvalidOperationException` before anything is sent. The server requires tenant access and the `OpenEhrAdmin` policy, and an authenticated identity with a non-blank `oid` or, failing that, `sub`.
- No body is sent and the response has none; `Accept` is JSON but the server ignores it. There is no bulk method: the bulk route (`DELETE .../admin/ehr/all`) is not reachable through this client, because `ehrId` must be a UUID, which `all` is not.
- `ehrId` and `versionedObjectUid` must each be a UUID in its canonical hyphenated form (`8-4-4-4-12` hexadecimal digits, either case), else an `ArgumentException` naming the parameter, with fixed text that does not quote it, before anything is sent: a version uid such as `x::y::1`, braces, the undelimited form, surrounding white space and `all` (any case) are refused, because a purge is irreversible and the server accepts one spelling only.
- **Outcomes.** 204 is the only success; any other 2xx is `UnexpectedStatus`. The statuses the server uses are `Rejected` with its message: 403 (no tenant or admin access, or a caller with neither `oid` nor `sub`, which includes the name-only `LocalDemo` identity), 404 (unknown EHR or composition), 409 (a pending ingestion receipt, or a purge over the server's synchronous limit; nothing is deleted), 501 (the host has no purge key for the tenant, or the store cannot physically delete) and 405 (the bulk route; not reachable through this client).
- **A purge cannot be undone, but a repeat is safe.** The server answers a repeat of a completed purge with 204 too. So when a call fails with a transport error (`HttpRequestException`, a timeout), whose outcome the client cannot know, repeat it: it either completes the purge or reports that it is already done. The client never retries by itself.
- A purge leaves an audit tombstone on the server; neither it nor its counts are returned.

## Errors

- A non-2xx status throws `OpenEhrApiException` with `StatusCode`, `ETag` (on 412, the current version) and whatever the body yields:
  - `ServerMessage` and `Code` from an openEHR error body;
  - `Errors` from its coded `errors` and plain `validationErrors`;
  - `UnsupportedFeature` from its top-level `unsupportedFeature` string, the name of the AQL feature a rejected query uses. It is null when the body has none or the value is not a string, and, as with `ServerMessage` and `Code`, a non-string value drops only itself.

  A body that is not openEHR JSON, or that has a string which is not valid Unicode (`unsupportedFeature` included), yields no details at all, never a partial set. `StatusCode`, `ETag` and `Reason` are kept. None of the details is in `Message` or `ToString()`.
- Error bodies depend on the write's `Prefer`. Under `return=minimal` or no `Prefer`, servers commonly answer a failed write with a status and an empty body, so a status-only exception with no `ServerMessage`, `Code` or `Errors` is ordinary and not a client fault. Sending `OpenEhrReturn.Representation` on a write may elicit the typed error body. The client does not change its `Minimal` default to get one.
- An unexpected 2xx status also throws `OpenEhrApiException`, for example a 204 from a read or a 200 from a create. So does a body that cannot be read as the expected representation, or that is labelled with a media type it cannot be read from (see [Formats](#formats)). `Reason` tells these cases apart: `Rejected`, `UnexpectedStatus` or `UnreadableBody`, plus `BodyTooLarge` below. An AQL result set is checked whole before any of it is returned: a string or property name anywhere in `meta`, `columns` or `rows` that is not valid Unicode makes it `UnreadableBody`, so the exposed `JsonElement`s never throw when read.
- `Message` contains only the method, the status and the reason. URIs, identifiers, tokens and server text can carry patient data or secrets, so they are kept out of `Message` and `ToString()`. That is why an unreadable body has no `InnerException`: the parser's message quotes the server's property names and values.
- A body is read only after the status and headers, and at most `HttpClient.MaxResponseContentBufferSize` bytes of it, whether or not `Content-Length` is sent. A longer body throws `OpenEhrApiException` with `Reason` `BodyTooLarge`, the actual `StatusCode` and `ETag`, and no error details, whatever the status. Raise the limit on the `HttpClient` to accept larger bodies. The limit also holds for content a handler substitutes that is not a network stream: it is copied into a buffer that refuses the first byte over the limit, never buffered whole first.
- Transport failures (`HttpRequestException`) and cancellation propagate unchanged. `HttpClient.Timeout` covers reading the body as well as the headers, and expiring throws `TaskCanceledException` with an inner `TimeoutException`, as `HttpClient` does. Both end a stalled body read too, even one whose stream ignores its cancellation token: the client gives such a read one second to stop, then throws and leaves the read to end by itself. This holds for .NET's `SocketsHttpHandler`, but not for content or a stream supplied by your own handler that blocks the calling thread instead of returning a task, or whose `Dispose` waits for the pending read.
- Each call sends exactly one request, with no retries. Resilience belongs in the `HttpClient` pipeline.

## Interpretations of the specification

- `Location` is exposed on 201 Created and on the stored-query PUT's 200, the statuses where the specification defines it, and on no other. Relative values are resolved against the request URI.
- The client reads the `openehr-uri` header case-insensitively, which also covers the legacy `openEHR-uri`.
- POST AQL sends `ehr_id` as the `openehr-ehr-id` header. GET AQL sends it as a query parameter, followed by each parameter as its own query field. A parameter named `q`, `ehr_id`, `offset` or `fetch`, in any case, cannot be told apart on GET, so it is refused. So are two parameters whose names differ only by case (`a` and `A`), which the server's query collection combines into one repeated key and then refuses, and a parameter with an empty name, which the server refuses; each is an `ArgumentException` for the `query` parameter (`request` for a stored query) with fixed text, thrown before anything is sent. POST sends parameter names case-sensitively, as the server reads them as distinct JSON members, so `a` and `A` both travel; an empty name is refused there too, as the server refuses it. Other names, such as white space only, are sent as given.
- AQL parameter values are limited to `string`, `bool`, `int`, `long`, finite `double`, `decimal` and `Guid`. These are the types with an unambiguous JSON and query-string form.
- `DeleteCompositionAsync` and `DeleteDirectoryAsync` send no `Prefer` header, because the response to a delete has no body.
- The template list has no filters. Contribution `uid` is left to the server.
- A template (from `GetTemplateAsync`, or an upload with `Representation`) must be a nonempty body with an XML media type: `application/xml`, `text/xml` or `+xml`. It is decoded by its byte order mark, else the `charset` parameter, else UTF-8, following RFC 7303. The `encoding` in the XML declaration is not consulted. It must also be one well-formed XML document without a DTD. Anything else, including bytes the encoding cannot decode, is `UnreadableBody`, with no parser text. The XML is returned as text.
- `UploadTemplateAsync` checks the template the same way before sending: one well-formed document, no DTD, and at most 50 Mi characters (52,428,800 UTF-16 code units, the most this repository's server parses), counted before the XML is parsed. Otherwise it throws `ArgumentException` without quoting the template, and nothing is sent. The template is sent as strict UTF-8 bytes with `Content-Type: application/xml; charset=utf-8`; an `encoding` in its XML declaration does not change that.
- Bearer tokens are checked as visible ASCII rather than against the full `token68` grammar.
