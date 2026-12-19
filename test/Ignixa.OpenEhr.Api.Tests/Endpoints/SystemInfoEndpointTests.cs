// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text.Json;
using Ignixa.OpenEhr.Api.Endpoints;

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
        ];
        string[] expected = aqlEnabled
            ? ["/definition", "/ehr", "/query", "/admin", .. routes, "/query/aql", "/query/{name}/{version?}"]
            : ["/definition", "/ehr", "/admin", .. routes];
        root.GetProperty("endpoints").EnumerateArray().Select(endpoint => endpoint.GetString()).ShouldBe(expected);
        root.GetProperty("media_types").EnumerateArray().Select(mediaType => mediaType.GetString()).ShouldBe(["application/json", "application/xml"]);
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
