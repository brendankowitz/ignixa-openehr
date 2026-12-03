# Ignixa.OpenEhr.Api

The openEHR REST API host pieces: Minimal API routing, tenancy, authentication and authorization, error bodies and
content negotiation. `Ignixa.OpenEhr.Web` is the host that wires it (`AddOpenEhrApi`, `OpenEhrApiModule`,
`UseOpenEhrApi`, `MapOpenEhrApi`).

## Configuration

Everything is bound from the `OpenEhr` section and validated at host start; an invalid value fails startup.

```json
"OpenEhr": {
  "Tenancy": { "Mode": "SingleTenant", "Tenants": [ { "TenantId": 1 } ] },
  "Authentication": {
    "Mode": "JwtBearer",
    "Authority": null,
    "Audience": null,
    "RequireHttpsMetadata": true,
    "TenantClaim": "tenant_id"
  }
}
```

| Setting | Meaning |
| --- | --- |
| `Tenancy:Mode` | `SingleTenant` (exactly one tenant) or `MultiTenant`. |
| `Tenancy:Tenants` | Served tenant ids. At least one, all greater than 0, no duplicates. Tenant 0 is reserved. |
| `Authentication:Mode` | `JwtBearer` (production) or `LocalDemo`. |
| `Authentication:Authority` | OIDC authority (issuer). While it is empty every bearer token is rejected. |
| `Authentication:Audience` | Expected audience. Required when an Authority is set. |
| `Authentication:RequireHttpsMetadata` | Must be `true` outside Development. |
| `Authentication:TenantClaim` | Token claim type that lists the caller's tenants (default `tenant_id`). Required in `JwtBearer` mode. |

- `OpenEhr:Authentication` is the only source of JwtBearer settings. The framework's `Authentication:Schemes:Bearer`
  section is ignored (its keys, issuers and audiences cannot widen trust). Claim types are the raw JWT names
  (`MapInboundClaims` is off).
- `LocalDemo` authenticates every request as a fixed `local-demo` principal and is allowed **only in the Development
  environment**; any other environment fails startup. Never put it in an appsettings file; use the `LocalDemo` launch profile.

## Routes and tenants

- `/tenant/{tenantId}/openehr/v1` is always mapped. `/openehr/v1` is mapped only in `SingleTenant` mode and addresses the
  single tenant.
- `tenantId` must be a canonical positive integer (ASCII digits, no leading zero, at least 1). `/tenant/0/...`,
  `/tenant/00/...`, `/tenant/-1/...` and `/tenant/abc/...` match no route (404 for an authenticated caller; 401 without a
  token, as for any unmatched route); tenant 0 is never addressable.
- Tenant-scoped groups are built with `WithOpenEhrTenantScope(routeQualified)`, which applies the tenant policy, tenant
  resolution and content negotiation; endpoints added to a group inherit all three.
- `OPTIONS /` (the system information document) is anonymous (`security: []` in the spec) and tenant-agnostic: it is
  served without a token and returns the same document for every route-valid tenant id, whether or not the tenant exists.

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

## Error body

Every error the host produces has the openEHR shape; messages are fixed and never carry exception details:

```json
{ "message": "Tenant 3 was not found.", "code": 404, "errors": [] }
```

`code` is the HTTP status; `errors` is always present and holds `DV_CODED_TEXT` items when there are any. Unhandled
exceptions answer 500 with `An unexpected error occurred. Trace id: <id>` and are logged server-side.
