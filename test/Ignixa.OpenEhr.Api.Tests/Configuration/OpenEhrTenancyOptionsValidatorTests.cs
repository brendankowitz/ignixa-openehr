// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Tests.Configuration;

public sealed class OpenEhrTenancyOptionsValidatorTests
{
    private readonly OpenEhrTenancyOptionsValidator _validator = new();

    [Fact]
    public void GivenOneTenantInSingleTenantMode_WhenValidated_ThenSucceeds()
    {
        ValidateOptionsResult result = _validator.Validate(null, Create(TenancyMode.SingleTenant, 1));

        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void GivenTwoTenantsInMultiTenantMode_WhenValidated_ThenSucceeds()
    {
        ValidateOptionsResult result = _validator.Validate(null, Create(TenancyMode.MultiTenant, 1, 2));

        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void GivenNoTenants_WhenValidated_ThenFailsRequiringATenant()
    {
        ValidateOptionsResult result = _validator.Validate(null, Create(TenancyMode.MultiTenant));

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("At least one tenant is required");
    }

    [Fact]
    public void GivenTenantZero_WhenValidated_ThenFailsSayingItIsReserved()
    {
        ValidateOptionsResult result = _validator.Validate(null, Create(TenancyMode.SingleTenant, 0));

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("Tenant 0 is reserved");
    }

    [Fact]
    public void GivenNegativeTenant_WhenValidated_ThenFailsRequiringPositiveIds()
    {
        ValidateOptionsResult result = _validator.Validate(null, Create(TenancyMode.SingleTenant, -5));

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("must be greater than 0");
    }

    [Fact]
    public void GivenDuplicateTenantIds_WhenValidated_ThenFailsNamingTheDuplicate()
    {
        ValidateOptionsResult result = _validator.Validate(null, Create(TenancyMode.MultiTenant, 2, 3, 2));

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("Tenant id 2 is configured more than once");
    }

    [Fact]
    public void GivenSingleTenantModeWithTwoTenants_WhenValidated_ThenFailsRequiringExactlyOne()
    {
        ValidateOptionsResult result = _validator.Validate(null, Create(TenancyMode.SingleTenant, 1, 2));

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("SingleTenant mode requires exactly one tenant");
    }

    [Fact]
    public void GivenUndefinedMode_WhenValidated_ThenFails()
    {
        ValidateOptionsResult result = _validator.Validate(null, Create((TenancyMode)42, 1));

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("Tenancy:Mode");
    }

    private static OpenEhrTenancyOptions Create(TenancyMode mode, params int[] tenantIds)
    {
        var options = new OpenEhrTenancyOptions { Mode = mode };
        options.Tenants.AddRange(tenantIds.Select(id => new OpenEhrTenantOptions { TenantId = id }));

        return options;
    }
}
