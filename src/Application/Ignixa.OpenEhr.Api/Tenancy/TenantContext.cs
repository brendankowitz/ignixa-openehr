// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Tenancy;

/// <summary>
/// The tenant a request was resolved to, as the Domain <see cref="Domain.TenantId"/> that every Medino request carries.
/// This is the one place the Api turns the route or single-tenant id into a Domain tenant.
/// </summary>
public sealed record TenantContext
{
    /// <summary>Initializes a new instance of the <see cref="TenantContext"/> class.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default (reserved tenant 0).</exception>
    public TenantContext(TenantId tenantId)
    {
        TenantId.ThrowIfDefault(tenantId);
        TenantId = tenantId;
    }

    /// <summary>Gets the tenant id, never the default (tenant 0 is reserved).</summary>
    public TenantId TenantId { get; }

    /// <summary>
    /// Minimal API parameter binding: supplies the tenant resolved by <see cref="OpenEhrTenantResolutionMiddleware"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The endpoint is not tenant-scoped (a programmer error).</exception>
    public static ValueTask<TenantContext?> BindAsync(HttpContext context) => ValueTask.FromResult<TenantContext?>(context.GetTenantContext());
}
