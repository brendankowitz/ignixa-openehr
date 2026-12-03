// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Security.Claims;
using Ignixa.OpenEhr.Api.Authorization;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Ignixa.OpenEhr.Api.Tests.Authorization;

public sealed class OpenEhrTenantAccessHandlerTests
{
    [Fact]
    public async Task GivenAResourceThatIsNotAnHttpContext_WhenHandled_ThenItFailsClosed()
    {
        AuthorizationHandlerContext context = Context(resource: new object(), routeTenant: null, claims: [], routeQualified: true);

        await Handler(TenancyMode.MultiTenant, OpenEhrAuthenticationMode.JwtBearer).HandleAsync(context);

        context.HasSucceeded.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenARouteQualifiedEndpointAndAMatchingClaim_WhenHandled_ThenSucceeds()
    {
        AuthorizationHandlerContext context = Context(routeTenant: "2", claims: [new Claim("tenant_id", "2")], routeQualified: true);

        await Handler(TenancyMode.MultiTenant, OpenEhrAuthenticationMode.JwtBearer).HandleAsync(context);

        context.HasSucceeded.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenARouteQualifiedEndpointWithoutTheClaim_WhenHandled_ThenItDoesNotSucceed()
    {
        AuthorizationHandlerContext context = Context(routeTenant: "2", claims: [new Claim("tenant_id", "1")], routeQualified: true);

        await Handler(TenancyMode.MultiTenant, OpenEhrAuthenticationMode.JwtBearer).HandleAsync(context);

        context.HasSucceeded.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenARouteQualifiedEndpointWithoutARouteTenant_WhenHandled_ThenItFailsClosed()
    {
        AuthorizationHandlerContext context = Context(routeTenant: null, claims: [new Claim("tenant_id", "1")], routeQualified: true);

        await Handler(TenancyMode.MultiTenant, OpenEhrAuthenticationMode.JwtBearer).HandleAsync(context);

        context.HasSucceeded.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenAnUnqualifiedEndpoint_WhenHandled_ThenSucceedsWithoutAClaim()
    {
        AuthorizationHandlerContext context = Context(routeTenant: null, claims: [], routeQualified: false);

        await Handler(TenancyMode.MultiTenant, OpenEhrAuthenticationMode.JwtBearer).HandleAsync(context);

        context.HasSucceeded.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenAnEndpointWithoutTenantScopeAndNoClaim_WhenHandled_ThenItDoesNotSucceedSoAMissingMarkerCannotBypassTenantAccess()
    {
        AuthorizationHandlerContext context = Context(routeTenant: "2", claims: [], routeQualified: null);

        await Handler(TenancyMode.MultiTenant, OpenEhrAuthenticationMode.JwtBearer).HandleAsync(context);

        context.HasSucceeded.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenAnEndpointWithoutTenantScopeAndNoRouteTenant_WhenHandled_ThenItDoesNotSucceed()
    {
        AuthorizationHandlerContext context = Context(routeTenant: null, claims: [new Claim("tenant_id", "1")], routeQualified: null);

        await Handler(TenancyMode.MultiTenant, OpenEhrAuthenticationMode.JwtBearer).HandleAsync(context);

        context.HasSucceeded.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenAnEndpointWithoutTenantScopeButAMatchingClaim_WhenHandled_ThenTheClaimCheckStillApplies()
    {
        AuthorizationHandlerContext context = Context(routeTenant: "2", claims: [new Claim("tenant_id", "2")], routeQualified: null);

        await Handler(TenancyMode.MultiTenant, OpenEhrAuthenticationMode.JwtBearer).HandleAsync(context);

        context.HasSucceeded.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenSingleTenantMode_WhenHandled_ThenSucceedsWithoutAClaim()
    {
        AuthorizationHandlerContext context = Context(routeTenant: "1", claims: [], routeQualified: true);

        await Handler(TenancyMode.SingleTenant, OpenEhrAuthenticationMode.JwtBearer).HandleAsync(context);

        context.HasSucceeded.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenLocalDemoAuthentication_WhenHandled_ThenSucceedsWithoutAClaim()
    {
        AuthorizationHandlerContext context = Context(routeTenant: "2", claims: [], routeQualified: true);

        await Handler(TenancyMode.MultiTenant, OpenEhrAuthenticationMode.LocalDemo).HandleAsync(context);

        context.HasSucceeded.ShouldBeTrue();
    }

    private static OpenEhrTenantAccessHandler Handler(TenancyMode tenancy, OpenEhrAuthenticationMode authentication)
    {
        ITenantRegistry registry = Substitute.For<ITenantRegistry>();
        registry.Mode.Returns(tenancy);

        return new OpenEhrTenantAccessHandler(registry, Options.Create(new OpenEhrAuthenticationOptions { Mode = authentication }));
    }

    private static AuthorizationHandlerContext Context(string? routeTenant, Claim[] claims, bool? routeQualified, object? resource = null)
    {
        var httpContext = new DefaultHttpContext();
        object[] metadata = routeQualified is { } qualified ? [new OpenEhrTenantScopeMetadata(qualified)] : [];
        httpContext.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), "test"));
        if (routeTenant is not null)
        {
            httpContext.Request.RouteValues["tenantId"] = routeTenant;
        }

        var user = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));

        return new AuthorizationHandlerContext([new OpenEhrTenantAccessRequirement()], user, resource ?? httpContext);
    }
}
