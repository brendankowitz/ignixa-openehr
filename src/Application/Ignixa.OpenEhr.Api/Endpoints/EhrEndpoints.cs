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
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Medino;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The EHR resource endpoints of the EHR API (ITS-REST 1.1.0, specifications-ITS-REST commit
/// <c>9d25ea783f790512e05f908ef743626b4f7e8d2c</c>, <c>ehr-validation.openapi.yaml</c>): create (with a new or a given id),
/// read by id and read by subject. The EHR and a create's optional EHR_STATUS body are canonical JSON or canonical XML
/// (<see cref="OpenEhrRmContent"/>).
/// </summary>
internal static class EhrEndpoints
{
    private const string Json = OpenEhrMediaTypes.Json;
    private const string Xml = OpenEhrMediaTypes.Xml;
    private const string SubjectIdParameter = "subject_id";
    private const string SubjectNamespaceParameter = "subject_namespace";

    private static readonly OpenEhrProblem.Invalid SubjectRequired =
        new(["subject_id and subject_namespace are required, each once and not empty."]);

    /// <summary>Maps <c>POST /ehr</c>, <c>GET /ehr</c> (by subject), <c>PUT /ehr/{ehr_id}</c> and <c>GET /ehr/{ehr_id}</c>.</summary>
    public static void MapEhrEndpoints(this RouteGroupBuilder group)
    {
        string ehr = $"/ehr/{{{EhrRouteParameters.EhrId}}}";
        group.MapPost("/ehr", CreateEhrAsync).WithOpenEhrMediaTypes([Json, Xml], [Json, Xml]);
        group.MapGet("/ehr", GetEhrBySubjectAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
        group.MapPut(ehr, CreateEhrWithIdAsync).WithOpenEhrMediaTypes([Json, Xml], [Json, Xml]);
        group.MapGet(ehr, GetEhrAsync).WithOpenEhrMediaTypes([], [Json, Xml]);
    }

    private static async Task<IResult> CreateEhrAsync(
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrApiOptions> options,
        IOptions<OpenEhrCompatibilityOptions> compatibility,
        CancellationToken cancellationToken)
    {
        if (OpenEhrRmContent.IdentifierNotAcceptable(context.Request) is { } notAcceptable)
        {
            return notAcceptable;
        }

        OpenEhrResult<AuditInput> audit = OpenEhrAuditHeaders.From(context.Request);
        if (!audit.IsSuccess)
        {
            return CreateProblem(audit.Problem);
        }

        OpenEhrResult<EhrStatus>? status = await OpenEhrRmContent.ReadOptionalAsync<EhrStatus>(context.Request, options.Value, cancellationToken);
        if (status is { IsSuccess: false })
        {
            return CreateProblem(status.Problem);
        }

        OpenEhrResult<EhrView> result = await mediator.SendAsync(new CreateEhrCommand(tenant.TenantId, status?.Value, audit.Value), cancellationToken);

        return result.IsSuccess ? Created(context, result.Value, compatibility.Value) : CreateProblem(result.Problem);
    }

    private static async Task<IResult> CreateEhrWithIdAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrApiOptions> options,
        IOptions<OpenEhrCompatibilityOptions> compatibility,
        CancellationToken cancellationToken)
    {
        if (OpenEhrRmContent.IdentifierNotAcceptable(context.Request) is { } notAcceptable)
        {
            return notAcceptable;
        }

        OpenEhrResult<Guid> ehrId = EhrRouteParameters.Uuid(ehrIdText, EhrRouteParameters.EhrId);
        if (!ehrId.IsSuccess)
        {
            return CreateProblem(ehrId.Problem);
        }

        OpenEhrResult<AuditInput> audit = OpenEhrAuditHeaders.From(context.Request);
        if (!audit.IsSuccess)
        {
            return CreateProblem(audit.Problem);
        }

        OpenEhrResult<EhrStatus>? status = await OpenEhrRmContent.ReadOptionalAsync<EhrStatus>(context.Request, options.Value, cancellationToken);
        if (status is { IsSuccess: false })
        {
            return CreateProblem(status.Problem);
        }

        OpenEhrResult<EhrView> result = await mediator.SendAsync(
            new CreateEhrWithIdCommand(tenant.TenantId, ehrId.Value, status?.Value, audit.Value), cancellationToken);

        return result.IsSuccess ? Created(context, result.Value, compatibility.Value) : CreateProblem(result.Problem);
    }

    private static async Task<IResult> GetEhrAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrCompatibilityOptions> compatibility,
        CancellationToken cancellationToken)
    {
        OpenEhrResult<Guid> ehrId = EhrRouteParameters.Uuid(ehrIdText, EhrRouteParameters.EhrId);
        if (!ehrId.IsSuccess)
        {
            return Problem(ehrId.Problem);
        }

        OpenEhrResult<EhrView> result = await mediator.SendAsync(new GetEhrQuery(tenant.TenantId, ehrId.Value), cancellationToken);

        return result.IsSuccess ? EhrRepresentation.Result(context, result.Value, compatibility.Value) : Problem(result.Problem);
    }

    private static async Task<IResult> GetEhrBySubjectAsync(
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrCompatibilityOptions> compatibility,
        CancellationToken cancellationToken)
    {
        if (Single(context.Request.Query[SubjectIdParameter]) is not { } subjectId
            || Single(context.Request.Query[SubjectNamespaceParameter]) is not { } subjectNamespace)
        {
            return Problem(SubjectRequired);
        }

        OpenEhrResult<EhrView> result = await mediator.SendAsync(
            new GetEhrBySubjectQuery(tenant.TenantId, new SubjectKey(subjectNamespace, subjectId)), cancellationToken);

        return result.IsSuccess ? EhrRepresentation.Result(context, result.Value, compatibility.Value) : Problem(result.Problem);
    }

    // 201 with the EHR's location, its id as the ETag (the spec's ETag_EHR) and its creation time; the body follows Prefer.
    private static IResult Created(HttpContext context, EhrView ehr, OpenEhrCompatibilityOptions compatibility)
    {
        string ehrId = ehr.EhrId.ToString("D");
        OpenEhrPrefer prefer = OpenEhrPrefer.From(context.Request);
        context.Response.Headers.ETag = OpenEhrETag.Weak(ehrId);
        context.Response.Headers.LastModified = OpenEhrLastModified.Format(ehr.TimeCreated);
        context.Response.Headers.Location = OpenEhrLocation.For(context, "ehr", ehrId);
        prefer.SetPreferenceApplied(context.Response);
        IResult minimal = TypedResults.StatusCode(StatusCodes.Status201Created);

        return prefer.Return switch
        {
            OpenEhrReturnPreference.Identifier => TypedResults.Json(new ResourceIdentifier(ehrId), statusCode: StatusCodes.Status201Created),
            OpenEhrReturnPreference.Representation => EhrRepresentation.Result(context, ehr, compatibility, StatusCodes.Status201Created, minimal),
            _ => minimal,
        };
    }

    private static string? Single(StringValues values) => values.Count == 1 && !string.IsNullOrEmpty(values[0]) ? values[0] : null;

    private static OpenEhrErrorResult Problem(OpenEhrProblem problem) => OpenEhrProblemResults.ToResult(problem, OpenEhrProblemContext.None);

    // ehr_create and ehr_create_with_id list 201, 400 and 409 but no 422, so an EHR_STATUS that is not acceptable is 400.
    private static OpenEhrErrorResult CreateProblem(OpenEhrProblem problem) =>
        OpenEhrProblemResults.ToResult(problem, OpenEhrProblemContext.UnprocessableAsBadRequest);
}
