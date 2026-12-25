---
title: Authentication
description: JWT bearer authentication, tenant authorization and the Development-only LocalDemo mode.
---

Every endpoint requires an authenticated caller unless it explicitly allows anonymous access. The only anonymous
endpoints are `OPTIONS /` (the spec declares it `security: []`), `/health/live` and `/health/ready`.

## Modes

| `OpenEhr:Authentication:Mode` | Use |
| --- | --- |
| `JwtBearer` (default) | Production. OIDC/JWT bearer tokens validated against the configured authority. |
| `LocalDemo` | Development only. Every request is authenticated as the fixed principal `local-demo`. |

## JwtBearer configuration

Authentication is bound from `OpenEhr:Authentication` and validated at host start.

```json
"OpenEhr": {
  "Authentication": {
    "Mode": "JwtBearer",
    "Authority": "https://login.example.org/",
    "Audience": "api://ignixa-openehr",
    "RequireHttpsMetadata": true,
    "TenantClaim": "tenant_id",
    "AdminRoleClaim": "roles",
    "AdminRole": "openehr.admin"
  }
}
```

| Setting | Default | Meaning |
| --- | --- | --- |
| `Mode` | `JwtBearer` | `JwtBearer` or `LocalDemo`. |
| `Authority` | none | OIDC authority (issuer) used to discover signing keys. While it is empty, every bearer token is rejected and the host logs a warning at startup. |
| `Audience` | none | Expected token audience. Required when an `Authority` is set, so tokens issued for other applications are rejected. Compared exactly; a trailing slash is significant. |
| `RequireHttpsMetadata` | `true` | Whether authority metadata must be fetched over HTTPS. May be `false` only in the Development environment. |
| `TenantClaim` | `tenant_id` | The token claim type that lists the caller's tenants. Must not be empty in `JwtBearer` mode. |
| `AdminRoleClaim` | `roles` | The token claim type that lists the caller's roles, read for the [admin endpoints](#admin-endpoints). Must not be blank in `JwtBearer` mode. |
| `AdminRole` | `openehr.admin` | The role the admin endpoints require, compared exactly. In `JwtBearer` mode one value without white space. |

Tokens are validated for issuer, lifetime and signing key, and for audience when one is configured.

- `OpenEhr:Authentication` is the only source of JwtBearer settings. The framework's `Authentication:Schemes:Bearer`
  section is ignored, so its keys, issuers and audiences cannot widen trust.
- Claim types are the raw JWT names: inbound claim mapping (`MapInboundClaims`) is off.
- Error details are not included in the `WWW-Authenticate` challenge.

## Tenant authorization

Protected endpoints in the tenant-qualified route groups (`/tenant/{tenantId}/openehr/v1/...`, the FHIR Connect
routes `/tenant/{tenantId}/fhir-connect/...` and `/tenant/{tenantId}/admin/fhir-connect/...`, and the FHIR sync route
`/tenant/{tenantId}/admin/fhir-sync/...`) also require the
`OpenEhrTenantAccess` policy: the route's tenant id must appear in the caller's `TenantClaim` values.

- The claim may repeat, and each value may hold several tenant ids separated by spaces.
- Ids are compared as exact strings. There is no substring or number-format matching.
- The check is skipped in `SingleTenant` mode, in `LocalDemo` mode, and on the unqualified `/openehr/v1` route. It is
  therefore enforced in `MultiTenant` mode with JWT bearer authentication.
- `SingleTenant` mode does not exempt endpoints from authentication; it only skips the tenant claim check.

For example, a token with `"tenant_id": "3 7"` may call `/tenant/3/...` and `/tenant/7/...`, but not `/tenant/37/...`.

