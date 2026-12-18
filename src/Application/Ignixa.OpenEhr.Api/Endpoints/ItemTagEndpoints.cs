// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Api.ContentNegotiation;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Tags;
using Ignixa.OpenEhr.Domain;
using Medino;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>Standalone JSON ITEM_TAG routes (experimental, ITS-REST 1.1.0).</summary>
internal static class ItemTagEndpoints
{
    private const string Ehr = $"/ehr/{{{EhrRouteParameters.EhrId}}}";
    private const string Json = OpenEhrMediaTypes.Json;
    private const string TagKey = "tag_key";
    private const string TagValue = "tag_value";
    private const string TagTargetPath = "tag_target_path";

    public static void MapItemTagEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet($"{Ehr}/tags", ListAsync).WithOpenEhrMediaTypes([], [Json]);
        MapTarget(group, "composition", VersionedObjectKind.Composition);
        MapTarget(group, "ehr_status", VersionedObjectKind.EhrStatus);
    }

    private static void MapTarget(RouteGroupBuilder group, string segment, VersionedObjectKind kind)
    {
        RouteGroupBuilder target = group.MapGroup($"{Ehr}/{segment}/{{{EhrRouteParameters.UidBasedId}}}")
            .WithMetadata(new TargetKind(kind));
        target.MapGet("/tags", GetAsync).WithOpenEhrMediaTypes([], [Json]);
        target.MapPut("/tags", SetAsync).WithMetadata(new OpenEhrMediaTypesMetadata([Json], [Json])
        {
            AcceptOnlyForReturnRepresentation = true,
        });
        target.MapDelete("/tags/{key}", DeleteAsync).WithOpenEhrNoRepresentation([]);
    }

    private static async Task<IResult> ListAsync(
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

        IQueryCollection query = context.Request.Query;
        StringValues key = query[TagKey];
        StringValues value = query[TagValue];
        StringValues targetPath = query[TagTargetPath];
        string? repeated = key.Count > 1 ? TagKey : value.Count > 1 ? TagValue : targetPath.Count > 1 ? TagTargetPath : null;
        if (repeated is not null)
        {
            return Problem(new OpenEhrProblem.Invalid([$"{repeated} must not be repeated."]));
        }

        OpenEhrResult<IReadOnlyList<ItemTagView>> result = await mediator.SendAsync(
            new ListEhrItemTagsQuery(tenant.TenantId, ehrId.Value, key.FirstOrDefault(), value.FirstOrDefault(), targetPath.FirstOrDefault()),
            cancellationToken);
        return result.IsSuccess ? JsonTags(result.Value) : Problem(result.Problem);
    }

    private static async Task<IResult> GetAsync(
        [AsParameters] TargetRoute route,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        OpenEhrResult<Guid> ehrId = route.Validate();
        if (!ehrId.IsSuccess)
        {
            return Problem(ehrId.Problem);
        }

        OpenEhrResult<IReadOnlyList<ItemTagView>> result = await mediator.SendAsync(
            new GetItemTagsQuery(tenant.TenantId, ehrId.Value, KindOf(context), route.UidBasedId), cancellationToken);
        return result.IsSuccess ? JsonTags(result.Value) : Problem(result.Problem);
    }

    private static async Task<IResult> SetAsync(
        [AsParameters] TargetRoute route,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrApiOptions> options,
        CancellationToken cancellationToken)
    {
        OpenEhrResult<Guid> ehrId = route.Validate();
        if (!ehrId.IsSuccess)
        {
            return Problem(ehrId.Problem);
        }

        byte[] body = await OpenEhrJsonContent.ReadBodyAsync(context.Request, options.Value, cancellationToken);
        OpenEhrResult<IReadOnlyList<ItemTagInput>> tags = ItemTagRequest.Parse(body);
        if (!tags.IsSuccess)
        {
            return Problem(tags.Problem);
        }

        OpenEhrResult<IReadOnlyList<ItemTagView>> result = await mediator.SendAsync(
            new SetItemTagsCommand(tenant.TenantId, ehrId.Value, KindOf(context), route.UidBasedId, tags.Value), cancellationToken);
        if (!result.IsSuccess)
        {
            return Problem(result.Problem);
        }

        OpenEhrPrefer prefer = OpenEhrPrefer.From(context.Request);
        if (prefer.Return != OpenEhrReturnPreference.Identifier)
        {
            prefer.SetPreferenceApplied(context.Response);
        }

        return prefer.Return == OpenEhrReturnPreference.Representation ? JsonTags(result.Value) : TypedResults.NoContent();
    }

    private static async Task<IResult> DeleteAsync(
        [AsParameters] TargetRoute route,
        [FromRoute] string key,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        // Routing preserves encoded slashes, so the bound value can also look like a literal key.
        if (key.Contains("%2F", StringComparison.OrdinalIgnoreCase))
        {
            return Problem(new OpenEhrProblem.Invalid(["The tag key cannot be addressed as a single URL path segment."]));
        }

        OpenEhrResult<Guid> ehrId = route.Validate();
        if (!ehrId.IsSuccess)
        {
            return Problem(ehrId.Problem);
        }

        OpenEhrResult<ItemTagsDeleted> result = await mediator.SendAsync(
            new DeleteItemTagCommand(tenant.TenantId, ehrId.Value, KindOf(context), route.UidBasedId, key), cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : Problem(result.Problem);
    }

    private static IResult JsonTags(IReadOnlyList<ItemTagView> tags) => TypedResults.Json(tags.Select(ItemTagResponse.From).ToArray());

    private static VersionedObjectKind KindOf(HttpContext context) => context.GetEndpoint()!.Metadata.GetRequiredMetadata<TargetKind>().Kind;

    private static OpenEhrErrorResult Problem(OpenEhrProblem problem) => OpenEhrProblemResults.ToResult(problem, OpenEhrProblemContext.None);

    private sealed record TargetKind(VersionedObjectKind Kind);

    private sealed record TargetRoute(
        [property: FromRoute(Name = EhrRouteParameters.EhrId)] string EhrId,
        [property: FromRoute(Name = EhrRouteParameters.UidBasedId)] string UidBasedId)
    {
        public OpenEhrResult<Guid> Validate()
        {
            OpenEhrResult<Guid> ehrId = EhrRouteParameters.Uuid(EhrId, EhrRouteParameters.EhrId);
            if (!ehrId.IsSuccess)
            {
                return ehrId;
            }

            OpenEhrResult<string> uid = EhrRouteParameters.UidBased(UidBasedId);
            return uid.IsSuccess ? ehrId : uid.Problem;
        }
    }
}
