// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Authorization;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Api.ContentNegotiation;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Templates;
using Medino;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>Ignixa's tenant-qualified ADL 1.4 template lifecycle extension.</summary>
internal static class TemplateAdminEndpoints
{
    private const string TemplateIdRouteKey = "template_id";
    private const string TemplateRoute = $"/{{{TemplateIdRouteKey}}}";
    private const string Json = "application/json";

    public static void MapTemplateAdminEndpoints(this RouteGroupBuilder group)
    {
        group.RequireAuthorization(OpenEhrAuthorizationPolicies.Admin);
        group.MapPut(TemplateRoute, ReplaceTemplateAsync).WithOpenEhrMediaTypes(["application/xml"], [Json]);
        group.MapDelete(TemplateRoute, DeleteTemplateAsync).WithOpenEhrMediaTypes([], [Json]);
    }

    private static async Task<IResult> ReplaceTemplateAsync(
        [FromRoute(Name = TemplateIdRouteKey)] string templateId,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrApiOptions> options,
        [FromServices] OpenEhrApplicationOptions applicationOptions,
        CancellationToken cancellationToken)
    {
        if (DefinitionEndpoints.ValidateTemplateIdLength(templateId, applicationOptions) is { } idError)
        {
            return idError;
        }

        (string? optXml, OpenEhrErrorResult? error) = await TemplateUploadContent.ReadAsync(
            context.Request, options.Value.MaxTemplateUploadBytes, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        return ToResult(await mediator.SendAsync(new ReplaceTemplateCommand(tenant.TenantId, templateId, optXml!), cancellationToken));
    }

    private static async Task<IResult> DeleteTemplateAsync(
        [FromRoute(Name = TemplateIdRouteKey)] string templateId,
        TenantContext tenant,
        IMediator mediator,
        [FromServices] OpenEhrApplicationOptions applicationOptions,
        CancellationToken cancellationToken) =>
        DefinitionEndpoints.ValidateTemplateIdLength(templateId, applicationOptions)
        ?? ToResult(await mediator.SendAsync(new DeleteTemplateCommand(tenant.TenantId, templateId), cancellationToken));

    private static IResult ToResult(OpenEhrResult<TemplateView> result) =>
        result.IsSuccess
            ? TypedResults.Json(TemplateListItem.From(result.Value))
            : OpenEhrProblemResults.ToResult(result.Problem, OpenEhrProblemContext.None);
}
