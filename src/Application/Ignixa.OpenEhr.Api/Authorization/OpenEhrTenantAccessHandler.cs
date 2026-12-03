// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Routing;
using Ignixa.OpenEhr.Api.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Authorization;

/// <summary>
/// Decides whether the caller may access the tenant of a tenant-qualified route. It succeeds when the host serves a single
/// tenant, authentication is <see cref="OpenEhrAuthenticationMode.LocalDemo"/>, the endpoint is explicitly marked as not
/// route-qualified (<see cref="OpenEhrTenantScopeMetadata.RouteQualified"/> false), or the caller's
/// <see cref="OpenEhrAuthenticationOptions.TenantClaim"/> lists the route's tenant. An endpoint without the scope marker
/// is never exempt: it falls through to the claim check, which refuses when there is no route tenant, so a missing marker
/// fails closed. Otherwise it does not succeed and the authenticated caller receives 403. It never consults
/// <see cref="ITenantRegistry.IsKnown"/>, so a caller learns nothing about which tenants exist; unknown tenants are
/// answered 404 only after this handler succeeded.
/// </summary>
public sealed class OpenEhrTenantAccessHandler(ITenantRegistry registry, IOptions<OpenEhrAuthenticationOptions> settings)
    : AuthorizationHandler<OpenEhrTenantAccessRequirement>
{
    private const char ClaimValueSeparator = ' ';

    /// <inheritdoc />
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, OpenEhrTenantAccessRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Endpoint routing passes the HttpContext as the resource; anything else cannot be evaluated, so fail closed.
        if (context.Resource is not HttpContext httpContext)
        {
            return Task.CompletedTask;
        }

        OpenEhrAuthenticationOptions authentication = settings.Value;
        if (registry.Mode == TenancyMode.SingleTenant
            || authentication.Mode == OpenEhrAuthenticationMode.LocalDemo
            || httpContext.GetEndpoint()?.Metadata.GetMetadata<OpenEhrTenantScopeMetadata>() is { RouteQualified: false })
        {
            context.Succeed(requirement);

            return Task.CompletedTask;
        }

        if (TryGetRouteTenant(httpContext, out string tenantId)
            && context.User.FindAll(authentication.TenantClaim)
                .SelectMany(claim => claim.Value.Split(ClaimValueSeparator, StringSplitOptions.RemoveEmptyEntries))
                .Contains(tenantId, StringComparer.Ordinal))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }

    private static bool TryGetRouteTenant(HttpContext httpContext, out string tenantId)
    {
        // The openEhrTenantId route constraint guarantees a canonical positive integer; parsing again and formatting it
        // invariantly is what makes the ordinal comparison with claim values exact.
        if (httpContext.Request.RouteValues.TryGetValue(OpenEhrRoutes.TenantIdRouteKey, out object? routeValue)
            && int.TryParse(Convert.ToString(routeValue, CultureInfo.InvariantCulture), NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
        {
            tenantId = parsed.ToString(CultureInfo.InvariantCulture);

            return true;
        }

        tenantId = string.Empty;

        return false;
    }
}
