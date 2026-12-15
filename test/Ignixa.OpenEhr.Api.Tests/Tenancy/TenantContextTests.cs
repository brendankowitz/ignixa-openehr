// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Domain;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Tests.Tenancy;

public sealed class TenantContextTests
{
    [Fact]
    public void GivenTheDefaultTenantId_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(() => new TenantContext(default));
    }

    [Fact]
    public void GivenATenantId_WhenConstructed_ThenExposesTheDomainTenantId()
    {
        var context = new TenantContext(new TenantId(7));

        context.TenantId.ShouldBe(new TenantId(7));
    }

    [Fact]
    public async Task GivenResolvedTenantFeature_WhenBound_ThenReturnsTheSameContext()
    {
        var httpContext = new DefaultHttpContext();
        var tenant = new TenantContext(new TenantId(3));
        httpContext.Features.Set(tenant);

        TenantContext? bound = await TenantContext.BindAsync(httpContext);

        bound.ShouldBeSameAs(tenant);
    }

    [Fact]
    public async Task GivenNoResolvedTenant_WhenBound_ThenThrowsInvalidOperation()
    {
        var httpContext = new DefaultHttpContext();

        await Should.ThrowAsync<InvalidOperationException>(async () => await TenantContext.BindAsync(httpContext));
    }

    [Fact]
    public void GivenResolvedTenantFeature_WhenGetTenantContext_ThenReturnsIt()
    {
        var httpContext = new DefaultHttpContext();
        var tenant = new TenantContext(new TenantId(3));
        httpContext.Features.Set(tenant);

        httpContext.GetTenantContext().ShouldBeSameAs(tenant);
    }

    [Fact]
    public void GivenNoResolvedTenant_WhenGetTenantContext_ThenThrowsInvalidOperation()
    {
        var httpContext = new DefaultHttpContext();

        Should.Throw<InvalidOperationException>(() => httpContext.GetTenantContext());
    }
}
