---
title: Tenancy
description: How tenants are configured and addressed by route, and how tenant 0 stays unreachable.
---

Every openEHR request belongs to one tenant. The tenant comes from the route, and the host serves only the tenants it is
configured with.

## Routes

| Route | Mapped | Tenant |
| --- | --- | --- |
| `/tenant/{tenantId}/openehr/v1/...` | Always | `tenantId` from the route |
| `/openehr/v1/...` | Only in `SingleTenant` mode | The single configured tenant |
| `/tenant/{tenantId}/fhir-connect/...`, `/tenant/{tenantId}/admin/fhir-connect/...`, `/tenant/{tenantId}/admin/fhir-sync/...` | Always, in every mode; never unqualified | `tenantId` from the route; see [Operations](/ignixa-openehr/fhir-integration/operations/#endpoints) |

On the unqualified `/openehr/v1` route the host never reads a tenant id from route values; it always uses the single
configured tenant.

### Tenant ids

`tenantId` must be a canonical positive integer: ASCII digits, no leading zero, at least 1, and within the range of a
32-bit `int`. The `openEhrTenantId` route constraint enforces this, so any other spelling matches no route:

| Request | Result |
| --- | --- |
| `/tenant/1/openehr/v1/` | Matches. |
| `/tenant/0/openehr/v1/` | No route: tenant 0 is reserved and never addressable. |
| `/tenant/00/...`, `/tenant/01/...`, `/tenant/-1/...`, `/tenant/abc/...` | No route. |

An unmatched route answers 404 to an authenticated caller and 401 to a caller without a token, as for any other
unmatched route.

### Resolution

For a tenant-scoped endpoint, `OpenEhrTenantResolutionMiddleware` resolves the tenant after authentication and
authorization, so an unauthenticated caller learns nothing about which tenants exist. A route tenant that the host does
not serve answers 404 with the message `Tenant N was not found.` Endpoints receive the resolved tenant as a
`TenantContext` parameter.

`OPTIONS /` is the exception: it is anonymous and tenant-agnostic, and answers identically for every route-valid tenant
id. See [REST API](/ignixa-openehr/server/rest-api/).

## Configuration

Tenancy is bound from `OpenEhr:Tenancy` and validated at host start.

```json
"OpenEhr": {
  "Tenancy": {
    "Mode": "SingleTenant",
    "Tenants": [ { "TenantId": 1 } ]
  }
}
```

| Setting | Default | Meaning |
| --- | --- | --- |
| `Mode` | `SingleTenant` | `SingleTenant` (exactly one tenant, also served on `/openehr/v1`) or `MultiTenant` (only `/tenant/{tenantId}/openehr/v1`). |
| `Tenants` | none | The served tenants, each with a `TenantId`. |

Startup fails when:

- `Tenants` is empty;
- `Mode` is `SingleTenant` and more than one tenant is configured;
- a `TenantId` is 0 (`Tenant 0 is reserved and cannot be configured`) or negative;
- a `TenantId` appears more than once;
- `Tenants` has a value of its own instead of a list (for example `OpenEhr__Tenancy__Tenants=2`):
  `OpenEhr:Tenancy:Tenants must be a list of tenants.`

Environment variables use the usual double-underscore form, for example
`OpenEhr__Tenancy__Mode=MultiTenant` and `OpenEhr__Tenancy__Tenants__0__TenantId=7`.

## Tenant access

In `MultiTenant` mode with JWT bearer authentication, a caller's token must name the route tenant. See
[Authentication](/ignixa-openehr/server/authentication/#tenant-authorization).

:::note[Planned]
Today the served tenants come from configuration (`ConfiguredTenantRegistry` behind `ITenantRegistry`), and every
tenant's data is in the one configured store, which binds the tenant into every statement. A Domain tenant store to
replace the configured registry, and per-tenant connection strings (ADR 2612, decision 6), are planned.
:::

Each tenant's version uids carry its own `system_id`, from `OpenEhr:Application:TenantSystemIds`, else
`OpenEhr:Application:DefaultSystemId`; see [Configuration](/ignixa-openehr/server/configuration/#application).
