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
using Ignixa.OpenEhr.Application.Ehrs;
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
/// The EHR_STATUS and VERSIONED_EHR_STATUS endpoints of the EHR API (ITS-REST 1.1.0, specifications-ITS-REST commit
/// <c>9d25ea783f790512e05f908ef743626b4f7e8d2c</c>, <c>ehr-validation.openapi.yaml</c>), in canonical JSON or canonical
/// XML (<see cref="OpenEhrRmContent"/>).
/// </summary>
internal static class EhrStatusEndpoints
{
    private const string Json = OpenEhrMediaTypes.Json;
    private const string Xml = OpenEhrMediaTypes.Xml;
    private const string EhrStatusSegment = "ehr_status";

    /// <summary>
    /// Maps the EHR_STATUS read (latest, at a time, or by version uid) and update, and the VERSIONED_EHR_STATUS reads: the
    /// object, its revision history and its versions (latest, at a time, or by version uid).
    /// </summary>
    public static void MapEhrStatusEndpoints(this RouteGroupBuilder group)
    {
        string status = $"/ehr/{{{EhrRouteParameters.EhrId}}}/{EhrStatusSegment}";
        string versioned = $"/ehr/{{{EhrRouteParameters.EhrId}}}/versioned_ehr_status";
        string byVersion = $"{{{EhrRouteParameters.VersionUid}}}";
        group.MapGet(status, GetEhrStatusAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
        group.MapGet($"{status}/{byVersion}", GetEhrStatusByVersionAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
        group.MapPut(status, UpdateEhrStatusAsync).WithOpenEhrMediaTypes([Json, Xml], [Json, Xml]);
        group.MapGet(versioned, GetVersionedEhrStatusAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
        group.MapGet($"{versioned}/revision_history", GetRevisionHistoryAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
        group.MapGet($"{versioned}/version", GetVersionAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
        group.MapGet($"{versioned}/version/{byVersion}", GetVersionByIdAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
    }

    private static Task<IResult> GetEhrStatusAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrId,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken) =>
        ReadAsync(ehrId, versionUid: null, asVersion: false, context, tenant, mediator, cancellationToken);

    private static Task<IResult> GetEhrStatusByVersionAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrId,
        [FromRoute(Name = EhrRouteParameters.VersionUid)] string versionUid,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken) =>
        ReadAsync(ehrId, versionUid, asVersion: false, context, tenant, mediator, cancellationToken);

    private static Task<IResult> GetVersionAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrId,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken) =>
        ReadAsync(ehrId, versionUid: null, asVersion: true, context, tenant, mediator, cancellationToken);

    private static Task<IResult> GetVersionByIdAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrId,
        [FromRoute(Name = EhrRouteParameters.VersionUid)] string versionUid,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken) =>
        ReadAsync(ehrId, versionUid, asVersion: true, context, tenant, mediator, cancellationToken);

    // One version, the latest, the one at version_at_time or the one with version_uid: the EHR_STATUS itself (the
    // version's data) on /ehr_status, the ORIGINAL_VERSION on /versioned_ehr_status/version (asVersion).
    private static async Task<IResult> ReadAsync(
        string ehrIdText,
        string? versionUid,
        bool asVersion,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        OpenEhrResult<Guid> ehrId = asVersion ? VersionedEhrId(ehrIdText) : EhrRouteParameters.Uuid(ehrIdText, EhrRouteParameters.EhrId);
        if (!ehrId.IsSuccess)
        {
            return Problem(ehrId.Problem);
        }

        // /versioned_ehr_status/version/{version_uid} declares no version_at_time; /ehr_status/{version_uid} does.
        OpenEhrResult<VersionSelector> selector = asVersion && versionUid is not null
            ? VersionSelector.ByUid(versionUid)
            : VersionSelector.Read(context.Request, versionUid);
        if (!selector.IsSuccess)
        {
            return Problem(selector.Problem);
        }

        OpenEhrResult<VersionView> result = asVersion
            ? await mediator.SendAsync(
                new GetVersionQuery(tenant.TenantId, ehrId.Value, VersionedObjectKind.EhrStatus, null, selector.Value.VersionUid, selector.Value.AtTime),
                cancellationToken)
            : await mediator.SendAsync(
                new GetEhrStatusQuery(tenant.TenantId, ehrId.Value, selector.Value.VersionUid, selector.Value.AtTime), cancellationToken);
        if (!result.IsSuccess)
        {
            return Problem(result.Problem);
        }

        // An EHR_STATUS cannot be deleted, so every version has its content.
        object body = asVersion
            ? OpenEhrRmResources.OriginalVersion<EhrStatus>(result.Value)
            : result.Value.Data ?? throw new InvalidOperationException($"EHR_STATUS version '{result.Value.Uid}' has no content.");

        return VersionResults.Read(context, result.Value, body);
    }

    // PUT with If-Match: 204 (minimal), or 200 with {"uid"} or the committed EHR_STATUS; a stale If-Match is 412.
    // ehr_status_update lists 200, 204, 400, 404 and 412 but no 422, so an EHR_STATUS that is not acceptable is 400.
    private static async Task<IResult> UpdateEhrStatusAsync(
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
            return UpdateProblem(ehrId.Problem);
        }

        OpenEhrResult<ObjectVersionId> precedingVersionUid = OpenEhrIfMatch.From(context.Request);
        if (!precedingVersionUid.IsSuccess)
        {
            return UpdateProblem(precedingVersionUid.Problem);
        }

        OpenEhrResult<AuditInput> audit = OpenEhrAuditHeaders.From(context.Request);
        if (!audit.IsSuccess)
        {
            return UpdateProblem(audit.Problem);
        }

        OpenEhrResult<EhrStatus> status = await OpenEhrRmContent.ReadAsync<EhrStatus>(context.Request, options.Value, cancellationToken);
        if (!status.IsSuccess)
        {
            return UpdateProblem(status.Problem);
        }

        OpenEhrResult<VersionView> result = await mediator.SendAsync(
            new UpdateEhrStatusCommand(tenant.TenantId, ehrId.Value, precedingVersionUid.Value, status.Value, audit.Value), cancellationToken);
        if (!result.IsSuccess)
        {
            return UpdateProblem(result.Problem);
        }

        return VersionResults.Written(
            context,
            OpenEhrPrefer.From(context.Request),
            result.Value,
            created: false,
            "ehr",
            ehrId.Value.ToString("D"),
            EhrStatusSegment,
            result.Value.Uid.ToString());
    }

    private static async Task<IResult> GetVersionedEhrStatusAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        OpenEhrResult<Guid> ehrId = VersionedEhrId(ehrIdText);
        if (!ehrId.IsSuccess)
        {
            return Problem(ehrId.Problem);
        }

        OpenEhrResult<VersionedObjectView> result = await mediator.SendAsync(
            new GetVersionedObjectQuery(tenant.TenantId, ehrId.Value, VersionedObjectKind.EhrStatus, null), cancellationToken);

        return result.IsSuccess
            ? OpenEhrRmContent.Result(context, OpenEhrRmResources.VersionedEhrStatus(result.Value))
            : Problem(result.Problem);
    }

