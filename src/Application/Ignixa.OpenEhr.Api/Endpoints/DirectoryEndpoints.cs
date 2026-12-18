// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Api.ContentNegotiation;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Rm;
using Medino;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>Maps the canonical FOLDER transport for an EHR's versioned directory.</summary>
internal static class DirectoryEndpoints
{
    private const string DirectorySegment = "directory";
    private const int MaxPathUtf8Bytes = 1024;
    private const string Json = OpenEhrMediaTypes.Json;
    private const string Xml = OpenEhrMediaTypes.Xml;
    private const OpenEhrProblemContext WriteContext = OpenEhrProblemContext.DirectoryChange | OpenEhrProblemContext.UnprocessableAsBadRequest;
    private const OpenEhrProblemContext ConditionalWriteContext = WriteContext | OpenEhrProblemContext.IfMatchUpdate;

    public static void MapDirectoryEndpoints(this RouteGroupBuilder group)
    {
        string directory = $"/ehr/{{{EhrRouteParameters.EhrId}}}/{DirectorySegment}";
        group.MapPost(directory, CreateAsync).WithOpenEhrMediaTypes([Json, Xml], [Json, Xml]);
        group.MapPut(directory, UpdateAsync).WithOpenEhrMediaTypes([Json, Xml], [Json, Xml]);
        group.MapDelete(directory, DeleteAsync).WithOpenEhrNoRepresentation([]);
        group.MapGet(directory, GetCurrentOrAtTimeAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
        group.MapGet($"{directory}/{{{EhrRouteParameters.VersionUid}}}", GetExactAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
    }

    private static Task<IResult> CreateAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrApiOptions> options,
        CancellationToken cancellationToken) =>
        WriteAsync(ehrIdText, context, tenant, mediator, options.Value, created: true, cancellationToken);

    private static Task<IResult> UpdateAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrApiOptions> options,
        CancellationToken cancellationToken) =>
        WriteAsync(ehrIdText, context, tenant, mediator, options.Value, created: false, cancellationToken);

    private static async Task<IResult> WriteAsync(
        string ehrIdText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        OpenEhrApiOptions options,
        bool created,
        CancellationToken cancellationToken)
    {
        if (OpenEhrRmContent.IdentifierNotAcceptable(context.Request) is { } notAcceptable)
        {
            return notAcceptable;
        }

        OpenEhrResult<Guid> ehrId = EhrRouteParameters.Uuid(ehrIdText, EhrRouteParameters.EhrId);
        if (!ehrId.IsSuccess)
        {
            return Problem(ehrId.Problem);
        }

        string? precedingUid = null;
        if (!created)
        {
            OpenEhrResult<ObjectVersionId> match = OpenEhrIfMatch.From(context.Request);
            if (!match.IsSuccess)
            {
                return Problem(match.Problem);
            }

            precedingUid = match.Value.ToString();
        }

        OpenEhrResult<AuditInput> audit = OpenEhrAuditHeaders.From(context.Request);
        if (!audit.IsSuccess)
        {
            return Problem(audit.Problem);
        }

        OpenEhrResult<Folder> content = await OpenEhrRmContent.ReadAsync<Folder>(context.Request, options, cancellationToken);
        if (!content.IsSuccess)
        {
            return Problem(content.Problem, WriteContext);
        }

        IRequest<OpenEhrResult<VersionView>> command = precedingUid is null
            ? new CreateDirectoryCommand(tenant.TenantId, ehrId.Value, content.Value, audit.Value)
            : new UpdateDirectoryCommand(tenant.TenantId, ehrId.Value, precedingUid, content.Value, audit.Value);
        OpenEhrResult<VersionView> result = await mediator.SendAsync(command, cancellationToken);
        return result.IsSuccess
            ? VersionResults.Written(context, OpenEhrPrefer.From(context.Request), result.Value, created,
                "ehr", ehrId.Value.ToString("D"), DirectorySegment, result.Value.Uid.ToString())
            : Problem(result.Problem, created ? WriteContext : ConditionalWriteContext);
    }

    private static async Task<IResult> DeleteAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        OpenEhrResult<Guid> ehrId = EhrRouteParameters.Uuid(ehrIdText, EhrRouteParameters.EhrId);
        if (!ehrId.IsSuccess)
        {
            return Problem(ehrId.Problem);
        }

