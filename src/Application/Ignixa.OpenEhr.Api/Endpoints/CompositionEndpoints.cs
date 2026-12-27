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
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Sdt;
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
        var writeMediaTypes = new OpenEhrMediaTypesMetadata(OpenEhrSdtContent.Representations, OpenEhrSdtContent.Representations)
        {
            AcceptOnlyForReturnRepresentation = true,
        };
        group.MapPost(compositions, CreateCompositionAsync).WithMetadata(writeMediaTypes);
        group.MapGet(composition, GetCompositionAsync).WithOpenEhrMediaTypes([], OpenEhrSdtContent.Representations);
        group.MapPut(composition, UpdateCompositionAsync).WithMetadata(writeMediaTypes);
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
        [FromServices] OpenEhrApplicationOptions applicationOptions,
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

        if (OpenEhrSdtContent.InputShape(context.Request) is SdtShape shape)
        {
            OpenEhrResult<string> templateId = OpenEhrTemplateId.From(context.Request, applicationOptions);
            if (!templateId.IsSuccess)
            {
                return Problem(templateId.Problem);
            }

            var body = new SdtBody(templateId.Value, shape,
                await OpenEhrJsonContent.ReadBodyAsync(context.Request, options.Value, cancellationToken));
            OpenEhrResult<FormattedCompositionView> formatted = await mediator.SendAsync(
                new CreateFormattedCompositionCommand(tenant.TenantId, ehrId.Value, body, audit.Value, WriteOutput(context)),
                cancellationToken);
            return formatted.IsSuccess ? WrittenFormatted(context, ehrId.Value, formatted.Value, created: true) : Problem(formatted.Problem);
        }

        if (CanonicalWriteNotAcceptable(context.Request) is { } unsupported)
        {
            return unsupported;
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

        CompositionOutput output = OpenEhrSdtContent.SelectOutput(context);
        if (output is CompositionOutput.Flat or CompositionOutput.Structured)
        {
            OpenEhrResult<SdtCompositionView> formatted = await mediator.SendAsync(
                new GetSdtCompositionQuery(tenant.TenantId, ehrId.Value, uid.Value, atTime, output), cancellationToken);
            if (!formatted.IsSuccess)
            {
                return Problem(formatted.Problem);
            }

            if (formatted.Value.Version.IsDeleted)
            {
                return TypedResults.NoContent();
            }

            VersionResults.SetVersionHeaders(context.Response, formatted.Value.Version);
            OpenEhrSdtWarnings.Set(context.Response, formatted.Value.Warnings);
            return OpenEhrSdtContent.Result(
                formatted.Value.Document ?? throw new InvalidOperationException("The selected composition has no document."),
                StatusCodes.Status200OK);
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
        [FromServices] OpenEhrApplicationOptions applicationOptions,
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

        if (OpenEhrSdtContent.InputShape(context.Request) is SdtShape shape)
        {
            OpenEhrResult<string> templateId = OpenEhrTemplateId.From(context.Request, applicationOptions);
            if (!templateId.IsSuccess)
            {
                return Problem(templateId.Problem);
            }

            var body = new SdtBody(templateId.Value, shape,
                await OpenEhrJsonContent.ReadBodyAsync(context.Request, options.Value, cancellationToken));
            OpenEhrResult<FormattedCompositionView> formatted = await mediator.SendAsync(
                new UpdateFormattedCompositionCommand(tenant.TenantId, ehrId.Value, versionedObjectUid.Value,
                    precedingVersionUid.Value, body, audit.Value, WriteOutput(context)),
                cancellationToken);
            return formatted.IsSuccess ? WrittenFormatted(context, ehrId.Value, formatted.Value, created: false)
                : OpenEhrProblemResults.ToResult(formatted.Problem, OpenEhrProblemContext.IfMatchUpdate);
        }

        if (CanonicalWriteNotAcceptable(context.Request) is { } unsupported)
        {
            return unsupported;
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
        OpenEhrResult<Target> target = await ReadTargetAsync(ehrIdText, versionedObjectUidText, tenant, mediator, cancellationToken);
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
        OpenEhrResult<Target> target = await ReadTargetAsync(ehrIdText, versionedObjectUidText, tenant, mediator, cancellationToken);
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
        OpenEhrResult<Target> target = await ReadTargetAsync(ehrIdText, versionedObjectUidText, tenant, mediator, cancellationToken);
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

    private static IResult WrittenFormatted(HttpContext context, Guid ehrId, FormattedCompositionView result, bool created)
    {
        OpenEhrSdtWarnings.Set(context.Response, result.Warnings);
        OpenEhrPrefer prefer = OpenEhrPrefer.From(context.Request);
        if (prefer.Return != OpenEhrReturnPreference.Representation)
        {
            return Written(context, ehrId, result.Version, created);
        }

        CompositionDocument document = result.Document ?? throw new InvalidOperationException("The committed composition has no document.");
        VersionResults.SetVersionHeaders(context.Response, result.Version);
        context.Response.Headers.Location = OpenEhrLocation.For(context, "ehr", ehrId.ToString("D"), CompositionSegment, result.Version.Uid.ToString());
        prefer.SetPreferenceApplied(context.Response);
        return OpenEhrSdtContent.Result(document, created ? StatusCodes.Status201Created : StatusCodes.Status200OK);
    }

    private static CompositionOutput WriteOutput(HttpContext context) =>
        OpenEhrPrefer.From(context.Request).Return == OpenEhrReturnPreference.Representation
            ? OpenEhrSdtContent.SelectOutput(context)
            : new CompositionOutput.None();

    private static OpenEhrErrorResult? CanonicalWriteNotAcceptable(HttpRequest request) =>
        OpenEhrPrefer.From(request).Return == OpenEhrReturnPreference.Representation
        && OpenEhrRmContent.Representation(request) is null ? OpenEhrRmContent.NotAcceptable() : null;

    private static async Task<OpenEhrResult<Target>> ReadTargetAsync(
        string ehrIdText,
        string versionedObjectUidText,
        TenantContext tenant,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        OpenEhrResult<Guid> ehrId = EhrRouteParameters.VersionedEhrId(ehrIdText);
        if (!ehrId.IsSuccess)
        {
            return ehrId.Problem;
        }

        if (EhrRouteParameters.TryParseUuid(versionedObjectUidText, out Guid objectUid))
        {
            return new Target(ehrId.Value, objectUid);
        }

        // A uid that cannot name an object is answered as an unknown one, so an EHR the caller cannot see is reported first.
        OpenEhrResult<EhrView> ehr = await mediator.SendAsync(new GetEhrQuery(tenant.TenantId, ehrId.Value), cancellationToken);
        return ehr.IsSuccess ? new OpenEhrProblem.NotFound("The EHR has no composition with this uid.") : ehr.Problem;
    }

    private static OpenEhrErrorResult Problem(OpenEhrProblem problem) => OpenEhrProblemResults.ToResult(problem, OpenEhrProblemContext.None);

    private sealed record Target(Guid EhrId, Guid ObjectUid);
}
