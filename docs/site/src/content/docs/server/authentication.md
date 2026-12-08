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
    "TenantClaim": "tenant_id"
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

Tokens are validated for issuer, lifetime and signing key, and for audience when one is configured.

- `OpenEhr:Authentication` is the only source of JwtBearer settings. The framework's `Authentication:Schemes:Bearer`
  section is ignored, so its keys, issuers and audiences cannot widen trust.
- Claim types are the raw JWT names: inbound claim mapping (`MapInboundClaims`) is off.
- Error details are not included in the `WWW-Authenticate` challenge.

## Tenant authorization

Tenant-qualified routes (`/tenant/{tenantId}/openehr/v1/...`) also require the `OpenEhrTenantAccess` policy: the route's
tenant id must appear in the caller's `TenantClaim` values.

- The claim may repeat, and each value may hold several tenant ids separated by spaces.
- Ids are compared as exact strings. There is no substring or number-format matching.
- The check is skipped in `SingleTenant` mode, in `LocalDemo` mode, and on the unqualified `/openehr/v1` route. It is
  therefore enforced in `MultiTenant` mode with JWT bearer authentication.
- `SingleTenant` mode does not exempt endpoints from authentication; it only skips the tenant claim check.

For example, a token with `"tenant_id": "3 7"` may call `/tenant/3/...` and `/tenant/7/...`, but not `/tenant/37/...`.

### Order of outcomes

A tenant-qualified request is answered in this order:

| Status | When |
| --- | --- |
| 401 | No token, or an invalid token. The response carries `WWW-Authenticate: Bearer`. This also applies to unmatched routes. |
| 403 | Authenticated, but the tenant claim does not name the route tenant. Known and unknown tenants are answered alike, so tenant existence is not revealed. |
| 404 | Authorized, but the host does not serve the tenant: `Tenant N was not found.` |

All three use the [openEHR error body](/ignixa-openehr/server/errors/).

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

:::note[Planned]
ADR 2612 plans admin and mapping-reload endpoints, which will require JWT bearer authentication like every other
protected endpoint. Outbound credentials for the Ignixa FHIR sync source will come from configuration and are never
logged.
:::
