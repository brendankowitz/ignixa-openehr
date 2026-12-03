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

        using HttpResponseMessage response = await client.SendAsync(HttpResponseAssertions.Options(path));

        string message = await response.ShouldBeOpenEhrErrorAsync(404);
        message.ShouldBe("The requested resource was not found.");
    }

    [Fact]
    public async Task GivenMultiTenantMode_WhenOptionsOnUnqualifiedRoute_ThenNotFound()
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendAsync(HttpResponseAssertions.Options("/openehr/v1"));

        await response.ShouldBeOpenEhrErrorAsync(404);
    }

    [Fact]
    public async Task GivenMultiTenantMode_WhenOptionsOnKnownSecondTenant_ThenOk()
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendAsync(HttpResponseAssertions.Options("/tenant/2/openehr/v1"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenMultiTenantMode_WhenOptionsOnUnknownTenant_ThenNotFoundNamingTenant()
    {
        await using OpenEhrFactory factory = MultiTenant();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendAsync(HttpResponseAssertions.Options("/tenant/3/openehr/v1"));

        string message = await response.ShouldBeOpenEhrErrorAsync(404);
        message.ShouldBe("Tenant 3 was not found.");
    }

    [Theory]
    [InlineData("/openehr/v1", HttpStatusCode.OK)]
    [InlineData("/tenant/1/openehr/v1", HttpStatusCode.OK)]
    [InlineData("/tenant/2/openehr/v1", HttpStatusCode.NotFound)]
    public async Task GivenSingleTenantMode_WhenOptions_ThenOnlyTheSingleTenantIsServed(string path, HttpStatusCode expected)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Tenancy:Mode", "SingleTenant");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendAsync(HttpResponseAssertions.Options(path));

        response.StatusCode.ShouldBe(expected);
    }

    [Fact]
    public async Task GivenRegistryReportsSingleTenantWhileOptionsSayMultiTenant_WhenOptionsOnUnqualifiedRoute_ThenTheRegistryDecidesAndItIsServed()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Tenancy:Mode", "MultiTenant")
            .WithContainer(builder => builder.RegisterInstance(RegistryOf(TenancyMode.SingleTenant)).As<ITenantRegistry>());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendAsync(HttpResponseAssertions.Options("/openehr/v1"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GivenRegistryReportsMultiTenantWhileOptionsSaySingleTenant_WhenOptionsOnUnqualifiedRoute_ThenTheRegistryDecidesAndItIsNotMapped()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithSetting("OpenEhr:Tenancy:Mode", "SingleTenant")
            .WithContainer(builder => builder.RegisterInstance(RegistryOf(TenancyMode.MultiTenant)).As<ITenantRegistry>());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendAsync(HttpResponseAssertions.Options("/openehr/v1"));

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

    private static OpenEhrFactory MultiTenant() => OpenEhrFactory.LocalDemo()
        .WithSetting("OpenEhr:Tenancy:Mode", "MultiTenant")
        .WithSetting("OpenEhr:Tenancy:Tenants:1:TenantId", "2");
}
