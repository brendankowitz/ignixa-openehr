// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Autofac.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Tests;

public sealed class WebHostTests
{
    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task GivenDefaultConfiguration_WhenHealthProbed_ThenHostStartsAndReportsHealthy(string path)
    {
        await using var factory = new WebApplicationFactory<Program>();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe("Healthy");
    }

    [Fact]
    public async Task GivenDefaultConfiguration_WhenHostBuilt_ThenAutofacIsTheServiceProvider()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using HttpClient client = factory.CreateClient();

        factory.Services.ShouldBeOfType<AutofacServiceProvider>();
    }

    [Fact]
    public async Task GivenKestrelLimitsConfiguration_WhenHostBuilt_ThenMaxRequestBodySizeIsBoundFromConfiguration()
    {
        // 12345 differs from Kestrel's built-in 30,000,000 default, so this fails if the configuration is not bound.
        await using var baseFactory = new WebApplicationFactory<Program>();
        await using WebApplicationFactory<Program> factory = baseFactory
            .WithWebHostBuilder(builder => builder.UseSetting("Kestrel:Limits:MaxRequestBodySize", "12345"));
        using HttpClient client = factory.CreateClient();

        KestrelServerOptions kestrel = factory.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value;

        kestrel.Limits.MaxRequestBodySize.ShouldBe(12_345);
        kestrel.AddServerHeader.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenOtherKestrelLimitsConfiguration_WhenHostBuilt_ThenTheWholeLimitsSectionIsBound()
    {
        // Both differ from Kestrel's defaults (32 KiB and 100), so this fails if only the body size is bound.
        await using var baseFactory = new WebApplicationFactory<Program>();
        await using WebApplicationFactory<Program> factory = baseFactory.WithWebHostBuilder(builder => builder
            .UseSetting("Kestrel:Limits:MaxRequestHeadersTotalSize", "65536")
            .UseSetting("Kestrel:Limits:Http2:MaxStreamsPerConnection", "7"));
        using HttpClient client = factory.CreateClient();

        KestrelServerOptions kestrel = factory.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value;

        kestrel.Limits.MaxRequestHeadersTotalSize.ShouldBe(65_536);
        kestrel.Limits.Http2.MaxStreamsPerConnection.ShouldBe(7);
        kestrel.Limits.MaxRequestBodySize.ShouldBe(30_000_000);
    }

    [Fact]
    public async Task GivenDefaultConfiguration_WhenUnauthenticatedRequestToAnUnmatchedRoute_ThenUnauthorized()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/tenant/1/openehr/v1/nope");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GivenDefaultConfiguration_WhenUnauthenticatedOptionsRequest_ThenOkBecauseItIsAnonymous()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using HttpClient client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/tenant/1/openehr/v1");

        using HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
