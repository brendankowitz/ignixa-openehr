// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Tenancy;
using Medino;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>Endpoints at the root of an openEHR base route.</summary>
internal static class SystemEndpoints
{
    /// <summary>
    /// Maps <c>OPTIONS /</c>, the system information document. It is anonymous (the spec declares <c>security: []</c>) and
    /// therefore also tenant-agnostic: it answers identically for every route-valid tenant id, so an unauthenticated
    /// caller cannot learn which tenants exist.
    /// </summary>
    public static void MapSystemEndpoints(this RouteGroupBuilder group)
    {
        group.MapMethods("/", ["OPTIONS"], async (HttpContext context, IMediator mediator, CancellationToken cancellationToken) =>
        {
            OpenEhrSystemInfo systemInfo = await mediator.SendAsync(new GetSystemInfoQuery(), cancellationToken);
            context.Response.Headers.Allow = "OPTIONS";

            return TypedResults.Json(systemInfo);
        })
        .AllowAnonymous()
        .WithMetadata(new OpenEhrTenantAgnosticMetadata());
    }
}
