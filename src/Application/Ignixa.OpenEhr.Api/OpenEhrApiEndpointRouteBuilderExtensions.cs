// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Endpoints;
using Ignixa.OpenEhr.Api.Routing;
using Ignixa.OpenEhr.Api.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api;

/// <summary>Maps the openEHR REST API.</summary>
public static class OpenEhrApiEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps the tenant-qualified API, and the unqualified API when the host is in
    /// <see cref="TenancyMode.SingleTenant"/> mode. Every endpoint requires authentication except the anonymous
    /// tenant-agnostic <c>OPTIONS /</c>. The <c>/query</c> group is mapped only when <see cref="OpenEhrAqlOptions.Enabled"/>,
    /// so otherwise its routes match nothing, like any unmapped route. The FHIR Connect operations
    /// (<see cref="OpenEhrRoutes.FhirConnectBase"/>), their admin operation (<see cref="OpenEhrRoutes.FhirConnectAdminBase"/>,
    /// also behind the admin policy) and the FHIR sync admin operation (<see cref="OpenEhrRoutes.FhirSyncAdminBase"/>, behind
    /// the admin policy), as well as template admin (<see cref="OpenEhrRoutes.TemplateAdminBase"/>) and physical delete
    /// (<see cref="OpenEhrRoutes.PurgeAdminBase"/>) operations behind the admin policy, are mapped tenant-qualified only,
    /// with the same tenant scope.
    /// </summary>
    public static IEndpointRouteBuilder MapOpenEhrApi(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        bool aqlEnabled = endpoints.ServiceProvider.GetRequiredService<IOptions<OpenEhrAqlOptions>>().Value.Enabled;
        MapGroup(endpoints, OpenEhrRoutes.TenantBase, routeQualified: true, aqlEnabled);

        // The registry is the single source of truth for the mode; the unqualified route exists only for one tenant.
        if (endpoints.ServiceProvider.GetRequiredService<ITenantRegistry>().Mode == TenancyMode.SingleTenant)
        {
            MapGroup(endpoints, OpenEhrRoutes.SingleTenantBase, routeQualified: false, aqlEnabled);
        }

        endpoints.MapGroup(OpenEhrRoutes.FhirConnectBase).WithOpenEhrTenantScope(routeQualified: true).MapFhirConnectEndpoints();
        endpoints.MapGroup(OpenEhrRoutes.FhirConnectAdminBase).WithOpenEhrTenantScope(routeQualified: true).MapFhirConnectAdminEndpoints();
        endpoints.MapGroup(OpenEhrRoutes.FhirSyncAdminBase).WithOpenEhrTenantScope(routeQualified: true).MapFhirSyncAdminEndpoints();
        endpoints.MapGroup(OpenEhrRoutes.TemplateAdminBase).WithOpenEhrTenantScope(routeQualified: true).MapTemplateAdminEndpoints();
        // Physical delete ignores request bodies and has no success representation to negotiate.
        endpoints.MapGroup(OpenEhrRoutes.PurgeAdminBase).WithOpenEhrTenantAccess(routeQualified: true).MapPurgeEndpoints();

        return endpoints;
    }

    private static void MapGroup(IEndpointRouteBuilder endpoints, string prefix, bool routeQualified, bool aqlEnabled)
    {
        MapOpenEhrEndpoints(endpoints.MapGroup(prefix).WithOpenEhrTenantScope(routeQualified), aqlEnabled);
    }

    // Both base routes serve the same endpoints.
    private static void MapOpenEhrEndpoints(RouteGroupBuilder group, bool aqlEnabled)
    {
        group.MapSystemEndpoints();
        group.MapDefinitionEndpoints();
        group.MapStoredQueryDefinitionEndpoints();
        group.MapEhrEndpoints();
        group.MapEhrStatusEndpoints();
        group.MapCompositionEndpoints();
        group.MapDirectoryEndpoints();
        group.MapContributionEndpoints();
        group.MapItemTagEndpoints();
        if (aqlEnabled)
        {
            group.MapQueryEndpoints();
        }
    }
}
