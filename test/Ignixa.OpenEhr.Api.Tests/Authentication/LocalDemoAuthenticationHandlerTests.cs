// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Encodings.Web;
using Ignixa.OpenEhr.Api.Authentication;
using Ignixa.OpenEhr.Api.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Ignixa.OpenEhr.Api.Tests.Authentication;

public sealed class LocalDemoAuthenticationHandlerTests
{
    [Fact]
    public async Task GivenLocalDemoModeInDevelopment_WhenAuthenticating_ThenSucceedsAsTheFixedPrincipal()
    {
        AuthenticateResult result = await AuthenticateAsync(OpenEhrAuthenticationMode.LocalDemo, "Development");

        result.Succeeded.ShouldBeTrue();
        result.Principal.ShouldNotBeNull();
        result.Principal.Identity.ShouldNotBeNull();
        result.Principal.Identity.Name.ShouldBe("local-demo");
    }

    [Theory]
    [InlineData(OpenEhrAuthenticationMode.LocalDemo, "Production")]
    [InlineData(OpenEhrAuthenticationMode.LocalDemo, "Staging")]
    [InlineData(OpenEhrAuthenticationMode.JwtBearer, "Development")]
    [InlineData(OpenEhrAuthenticationMode.JwtBearer, "Production")]
    public async Task GivenModeOrEnvironmentThatDoesNotAllowLocalDemo_WhenAuthenticatingExplicitly_ThenNoResult(
        OpenEhrAuthenticationMode mode,
        string environment)
    {
        AuthenticateResult result = await AuthenticateAsync(mode, environment);

        result.Succeeded.ShouldBeFalse();
        result.None.ShouldBeTrue();
    }

    private static async Task<AuthenticateResult> AuthenticateAsync(OpenEhrAuthenticationMode mode, string environmentName)
    {
        IOptionsMonitor<AuthenticationSchemeOptions> schemeOptions = Substitute.For<IOptionsMonitor<AuthenticationSchemeOptions>>();
        schemeOptions.Get(Arg.Any<string?>()).Returns(new AuthenticationSchemeOptions());
        IHostEnvironment environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(environmentName);

        var handler = new LocalDemoAuthenticationHandler(
            schemeOptions,
            NullLoggerFactory.Instance,
            UrlEncoder.Default,
            Options.Create(new OpenEhrAuthenticationOptions { Mode = mode }),
            environment);
        await handler.InitializeAsync(
            new AuthenticationScheme(OpenEhrAuthenticationSchemes.LocalDemo, null, typeof(LocalDemoAuthenticationHandler)),
            new DefaultHttpContext());

        return await handler.AuthenticateAsync();
    }
}
