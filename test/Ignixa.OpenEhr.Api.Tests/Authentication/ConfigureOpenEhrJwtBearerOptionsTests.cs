// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Authentication;
using Ignixa.OpenEhr.Api.Configuration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Ignixa.OpenEhr.Api.Tests.Authentication;

public sealed class ConfigureOpenEhrJwtBearerOptionsTests
{
    [Fact]
    public void GivenAuthorityAndAudience_WhenConfiguringTheJwtBearerScheme_ThenValidationIsStrict()
    {
        var configure = new ConfigureOpenEhrJwtBearerOptions(Options.Create(new OpenEhrAuthenticationOptions
        {
            Authority = "https://issuer.test",
            Audience = "ignixa-openehr",
            RequireHttpsMetadata = true,
        }));
        var options = new JwtBearerOptions();

        configure.Configure(OpenEhrAuthenticationSchemes.JwtBearer, options);

        options.Authority.ShouldBe("https://issuer.test");
        options.Audience.ShouldBe("ignixa-openehr");
        options.RequireHttpsMetadata.ShouldBeTrue();
        options.MapInboundClaims.ShouldBeFalse();
        options.IncludeErrorDetails.ShouldBeFalse();
        options.TokenValidationParameters.ValidateIssuer.ShouldBeTrue();
        options.TokenValidationParameters.ValidateLifetime.ShouldBeTrue();
        options.TokenValidationParameters.ValidateIssuerSigningKey.ShouldBeTrue();
        options.TokenValidationParameters.ValidateAudience.ShouldBeTrue();
        options.TokenValidationParameters.IgnoreTrailingSlashWhenValidatingAudience.ShouldBeFalse();
    }

    [Fact]
    public void GivenNoAudience_WhenConfiguringTheJwtBearerScheme_ThenAudienceIsNotValidated()
    {
        var configure = new ConfigureOpenEhrJwtBearerOptions(Options.Create(new OpenEhrAuthenticationOptions()));
        var options = new JwtBearerOptions();

        configure.Configure(OpenEhrAuthenticationSchemes.JwtBearer, options);

        options.TokenValidationParameters.ValidateAudience.ShouldBeFalse();
        options.Authority.ShouldBeNull();
    }

    [Fact]
    public void GivenFrameworkConfiguredValues_WhenConfiguringTheJwtBearerScheme_ThenTheyAreDiscarded()
    {
        var configure = new ConfigureOpenEhrJwtBearerOptions(Options.Create(new OpenEhrAuthenticationOptions
        {
            Authority = "https://issuer.test",
            Audience = "ignixa-openehr",
        }));
        var options = new JwtBearerOptions
        {
            MetadataAddress = "https://elsewhere.test/.well-known/openid-configuration",
            ForwardDefault = "Other",
            ForwardAuthenticate = "Other",
            ForwardChallenge = "Other",
            ForwardForbid = "Other",
            ForwardSignIn = "Other",
            ForwardSignOut = "Other",
            ForwardDefaultSelector = _ => "Other",
            TokenValidationParameters =
            {
                ValidIssuer = "https://rogue-issuer.test",
                ValidIssuers = ["https://rogue-issuer.test"],
                ValidAudience = "some-other-app",
                ValidAudiences = ["some-other-app"],
                IssuerSigningKey = new SymmetricSecurityKey(new byte[32]),
                IssuerSigningKeys = [new SymmetricSecurityKey(new byte[32])],
            },
        };

        configure.Configure(OpenEhrAuthenticationSchemes.JwtBearer, options);

        options.MetadataAddress.ShouldBeNull();
        options.ForwardDefault.ShouldBeNull();
        options.ForwardAuthenticate.ShouldBeNull();
        options.ForwardChallenge.ShouldBeNull();
        options.ForwardForbid.ShouldBeNull();
        options.ForwardSignIn.ShouldBeNull();
        options.ForwardSignOut.ShouldBeNull();
        options.ForwardDefaultSelector.ShouldBeNull();
        TokenValidationParameters validation = options.TokenValidationParameters;
        validation.ValidIssuer.ShouldBeNull();
        validation.ValidIssuers.ShouldBeNull();
        validation.IssuerSigningKey.ShouldBeNull();
        validation.IssuerSigningKeys.ShouldBeNull();
        validation.ValidAudience.ShouldBe("ignixa-openehr");
        validation.ValidAudiences.ShouldBeNull();
        validation.ValidateAudience.ShouldBeTrue();
    }

    [Fact]
    public void GivenAnotherSchemeName_WhenConfiguring_ThenTheOptionsAreLeftUntouched()
    {
        var configure = new ConfigureOpenEhrJwtBearerOptions(Options.Create(new OpenEhrAuthenticationOptions
        {
            Authority = "https://issuer.test",
            Audience = "ignixa-openehr",
        }));
        var options = new JwtBearerOptions();

        configure.Configure("SomeOtherScheme", options);

        options.Authority.ShouldBeNull();
        options.Audience.ShouldBeNull();
        options.MapInboundClaims.ShouldBeTrue();
        options.IncludeErrorDetails.ShouldBeTrue();
    }
}
