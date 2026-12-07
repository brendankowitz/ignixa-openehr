// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Tenancy;

/// <summary>A tenant registry backed by the validated <c>OpenEhr:Tenancy</c> options.</summary>
public sealed class ConfiguredTenantRegistry : ITenantRegistry
{
    private readonly HashSet<int> _tenantIds;

    /// <summary>Initializes a new instance of the <see cref="ConfiguredTenantRegistry"/> class.</summary>
    public ConfiguredTenantRegistry(IOptions<OpenEhrTenancyOptions> options)
    {
        OpenEhrTenancyOptions tenancy = options.Value;

        Mode = tenancy.Mode;
        _tenantIds = [.. tenancy.Tenants.Select(tenant => tenant.TenantId)];
        SingleTenantId = Mode == TenancyMode.SingleTenant ? tenancy.Tenants[0].TenantId : null;
    }

    /// <inheritdoc />
    public TenancyMode Mode { get; }

    /// <inheritdoc />
    public int? SingleTenantId { get; }

    /// <inheritdoc />
    public bool IsKnown(int tenantId) => tenantId > 0 && _tenantIds.Contains(tenantId);
}
