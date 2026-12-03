// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Autofac;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Tenancy;
using NSubstitute;

namespace Ignixa.OpenEhr.Api.Tests.Tenancy;

public sealed class TenantRoutingTests
{
    [Theory]
    [InlineData("/tenant/0/openehr/v1")]
    [InlineData("/tenant/00/openehr/v1")]
    [InlineData("/tenant/-1/openehr/v1")]
    [InlineData("/tenant/abc/openehr/v1")]
    [InlineData("/tenant/+1/openehr/v1")]
    [InlineData("/tenant/01/openehr/v1")]
    public async Task GivenTenantIdThatIsNotACanonicalPositiveInteger_WhenOptions_ThenNoRouteMatchesAndTheGenericNotFoundIsReturned(string path)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync(path);

        string message = await response.ShouldBeOpenEhrErrorAsync(404);
        message.ShouldBe("The requested resource was not found.");
    }

    [Fact]
    public async Task GivenMultiTenantMode_WhenOptionsOnUnqualifiedRoute_ThenNotFound()
    {
        await using OpenEhrFactory factory = MultiTenantFactory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync("/openehr/v1");

        await response.ShouldBeOpenEhrErrorAsync(404);
    }

    [Fact]
    public async Task GivenMultiTenantMode_WhenOptionsOnUnknownTenant_ThenTheSameDocumentAsAKnownTenantIsServed()
    {
        await using OpenEhrFactory factory = MultiTenantFactory();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage known = await client.SendOptionsAsync("/tenant/1/openehr/v1");
        using HttpResponseMessage unknown = await client.SendOptionsAsync("/tenant/3/openehr/v1");

        known.StatusCode.ShouldBe(HttpStatusCode.OK);
        unknown.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await unknown.Content.ReadAsStringAsync()).ShouldBe(await known.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task GivenMultiTenantMode_WhenProbingKnownSecondTenant_ThenTheBoundTenantContextIsTenantTwo()
    {
        await using OpenEhrProbeHost host = MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync("/tenant/2/openehr/v1/probe");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe("2");
    }

    [Fact]
    public async Task GivenMultiTenantMode_WhenProbingUnknownTenant_ThenNotFoundNamingTenant()
    {
        await using OpenEhrProbeHost host = MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync("/tenant/3/openehr/v1/probe");

        string message = await response.ShouldBeOpenEhrErrorAsync(404);
        message.ShouldBe("Tenant 3 was not found.");
    }

    [Fact]
    public async Task GivenMultiTenantMode_WhenProbingUnqualifiedRoute_ThenNotFound()
    {
        await using OpenEhrProbeHost host = MultiTenant();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync("/openehr/v1/probe");

        await response.ShouldBeOpenEhrErrorAsync(404);
    }

    [Theory]
    [InlineData("/openehr/v1/probe", HttpStatusCode.OK, "1")]
    [InlineData("/tenant/1/openehr/v1/probe", HttpStatusCode.OK, "1")]
    [InlineData("/tenant/2/openehr/v1/probe", HttpStatusCode.NotFound, null)]
    public async Task GivenSingleTenantMode_WhenProbing_ThenOnlyTheSingleTenantIsServed(string path, HttpStatusCode expected, string? tenantId)
    {
        await using OpenEhrProbeHost host = OpenEhrProbeHost.LocalDemo();
        using HttpClient client = await host.CreateClientAsync();

        using HttpResponseMessage response = await client.SendGetAsync(path);

        response.StatusCode.ShouldBe(expected);
        if (tenantId is not null)
        {
            (await response.Content.ReadAsStringAsync()).ShouldBe(tenantId);
        }
    }

    [Theory]
    [InlineData("/openehr/v1", HttpStatusCode.OK)]
    [InlineData("/tenant/1/openehr/v1", HttpStatusCode.OK)]
    [InlineData("/tenant/2/openehr/v1", HttpStatusCode.OK)]
    public async Task GivenSingleTenantMode_WhenOptions_ThenTheTenantAgnosticDocumentIsServedForAnyRouteValidTenant(string path, HttpStatusCode expected)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Tenancy:Mode", "SingleTenant");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync(path);

        response.StatusCode.ShouldBe(expected);
    }

    [Fact]
    public async Task GivenRegistryReportsSingleTenantWhileOptionsSayMultiTenant_WhenOptionsOnUnqualifiedRoute_ThenTheRegistryDecidesAndItIsServed()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Tenancy:Mode", "MultiTenant")
            .WithContainer(builder => builder.RegisterInstance(RegistryOf(TenancyMode.SingleTenant)).As<ITenantRegistry>());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync("/openehr/v1");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenRegistryReportsMultiTenantWhileOptionsSaySingleTenant_WhenOptionsOnUnqualifiedRoute_ThenTheRegistryDecidesAndItIsNotMapped()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Tenancy:Mode", "SingleTenant")
            .WithContainer(builder => builder.RegisterInstance(RegistryOf(TenancyMode.MultiTenant)).As<ITenantRegistry>());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendOptionsAsync("/openehr/v1");

        await response.ShouldBeOpenEhrErrorAsync(404);
    }

    private static ITenantRegistry RegistryOf(TenancyMode mode)
    {
        ITenantRegistry registry = Substitute.For<ITenantRegistry>();
        registry.Mode.Returns(mode);
        registry.SingleTenantId.Returns(mode == TenancyMode.SingleTenant ? 1 : null);
        registry.IsKnown(1).Returns(true);

        return registry;
    }

    private static OpenEhrFactory MultiTenantFactory() => OpenEhrFactory.LocalDemo()
        .WithSetting("OpenEhr:Tenancy:Mode", "MultiTenant")
        .WithSetting("OpenEhr:Tenancy:Tenants:1:TenantId", "2");

    private static OpenEhrProbeHost MultiTenant() => OpenEhrProbeHost.MultiTenant().WithSetting("OpenEhr:Authentication:Mode", "LocalDemo");
}
