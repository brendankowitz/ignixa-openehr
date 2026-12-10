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
    [Fact]
    public async Task GivenTenantRoute_WhenOptions_ThenReturnsSystemInfoDocument()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync("/tenant/1/openehr/v1");

        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
        response.Content.Headers.ContentType.ShouldNotBeNull();
        response.Content.Headers.ContentType.MediaType.ShouldBe("application/json");
        response.Content.Headers.Allow.ShouldBe(["OPTIONS"]);
        using JsonDocument document = await response.ReadJsonAsync();
        JsonElement root = document.RootElement;
        root.EnumerateObject().Select(property => property.Name).ShouldBe(
            ["solution", "solution_version", "vendor", "restapi_specs_version", "conformance_profile", "endpoints"]);
        root.GetProperty("solution").GetString().ShouldBe("Ignixa openEHR");
        root.GetProperty("solution_version").GetString().ShouldBe("0.1.0");
        root.GetProperty("vendor").GetString().ShouldBe("Ignixa");
        root.GetProperty("restapi_specs_version").GetString().ShouldBe("1.1.0");
        root.GetProperty("conformance_profile").GetString().ShouldBe("CORE");
        root.GetProperty("endpoints").EnumerateArray().Select(endpoint => endpoint.GetString()).ShouldBe(["/definition", "/ehr"]);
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
