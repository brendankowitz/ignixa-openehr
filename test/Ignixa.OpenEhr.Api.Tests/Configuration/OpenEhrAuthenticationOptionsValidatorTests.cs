// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Ignixa.OpenEhr.Api.Tests.Configuration;

public sealed class OpenEhrAuthenticationOptionsValidatorTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void GivenJwtBearerMode_WhenValidated_ThenSucceedsInAnyEnvironment(string environment)
    {
        OpenEhrAuthenticationOptionsValidator validator = CreateValidator(environment);

        ValidateOptionsResult result = validator.Validate(null, new OpenEhrAuthenticationOptions { Mode = OpenEhrAuthenticationMode.JwtBearer });

        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void GivenLocalDemoModeInDevelopment_WhenValidated_ThenSucceeds()
    {
        OpenEhrAuthenticationOptionsValidator validator = CreateValidator("Development");

        ValidateOptionsResult result = validator.Validate(null, new OpenEhrAuthenticationOptions { Mode = OpenEhrAuthenticationMode.LocalDemo });

        result.Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("")]
    public void GivenLocalDemoModeOutsideDevelopment_WhenValidated_ThenFailsNamingTheRestriction(string environment)
    {
        OpenEhrAuthenticationOptionsValidator validator = CreateValidator(environment);

        ValidateOptionsResult result = validator.Validate(null, new OpenEhrAuthenticationOptions { Mode = OpenEhrAuthenticationMode.LocalDemo });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("LocalDemo is allowed only in the Development environment");
    }

    [Theory]
    [InlineData("Development", null)]
    [InlineData("Production", "")]
    [InlineData("Production", "   ")]
    public void GivenJwtBearerWithAuthorityAndNoAudience_WhenValidated_ThenFailsRequiringAnAudience(string environment, string? audience)
    {
        OpenEhrAuthenticationOptionsValidator validator = CreateValidator(environment);

        ValidateOptionsResult result = validator.Validate(
            null,
            new OpenEhrAuthenticationOptions { Authority = "https://issuer.test", Audience = audience });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("Authentication:Audience is required");
        result.FailureMessage.ShouldContain("tokens issued for other applications");
    }

    [Fact]
    public void GivenJwtBearerWithAuthorityAndAudience_WhenValidated_ThenSucceeds()
    {
        OpenEhrAuthenticationOptionsValidator validator = CreateValidator("Production");

        ValidateOptionsResult result = validator.Validate(
            null,
            new OpenEhrAuthenticationOptions { Authority = "https://issuer.test", Audience = "ignixa-openehr" });

        result.Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void GivenHttpsMetadataNotRequiredOutsideDevelopment_WhenValidated_ThenFails(string environment)
    {
        OpenEhrAuthenticationOptionsValidator validator = CreateValidator(environment);

        ValidateOptionsResult result = validator.Validate(null, new OpenEhrAuthenticationOptions { RequireHttpsMetadata = false });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("RequireHttpsMetadata");
        result.FailureMessage.ShouldContain("Development");
    }

    [Fact]
    public void GivenHttpsMetadataNotRequiredInDevelopment_WhenValidated_ThenSucceeds()
    {
        OpenEhrAuthenticationOptionsValidator validator = CreateValidator("Development");

        ValidateOptionsResult result = validator.Validate(null, new OpenEhrAuthenticationOptions { RequireHttpsMetadata = false });

        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void GivenJwtBearerWithAnEmptyTenantClaim_WhenValidated_ThenFails()
    {
        OpenEhrAuthenticationOptionsValidator validator = CreateValidator("Production");

        ValidateOptionsResult result = validator.Validate(null, new OpenEhrAuthenticationOptions { TenantClaim = " " });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("Authentication:TenantClaim");
    }

    [Fact]
    public void GivenLocalDemoWithAnEmptyTenantClaim_WhenValidated_ThenSucceedsBecauseTheClaimIsIgnored()
    {
        OpenEhrAuthenticationOptionsValidator validator = CreateValidator("Development");

        ValidateOptionsResult result = validator.Validate(
            null,
            new OpenEhrAuthenticationOptions { Mode = OpenEhrAuthenticationMode.LocalDemo, TenantClaim = string.Empty });

        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void GivenUndefinedMode_WhenValidated_ThenFails()
    {
        OpenEhrAuthenticationOptionsValidator validator = CreateValidator("Development");

        ValidateOptionsResult result = validator.Validate(null, new OpenEhrAuthenticationOptions { Mode = (OpenEhrAuthenticationMode)42 });

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("Authentication:Mode");
    }

    private static OpenEhrAuthenticationOptionsValidator CreateValidator(string environmentName)
    {
        IHostEnvironment environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(environmentName);

        return new OpenEhrAuthenticationOptionsValidator(environment);
    }
}
