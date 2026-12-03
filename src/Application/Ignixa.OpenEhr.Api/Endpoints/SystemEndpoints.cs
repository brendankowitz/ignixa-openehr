// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>Endpoints at the root of an openEHR base route.</summary>
internal static class SystemEndpoints
{
    /// <summary>Maps <c>OPTIONS /</c>, the system information document.</summary>
    public static void MapSystemEndpoints(this RouteGroupBuilder group)
    {
        group.MapMethods("/", ["OPTIONS"], (HttpContext context) =>
        {
            context.Response.Headers.Allow = "OPTIONS";

            return TypedResults.Json(OpenEhrSystemInfo.Current);
        });
    }
}
