// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client.Tests.TestSupport;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Client.Tests;

/// <summary>
/// The typed-client registration the README documents. <c>AddHttpClient</c> picks the constructor by its
/// <see cref="HttpClient"/> parameter, so a second public constructor would make it throw.
/// </summary>
public sealed class DependencyInjectionTests
{
    [Fact]
    public async Task GivenOnlyTheAddress_WhenTheTypedClientIsResolved_ThenItCallsThatAddressWithoutAToken()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, "[]");
        await using ServiceProvider services = Services(handler).BuildServiceProvider();

        await services.GetRequiredService<OpenEhrClient>().ListTemplatesAsync();

        handler.SingleRequest.Uri.ShouldBe("https://ehr.example.org/tenant/7/openehr/v1/definition/template/adl1.4");
        handler.SingleRequest.Header("Authorization").ShouldBeNull();
    }

    [Fact]
    public async Task GivenATokenProviderAndOptionsToo_WhenTheTypedClientIsResolved_ThenItUsesBoth()
    {
        var handler = new FakeHttpMessageHandler().Respond(HttpStatusCode.OK, Fixtures.EhrStatusJson);
        IServiceCollection registrations = Services(handler);
        registrations.AddSingleton<Func<CancellationToken, ValueTask<string?>>>(_ => ValueTask.FromResult<string?>("token"));
        registrations.AddSingleton(new OpenEhrClientOptions { Format = OpenEhrContentFormat.Xml });
        await using ServiceProvider services = registrations.BuildServiceProvider();

        await services.GetRequiredService<OpenEhrClient>().GetEhrStatusAsync("7d44b88c-4199-4bad-97dc-d78268e01398");

        handler.SingleRequest.Header("Authorization").ShouldBe("Bearer token");
        handler.SingleRequest.Header("Accept")!.ShouldStartWith("application/xml");
    }

    private static ServiceCollection Services(FakeHttpMessageHandler handler)
    {
        ServiceCollection services = [];
        services.AddSingleton(OpenEhrServiceAddress.ForTenant(new Uri("https://ehr.example.org"), 7));
        services.AddHttpClient<OpenEhrClient>().ConfigurePrimaryHttpMessageHandler(() => handler);
        return services;
    }
}
