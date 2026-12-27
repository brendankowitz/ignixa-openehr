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
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Sdt;
using Medino;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The CONTRIBUTION endpoints of the EHR API (ITS-REST 1.1.0, specifications-ITS-REST commit
/// <c>9d25ea783f790512e05f908ef743626b4f7e8d2c</c>, <c>ehr-validation.openapi.yaml</c>): commit and read. A commit's body
/// is a canonical JSON or canonical XML NewContribution (<see cref="ContributionRequest"/>); the CONTRIBUTION a read or a commit's representation answers is canonical JSON or
/// canonical XML (<see cref="OpenEhrRmContent"/>). A contribution carries its audits in its body, so the
/// <c>openehr-version</c> and <c>openehr-audit-details</c> headers are not read here.
/// </summary>
internal static class ContributionEndpoints
{
    private const string Json = OpenEhrMediaTypes.Json;
    private const string Xml = OpenEhrMediaTypes.Xml;
    private const string ContributionSegment = "contribution";

    private static readonly string[] Representations =
        [Json, Xml, OpenEhrMediaTypes.FlatWebTemplate, OpenEhrMediaTypes.StructuredWebTemplate];

    /// <summary>Maps <c>POST /ehr/{ehr_id}/contribution</c> and <c>GET /ehr/{ehr_id}/contribution/{contribution_uid}</c>.</summary>
    public static void MapContributionEndpoints(this RouteGroupBuilder group)
    {
        string contributions = $"/ehr/{{{EhrRouteParameters.EhrId}}}/{ContributionSegment}";
        group.MapPost(contributions, CommitContributionAsync).WithOpenEhrMediaTypes(Representations, Representations);
        group.MapGet($"{contributions}/{{{EhrRouteParameters.ContributionUid}}}", GetContributionAsync).WithOpenEhrMediaTypes([], Representations);
    }

    // POST: 201 with the contribution's Location and its uid as the ETag (the spec's ETag_CONTRIBUTION); the body follows
    // Prefer. It has no If-Match, so a stale preceding version is 409 without an ETag.
    private static async Task<IResult> CommitContributionAsync(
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

        if (OpenEhrPrefer.From(context.Request).Return == OpenEhrReturnPreference.Representation
            && RulesOutEveryRepresentation(context.Request))
        {
            return OpenEhrRmContent.NotAcceptable();
        }

        OpenEhrResult<Guid> ehrId = EhrRouteParameters.Uuid(ehrIdText, EhrRouteParameters.EhrId);
        if (!ehrId.IsSuccess)
        {
            return CommitProblem(ehrId.Problem);
        }

        int maxVersions = options.Value.MaxContributionVersions;
        if (OpenEhrSdtContent.InputShape(context.Request) is SdtShape shape)
        {
            OpenEhrResult<string> templateId = OpenEhrTemplateId.From(context.Request, applicationOptions);
            if (!templateId.IsSuccess)
            {
                return CommitProblem(templateId.Problem);
            }

            byte[] simplifiedBody = await OpenEhrJsonContent.ReadBodyAsync(context.Request, options.Value, cancellationToken);
            OpenEhrResult<ContributionRequest.Simplified> simplified = ContributionRequest.ParseSdt(
                simplifiedBody, maxVersions, templateId.Value, shape);
            if (!simplified.IsSuccess)
            {
                return CommitProblem(simplified.Problem);
            }

            ContributionRequest.Simplified envelope = simplified.Value;
            OpenEhrResult<SdtContributionView> committed = await mediator.SendAsync(
                new CommitSdtContributionCommand(tenant.TenantId, ehrId.Value, templateId.Value, shape, envelope.Versions, envelope.Audit, envelope.Uid),
                cancellationToken);
            if (!committed.IsSuccess)
            {
                return CommitProblem(committed.Problem);
            }

            OpenEhrSdtWarnings.Set(context.Response, committed.Value.Warnings);
            return Created(context, committed.Value.Contribution);
        }

        byte[] body = await OpenEhrJsonContent.ReadBodyAsync(context.Request, options.Value, cancellationToken);
        OpenEhrResult<ContributionRequest> request = OpenEhrRmContent.IsXml(context.Request)
            ? ContributionRequest.ParseXml(body, maxVersions)
            : ContributionRequest.Parse(body, maxVersions);
        if (!request.IsSuccess)
        {
            return CommitProblem(request.Problem);
        }

        OpenEhrResult<ContributionView> result = await mediator.SendAsync(
            new CommitContributionCommand(tenant.TenantId, ehrId.Value, request.Value.Versions, request.Value.Audit, request.Value.Uid),
            cancellationToken);

        return result.IsSuccess ? Created(context, result.Value) : CommitProblem(result.Problem);
    }

    private static async Task<IResult> GetContributionAsync(
        [FromRoute(Name = EhrRouteParameters.EhrId)] string ehrIdText,
        [FromRoute(Name = EhrRouteParameters.ContributionUid)] string contributionUidText,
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

        OpenEhrResult<Guid> contributionUid = EhrRouteParameters.Uuid(contributionUidText, EhrRouteParameters.ContributionUid);
        if (!contributionUid.IsSuccess)
        {
            return Problem(contributionUid.Problem);
        }

        OpenEhrResult<ContributionView> result = await mediator.SendAsync(
            new GetContributionQuery(tenant.TenantId, ehrId.Value, contributionUid.Value), cancellationToken);

        return result.IsSuccess ? Representation(context, result.Value, StatusCodes.Status200OK) : Problem(result.Problem);
    }

    private static IResult Created(HttpContext context, ContributionView contribution)
    {
        string uid = contribution.Uid.ToString("D");
        OpenEhrPrefer prefer = OpenEhrPrefer.From(context.Request);
        context.Response.Headers.ETag = OpenEhrETag.Weak(uid);
        context.Response.Headers.Location = OpenEhrLocation.For(context, "ehr", contribution.EhrId.ToString("D"), ContributionSegment, uid);
        prefer.SetPreferenceApplied(context.Response);
        IResult minimal = TypedResults.StatusCode(StatusCodes.Status201Created);

        return prefer.Return switch
        {
            OpenEhrReturnPreference.Identifier => TypedResults.Json(new ResourceIdentifier(uid), statusCode: StatusCodes.Status201Created),
            OpenEhrReturnPreference.Representation => Representation(context, contribution, StatusCodes.Status201Created, minimal),
            _ => minimal,
        };
    }

    private static IResult Representation(HttpContext context, ContributionView contribution, int statusCode, IResult? committed = null)
    {
        var resource = OpenEhrRmResources.Contribution(contribution);
        // A CONTRIBUTION contains only version references, so it has no simplified form: a simplified Accept selects
        // canonical JSON, unless it rules JSON out, which leaves canonical XML or 406.
        return OpenEhrAccept.Select(context.Request, Representations) is OpenEhrMediaTypes.FlatWebTemplate or OpenEhrMediaTypes.StructuredWebTemplate
            && !OpenEhrAccept.Excludes(context.Request, Json)
            ? OpenEhrJsonContent.Result(resource, statusCode)
            : OpenEhrRmContent.Result(context, resource, statusCode, committed);
    }

    // Representation answers 406 for such a request; a commit asks first, so that nothing is left behind.
    private static bool RulesOutEveryRepresentation(HttpRequest request) =>
        OpenEhrAccept.Excludes(request, Json) && !OpenEhrAccept.Allows(request, Xml);

    private static OpenEhrErrorResult Problem(OpenEhrProblem problem) => OpenEhrProblemResults.ToResult(problem, OpenEhrProblemContext.None);

    // contribution_create lists 201, 400, 404 and 409 but no 422, so a version whose content is not acceptable is 400.
    private static OpenEhrErrorResult CommitProblem(OpenEhrProblem problem) =>
        OpenEhrProblemResults.ToResult(problem, OpenEhrProblemContext.UnprocessableAsBadRequest);
}
