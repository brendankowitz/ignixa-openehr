---
title: Errors
description: The openEHR error body, the fixed error messages and the planned status codes.
---

The Api writes its error responses with the openEHR REST error shape and the content type
`application/json; charset=utf-8`. That covers the errors it produces itself (tenant resolution, content negotiation,
exceptions) and the empty 4xx and 5xx responses that status code pages fill (see [Messages](#messages)). Status code
pages leave a response that already has a body or content type as it is. For a request that has not been aborted, an
exception thrown before the response has started clears the status, headers and content type the pipeline had set and
writes an error body in their place; one thrown after the response has started is logged and rethrown without an error
body. If the request has been aborted (the client disconnected), the exception propagates without an error body.

```json
{ "message": "Tenant 3 was not found.", "code": 404, "errors": [] }
```

| Field | Meaning |
| --- | --- |
| `message` | A human-readable summary from a fixed template. It never carries exception messages, types or stack traces. Two messages include a value: the tenant 404 names the tenant id from the route, and the 500 names the request's trace id. |
| `code` | The HTTP status code. |
| `errors` | Detailed error items. Always present; empty when there are none. |

## Error items

Items in `errors` have the openEHR `DV_CODED_TEXT` shape, with a code in the `local` terminology:

```json
{
  "_type": "DV_CODED_TEXT",
  "value": "Human-readable text",
  "defining_code": {
    "terminology_id": { "value": "local" },
    "code_string": "code"
  }
}
```

No error the host produces today has items, so `errors` is always `[]`. Items are intended for the planned endpoints,
such as validation issues on a rejected composition.

## Messages

| Status | Message | Produced by |
| --- | --- | --- |
| 400 | `The request is not valid.` | A malformed request rejected by the server. |
| 401 | `Authentication is required to access this resource.` | No or invalid token, including on unmatched routes. Carries `WWW-Authenticate: Bearer`. |
| 403 | `You are not authorized to access this resource.` | The token does not name the route tenant. |
| 404 | `The requested resource was not found.` | An unmatched route. |
| 404 | `Tenant N was not found.` | The route names a tenant the host does not serve. |
| 405 | `The method is not allowed for this resource.` | A method the route does not support. |
| 406 | `The requested media type is not supported; this resource produces ....` | Content negotiation: no acceptable media type. |
| 415 | `The request content type is not supported; this resource consumes ....` | Content negotiation: unsupported request content type. |
| 500 | `An unexpected error occurred. Trace id: <id>` | An unhandled exception. |

Other statuses use the standard reason phrase. Empty 4xx and 5xx responses from the framework, such as the 401
challenge, a 405 or an unmatched route, are filled with this body; responses that already have a body or content type
keep it.

## Unhandled exceptions

The outermost middleware (`OpenEhrExceptionMiddleware`) handles exceptions as follows:

- If the request has not been aborted and the response has not started, an unhandled exception answers 500 with the
  request's trace id in the message. The exception is logged server-side with the same trace id; its message, type and
  stack trace never reach the response.
- If the request has not been aborted and the response has not started, a malformed request rejected by the server
  (`BadHttpRequestException`) answers its own status with the fixed message for that status.
- If the client has disconnected, the exception propagates without an error body.
- If the response has already started and the request has not been aborted, the exception is logged and rethrown.

## Planned status codes

:::note[Planned]
The REST endpoints are not implemented yet. ADR 2612 (decision 5) specifies that status codes follow the openEHR REST
specification: 400, 404, 406, 409, 412, 415 and 422.
:::

The ADR names these specific uses:

| Status | Planned use |
| --- | --- |
| 400 | An AQL query outside the supported subset; the message names the construct. |
| 412 | `If-Match` does not name the latest version; the `ETag` carries the latest version. |
| 422 | A composition commit that fails RM or template validation, including an `unsupported-constraint` issue from the template validator. The response carries the validation issues. |
| 501 | AQL against the in-memory development store. |

406 and 415 are already produced by content negotiation. See [REST API](/ignixa-openehr/server/rest-api/#content-negotiation).
