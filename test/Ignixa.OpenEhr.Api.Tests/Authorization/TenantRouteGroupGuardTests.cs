// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Authorization;
using Ignixa.OpenEhr.Api.Routing;
using Ignixa.OpenEhr.Api.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Api.Tests.Authorization;

/// <summary>
/// Guards the real composition: every endpoint the Web host maps under an openEHR base route must carry the tenant access
/// policy and the matching tenant scope marker, so a future group or endpoint cannot silently skip tenant authorization
/// (the handler fails closed on a missing marker, but this pins the wiring itself).
/// </summary>
public sealed class TenantRouteGroupGuardTests
{
    [Fact]
    public async Task GivenSingleTenantMode_WhenTheWebHostMapsItsEndpoints_ThenEveryOpenEhrEndpointCarriesTheTenantPolicyAndTheMatchingScope()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Tenancy:Mode", "SingleTenant");

        RouteEndpoint[] tenantEndpoints = OpenEhrEndpoints(factory, OpenEhrRoutes.TenantBase);
        RouteEndpoint[] unqualifiedEndpoints = OpenEhrEndpoints(factory, OpenEhrRoutes.SingleTenantBase);

        AssertGuarded(tenantEndpoints, routeQualified: true);
        AssertGuarded(unqualifiedEndpoints, routeQualified: false);
    }

    [Fact]
    public async Task GivenMultiTenantMode_WhenTheWebHostMapsItsEndpoints_ThenEveryOpenEhrEndpointIsTenantQualifiedAndGuarded()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Tenancy:Mode", "MultiTenant")
            .WithSetting("OpenEhr:Tenancy:Tenants:1:TenantId", "2");

        RouteEndpoint[] tenantEndpoints = OpenEhrEndpoints(factory, OpenEhrRoutes.TenantBase);
        RouteEndpoint[] unqualifiedEndpoints = OpenEhrEndpoints(factory, OpenEhrRoutes.SingleTenantBase);

        AssertGuarded(tenantEndpoints, routeQualified: true);
        unqualifiedEndpoints.ShouldBeEmpty();
    }

    private static RouteEndpoint[] OpenEhrEndpoints(OpenEhrFactory factory, string baseRoute) => factory.Services
        .GetRequiredService<EndpointDataSource>()
        .Endpoints
        .OfType<RouteEndpoint>()
        .Where(endpoint => IsUnder(endpoint, baseRoute))
        .ToArray();

    // Compares whole route segments so the unqualified base is not confused with the tenant base that contains it.
    private static bool IsUnder(RouteEndpoint endpoint, string baseRoute)
    {
        string? route = endpoint.RoutePattern.RawText;

        return route is not null
            && (route.Equals(baseRoute, StringComparison.Ordinal) || route.StartsWith(baseRoute + "/", StringComparison.Ordinal));
    }

    private static void AssertGuarded(RouteEndpoint[] endpoints, bool routeQualified)
    {
        endpoints.ShouldNotBeEmpty();
        foreach (RouteEndpoint endpoint in endpoints)
        {
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .ShouldContain(
                    data => data.Policy == OpenEhrAuthorizationPolicies.TenantAccess,
                    $"{endpoint.DisplayName} must require the tenant access policy.");
            endpoint.Metadata.GetMetadata<OpenEhrTenantScopeMetadata>()
                .ShouldBe(new OpenEhrTenantScopeMetadata(routeQualified), $"{endpoint.DisplayName} must carry the matching tenant scope.");
        }
    }
}