The FHIR Connect `$toopenehr` and `$commit` operations treat every caller admitted to the tenant as the tenant's FHIR
source, so which tokens to issue depends on these modes; see
[Who may call `$toopenehr` and `$commit`](/ignixa-openehr/fhir-integration/operations/#who-may-call-toopenehr-and-commit).

### Order of outcomes

The policy applies to protected endpoints in a tenant-qualified route group. In `MultiTenant` mode with JWT bearer
authentication, a request to such an endpoint is answered in this order:

| Status | When |
| --- | --- |
| 401 | No token, or an invalid token. The response carries `WWW-Authenticate: Bearer`. |
| 403 | Authenticated, but the tenant claim does not name the route tenant. Known and unknown tenants are answered alike, so tenant existence is not revealed. |
| 404 | Authorized, but the host does not serve the tenant: `Tenant N was not found.` |

All three use the [openEHR error body](/ignixa-openehr/server/errors/).

Requests that reach no protected endpoint take one of three other paths:

- **`OPTIONS /`** is anonymous and tenant-agnostic. Neither the tenant claim nor tenant existence is checked; see
  [REST API](/ignixa-openehr/server/rest-api/#options--system-information).
- **Another method on a mapped path**, such as `GET /tenant/1/openehr/v1`, returns 405
  `The method is not allowed for this resource.`
- **An unknown path** returns 404 `The requested resource was not found.` This includes `/query/aql` while
  `OpenEhr:Api:Aql:Enabled` is `false`.

The last two fall under the fallback policy, which only requires an authenticated caller; the tenant claim and tenant
existence are not checked. With JWT bearer authentication, a request without a valid token gets 401 before the 405 or
404. `LocalDemo` authenticates every request, so it answers 405 or 404 directly.

## Admin endpoints

The tenant admin endpoints for FHIR Connect reload, FHIR sync failed receipts, template replacement and deletion,
and [physical delete](/ignixa-openehr/server/rest-api/#physical-delete-tenant-admin) also require
the `OpenEhrAdmin` policy: the caller passes the tenant check above for the route's tenant and holds `AdminRole` among
the values of its `AdminRoleClaim` claims. The claim may repeat, each value may hold several roles separated by spaces,
and roles are compared as exact strings. Without the role the caller gets 403
`You are not authorized to access this resource.`, after the 401 and tenant-claim checks. In `LocalDemo` the role is not
required, and the policy grants it only in the Development environment.

Physical delete additionally requires a nonblank `oid` or `sub` claim to attribute the action. The name-only
`LocalDemo` identity cannot perform it.

## Committers are client-asserted

Authorization decides who may write to a tenant, not who the audit trail says wrote. A version's and a contribution's
`committer` is what the client sends, in `openehr-audit-details` or a contribution body's audits, or
`OpenEhr:Application:DefaultCommitterName` when it sends none. It is not checked against, or derived from, the
authenticated principal, and the principal is not recorded with the version. Where attribution matters, keep an access
log of authenticated principals.

## LocalDemo

`LocalDemo` authenticates every request as the fixed principal `local-demo` and skips the tenant claim check. It
effectively disables authentication, so:

- the host fails to start with `LocalDemo` in any environment other than Development;
- the handler itself returns no result unless the mode is `LocalDemo` and the environment is Development, so naming its
  scheme elsewhere cannot bypass authentication;
- the host logs a warning at startup whenever it is active.

Never put `LocalDemo` in an appsettings file. Use the `LocalDemo` launch profile of `Ignixa.OpenEhr.Web`, which sets
`ASPNETCORE_ENVIRONMENT=Development` and `OpenEhr__Authentication__Mode=LocalDemo`. See
[Getting Started](/ignixa-openehr/getting-started/).

## Sync job credentials

The FHIR sync job authenticates to each tenant's FHIR source as `OpenEhr:FhirSync:Tenants:{i}:Auth` says: `None`,
`Bearer` with a static token, or `ClientCredentials`, which posts the client id and secret to an `https` token endpoint
(`http` only for a loopback host), caches the token until shortly before it expires, and on a 401 renews it and
retries once. The server never writes the token or the secret to its own logs or responses, and a configuration failure
names their keys only. .NET's runtime HTTP EventSources can still record them if a diagnostics session enables them: the
job skips a run while one is enabled, but checks only at the start of each run, so keep them disabled where the job runs
([HTTP EventSource guard](/ignixa-openehr/reference/api/#http-eventsource-guard-f172)).
See [Configuration](/ignixa-openehr/server/configuration/#fhir-sync-job) and the
[Application reference, Outbound security](/ignixa-openehr/reference/application/#outbound-security-summary).
