// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Tenancy;

/// <summary>Access to the tenant resolved for the current request.</summary>
public static class HttpContextTenantExtensions
{
    /// <summary>Gets the tenant resolved for this request.</summary>
    /// <exception cref="InvalidOperationException">
    /// No tenant was resolved: the endpoint is not tenant-scoped or the resolution middleware is not in the pipeline.
    /// </exception>
    public static TenantContext GetTenantContext(this HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Features.Get<TenantContext>()
            ?? throw new InvalidOperationException(
                "No tenant was resolved for this request. The endpoint must carry OpenEhrTenantScopeMetadata and " +
                "OpenEhrTenantResolutionMiddleware must run before it.");
    }
}
