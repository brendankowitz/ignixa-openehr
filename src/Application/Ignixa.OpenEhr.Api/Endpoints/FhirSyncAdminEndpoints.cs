// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Api.Authorization;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Api.ContentNegotiation;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Api.Tenancy;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Domain.Ingestion;
using Medino;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The FHIR sync admin operation under <c>/tenant/{tenantId}/admin/fhir-sync</c>: <c>GET failed-receipts</c> sends
/// <see cref="ListFailedFhirReceiptsQuery"/> for the route's tenant, behind the <see cref="OpenEhrAuthorizationPolicies.Admin"/>
/// policy, and answers one keyset page of the source versions the sync job gave up on as
/// <c>{"receipts":[{"resourceType","id","versionId","attempts","lastError"}],"next":"Type/id/_history/version"|null}</c>,
/// <c>no-store</c>. The keys are FHIR source identifiers (resource type, logical id, version id) of the tenant's source;
/// this is the only answer that lists receipts, and it never writes the source's base URL. (A committed composition
/// carries its own source identity in its <c>FEEDER_AUDIT</c>, which the composition routes return.)
/// </summary>
/// <remarks>
/// <c>limit</c> (optional, default 100) and <c>after</c> (optional, a page's <c>next</c>) are each given at most once.
/// <c>after</c> must be <c>{resourceType}/{id}/_history/{versionId}</c> with a FHIR type name and FHIR ids, as the sync
/// job reads them from the source, else 400 with a fixed text that never echoes it. The Application owns the limit's
/// range and its text; a limit that is not ASCII digits within <see cref="int"/> is out of that range like any other and
/// is sent as 0, so the Application answers it, after the problems it checks first (storage without the receipt query,
/// a tenant without the FHIR integration, both 501).
/// </remarks>
internal static partial class FhirSyncAdminEndpoints
{
    /// <summary>The fixed 400 text of an <c>after</c> that is not a FHIR resource version.</summary>
    public const string AfterNotAVersion = "The after parameter is not a FHIR resource version.";

    private const string Json = "application/json";
    private const string LimitParameter = "limit";
    private const string AfterParameter = "after";
    private const string HistorySegment = "_history";
    private const int DefaultLimit = 100;

    // An int has at most ten digits.
    private const int MaxLimitDigits = 10;

    /// <summary>Maps <c>GET failed-receipts</c> on <paramref name="group"/>, a tenant-scoped group.</summary>
    public static void MapFhirSyncAdminEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/failed-receipts", ListFailedReceiptsAsync)
            .RequireAuthorization(OpenEhrAuthorizationPolicies.Admin)
            .WithOpenEhrMediaTypes([], [Json])
            .WithMetadata(OpenEhrNoStoreMetadata.Instance);
    }

    // FromServices: resolved per request, so a host that maps the Api without the Application layer still maps the route.
    private static async Task<IResult> ListFailedReceiptsAsync(
        HttpRequest request,
        TenantContext tenant,
        [FromServices] FhirIntegrationSettings integration,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        if (Single(request.Query, LimitParameter, out string? limitText) is { } repeatedLimit)
        {
            return repeatedLimit;
        }

        if (Single(request.Query, AfterParameter, out string? afterText) is { } repeatedAfter)
        {
            return repeatedAfter;
        }

        (string Type, string Id, string Version)? after = null;
        if (afterText is not null)
        {
            after = ParseVersion(afterText);
            if (after is null)
            {
                return Invalid(AfterNotAVersion);
            }
        }

        // A tenant the FHIR integration does not serve has no source endpoint to key the receipts by; the Application
        // answers it 501 before it reads After, so After is not needed to answer.
        SourceVersionKey? afterKey = after is { } version && integration.TryGetTenant(tenant.TenantId, out FhirIntegrationTenant? source)
            ? new SourceVersionKey(new SourceResourceKey(source.SourceBaseUrl, version.Type, version.Id), version.Version)
            : null;

        OpenEhrResult<FailedFhirReceiptsView> result = await mediator.SendAsync(
            new ListFailedFhirReceiptsQuery(tenant.TenantId, Limit(limitText), afterKey), cancellationToken);

        return result.IsSuccess
            ? new OpenEhrBytesResult(Page(result.Value), OpenEhrJsonContent.ContentType, StatusCodes.Status200OK)
            : OpenEhrProblemResults.ToResult(result.Problem, OpenEhrProblemContext.None);
    }

    private static OpenEhrErrorResult? Single(IQueryCollection query, string name, out string? value)
    {
        value = null;
        if (!query.TryGetValue(name, out StringValues values))
        {
            return null;
        }

        if (values.Count != 1)
        {
            return Invalid($"The {name} parameter must be given at most once.");
        }

        value = values[0] ?? string.Empty;
        return null;
    }

    private static int Limit(string? text)
    {
        if (text is null)
        {
            return DefaultLimit;
        }

        return text.Length is > 0 and <= MaxLimitDigits
            && !text.AsSpan().ContainsAnyExceptInRange('0', '9')
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int limit)
            ? limit
            : 0;
    }

    // {resourceType}/{id}/_history/{versionId}, each part as the sync job reads it from the source.
    private static (string Type, string Id, string Version)? ParseVersion(string text)
    {
        string[] parts = text.Split('/');
        return parts is [var type, var id, HistorySegment, var version]
            && TypeNamePattern().IsMatch(type)
            && FhirIdPattern().IsMatch(id)
            && FhirIdPattern().IsMatch(version)
            ? (type, id, version)
            : null;
    }

    // Written member by member, so the answer is exactly these fields whatever the view gains; never the source endpoint.
    private static byte[] Page(FailedFhirReceiptsView view)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("receipts");
            foreach (FailedFhirReceiptView receipt in view.Receipts)
            {
                writer.WriteStartObject();
                writer.WriteString("resourceType", receipt.Key.Resource.ResourceType);
                writer.WriteString("id", receipt.Key.Resource.LogicalId);
                writer.WriteString("versionId", receipt.Key.VersionId);
                writer.WriteNumber("attempts", receipt.Attempts);
                writer.WriteString("lastError", receipt.LastError);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            if (view.Next is { } next)
            {
                writer.WriteString("next", $"{next.Resource.ResourceType}/{next.Resource.LogicalId}/{HistorySegment}/{next.VersionId}");
            }
            else
            {
                writer.WriteNull("next");
            }

            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static OpenEhrErrorResult Invalid(string error) =>
        OpenEhrProblemResults.ToResult(new OpenEhrProblem.Invalid([error]), OpenEhrProblemContext.None);

    // The sync job's own reading of a FHIR resource type name and a FHIR id (FhirHistoryWalker, FhirSourceVersion).
    [GeneratedRegex(@"\A[A-Z][A-Za-z]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex TypeNamePattern();

    [GeneratedRegex(@"\A[A-Za-z0-9\-.]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex FhirIdPattern();
}
