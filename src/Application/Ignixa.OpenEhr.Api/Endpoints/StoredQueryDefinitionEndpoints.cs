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
using Ignixa.OpenEhr.Application.Queries;
using Medino;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>Stored query definitions (ITS-REST 1.1.0), independent of the execution switch.</summary>
internal static class StoredQueryDefinitionEndpoints
{
    private const string Route = "/definition/query";
    private const string Json = "application/json";
    private const string QueryTypeKey = "query_type";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static void MapStoredQueryDefinitionEndpoints(this RouteGroupBuilder group)
    {
        group.MapPut($"{Route}/{{name}}/{{version?}}", StoreAsync).WithOpenEhrNoRepresentation(["text/plain"]);
        group.MapGet($"{Route}/{{pattern?}}", ListAsync).WithOpenEhrMediaTypes([], [Json]);
        group.MapGet($"{Route}/{{name}}/{{version}}", GetAsync).WithOpenEhrMediaTypes([], [Json]);
    }

    private static async Task<IResult> StoreAsync(
        HttpContext context,
        string name,
        string? version,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrApiOptions> apiOptions,
        IOptions<OpenEhrAqlOptions> aqlOptions,
        CancellationToken cancellationToken)
    {
        string type = "AQL";
        if (context.Request.Query.TryGetValue(QueryTypeKey, out StringValues types))
        {
            if (types.Count != 1)
            {
                return Problem(new OpenEhrProblem.Invalid(["query_type is given more than once."]));
            }

            type = types.ToString();
        }

        byte[] body = await OpenEhrJsonContent.ReadBodyAsync(context.Request, apiOptions.Value, cancellationToken);
        string q;
        try
        {
            if (StrictUtf8.GetCharCount(body) > aqlOptions.Value.MaxQueryLength)
            {
                return Problem(AqlQueryRequest.QueryTooLong(aqlOptions.Value));
            }

            q = StrictUtf8.GetString(body);
        }
        catch (DecoderFallbackException)
        {
            return Problem(new OpenEhrProblem.Invalid(["The query body is not valid UTF-8."]));
        }

        OpenEhrResult<StoredQueryView> result = await mediator.SendAsync(
            new StoreQueryCommand(tenant.TenantId, name, version, type, q), cancellationToken);
        if (!result.IsSuccess)
        {
            return Problem(result.Problem);
        }

        context.Response.Headers.Location = OpenEhrLocation.For(context, "definition", "query", result.Value.Name, result.Value.Version);
        return TypedResults.Ok();
    }

    private static async Task<IResult> ListAsync(
        string? pattern, TenantContext tenant, IMediator mediator, CancellationToken cancellationToken)
    {
        OpenEhrResult<IReadOnlyList<StoredQueryView>> result = await mediator.SendAsync(
            new ListStoredQueriesQuery(tenant.TenantId, pattern), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Json(result.Value.Select(StoredQueryDefinition.From).ToArray())
            : Problem(result.Problem);
    }

    private static async Task<IResult> GetAsync(
        string name, string version, TenantContext tenant, IMediator mediator, CancellationToken cancellationToken)
    {
        OpenEhrResult<StoredQueryView> result = await mediator.SendAsync(
            new GetStoredQueryQuery(tenant.TenantId, name, version), cancellationToken);
        return result.IsSuccess ? TypedResults.Json(StoredQueryDefinition.From(result.Value)) : Problem(result.Problem);
    }

    private static OpenEhrErrorResult Problem(OpenEhrProblem problem) =>
        OpenEhrProblemResults.ToResult(problem, OpenEhrProblemContext.None);
}
