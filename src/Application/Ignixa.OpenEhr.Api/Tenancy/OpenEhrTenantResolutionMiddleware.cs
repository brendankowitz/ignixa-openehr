// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Routing;
using Ignixa.OpenEhr.Domain;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Tenancy;

/// <summary>
/// Resolves the tenant of tenant-scoped endpoints and exposes it as <see cref="TenantContext"/>. Runs after
/// authorization, so an unauthenticated caller learns nothing about which tenants exist.
/// </summary>
public sealed class OpenEhrTenantResolutionMiddleware(RequestDelegate next)
{
    /// <summary>Resolves the tenant, or answers 404 when the route names a tenant this host does not serve.</summary>
    public Task InvokeAsync(HttpContext context, ITenantRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(registry);

        if (context.GetEndpoint()?.Metadata is not { } metadata
            || metadata.GetMetadata<OpenEhrTenantAgnosticMetadata>() is not null
            || metadata.GetMetadata<OpenEhrTenantScopeMetadata>() is not { } scope)
        {
            return next(context);
        }

        // The unqualified route never reads route values, so a stray tenantId cannot select another tenant.
        if (!scope.RouteQualified)
        {
            return Resolve(context, registry.SingleTenantId
                ?? throw new InvalidOperationException("An unqualified tenant route is mapped but the host is not in SingleTenant mode."));
        }

        if (!context.Request.RouteValues.TryGetValue(OpenEhrRoutes.TenantIdRouteKey, out object? routeValue))
        {
            throw new InvalidOperationException("A tenant-qualified route has no tenantId route value; the route template is missing {tenantId}.");
        }

        string? text = Convert.ToString(routeValue, CultureInfo.InvariantCulture);
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int tenantId))
        {
            // The openEhrTenantId route constraint only admits canonical positive integers.
            throw new InvalidOperationException("The tenant route value is not an integer; the openEhrTenantId route constraint is missing.");
        }

        return registry.IsKnown(tenantId)
            ? Resolve(context, tenantId)
            : OpenEhrErrors.WriteAsync(context, StatusCodes.Status404NotFound, $"Tenant {tenantId} was not found.", context.RequestAborted);
    }

    private Task Resolve(HttpContext context, int tenantId)
    {
        context.Features.Set(new TenantContext(new TenantId(tenantId)));

        return next(context);
    }
}
