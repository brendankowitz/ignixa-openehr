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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The ad-hoc and stored AQL endpoints of the Query API (ITS-REST 1.1.0, specifications-ITS-REST commit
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

    /// <summary>Maps GET and POST for ad-hoc and stored execution.</summary>
    public static void MapQueryEndpoints(this RouteGroupBuilder group)
    {
        string route = $"/{QuerySegment}/{AqlSegment}";
        string storedRoute = $"/{QuerySegment}/{{name}}/{{version?}}";
        foreach (string pattern in new[] { route, storedRoute })
        {
            group.MapGet(pattern, ExecuteGetAsync).WithOpenEhrMediaTypes([], [Json]);
            group.MapPost(pattern, ExecutePostAsync).WithOpenEhrMediaTypes([Json], [Json]);
        }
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
        bool stored = context.Request.RouteValues.ContainsKey("name");
        OpenEhrResult<AqlQueryRequest> request = AqlQueryRequest.FromQueryString(context.Request.Query, options.Value, stored);
        if (!request.IsSuccess)
        {
            return Problem(request.Problem);
        }

        return await ExecuteAsync(context, request.Value, tenant, mediator, includeHref: true, cancellationToken);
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
        bool stored = context.Request.RouteValues.ContainsKey("name");
        OpenEhrResult<AqlQueryRequest> request = AqlQueryRequest.FromBody(body, options.Value, stored);
        if (!request.IsSuccess)
        {
            return Problem(request.Problem);
        }

        if (stored && AqlQueryRequest.CheckStoredQueryString(context.Request.Query) is { } queryProblem)
        {
            return Problem(queryProblem);
        }

        return await ExecuteAsync(context, request.Value, tenant, mediator, includeHref: false, cancellationToken);
    }

    private static async Task<IResult> ExecuteAsync(
        HttpContext context,
        AqlQueryRequest request,
        TenantContext tenant,
        IMediator mediator,
        bool includeHref,
        CancellationToken cancellationToken)
    {
        if (AqlQueryRequest.ReadEhrId(context.Request, out Guid? ehrId) is { } ehrIdProblem)
        {
            return Problem(ehrIdProblem);
        }

        string? name = context.Request.RouteValues["name"] as string;
        string? version = context.Request.RouteValues["version"] as string;
        IRequest<OpenEhrResult<AqlResultSet>> execution = name is null
            ? new ExecuteAqlQuery(tenant.TenantId, request.Q!, request.Parameters, request.Offset, request.Fetch, ehrId)
            : new ExecuteStoredQuery(tenant.TenantId, name, version, request.Parameters, request.Offset, request.Fetch, ehrId);
        OpenEhrResult<AqlResultSet> result = await mediator.SendAsync(execution, cancellationToken);
        if (!result.IsSuccess)
        {
            if (result.Problem is OpenEhrProblem.QueryTimeout)
            {
                LogTimeLimit(context);
            }

            return Problem(result.Problem);
        }

        string? href = null;
        if (includeHref)
        {
            string path = version is null
                ? OpenEhrLocation.For(context, QuerySegment, name ?? AqlSegment)
                : OpenEhrLocation.For(context, QuerySegment, name!, version);
            href = path + context.Request.QueryString.ToUriComponent();
        }

        return AqlResultSetContent.Result(result.Value, href);
    }

    // A timed-out query is an answer, not an exception, so the exception middleware never records it. The line holds only
    // the trace id: the query, its name, its parameters and the EHR id are the caller's data.
    private static void LogTimeLimit(HttpContext context) =>
        context.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(QueryEndpoints))
            .LogWarning("The store stopped an AQL query at its time limit; trace id {TraceId}.", context.TraceIdentifier);

    private static OpenEhrErrorResult Problem(OpenEhrProblem problem) => OpenEhrProblemResults.ToResult(problem, OpenEhrProblemContext.None);
}
