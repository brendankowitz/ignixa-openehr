---
title: Errors
description: The openEHR error body, how Application problems map to status codes, and the fixed error messages.
---

The Api writes its error responses with the openEHR REST error shape and the content type
`application/json; charset=utf-8`. That covers every problem an endpoint answers, the errors the host produces itself
(tenant resolution, content negotiation, exceptions) and the empty 4xx and 5xx responses that status code pages fill
(see [Messages](#messages)). Status code pages leave a response that already has a body or content type as it is. For a
request that has not been aborted, an exception thrown before the response has started clears the status, headers and
content type the pipeline had set and writes an error body in their place; one thrown after the response has started is
logged and rethrown without an error body. If the request has been aborted (the client disconnected), the exception
propagates without an error body.

```json
{ "message": "Tenant 3 was not found.", "code": 404, "errors": [] }
```

| Field | Meaning |
| --- | --- |
| `message` | A human-readable summary from a fixed template. It never carries exception messages, types or stack traces, or values from the request body. A few messages include a value: the tenant 404 names the tenant id from the route, the two 500s name the request's trace id, and the template upload 413 names the configured limit. |
| `code` | The HTTP status code. |
| `errors` | Detailed error items. Always present; empty when there are none. |

## Error items

A 400 or 422 from an endpoint lists its reasons in `errors`. A 400 the server itself raises for a malformed request at
the transport (a `BadHttpRequestException`, see [Unhandled exceptions](#unhandled-exceptions)) has `errors: []`. Each
item has the openEHR `DV_CODED_TEXT` shape, coded in the `local` terminology with the status code:

```json
{
  "message": "The request is not valid.",
  "code": 400,
  "errors": [
    {
      "_type": "DV_CODED_TEXT",
      "value": "The AQL query is not valid (line 1, column 1).",
      "defining_code": { "terminology_id": { "value": "local" }, "code_string": "400" }
    }
  ]
}
```

Item texts are fixed sentences that name attributes, paths and bounds, never submitted values. A response carries at
most the first 100 items and at most 64 KiB of their UTF-8 text; when any is left out, one more item says
`Further errors were omitted.`

## Problem mapping

The Application answers with an `OpenEhrProblem`, and `OpenEhrProblemResults` maps it to the response:

| Problem | Status |
| --- | --- |
| `EhrNotFound`, `NotFound` | 404 |
| `AlreadyExists`, `NotModifiable` | 409 |
| `VersionConflict` | 412 with the latest version as `ETag` on a direct `If-Match` update; 409 in a contribution |
| `NotLatest` | 409; with the latest version as `ETag` on a direct `DELETE` |
| `Invalid` | 400, with `errors` |
| `Unprocessable` | 422, with `errors` (an RM or template validation failure); 400 with the same message and `errors` on `POST /ehr`, `PUT /ehr/{ehr_id}`, `PUT /ehr/{ehr_id}/ehr_status` and `POST /ehr/{ehr_id}/contribution`, whose spec response sets list 400 but no 422 |
| `NotSupported` | 501 |
| `ServiceUnavailable` | 503 with `Retry-After: 1` |

The FHIR Connect routes map problems with no endpoint context, so `Unprocessable` is always 422 there; see
[Operations](/ignixa-openehr/fhir-integration/operations/#endpoints).

## Messages

| Status | Message | Produced by |
| --- | --- | --- |
| 400 | `The request is not valid.` | An `Invalid` problem (the reasons are in `errors`), or a malformed request rejected by the server. |
| 401 | `Authentication is required to access this resource.` | No or invalid token, including on unmatched routes. Carries `WWW-Authenticate: Bearer`. |
| 403 | `You are not authorized to access this resource.` | The token does not name the route tenant. |
| 404 | `The requested resource was not found.` | An unmatched route. |
| 404 | `Tenant N was not found.` | The route names a tenant the host does not serve. |
| 404 | `The EHR was not found.` | The EHR in the route, or the AQL `ehr_id`, does not exist in the tenant. |
| 405 | `The method is not allowed for this resource.` | A method the route does not support. |
| 406 | `The requested media type is not supported; this resource produces ....` | Content negotiation: no acceptable media type. |
| 409 | `The EHR is not modifiable, so its compositions cannot be changed.` | A write to an EHR whose status is not modifiable. |
| 404, 409, 412 | The handler's fixed message | A missing resource, a conflict or a stale `If-Match`. |
| 413 | `Payload Too Large` | A JSON body over `OpenEhr:Api:MaxJsonBodyBytes`, or a FHIR Connect body over `OpenEhr:Api:MaxFhirConnectBodyBytes`. |
| 413 | `The template is larger than the N bytes this server accepts.` | A template upload over `OpenEhr:Api:MaxTemplateUploadBytes` (N). |
| 415 | `The request content type is not supported; this resource consumes ....` | Content negotiation: unsupported request content type. |
| 415 | `The request content type names a FHIR version this server does not accept; only FHIR R4 (fhirVersion 4.0) is accepted.` | A FHIR Connect request whose `fhirVersion` is not R4. |
| 422, 400 | `The request content is not acceptable openEHR content.` | An `Unprocessable` problem (the findings are in `errors`); 400 on the four endpoints named under [Problem mapping](#problem-mapping), so a content error can still be told from a request error. |
| 500 | `An unexpected error occurred. Trace id: <id>` | An unhandled exception, including a database failure. |
| 500 | `A stored template could not be read. Trace id: <id>` | A stored template that no longer parses or cannot be encoded. |
| 501 | `This server's storage does not execute AQL queries.` | An AQL query against the in-memory store. |
| 501 | `FHIR Connect is not configured for this tenant.` | A FHIR Connect operation or reload for a tenant without an engine (for the reload, one the FHIR integration does not configure). |
| 503 | `The server cannot run the query now; retry later.` | The AQL executor did not admit the query in time. |

Other statuses use the standard reason phrase. Empty 4xx and 5xx responses from the framework, such as the 401
challenge, a 405 or an unmatched route, are filled with this body; responses that already have a body or content type
keep it.

## Unhandled exceptions

The outermost middleware (`OpenEhrExceptionMiddleware`) handles exceptions as follows:

- If the request has not been aborted and the response has not started, an unhandled exception answers 500 with the
  request's trace id in the message. The exception is logged server-side with the same trace id; its message, type and
  stack trace never reach the response.
- A database failure (a `DbException` anywhere in the exception chain) answers the same 500, but is logged as one fixed
  line with the exception types and the SQL Server error numbers only, because database messages can name the server,
  the database or the login.
- A stored template that no longer parses, or that no encoding can write, answers 500
  `A stored template could not be read. Trace id: <id>` and is logged at Error without the reason, which would quote the
  OPT.
- If the request has not been aborted and the response has not started, a malformed request rejected by the server
  (`BadHttpRequestException`) answers its own status with the fixed message for that status.
- If the client has disconnected, the exception propagates without an error body.
- If the response has already started and the request has not been aborted, the exception is logged and rethrown.

## Deviations from ADR 2612

- ADR 2612 (decision 7) says an AQL query outside the supported subset is rejected with a 400 that names the
  construct. The server answers a 400 with one fixed sentence instead, because the parser's and executor's messages can
  quote identifiers, literals and parameter values from the query.
- A query stopped by the SQL command timeout is the generic 500, not 408.
