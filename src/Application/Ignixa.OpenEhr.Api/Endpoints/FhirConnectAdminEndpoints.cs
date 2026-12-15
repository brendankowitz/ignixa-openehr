// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text.Json;
using Ignixa.OpenEhr.Api.Authorization;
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

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The FHIR Connect admin operation under <c>/tenant/{tenantId}/admin/fhir-connect</c>: <c>POST $reload</c> sends
/// <see cref="BootstrapFhirConnectCommand"/> for the route's tenant, behind the
/// <see cref="OpenEhrAuthorizationPolicies.Admin"/> policy. It takes no body (a body is 415,
/// <see cref="OpenEhrContentNegotiationFilter.NoBodyAccepted"/>). The answer is <see cref="FhirConnectBootstrapView"/>'s counts as a JSON object with camelCase
/// members, <c>no-store</c>; a problem (<c>Invalid</c> 400 with the bootstrap's fixed sentences, <c>NotSupported</c> 501)
/// keeps the engine in place.
/// </summary>
internal static class FhirConnectAdminEndpoints
{
    private const string Json = "application/json";

    /// <summary>Maps <c>POST $reload</c> on <paramref name="group"/>, a tenant-scoped group.</summary>
    public static void MapFhirConnectAdminEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/$reload", ReloadAsync)
            .RequireAuthorization(OpenEhrAuthorizationPolicies.Admin)
            .WithOpenEhrMediaTypes([], [Json])
            .WithMetadata(OpenEhrNoStoreMetadata.Instance);
    }

    private static async Task<IResult> ReloadAsync(TenantContext tenant, IMediator mediator, CancellationToken cancellationToken)
    {
        OpenEhrResult<FhirConnectBootstrapView> result = await mediator.SendAsync(new BootstrapFhirConnectCommand(tenant.TenantId), cancellationToken);

        return result.IsSuccess
            ? new OpenEhrBytesResult(Counts(result.Value), OpenEhrJsonContent.ContentType, StatusCodes.Status200OK)
            : OpenEhrProblemResults.ToResult(result.Problem, OpenEhrProblemContext.None);
    }

    // Written member by member, so the answer is exactly these counts whatever the view gains.
    private static byte[] Counts(FhirConnectBootstrapView view)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("engineRegistered", view.EngineRegistered);
            writer.WriteNumber("templatesProvisioned", view.TemplatesProvisioned);
            writer.WriteNumber("templatesUnchanged", view.TemplatesUnchanged);
            writer.WriteNumber("mappingDocumentsLoaded", view.MappingDocumentsLoaded);
            writer.WriteNumber("mappableTemplates", view.MappableTemplates);
            writer.WriteNumber("warnings", view.Warnings);
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }
}
