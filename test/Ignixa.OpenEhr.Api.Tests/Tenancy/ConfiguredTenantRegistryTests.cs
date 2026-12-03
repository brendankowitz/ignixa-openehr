// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Tenancy;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Tests.Tenancy;

public sealed class ConfiguredTenantRegistryTests
{
    [Fact]
    public void GivenSingleTenantMode_WhenCreated_ThenExposesSingleTenantId()
    {
        ITenantRegistry registry = Create(TenancyMode.SingleTenant, 4);

        registry.Mode.ShouldBe(TenancyMode.SingleTenant);
        registry.SingleTenantId.ShouldBe(4);
        registry.IsKnown(4).ShouldBeTrue();
        registry.IsKnown(5).ShouldBeFalse();
    }

    [Fact]
    public void GivenMultiTenantMode_WhenCreated_ThenHasNoSingleTenantId()
    {
        ITenantRegistry registry = Create(TenancyMode.MultiTenant, 1, 2);

        registry.Mode.ShouldBe(TenancyMode.MultiTenant);
        registry.SingleTenantId.ShouldBeNull();
        registry.IsKnown(1).ShouldBeTrue();
        registry.IsKnown(2).ShouldBeTrue();
        registry.IsKnown(3).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenAnyConfiguration_WhenAskedAboutNonPositiveTenant_ThenNeverKnown(int tenantId)
    {
        ITenantRegistry registry = Create(TenancyMode.MultiTenant, 1, 2);

        registry.IsKnown(tenantId).ShouldBeFalse();
    }

    private static ConfiguredTenantRegistry Create(TenancyMode mode, params int[] tenantIds)
    {
        var options = new OpenEhrTenancyOptions { Mode = mode };
        options.Tenants.AddRange(tenantIds.Select(id => new OpenEhrTenantOptions { TenantId = id }));

        return new ConfiguredTenantRegistry(Options.Create(options));
    }
}
