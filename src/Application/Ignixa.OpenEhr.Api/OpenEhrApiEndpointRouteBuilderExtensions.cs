// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.ContentNegotiation;
using Ignixa.OpenEhr.Api.Endpoints;
using Ignixa.OpenEhr.Api.Routing;
using Ignixa.OpenEhr.Api.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Api;

/// <summary>Maps the openEHR REST API.</summary>
public static class OpenEhrApiEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps the tenant-qualified API, and the unqualified API when the host is in
    /// <see cref="TenancyMode.SingleTenant"/> mode. Every endpoint requires authentication.
    /// </summary>
    public static IEndpointRouteBuilder MapOpenEhrApi(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        MapGroup(endpoints, OpenEhrRoutes.TenantBase, routeQualified: true);

        // The registry is the single source of truth for the mode; the unqualified route exists only for one tenant.
        if (endpoints.ServiceProvider.GetRequiredService<ITenantRegistry>().Mode == TenancyMode.SingleTenant)
        {
            MapGroup(endpoints, OpenEhrRoutes.SingleTenantBase, routeQualified: false);
        }

        return endpoints;
    }

    private static void MapGroup(IEndpointRouteBuilder endpoints, string prefix, bool routeQualified)
    {
        RouteGroupBuilder group = endpoints.MapGroup(prefix)
            .RequireAuthorization()
            .WithMetadata(new OpenEhrTenantScopeMetadata(routeQualified))
            .AddEndpointFilter<OpenEhrContentNegotiationFilter>();

        MapOpenEhrEndpoints(group);
    }

    // Both base routes serve the same endpoints. Later tasks add the /ehr, /definition and /query groups here.
    private static void MapOpenEhrEndpoints(RouteGroupBuilder group)
    {
        group.MapSystemEndpoints();
    }
}
