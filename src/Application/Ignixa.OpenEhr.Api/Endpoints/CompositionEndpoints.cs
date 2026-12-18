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
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Medino;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The COMPOSITION and VERSIONED_COMPOSITION endpoints of the EHR API (ITS-REST 1.1.0, specifications-ITS-REST commit
/// <c>9d25ea783f790512e05f908ef743626b4f7e8d2c</c>, <c>ehr-validation.openapi.yaml</c>), in canonical JSON or canonical
/// XML (<see cref="OpenEhrRmContent"/>).
/// </summary>
internal static class CompositionEndpoints
{
    private const string Json = OpenEhrMediaTypes.Json;
    private const string Xml = OpenEhrMediaTypes.Xml;
    private const string CompositionSegment = "composition";

    /// <summary>
    /// Maps the COMPOSITION create, read (by version uid, or by versioned object uid: the latest or the one at a time),
    /// update and delete, and the VERSIONED_COMPOSITION reads: the object, its revision history and its versions.
    /// </summary>
    public static void MapCompositionEndpoints(this RouteGroupBuilder group)
    {
        string compositions = $"/ehr/{{{EhrRouteParameters.EhrId}}}/{CompositionSegment}";
        string composition = $"{compositions}/{{{EhrRouteParameters.UidBasedId}}}";
        string versioned = $"/ehr/{{{EhrRouteParameters.EhrId}}}/versioned_composition/{{{EhrRouteParameters.VersionedObjectUid}}}";
        group.MapPost(compositions, CreateCompositionAsync).WithOpenEhrMediaTypes([Json, Xml], [Json, Xml]);
        group.MapGet(composition, GetCompositionAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
        group.MapPut(composition, UpdateCompositionAsync).WithOpenEhrMediaTypes([Json, Xml], [Json, Xml]);
        // A DELETE's 204 has no body and the spec gives it no Accept parameter: Accept is not checked there.
        group.MapDelete(composition, DeleteCompositionAsync).WithOpenEhrNoRepresentation([]);
        group.MapGet(versioned, GetVersionedCompositionAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
        group.MapGet($"{versioned}/revision_history", GetRevisionHistoryAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
        group.MapGet($"{versioned}/version", GetVersionAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
        group.MapGet($"{versioned}/version/{{{EhrRouteParameters.VersionUid}}}", GetVersionByIdAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
    }

    // POST: 201 with the new version's Location, ETag and Last-Modified; the body follows Prefer.
    private static async Task<IResult> CreateCompositionAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrApiOptions> options,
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

        OpenEhrResult<AuditInput> audit = OpenEhrAuditHeaders.From(context.Request);
        if (!audit.IsSuccess)
        {
            return Problem(audit.Problem);
        }

        OpenEhrResult<Composition> content = await OpenEhrRmContent.ReadAsync<Composition>(context.Request, options.Value, cancellationToken);
        if (!content.IsSuccess)
        {
            return Problem(content.Problem);
        }

        OpenEhrResult<VersionView> result = await mediator.SendAsync(
            new CreateCompositionCommand(tenant.TenantId, ehrId.Value, content.Value, audit.Value), cancellationToken);

        return result.IsSuccess ? Written(context, ehrId.Value, result.Value, created: true) : Problem(result.Problem);
    }

    // GET: the COMPOSITION of a version uid, or of a versioned object uid's latest version or the one at version_at_time.
    // A deleted version is 204 with no body.
    private static async Task<IResult> GetCompositionAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        [FromRoute(Name = EhrRouteParameters.UidBasedId)] string uidBasedId,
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

        OpenEhrResult<string> uid = EhrRouteParameters.UidBased(uidBasedId);
        if (!uid.IsSuccess)
        {
            return Problem(uid.Problem);
        }

        if (!OpenEhrVersionAtTime.TryParse(context.Request, out DateTimeOffset? atTime))
        {
            return Problem(OpenEhrVersionAtTime.Invalid);
        }

        OpenEhrResult<VersionView> result = await mediator.SendAsync(
            new GetCompositionQuery(tenant.TenantId, ehrId.Value, uid.Value, atTime), cancellationToken);
        if (!result.IsSuccess)
        {
            return Problem(result.Problem);
        }

        return result.Value.IsDeleted
            ? TypedResults.NoContent()
            : VersionResults.Read(context, result.Value, result.Value.Data ?? throw new InvalidOperationException($"Composition version '{result.Value.Uid}' has no content."));
    }

    // PUT with If-Match: 204 (minimal), or 200 with {"uid"} or the committed COMPOSITION; a stale If-Match is 412.
    private static async Task<IResult> UpdateCompositionAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        [FromRoute(Name = EhrRouteParameters.UidBasedId)] string versionedObjectUidText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrApiOptions> options,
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

        OpenEhrResult<Guid> versionedObjectUid = EhrRouteParameters.Uuid(versionedObjectUidText, "versioned_object_uid");
        if (!versionedObjectUid.IsSuccess)
        {
            return Problem(versionedObjectUid.Problem);
        }

        OpenEhrResult<ObjectVersionId> precedingVersionUid = OpenEhrIfMatch.From(context.Request);
        if (!precedingVersionUid.IsSuccess)
        {
            return Problem(precedingVersionUid.Problem);
        }

        OpenEhrResult<AuditInput> audit = OpenEhrAuditHeaders.From(context.Request);
        if (!audit.IsSuccess)
        {
            return Problem(audit.Problem);
        }

        OpenEhrResult<Composition> content = await OpenEhrRmContent.ReadAsync<Composition>(context.Request, options.Value, cancellationToken);
        if (!content.IsSuccess)
        {
            return Problem(content.Problem);
        }

        OpenEhrResult<VersionView> result = await mediator.SendAsync(
            new UpdateCompositionCommand(tenant.TenantId, ehrId.Value, versionedObjectUid.Value, precedingVersionUid.Value, content.Value, audit.Value),
            cancellationToken);

        return result.IsSuccess
            ? Written(context, ehrId.Value, result.Value, created: false)
            : OpenEhrProblemResults.ToResult(result.Problem, OpenEhrProblemContext.IfMatchUpdate);
    }

    // DELETE of the latest version: 204 with the deletion's version uid as the ETag (no Location: there is no resource to
    // locate); a preceding version that is not the latest is 409 with the latest as the ETag.
    private static async Task<IResult> DeleteCompositionAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        [FromRoute(Name = EhrRouteParameters.UidBasedId)] string precedingVersionUidText,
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

        OpenEhrResult<ObjectVersionId> precedingVersionUid = EhrRouteParameters.Version(precedingVersionUidText, "preceding_version_uid");
        if (!precedingVersionUid.IsSuccess)
        {
            return Problem(precedingVersionUid.Problem);
        }

        OpenEhrResult<AuditInput> audit = OpenEhrAuditHeaders.From(context.Request);
        if (!audit.IsSuccess)
        {
            return Problem(audit.Problem);
        }

        OpenEhrResult<VersionView> result = await mediator.SendAsync(
            new DeleteCompositionCommand(tenant.TenantId, ehrId.Value, precedingVersionUid.Value, audit.Value), cancellationToken);
        if (!result.IsSuccess)
        {
            return OpenEhrProblemResults.ToResult(result.Problem, OpenEhrProblemContext.DirectDelete);
        }

        context.Response.Headers.ETag = OpenEhrETag.Weak(result.Value.Uid.ToString());

        return TypedResults.NoContent();
    }

    private static async Task<IResult> GetVersionedCompositionAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        [FromRoute(Name = EhrRouteParameters.VersionedObjectUid)] string versionedObjectUidText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        OpenEhrResult<Target> target = ReadTarget(ehrIdText, versionedObjectUidText);
        if (!target.IsSuccess)
        {
            return Problem(target.Problem);
        }

        OpenEhrResult<VersionedObjectView> result = await mediator.SendAsync(
            new GetVersionedObjectQuery(tenant.TenantId, target.Value.EhrId, VersionedObjectKind.Composition, target.Value.ObjectUid), cancellationToken);

        return result.IsSuccess
            ? OpenEhrRmContent.Result(context, OpenEhrRmResources.VersionedComposition(result.Value))
            : Problem(result.Problem);
    }

    private static async Task<IResult> GetRevisionHistoryAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        [FromRoute(Name = EhrRouteParameters.VersionedObjectUid)] string versionedObjectUidText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        OpenEhrResult<Target> target = ReadTarget(ehrIdText, versionedObjectUidText);
        if (!target.IsSuccess)
        {
            return Problem(target.Problem);
        }

        OpenEhrResult<RevisionHistory> result = await mediator.SendAsync(
            new GetRevisionHistoryQuery(tenant.TenantId, target.Value.EhrId, VersionedObjectKind.Composition, target.Value.ObjectUid), cancellationToken);

        return result.IsSuccess ? OpenEhrRmContent.Result(context, result.Value) : Problem(result.Problem);
    }

    private static Task<IResult> GetVersionAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrId,
        [FromRoute(Name = EhrRouteParameters.VersionedObjectUid)] string versionedObjectUid,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken) =>
        ReadVersionAsync(ehrId, versionedObjectUid, versionUid: null, context, tenant, mediator, cancellationToken);

    private static Task<IResult> GetVersionByIdAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrId,
        [FromRoute(Name = EhrRouteParameters.VersionedObjectUid)] string versionedObjectUid,
        [FromRoute(Name = EhrRouteParameters.VersionUid)] string versionUid,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken) =>
        ReadVersionAsync(ehrId, versionedObjectUid, versionUid, context, tenant, mediator, cancellationToken);

    // The ORIGINAL_VERSION, the latest, the one at version_at_time or the one with version_uid (version_at_time is not
    // read then); a deleted version is answered like any other (200, lifecycle state deleted, no data).
    private static async Task<IResult> ReadVersionAsync(
        string ehrIdText,
        string versionedObjectUidText,
        string? versionUid,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        OpenEhrResult<Target> target = ReadTarget(ehrIdText, versionedObjectUidText);
        if (!target.IsSuccess)
        {
            return Problem(target.Problem);
        }

        // /version/{version_uid} declares no version_at_time: the uid alone selects there.
        OpenEhrResult<VersionSelector> selector = versionUid is null
            ? VersionSelector.Read(context.Request, versionUidText: null)
            : VersionSelector.ByUid(versionUid);
        if (!selector.IsSuccess)
        {
            return Problem(selector.Problem);
        }

        OpenEhrResult<VersionView> result = await mediator.SendAsync(
            new GetVersionQuery(
                tenant.TenantId,
                target.Value.EhrId,
                VersionedObjectKind.Composition,
                target.Value.ObjectUid,
                selector.Value.VersionUid,
                selector.Value.AtTime),
            cancellationToken);

        return result.IsSuccess
            ? VersionResults.Read(context, result.Value, OpenEhrRmResources.OriginalVersion<Composition>(result.Value))
            : Problem(result.Problem);
    }

    private static IResult Written(HttpContext context, Guid ehrId, VersionView version, bool created) =>
        VersionResults.Written(
            context, OpenEhrPrefer.From(context.Request), version, created, "ehr", ehrId.ToString("D"), CompositionSegment, version.Uid.ToString());

    private static OpenEhrResult<Target> ReadTarget(string ehrIdText, string versionedObjectUidText)
    {
        OpenEhrResult<Guid> ehrId = EhrRouteParameters.Uuid(ehrIdText, EhrRouteParameters.EhrId);
        if (!ehrId.IsSuccess)
        {
            return ehrId.Problem;
        }

        OpenEhrResult<Guid> objectUid = EhrRouteParameters.Uuid(versionedObjectUidText, EhrRouteParameters.VersionedObjectUid);
        if (!objectUid.IsSuccess)
        {
            return objectUid.Problem;
        }

        return new Target(ehrId.Value, objectUid.Value);
    }

    private static OpenEhrErrorResult Problem(OpenEhrProblem problem) => OpenEhrProblemResults.ToResult(problem, OpenEhrProblemContext.None);

    private sealed record Target(Guid EhrId, Guid ObjectUid);
}