        OpenEhrResult<ObjectVersionId> match = OpenEhrIfMatch.From(context.Request);
        if (!match.IsSuccess)
        {
            return Problem(match.Problem);
        }

        OpenEhrResult<AuditInput> audit = OpenEhrAuditHeaders.From(context.Request);
        if (!audit.IsSuccess)
        {
            return Problem(audit.Problem);
        }

        OpenEhrResult<VersionView> result = await mediator.SendAsync(
            new DeleteDirectoryCommand(tenant.TenantId, ehrId.Value, match.Value.ToString(), audit.Value), cancellationToken);
        if (!result.IsSuccess)
        {
            return Problem(result.Problem, OpenEhrProblemContext.DirectoryChange | OpenEhrProblemContext.IfMatchUpdate);
        }

        // PUT restores the same directory by matching this deletion version, not its predecessor.
        context.Response.Headers.ETag = OpenEhrETag.Weak(result.Value.Uid.ToString());
        return TypedResults.NoContent();
    }

    private static Task<IResult> GetCurrentOrAtTimeAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        [FromServices] DirectoryGuardrailOptions guardrails,
        CancellationToken cancellationToken) =>
        GetAsync(ehrIdText, null, context, tenant, mediator, guardrails, cancellationToken);

    private static Task<IResult> GetExactAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        [FromRoute(Name = EhrRouteParameters.VersionUid)] string versionUidText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        [FromServices] DirectoryGuardrailOptions guardrails,
        CancellationToken cancellationToken) =>
        GetAsync(ehrIdText, versionUidText, context, tenant, mediator, guardrails, cancellationToken);

    private static async Task<IResult> GetAsync(
        string ehrIdText,
        string? versionUidText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        DirectoryGuardrailOptions guardrails,
        CancellationToken cancellationToken)
    {
        OpenEhrResult<Guid> ehrId = EhrRouteParameters.Uuid(ehrIdText, EhrRouteParameters.EhrId);
        if (!ehrId.IsSuccess)
        {
            return Problem(ehrId.Problem);
        }

        DateTimeOffset? atTime = null;
        if (versionUidText is null)
        {
            if (!OpenEhrVersionAtTime.TryParse(context.Request, out atTime))
            {
                return Problem(OpenEhrVersionAtTime.Invalid);
            }
        }
        else
        {
            OpenEhrResult<ObjectVersionId> version = EhrRouteParameters.Version(versionUidText, EhrRouteParameters.VersionUid);
            if (!version.IsSuccess)
            {
                return Problem(version.Problem);
            }
        }

        StringValues path = context.Request.Query["path"];
        if (path.Count > 1)
        {
            return OpenEhrErrorResult.Of(StatusCodes.Status400BadRequest, "The path parameter must occur at most once.");
        }

        string? pathText = path.Count == 0 ? null : path[0];
        if (pathText is not null && ExceedsPathLimits(pathText, guardrails.MaxDepth))
        {
            return OpenEhrErrorResult.Of(StatusCodes.Status400BadRequest, "The path parameter exceeds the directory path limits.");
        }

        OpenEhrResult<DirectoryView> result = await mediator.SendAsync(
            new GetDirectoryQuery(tenant.TenantId, ehrId.Value, versionUidText, atTime, pathText),
            cancellationToken);
        if (!result.IsSuccess)
        {
            return Problem(result.Problem);
        }

        DirectoryView selected = result.Value;
        return selected.IsDeleted
            ? TypedResults.NoContent()
            : VersionResults.Read(context, selected.Version, selected.Folder ?? throw new InvalidOperationException("The selected directory version has no folder."));
    }

    private static bool ExceedsPathLimits(string path, int maxDepth)
    {
        if (path.Length > MaxPathUtf8Bytes || Encoding.UTF8.GetByteCount(path) > MaxPathUtf8Bytes)
        {
            return true;
        }

        // Match the lookup's optional outer slashes without normalizing the path sent to Application.
        ReadOnlySpan<char> relative = path.AsSpan();
        relative = !relative.IsEmpty && relative[0] == '/' ? relative[1..] : relative;
        relative = !relative.IsEmpty && relative[^1] == '/' ? relative[..^1] : relative;
        return !relative.IsEmpty && relative.Count('/') >= maxDepth;
    }

    private static OpenEhrErrorResult Problem(OpenEhrProblem problem, OpenEhrProblemContext context = OpenEhrProblemContext.None) =>
        OpenEhrProblemResults.ToResult(problem, context);
}
