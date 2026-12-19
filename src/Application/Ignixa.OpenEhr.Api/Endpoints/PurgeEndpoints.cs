// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Security.Claims;
using Ignixa.OpenEhr.Api.Authorization;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Admin;
using Ignixa.OpenEhr.Domain.Purge;
using Medino;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>Tenant-admin physical delete, separate from the versioned logical delete routes.</summary>
internal static class PurgeEndpoints
{
    private const string EhrRoute = $"/{{{EhrRouteParameters.EhrId}}}";

    public static void MapPurgeEndpoints(this RouteGroupBuilder group)
    {
        group.RequireAuthorization(OpenEhrAuthorizationPolicies.Admin);
        group.MapDelete("/all", RefuseBulkDelete);
        group.MapDelete(EhrRoute, PurgeEhrAsync);
        group.MapDelete($"{EhrRoute}/composition/{{uid}}", PurgeCompositionAsync);
    }

    private static IResult RefuseBulkDelete(HttpContext context)
    {
        if (ActorId(context.User) is null)
        {
            return FixedError(StatusCodes.Status403Forbidden);
        }

        context.Response.Headers.Allow = string.Empty;
        return FixedError(StatusCodes.Status405MethodNotAllowed);
    }

    private static Task<IResult> PurgeEhrAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken) =>
        DispatchAsync(ehrIdText, uid: null, context, tenant, mediator, cancellationToken);

    private static Task<IResult> PurgeCompositionAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        [FromRoute] string uid,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken) =>
        DispatchAsync(ehrIdText, uid, context, tenant, mediator, cancellationToken);

    private static async Task<IResult> DispatchAsync(
        string ehrIdText,
        string? uid,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        if (ActorId(context.User) is not { } actor)
        {
            return FixedError(StatusCodes.Status403Forbidden);
        }

        if (ReadReason(context.Request.Query) is not { } reason)
        {
            return OpenEhrErrorResult.Of(StatusCodes.Status400BadRequest, "The purge reason is not valid.");
        }

        OpenEhrResult<Guid> ehrId = EhrRouteParameters.Uuid(ehrIdText, EhrRouteParameters.EhrId);
        if (!ehrId.IsSuccess)
        {
            return OpenEhrProblemResults.ToResult(ehrId.Problem, OpenEhrProblemContext.None);
        }

        IRequest<OpenEhrResult<PurgeView>> command = uid is null
            ? new PurgeEhrCommand(tenant.TenantId, ehrId.Value, actor, reason)
            : new PurgeCompositionCommand(tenant.TenantId, ehrId.Value, uid, actor, reason);
        OpenEhrResult<PurgeView> result = await mediator.SendAsync(command, cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : OpenEhrProblemResults.ToResult(result.Problem, OpenEhrProblemContext.None);
    }

    private static string? ActorId(ClaimsPrincipal user)
    {
        // LocalDemo may satisfy the admin policy without authentication. Only use claims from an authenticated identity.
        if (user.Identity is not ClaimsIdentity { IsAuthenticated: true } identity)
        {
            return null;
        }

        string? oid = identity.FindFirst("oid")?.Value;
        string? sub = identity.FindFirst("sub")?.Value;
        return !string.IsNullOrWhiteSpace(oid) ? oid : !string.IsNullOrWhiteSpace(sub) ? sub : null;
    }

    private static PurgeReason? ReadReason(IQueryCollection query)
    {
        if (!query.TryGetValue("reason", out StringValues values))
        {
            return PurgeReason.GdprErasure;
        }

        if (values.Count != 1)
        {
            return null;
        }

        return values[0] switch
        {
            nameof(PurgeReason.GdprErasure) => PurgeReason.GdprErasure,
            nameof(PurgeReason.AdministrativeCorrection) => PurgeReason.AdministrativeCorrection,
            _ => null,
        };
    }

    private static OpenEhrErrorResult FixedError(int status) => OpenEhrErrorResult.Of(status, OpenEhrErrors.GenericMessage(status));
}