    private static async Task<IResult> GetRevisionHistoryAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        OpenEhrResult<Guid> ehrId = VersionedEhrId(ehrIdText);
        if (!ehrId.IsSuccess)
        {
            return Problem(ehrId.Problem);
        }

        OpenEhrResult<RevisionHistory> result = await mediator.SendAsync(
            new GetRevisionHistoryQuery(tenant.TenantId, ehrId.Value, VersionedObjectKind.EhrStatus, null), cancellationToken);

        return result.IsSuccess ? OpenEhrRmContent.Result(context, result.Value) : Problem(result.Problem);
    }

    // The VERSIONED_EHR_STATUS reads (versioned_ehr_status_get, _revision_history, _version_get_at_time and
    // _version_get_by_id, ITS-REST 1.1.0) define 404 for a missing EHR and have no 400 for ehr_id, so an ehr_id that cannot
    // name an EHR is an EHR that was not found. The EHR_STATUS routes keep the 400 for it.
    private static OpenEhrResult<Guid> VersionedEhrId(string ehrIdText) =>
        EhrRouteParameters.TryParseUuid(ehrIdText, out Guid ehrId) ? ehrId : new OpenEhrProblem.EhrNotFound(Guid.Empty);

    private static OpenEhrErrorResult Problem(OpenEhrProblem problem) => OpenEhrProblemResults.ToResult(problem, OpenEhrProblemContext.None);

    private static OpenEhrErrorResult UpdateProblem(OpenEhrProblem problem) =>
        OpenEhrProblemResults.ToResult(problem, OpenEhrProblemContext.IfMatchUpdate | OpenEhrProblemContext.UnprocessableAsBadRequest);
}
