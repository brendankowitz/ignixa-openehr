// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Autofac;
using Ignixa.OpenEhr.Api.Tenancy;
using Microsoft.AspNetCore.Http;
using NSubstitute;

namespace Ignixa.OpenEhr.Api.Tests.Errors;

public sealed class ErrorPipelineTests
{
    [Theory]
    [InlineData("/nope")]
    [InlineData("/tenant/1/openehr/v1/nope")]
    public async Task GivenUnknownRoute_WhenRequested_ThenOpenEhr404Body(string path)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(path);

        string message = await response.ShouldBeOpenEhrErrorAsync(404);
        message.ShouldBe("The requested resource was not found.");
    }

    [Fact]
    public async Task GivenOnlyOptionsMapped_WhenGet_ThenOpenEhr405Body()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/tenant/1/openehr/v1");

        string message = await response.ShouldBeOpenEhrErrorAsync(405);
        message.ShouldBe("The method is not allowed for this resource.");
    }

    [Fact]
    public async Task GivenUnexpectedFailure_WhenRequested_ThenGeneric500WithTraceIdAndNoDetails()
    {
        await using OpenEhrProbeHost host = FailingRegistry(new InvalidOperationException("secret-detail"));
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync("/tenant/1/openehr/v1/probe");

        string body = await response.Content.ReadAsStringAsync();
        string message = await response.ShouldBeOpenEhrErrorAsync(500);
        message.ShouldContain("Trace id");
        body.ShouldNotContain("secret-detail");
        body.ShouldNotContain("InvalidOperationException");
        body.ShouldNotContain("   at ");
    }

    [Fact]
    public async Task GivenBadHttpRequestFailure_WhenRequested_ThenOpenEhr400Body()
    {
        await using OpenEhrProbeHost host = FailingRegistry(new BadHttpRequestException("secret-detail"));
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync("/tenant/1/openehr/v1/probe");

        string message = await response.ShouldBeOpenEhrErrorAsync(400);
        message.ShouldBe("The request is not valid.");
    }

    // The failing registry is hit by tenant resolution, which only tenant-scoped endpoints run; OPTIONS is tenant-agnostic.
    private static OpenEhrProbeHost FailingRegistry(Exception exception) => OpenEhrProbeHost.LocalDemo().WithContainer(builder =>
    {
        ITenantRegistry registry = Substitute.For<ITenantRegistry>();
        registry.IsKnown(Arg.Any<int>()).Returns(_ => throw exception);
        builder.RegisterInstance(registry).As<ITenantRegistry>();
    });
}
