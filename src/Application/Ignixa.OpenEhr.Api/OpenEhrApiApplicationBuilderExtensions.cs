// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Api.Tenancy;
using Microsoft.AspNetCore.Builder;

namespace Ignixa.OpenEhr.Api;

/// <summary>Request pipeline for the openEHR Api.</summary>
public static class OpenEhrApiApplicationBuilderExtensions
{
    /// <summary>
    /// Adds, in order: the exception middleware, status code pages, routing, the <c>no-store</c> marking of endpoints
    /// that ask for it, authentication, authorization and tenant resolution. Map endpoints after this call.
    /// </summary>
    public static IApplicationBuilder UseOpenEhrApi(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseMiddleware<OpenEhrExceptionMiddleware>();

        // Fills empty 4xx/5xx responses (unmatched routes, 405, the 401 challenge) with an openEHR error body. The
        // middleware skips responses that already have a body or content type and keeps headers such as WWW-Authenticate.
        app.UseStatusCodePages(context => OpenEhrErrors.WriteAsync(
            context.HttpContext,
            context.HttpContext.Response.StatusCode,
            OpenEhrErrors.GenericMessage(context.HttpContext.Response.StatusCode),
            context.HttpContext.RequestAborted));

        app.UseRouting();

        // After routing, so the endpoint is known, and before everything that can answer for it.
        app.Use(OpenEhrNoStoreMetadata.ApplyAsync);
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseMiddleware<OpenEhrTenantResolutionMiddleware>();

        return app;
    }
}
