// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.Abstractions;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Api.ContentNegotiation;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Medino;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The FHIR Connect operations of the built-in FHIR integration (ADR 2612; the contract is the Application README's
/// "FHIR Connect operations"): <c>POST $toopenehr</c>, <c>$commit</c> and <c>$tofhir</c> under
/// <c>/tenant/{tenantId}/fhir-connect</c>. Each reads its body within <see cref="OpenEhrApiOptions.MaxFhirConnectBodyBytes"/>
/// (<see cref="FhirConnectRequestBody"/>), sends one Medino request and writes the answer with the Application's writer
/// (<see cref="FhirJsonResult"/>), or maps the problem with <see cref="OpenEhrProblemContext.None"/>, whose mapping is
/// the contract's table (<c>Unprocessable</c> is 422 here). Every answer is <c>no-store</c>: it carries patient data.
/// </summary>
/// <remarks>
/// Every body's <c>Content-Type</c> must be <c>application/fhir+json</c> or <c>application/json</c> (the group's media
/// type filter, 415 otherwise) and may assert only FHIR R4 (<see cref="FhirConnectContent.AssertsR4"/>, 415 otherwise,
/// checked before the body is read): the server is R4-only. The bodies of <c>$toopenehr</c> and <c>$commit</c> are passed
/// to the Application as received, never parsed, validated or re-serialized here, as <see cref="FhirVersion.R4"/>. The
/// body of <c>$tofhir</c> is the IG's <c>Parameters</c> resource (<see cref="ToFhirParameters"/>).
/// </remarks>
internal static class FhirConnectEndpoints
{
    /// <summary>The fixed 400 message for a <c>templateId</c> given more than once.</summary>
    public const string TemplateIdRepeated = "The templateId parameter must be given at most once.";

    private const string Json = "application/json";
    private const string TemplateIdParameter = "templateId";

    /// <summary>Maps the three operations on <paramref name="group"/>, a tenant-scoped group.</summary>
    public static void MapFhirConnectEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/$toopenehr", ToOpenEhrAsync)
            .WithOpenEhrMediaTypes([FhirConnectContent.FhirJson, Json], [FhirConnectContent.FhirJson, Json])
            .WithMetadata(OpenEhrNoStoreMetadata.Instance);
        group.MapPost("/$commit", CommitAsync)
            .WithOpenEhrMediaTypes([FhirConnectContent.FhirJson, Json], [FhirConnectContent.FhirJson, Json])
            .WithMetadata(OpenEhrNoStoreMetadata.Instance);
        group.MapPost("/$tofhir", ToFhirAsync)
            .WithOpenEhrMediaTypes([FhirConnectContent.FhirJson, Json], [FhirConnectContent.FhirJson, Json])
            .WithMetadata(OpenEhrNoStoreMetadata.Instance);
    }

    private static async Task<IResult> ToOpenEhrAsync(
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrApiOptions> options,
        CancellationToken cancellationToken)
    {
        if (ReadSourceRequest(context.Request) is { } refused)
        {
            return refused;
        }

        string templateId = TemplateId(context.Request);
        byte[] body = await FhirConnectRequestBody.ReadAsync(context.Request, options.Value.MaxFhirConnectBodyBytes, cancellationToken);
        OpenEhrResult<ToOpenEhrView> result = await mediator.SendAsync(
            new ToOpenEhrCommand(tenant.TenantId, body, FhirVersion.R4, templateId), cancellationToken);
        if (!result.IsSuccess)
        {
            return Problem(result.Problem);
        }

        ToOpenEhrView view = result.Value;

        return new FhirJsonResult(StatusCodes.Status200OK, FhirConnectContent.ResponseContentType(context.Request), writer => FhirConnectParametersJson.Write(writer, view));
    }

    // 201 for a new composition, with the openEHR location of the version committed; 200 for an update or a replay.
    private static async Task<IResult> CommitAsync(
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrApiOptions> options,
        CancellationToken cancellationToken)
    {
        if (ReadSourceRequest(context.Request) is { } refused)
        {
            return refused;
        }

        string templateId = TemplateId(context.Request);
        byte[] body = await FhirConnectRequestBody.ReadAsync(context.Request, options.Value.MaxFhirConnectBodyBytes, cancellationToken);
        OpenEhrResult<CommitFhirView> result = await mediator.SendAsync(
            new CommitFhirCommand(tenant.TenantId, body, FhirVersion.R4, templateId), cancellationToken);
        if (!result.IsSuccess)
        {
            return Problem(result.Problem);
        }

        CommitFhirView view = result.Value;
        int status = StatusCodes.Status200OK;
        if (view.Outcome == CommitFhirOutcome.Created)
        {
            status = StatusCodes.Status201Created;
            context.Response.Headers.Location =
                OpenEhrLocation.For(context, "ehr", view.EhrId.ToString("D"), "composition", view.VersionUid.ToString());
        }

        return new FhirJsonResult(status, FhirConnectContent.ResponseContentType(context.Request), writer => FhirConnectParametersJson.Write(writer, view));
    }

    // The Parameters body is JSON the Api parses, so it is also bounded by the JSON body limit.
    private static async Task<IResult> ToFhirAsync(
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrApiOptions> options,
        CancellationToken cancellationToken)
    {
        if (!FhirConnectContent.AssertsR4(context.Request))
        {
            return UnsupportedFhirVersion();
        }

        long limit = Math.Min(options.Value.MaxFhirConnectBodyBytes, options.Value.MaxJsonBodyBytes);
        byte[] body = await FhirConnectRequestBody.ReadAsync(context.Request, limit, cancellationToken);
        OpenEhrResult<ToFhirParameters> parameters = ToFhirParameters.Read(body);
        if (!parameters.IsSuccess)
        {
            return Problem(parameters.Problem);
        }

        OpenEhrResult<ToFhirView> result = await mediator.SendAsync(parameters.Value.ToQuery(tenant.TenantId), cancellationToken);
        if (!result.IsSuccess)
        {
            return Problem(result.Problem);
        }

        ToFhirView view = result.Value;

        return new FhirJsonResult(StatusCodes.Status200OK, FhirConnectContent.ResponseContentType(context.Request), writer => FhirConnectBundleJson.Write(writer, view));
    }

    // The checks of a FHIR source request before its body is read: the FHIR version it asserts, then templateId given at
    // most once (absent or empty is the Application's Invalid).
    private static OpenEhrErrorResult? ReadSourceRequest(HttpRequest request)
    {
        if (!FhirConnectContent.AssertsR4(request))
        {
            return UnsupportedFhirVersion();
        }

        return request.Query[TemplateIdParameter].Count > 1
            ? Problem(new OpenEhrProblem.Invalid([TemplateIdRepeated]))
            : null;
    }

    private static string TemplateId(HttpRequest request)
    {
        StringValues values = request.Query[TemplateIdParameter];

        return values.Count == 1 ? values[0] ?? string.Empty : string.Empty;
    }

    private static OpenEhrErrorResult UnsupportedFhirVersion() =>
        OpenEhrErrorResult.Of(StatusCodes.Status415UnsupportedMediaType, FhirConnectContent.UnsupportedFhirVersion);

    private static OpenEhrErrorResult Problem(OpenEhrProblem problem) => OpenEhrProblemResults.ToResult(problem, OpenEhrProblemContext.None);
}
