// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Api.ContentNegotiation;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Templates;
using Medino;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The ADL 1.4 template endpoints of the definition API (ITS-REST 1.1.0, specifications-ITS-REST commit
/// <c>9d25ea783f790512e05f908ef743626b4f7e8d2c</c>, <c>definition-validation.openapi.yaml</c>). They are mapped on the
/// tenant-scoped groups, so they require an authenticated caller authorized for the route's tenant; template upload is an
/// administrative operation and is never anonymous.
/// </summary>
internal static class DefinitionEndpoints
{
    private const string TemplatesRoute = "/definition/template/adl1.4";
    private const string TemplateIdRouteKey = "template_id";
    private const string Xml = "application/xml";
    private const string Json = "application/json";

    private static readonly string[] TemplatesSegments = ["definition", "template", "adl1.4"];

    /// <summary>Maps upload, list and get under <c>/definition/template/adl1.4</c>.</summary>
    public static void MapDefinitionEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost(TemplatesRoute, UploadTemplateAsync).WithOpenEhrMediaTypes([Xml], [Xml, Json]);
        group.MapGet(TemplatesRoute, ListTemplatesAsync).WithOpenEhrMediaTypes([], [Json]);
        group.MapGet($"{TemplatesRoute}/{{{TemplateIdRouteKey}}}", GetTemplateAsync).WithOpenEhrMediaTypes([], [Xml]);
    }

    // POST: 201 with a Location; the body follows Prefer (none, the template id as JSON, or the OPT as XML). The upload is
    // bounded before any text exists (F50): at most MaxTemplateUploadBytes + 1 bytes are read, then decoded strictly.
    private static async Task<IResult> UploadTemplateAsync(
        HttpContext context,
        TenantContext tenant,
        IMediator mediator,
        IOptions<OpenEhrApiOptions> options,
        CancellationToken cancellationToken)
    {
        OpenEhrPrefer prefer = OpenEhrPrefer.From(context.Request);
        string? bodyMediaType = prefer.Return switch
        {
            OpenEhrReturnPreference.Identifier => Json,
            OpenEhrReturnPreference.Representation => Xml,
            _ => null,
        };

        // Checked before anything is stored: a refused representation must not leave a template behind.
        if (bodyMediaType is not null && !OpenEhrAccept.Allows(context.Request, bodyMediaType))
        {
            return OpenEhrErrorResult.Of(
                StatusCodes.Status406NotAcceptable,
                $"The requested media type is not supported; with this Prefer, this resource produces {bodyMediaType}.");
        }

        long limit = options.Value.MaxTemplateUploadBytes;
        byte[]? body = await OpenEhrRequestBody.ReadAsync(context.Request, limit, cancellationToken);
        if (body is null)
        {
            return OpenEhrErrorResult.Of(
                StatusCodes.Status413PayloadTooLarge,
                string.Create(CultureInfo.InvariantCulture, $"The template is larger than the {limit} bytes this server accepts."));
        }

        if (!TemplateXmlEncoding.TryDecode(body, context.Request.ContentType, out string? optXml, out string? decodeError))
        {
            return OpenEhrProblemResults.ToResult(new OpenEhrProblem.Invalid([decodeError]), OpenEhrProblemContext.None);
        }

        OpenEhrResult<TemplateView> result = await mediator.SendAsync(new UploadTemplateCommand(tenant.TenantId, optXml), cancellationToken);
        if (!result.IsSuccess)
        {
            return OpenEhrProblemResults.ToResult(result.Problem, OpenEhrProblemContext.None);
        }

        string templateId = result.Value.TemplateId;
        context.Response.Headers.Location = OpenEhrLocation.For(context, [.. TemplatesSegments, templateId]);
        prefer.SetPreferenceApplied(context.Response);

        return prefer.Return switch
        {
            OpenEhrReturnPreference.Identifier => TypedResults.Json(new TemplateIdentifier(templateId), statusCode: StatusCodes.Status201Created),
            OpenEhrReturnPreference.Representation => Xml201(TemplateXmlEncoding.Encode(optXml)),
            _ => TypedResults.StatusCode(StatusCodes.Status201Created),
        };
    }

    private static async Task<IResult> ListTemplatesAsync(TenantContext tenant, IMediator mediator, CancellationToken cancellationToken)
    {
        OpenEhrResult<IReadOnlyList<TemplateView>> result = await mediator.SendAsync(new ListTemplatesQuery(tenant.TenantId), cancellationToken);

        return result.IsSuccess
            ? TypedResults.Json(result.Value.Select(TemplateListItem.From).ToArray())
            : OpenEhrProblemResults.ToResult(result.Problem, OpenEhrProblemContext.None);
    }

    // GET: the stored OPT in the encoding its declaration names, with a matching charset (F53). A template id over
    // OpenEhrApplicationOptions.TemplateIdMaxUtf8Bytes is refused before Medino (F84). Upload and read share that option,
    // so they agree for the current configuration; lowering it after templates were stored makes the longer stored ids
    // unreadable here (400) until it is raised again. The message names the bound, never the id.
    private static async Task<IResult> GetTemplateAsync(
        [FromRoute(Name = TemplateIdRouteKey)] string templateId,
        TenantContext tenant,
        IMediator mediator,
        [FromServices] OpenEhrApplicationOptions applicationOptions,
        CancellationToken cancellationToken)
    {
        int maxUtf8Bytes = applicationOptions.TemplateIdMaxUtf8Bytes;
        if (Encoding.UTF8.GetByteCount(templateId) > maxUtf8Bytes)
        {
            OpenEhrProblem.Invalid tooLong = new([string.Create(CultureInfo.InvariantCulture, $"template_id exceeds {maxUtf8Bytes} UTF-8 bytes.")]);

            return OpenEhrProblemResults.ToResult(tooLong, OpenEhrProblemContext.None);
        }

        OpenEhrResult<TemplateDocument> result = await mediator.SendAsync(new GetTemplateQuery(tenant.TenantId, templateId), cancellationToken);
        if (!result.IsSuccess)
        {
            return OpenEhrProblemResults.ToResult(result.Problem, OpenEhrProblemContext.None);
        }

        EncodedTemplate encoded = TemplateXmlEncoding.Encode(result.Value.OptXml);

        return new OpenEhrBytesResult(encoded.Bytes, encoded.ContentType, StatusCodes.Status200OK);
    }

    private static OpenEhrBytesResult Xml201(EncodedTemplate encoded) =>
        new(encoded.Bytes, encoded.ContentType, StatusCodes.Status201Created);
}
