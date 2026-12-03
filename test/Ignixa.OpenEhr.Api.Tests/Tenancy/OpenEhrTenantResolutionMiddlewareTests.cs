// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Tenancy;
using Microsoft.AspNetCore.Http;
using NSubstitute;

namespace Ignixa.OpenEhr.Api.Tests.Tenancy;

public sealed class OpenEhrTenantResolutionMiddlewareTests
{
    [Fact]
    public async Task GivenTenantScopedEndpointWithKnownRouteTenant_WhenInvoked_ThenSetsTenantContextAndContinues()
    {
        DefaultHttpContext context = CreateContext(routeQualified: true, routeTenant: "2");
        bool continued = false;
        var middleware = new OpenEhrTenantResolutionMiddleware(_ =>
        {
            continued = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context, Registry(knownTenant: 2));

        continued.ShouldBeTrue();
        context.GetTenantContext().TenantId.ShouldBe(2);
    }

    [Fact]
    public async Task GivenTenantScopedEndpointWithoutRouteTenant_WhenInvoked_ThenUsesTheSingleTenant()
    {
        DefaultHttpContext context = CreateContext(routeQualified: false, routeTenant: null);
        var middleware = new OpenEhrTenantResolutionMiddleware(_ => Task.CompletedTask);

        await middleware.InvokeAsync(context, Registry(singleTenantId: 5));

        context.GetTenantContext().TenantId.ShouldBe(5);
    }

    [Fact]
    public async Task GivenTenantScopedEndpointWithoutRouteTenantAndNoSingleTenant_WhenInvoked_ThenThrows()
    {
        DefaultHttpContext context = CreateContext(routeQualified: false, routeTenant: null);
        var middleware = new OpenEhrTenantResolutionMiddleware(_ => Task.CompletedTask);

        await Should.ThrowAsync<InvalidOperationException>(() => middleware.InvokeAsync(context, Registry()));
    }

    [Fact]
    public async Task GivenUnknownRouteTenant_WhenInvoked_ThenWrites404AndStopsThePipeline()
    {
        DefaultHttpContext context = CreateContext(routeQualified: true, routeTenant: "9");
        bool continued = false;
        var middleware = new OpenEhrTenantResolutionMiddleware(_ =>
        {
            continued = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context, Registry(knownTenant: 2));

        continued.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(404);
        ReadBody(context).ShouldBe("""{"message":"Tenant 9 was not found.","code":404,"errors":[]}""");
    }

    [Fact]
    public async Task GivenRouteQualifiedEndpointWithoutRouteTenant_WhenInvoked_ThenThrowsBecauseItIsAProgrammerError()
    {
        DefaultHttpContext context = CreateContext(routeQualified: true, routeTenant: null);
        var middleware = new OpenEhrTenantResolutionMiddleware(_ => Task.CompletedTask);

        await Should.ThrowAsync<InvalidOperationException>(() => middleware.InvokeAsync(context, Registry(singleTenantId: 5)));
    }

    [Fact]
    public async Task GivenUnqualifiedEndpointWithAStrayRouteTenant_WhenInvoked_ThenIgnoresItAndUsesTheSingleTenant()
    {
        DefaultHttpContext context = CreateContext(routeQualified: false, routeTenant: "2");
        var middleware = new OpenEhrTenantResolutionMiddleware(_ => Task.CompletedTask);

        await middleware.InvokeAsync(context, Registry(knownTenant: 2, singleTenantId: 5));

        context.GetTenantContext().TenantId.ShouldBe(5);
    }

    [Fact]
    public async Task GivenEndpointWithoutTenantScope_WhenInvoked_ThenPassesThroughWithoutTenant()
    {
        DefaultHttpContext context = CreateContext(routeQualified: null, routeTenant: null);
        bool continued = false;
        var middleware = new OpenEhrTenantResolutionMiddleware(_ =>
        {
            continued = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context, Registry());

        continued.ShouldBeTrue();
        context.Features.Get<TenantContext>().ShouldBeNull();
    }

    [Fact]
    public async Task GivenRouteTenantThatIsNotAnInteger_WhenInvoked_ThenThrowsBecauseTheConstraintIsMissing()
    {
        DefaultHttpContext context = CreateContext(routeQualified: true, routeTenant: "abc");
        var middleware = new OpenEhrTenantResolutionMiddleware(_ => Task.CompletedTask);

        await Should.ThrowAsync<InvalidOperationException>(() => middleware.InvokeAsync(context, Registry(knownTenant: 1)));
    }

    private static DefaultHttpContext CreateContext(bool? routeQualified, string? routeTenant)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        object[] metadata = routeQualified is { } qualified ? [new OpenEhrTenantScopeMetadata(qualified)] : [];
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), "test"));
        if (routeTenant is not null)
        {
            context.Request.RouteValues["tenantId"] = routeTenant;
        }

        return context;
    }

    private static ITenantRegistry Registry(int? knownTenant = null, int? singleTenantId = null)
    {
        ITenantRegistry registry = Substitute.For<ITenantRegistry>();
        registry.Mode.Returns(singleTenantId is null ? TenancyMode.MultiTenant : TenancyMode.SingleTenant);
        registry.SingleTenantId.Returns(singleTenantId);
        registry.IsKnown(Arg.Any<int>()).Returns(call => call.Arg<int>() == knownTenant);

        return registry;
    }

    private static string ReadBody(DefaultHttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);

        return reader.ReadToEnd();
    }
}
