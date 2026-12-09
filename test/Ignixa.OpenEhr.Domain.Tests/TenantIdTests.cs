// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class TenantIdTests
{
    [Fact]
    public void GivenZero_WhenConstructed_ThenThrowsBecauseTenantZeroIsReserved()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new TenantId(0));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void GivenNegativeValue_WhenConstructed_ThenThrows(int value)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new TenantId(value));
    }

    [Fact]
    public void GivenPositiveValue_WhenConstructed_ThenKeepsValueAndIsNotDefault()
    {
        var tenantId = new TenantId(7);

        tenantId.Value.ShouldBe(7);
        tenantId.IsDefault.ShouldBeFalse();
        tenantId.ToString().ShouldBe("7");
    }

    [Fact]
    public void GivenDefaultTenantId_WhenInspected_ThenIsDefault()
    {
        default(TenantId).IsDefault.ShouldBeTrue();
    }

    [Fact]
    public void GivenDefaultTenantId_WhenThrowIfDefault_ThenThrowsNamingTheParameter()
    {
        TenantId tenantId = default;

        ArgumentException exception = Should.Throw<ArgumentException>(() => TenantId.ThrowIfDefault(tenantId));

        exception.ParamName.ShouldBe("tenantId");
    }

    [Fact]
    public void GivenNonDefaultTenantId_WhenThrowIfDefault_ThenDoesNotThrow()
    {
        Should.NotThrow(() => TenantId.ThrowIfDefault(new TenantId(3)));
    }
}
