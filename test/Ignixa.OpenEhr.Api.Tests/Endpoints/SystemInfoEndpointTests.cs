// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text.Json;
using Ignixa.OpenEhr.Api.Endpoints;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

public sealed class SystemInfoEndpointTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenAqlEnabledOrNot_WhenOptions_ThenReturnsOnlyTheMappedCapabilities(bool aqlEnabled)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Api:Aql:Enabled", aqlEnabled ? "true" : "false");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync("/tenant/1/openehr/v1");

        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
        response.Content.Headers.ContentType.ShouldNotBeNull();
        response.Content.Headers.ContentType.MediaType.ShouldBe("application/json");
        response.Content.Headers.Allow.ShouldBe(["OPTIONS"]);
        using JsonDocument document = await response.ReadJsonAsync();
        JsonElement root = document.RootElement;
        root.EnumerateObject().Select(property => property.Name).ShouldBe(
            ["solution", "solution_version", "vendor", "restapi_specs_version", "conformance_profile", "endpoints", "media_types"]);
        root.GetProperty("solution").GetString().ShouldBe("Ignixa openEHR");
        root.GetProperty("solution_version").GetString().ShouldBe("0.1.0");
        root.GetProperty("vendor").GetString().ShouldBe("Ignixa");
        root.GetProperty("restapi_specs_version").GetString().ShouldBe("1.1.0");
        root.GetProperty("conformance_profile").GetString().ShouldBe("CORE");
        string[] routes =
        [
            "/definition/template/adl1.4",
            "/definition/template/adl1.4/{template_id}",
            "/definition/template/adl1.4/{template_id}/example",
            "/definition/query/{pattern?}",
            "/definition/query/{name}/{version?}",
            "/definition/query/{name}/{version}",
            "/ehr/{ehr_id}/directory",
            "/ehr/{ehr_id}/directory/{version_uid}",
            "/ehr/{ehr_id}/tags",
            "/ehr/{ehr_id}/composition/{uid_based_id}/tags",
            "/ehr/{ehr_id}/composition/{uid_based_id}/tags/{key}",
            "/ehr/{ehr_id}/ehr_status/{uid_based_id}/tags",
            "/ehr/{ehr_id}/ehr_status/{uid_based_id}/tags/{key}",
            "/tenant/{tenantId}/admin/definition/template/adl1.4/{template_id}",
            "/tenant/{tenantId}/admin/ehr/{ehr_id}",
            "/tenant/{tenantId}/admin/ehr/{ehr_id}/composition/{uid}",
            "/tenant/{tenantId}/admin/fhir-connect/$reload",
            "/tenant/{tenantId}/admin/fhir-sync/failed-receipts",
        ];
        string[] expected = aqlEnabled
            ? ["/definition", "/ehr", "/query", "/admin", .. routes, "/query/aql", "/query/{name}/{version?}"]
            : ["/definition", "/ehr", "/admin", .. routes];
        root.GetProperty("endpoints").EnumerateArray().Select(endpoint => endpoint.GetString()).ShouldBe(expected);
        root.GetProperty("media_types").EnumerateArray().Select(mediaType => mediaType.GetString()).ShouldBe(
            ["application/json", "application/xml", "application/openehr.wt+json", "application/openehr.wt.flat+json", "application/openehr.wt.structured+json"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenMappedTenantRoutes_WhenOptions_ThenEveryRouteIsAdvertisedOrExplicitlyExcluded(bool aqlEnabled)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.MultiTenantJwt()
            .WithSetting("OpenEhr:Api:Aql:Enabled", aqlEnabled ? "true" : "false");
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage response = await client.SendOptionsAsync("/tenant/1/openehr/v1");
        using JsonDocument document = await response.ReadJsonAsync();

        const string tenantPrefix = "/tenant/{tenantId:openEhrTenantId}";
        const string apiPrefix = tenantPrefix + "/openehr/v1";
        string[] liveRoutes = factory.Services.GetRequiredService<EndpointDataSource>()
            .Endpoints.OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText!)
            .Where(route => route.StartsWith(tenantPrefix + "/", StringComparison.Ordinal))
            .Select(route => route.StartsWith(apiPrefix + "/", StringComparison.Ordinal) || route == apiPrefix
                ? route[apiPrefix.Length..]
                : "/tenant/{tenantId}" + route[tenantPrefix.Length..])
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        string[] excluded =
        [
            // The OPTIONS resource itself is discovery, not an advertised capability.
            "/",
            // Established core routes are grouped under /ehr. Keep exact paths so new routes are not hidden.
            "/ehr",
            "/ehr/{ehr_id}",
            "/ehr/{ehr_id}/composition",
            "/ehr/{ehr_id}/composition/{uid_based_id}",
            "/ehr/{ehr_id}/contribution",
            "/ehr/{ehr_id}/contribution/{contribution_uid}",
            "/ehr/{ehr_id}/ehr_status",
            "/ehr/{ehr_id}/ehr_status/{version_uid}",
            "/ehr/{ehr_id}/versioned_composition/{versioned_object_uid}",
            "/ehr/{ehr_id}/versioned_composition/{versioned_object_uid}/revision_history",
            "/ehr/{ehr_id}/versioned_composition/{versioned_object_uid}/version",
            "/ehr/{ehr_id}/versioned_composition/{versioned_object_uid}/version/{version_uid}",
            "/ehr/{ehr_id}/versioned_ehr_status",
            "/ehr/{ehr_id}/versioned_ehr_status/revision_history",
            "/ehr/{ehr_id}/versioned_ehr_status/version",
            "/ehr/{ehr_id}/versioned_ehr_status/version/{version_uid}",
            // Non-admin FHIR Connect operations are outside the openEHR API.
            "/tenant/{tenantId}/fhir-connect/$toopenehr",
            "/tenant/{tenantId}/fhir-connect/$commit",
            "/tenant/{tenantId}/fhir-connect/$tofhir",
            // The bulk route only refuses requests.
            "/tenant/{tenantId}/admin/ehr/all",
        ];
        string[] groups = aqlEnabled ? ["/definition", "/ehr", "/query", "/admin"] : ["/definition", "/ehr", "/admin"];
        string?[] advertised = document.RootElement.GetProperty("endpoints").EnumerateArray()
            .Select(endpoint => endpoint.GetString()).ToArray();

        advertised.ShouldBe([.. groups, .. liveRoutes.Except(excluded, StringComparer.Ordinal)], ignoreOrder: true);
    }

    [Theory]
    [InlineData("/tenant/1/openehr/v1")]
    [InlineData("/openehr/v1")]
    public async Task GivenAnOptionsRequest_WhenAnswered_ThenTheEndpointSentTheSystemInfoQuery(string path)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync(path);

        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
        requests.ShouldHaveSingleItem().ShouldBeOfType<GetSystemInfoQuery>();
    }

    [Theory]
    [InlineData("/tenant/1/openehr/v1")]
    [InlineData("/tenant/1/openehr/v1/")]
    [InlineData("/openehr/v1")]
    [InlineData("/openehr/v1/")]
    public async Task GivenSingleTenantMode_WhenOptionsWithOrWithoutTrailingSlash_ThenOk(string path)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync(path);

        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
    }
}
