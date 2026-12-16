// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Security.Claims;
using Ignixa.OpenEhr.Api.Authorization;
using Ignixa.OpenEhr.Api.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Ignixa.OpenEhr.Api.Tests.Authorization;

public sealed class OpenEhrAdminHandlerTests
{
    [Theory]
    [InlineData("openehr.admin")]
    [InlineData("reader openehr.admin")]
    [InlineData("  openehr.admin  ")]
    public async Task GivenTheAdminRoleInTheRoleClaim_WhenHandled_ThenSucceeds(string roles)
    {
        AuthorizationHandlerContext context = Context([new Claim("roles", roles)]);

        await Handler(OpenEhrAuthenticationMode.JwtBearer, "Production").HandleAsync(context);

        context.HasSucceeded.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenTheAdminRoleInOneOfRepeatedRoleClaims_WhenHandled_ThenSucceeds()
    {
        AuthorizationHandlerContext context = Context([new Claim("roles", "reader"), new Claim("roles", "openehr.admin")]);

        await Handler(OpenEhrAuthenticationMode.JwtBearer, "Production").HandleAsync(context);

        context.HasSucceeded.ShouldBeTrue();
    }

    // Values are compared whole and ordinal: a prefix, another case or the role under another claim type is not the role.
    [Theory]
    [InlineData("roles", "OpenEHR.Admin")]
    [InlineData("roles", "openehr.admin.read")]
    [InlineData("roles", "openehr")]
    [InlineData("roles", "openehr.admin,reader")]
    [InlineData("role", "openehr.admin")]
    [InlineData("tenant_id", "openehr.admin")]
    public async Task GivenNoExactAdminRoleValue_WhenHandled_ThenItDoesNotSucceed(string claimType, string value)
    {
        AuthorizationHandlerContext context = Context([new Claim(claimType, value)]);

        await Handler(OpenEhrAuthenticationMode.JwtBearer, "Production").HandleAsync(context);

        context.HasSucceeded.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenAConfiguredRoleClaimAndRole_WhenHandled_ThenThoseAreRequired()
    {
        var options = new OpenEhrAuthenticationOptions { AdminRoleClaim = "groups", AdminRole = "ehr-operators" };
        AuthorizationHandlerContext withDefault = Context([new Claim("roles", "openehr.admin")]);
        AuthorizationHandlerContext withConfigured = Context([new Claim("groups", "ehr-operators")]);

        await Handler(options, "Production").HandleAsync(withDefault);
        await Handler(options, "Production").HandleAsync(withConfigured);

        withDefault.HasSucceeded.ShouldBeFalse();
        withConfigured.HasSucceeded.ShouldBeTrue();
    }

    // LocalDemo is the anonymous local demo: admin is allowed, but only in Development, which is the only environment
    // LocalDemo starts in. Outside it the requirement is never met without the role, whatever the mode says.
    [Fact]
    public async Task GivenLocalDemoInDevelopment_WhenHandled_ThenSucceedsWithoutARole()
    {
        AuthorizationHandlerContext context = Context([]);

        await Handler(OpenEhrAuthenticationMode.LocalDemo, "Development").HandleAsync(context);

        context.HasSucceeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task GivenLocalDemoOutsideDevelopment_WhenHandled_ThenItDoesNotSucceedWithoutARole(string environment)
    {
        AuthorizationHandlerContext context = Context([new Claim("tenant_id", "1")]);

        await Handler(OpenEhrAuthenticationMode.LocalDemo, environment).HandleAsync(context);

        context.HasSucceeded.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenJwtBearerInDevelopmentWithoutTheRole_WhenHandled_ThenItDoesNotSucceed()
    {
        AuthorizationHandlerContext context = Context([new Claim("tenant_id", "1")]);

        await Handler(OpenEhrAuthenticationMode.JwtBearer, "Development").HandleAsync(context);

        context.HasSucceeded.ShouldBeFalse();
    }

    private static OpenEhrAdminHandler Handler(OpenEhrAuthenticationMode mode, string environment) =>
        Handler(new OpenEhrAuthenticationOptions { Mode = mode }, environment);

    private static OpenEhrAdminHandler Handler(OpenEhrAuthenticationOptions options, string environment)
    {
        IHostEnvironment host = Substitute.For<IHostEnvironment>();
        host.EnvironmentName.Returns(environment);

        return new OpenEhrAdminHandler(Options.Create(options), host);
    }

    private static AuthorizationHandlerContext Context(Claim[] claims)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));

        return new AuthorizationHandlerContext([new OpenEhrAdminRequirement()], user, new DefaultHttpContext());
    }
}
