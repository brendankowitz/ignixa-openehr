// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Tenancy;

/// <summary>
/// The tenant a request was resolved to. The id is a plain <see cref="int"/> for now; the Domain <c>TenantId</c>
/// (task 15) replaces it.
/// </summary>
public sealed record TenantContext
{
    /// <summary>Initializes a new instance of the <see cref="TenantContext"/> class.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tenantId"/> is 0 or negative.</exception>
    public TenantContext(int tenantId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tenantId);
        TenantId = tenantId;
    }

    /// <summary>Gets the tenant id, always greater than 0 (tenant 0 is reserved).</summary>
    public int TenantId { get; }

    /// <summary>
    /// Minimal API parameter binding: supplies the tenant resolved by <see cref="OpenEhrTenantResolutionMiddleware"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The endpoint is not tenant-scoped (a programmer error).</exception>
    public static ValueTask<TenantContext?> BindAsync(HttpContext context) => ValueTask.FromResult<TenantContext?>(context.GetTenantContext());
}
