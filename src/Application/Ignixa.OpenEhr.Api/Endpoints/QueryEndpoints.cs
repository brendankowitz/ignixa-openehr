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
using Ignixa.OpenEhr.Application.Queries;
using Medino;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The ad-hoc AQL endpoints of the Query API (ITS-REST 1.1.0, specifications-ITS-REST commit
/// <c>9d25ea783f790512e05f908ef743626b4f7e8d2c</c>, <c>query-validation.openapi.yaml</c>). Mapped only when
/// <see cref="OpenEhrAqlOptions.Enabled"/>. Canonical JSON only; the answer is the RESULT_SET
/// (<see cref="AqlResultSetContent"/>) or the handler's problem. The first check that fails is the answer: the request
/// (query string or body, <see cref="AqlQueryRequest"/>), then <c>ehr_id</c>; nothing reaches Medino before both pass.
/// </summary>
internal static class QueryEndpoints
{
    private const string Json = "application/json";
    private const string QuerySegment = "query";
    private const string AqlSegment = "aql";

    /// <summary>Maps <c>GET /query/aql</c> and <c>POST /query/aql</c>; every answer of either is <c>no-store</c>.</summary>
    public static void MapQueryEndpoints(this RouteGroupBuilder group)
    {
        string route = $"/{QuerySegment}/{AqlSegment}";
        group.MapGet(route, ExecuteGetAsync).WithOpenEhrMediaTypes([], [Json]).WithMetadata(OpenEhrNoStoreMetadata.Instance);
        group.MapPost(route, ExecutePostAsync).WithOpenEhrMediaTypes([Json], [Json]).WithMetadata(OpenEhrNoStoreMetadata.Instance);
    }

    // The query string carries the request; the RESULT_SET's _href is the request's path and query under the openEHR base
    // it used (as Location is, never from Host), which the spec gives the GET endpoint only.
    private static async Task<IResult> ExecuteGetAsync(
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrAqlOptions> options,
        CancellationToken cancellationToken)
    {
        OpenEhrResult<AqlQueryRequest> request = AqlQueryRequest.FromQueryString(context.Request.Query, options.Value);
        if (!request.IsSuccess)
        {
            return Problem(request.Problem);
        }

        string href = OpenEhrLocation.For(context, QuerySegment, AqlSegment) + context.Request.QueryString.ToUriComponent();

        return await ExecuteAsync(context.Request, request.Value, tenant, mediator, href, cancellationToken);
    }

    // The body is read within Api:MaxJsonBodyBytes (413 over it) before it is parsed. The spec gives _href to the GET
    // endpoint only ("URL of the executed query (only for GET endpoint)"), so the POST RESULT_SET has none.
    private static async Task<IResult> ExecutePostAsync(
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrAqlOptions> options,
        IOptions<OpenEhrApiOptions> apiOptions,
        CancellationToken cancellationToken)
    {
        byte[] body = await OpenEhrJsonContent.ReadBodyAsync(context.Request, apiOptions.Value, cancellationToken);
        OpenEhrResult<AqlQueryRequest> request = AqlQueryRequest.FromBody(body, options.Value);
        if (!request.IsSuccess)
        {
            return Problem(request.Problem);
        }

        return await ExecuteAsync(context.Request, request.Value, tenant, mediator, href: null, cancellationToken);
    }

    private static async Task<IResult> ExecuteAsync(
        HttpRequest httpRequest,
        AqlQueryRequest request,
        TenantContext tenant,
        IMediator mediator,
        string? href,
        CancellationToken cancellationToken)
    {
        if (AqlQueryRequest.ReadEhrId(httpRequest, out Guid? ehrId) is { } ehrIdProblem)
        {
            return Problem(ehrIdProblem);
        }

        OpenEhrResult<AqlResultSet> result = await mediator.SendAsync(
            new ExecuteAqlQuery(tenant.TenantId, request.Q, request.Parameters, request.Offset, request.Fetch, ehrId),
            cancellationToken);

        return result.IsSuccess ? AqlResultSetContent.Result(result.Value, href) : Problem(result.Problem);
    }

    private static OpenEhrErrorResult Problem(OpenEhrProblem problem) => OpenEhrProblemResults.ToResult(problem, OpenEhrProblemContext.None);
}
