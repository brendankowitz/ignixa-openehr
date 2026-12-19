// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Authorization;
using Ignixa.OpenEhr.Api.ContentNegotiation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ignixa.OpenEhr.Api.Tenancy;

/// <summary>The conventions every tenant-scoped openEHR route group shares.</summary>
public static class OpenEhrTenantScopeRouteGroupExtensions
{
    /// <summary>
    /// Makes every endpoint of <paramref name="group"/> tenant-scoped: it requires an authenticated caller who may access
    /// the route's tenant (<see cref="OpenEhrAuthorizationPolicies.TenantAccess"/>), has its tenant resolved before it runs,
    /// and negotiates openEHR media types.
    /// </summary>
    /// <param name="group">The group to convert; endpoints added later inherit the conventions.</param>
    /// <param name="routeQualified">
    /// True when the group's prefix carries the tenant (<c>/tenant/{tenantId}/...</c>); false for the unqualified
    /// single-tenant prefix.
    /// </param>
    public static RouteGroupBuilder WithOpenEhrTenantScope(this RouteGroupBuilder group, bool routeQualified) =>
        group.WithOpenEhrTenantAccess(routeQualified).AddEndpointFilter<OpenEhrContentNegotiationFilter>();

    internal static RouteGroupBuilder WithOpenEhrTenantAccess(this RouteGroupBuilder group, bool routeQualified)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group.RequireAuthorization(OpenEhrAuthorizationPolicies.TenantAccess)
            .WithMetadata(new OpenEhrTenantScopeMetadata(routeQualified));
    }
}
