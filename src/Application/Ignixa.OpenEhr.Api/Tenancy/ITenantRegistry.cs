// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;

namespace Ignixa.OpenEhr.Api.Tenancy;

/// <summary>
/// The set of tenants this host serves. Seam: the Domain tenant store replaces the configured implementation later.
/// Tenant 0 is reserved and is never reported.
/// </summary>
public interface ITenantRegistry
{
    /// <summary>Gets the tenancy mode.</summary>
    TenancyMode Mode { get; }

    /// <summary>Gets the only tenant id in <see cref="TenancyMode.SingleTenant"/> mode; otherwise null.</summary>
    int? SingleTenantId { get; }

    /// <summary>Returns whether <paramref name="tenantId"/> is a tenant served by this host.</summary>
    bool IsKnown(int tenantId);
}
