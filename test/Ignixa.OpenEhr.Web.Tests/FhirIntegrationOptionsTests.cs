// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Reflection;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.FhirConnect;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// <c>OpenEhr:FhirIntegration</c> is bound setting by setting to <see cref="FhirIntegrationOptions"/>, which the
/// Application snapshots into <see cref="FhirIntegrationSettings"/>; anything malformed fails startup naming the key,
/// never the value.
/// </summary>
public sealed class FhirIntegrationOptionsTests : IDisposable
{
    private const string Section = "OpenEhr:FhirIntegration";
    private const string Secret = "Zq7Secret";

    // An existing, empty bootstrap folder: no tenant has a folder there, so the host starts without engines.
    private readonly string _bootstrapPath = Directory.CreateTempSubdirectory("ignixa-openehr-p23-options-").FullName;

    [Fact]
    public async Task GivenFhirIntegrationSettings_WhenHostStarts_ThenTheApplicationSnapshotsTheBoundValues()
    {
        await using WebFactory factory = BootstrapFolder.Serve(new WebFactory(), 4, 7)
            .WithSetting($"{Section}:BootstrapPath", _bootstrapPath)
            .WithSetting($"{Section}:Tenants:0:TenantId", "4")
            .WithSetting($"{Section}:Tenants:0:SourceBaseUrl", "https://fhir.example.org/r4")
            .WithSetting($"{Section}:Tenants:0:CarriedSecurityLabels:0", "http://terminology.hl7.org/CodeSystem/v3-Confidentiality|R")
            .WithSetting($"{Section}:Tenants:0:CarriedSecurityLabels:1", "http://terminology.hl7.org/CodeSystem/v3-Confidentiality|N")
            .WithSetting($"{Section}:Tenants:0:ComposerName", "Tenant four composer")
            .WithSetting($"{Section}:Tenants:0:Language", "de")
            .WithSetting($"{Section}:Tenants:0:Territory", "DE")
            .WithSetting($"{Section}:Tenants:0:Setting", "228")
            .WithSetting($"{Section}:Tenants:1:TenantId", "7")
            .WithSetting($"{Section}:Tenants:1:SourceBaseUrl", "https://fhir.example.org");
        using HttpClient client = factory.CreateClient();

        FhirIntegrationSettings settings = factory.Services.GetRequiredService<FhirIntegrationSettings>();

        factory.Services.GetRequiredService<FhirIntegrationOptions>()
            .ShouldBeSameAs(factory.Services.GetRequiredService<IOptions<FhirIntegrationOptions>>().Value);
        settings.BootstrapPath.ShouldBe(_bootstrapPath);
        settings.Tenants.Select(t => t.TenantId.Value).ShouldBe([4, 7], ignoreOrder: true);
        settings.TryGetTenant(new TenantId(4), out FhirIntegrationTenant? four).ShouldBeTrue();
        four.SourceBaseUrl.ShouldBe("https://fhir.example.org/r4");
        four.CarriedSecurityLabels.ShouldBe(
            [
                new SecurityLabel("http://terminology.hl7.org/CodeSystem/v3-Confidentiality", "R"),
                new SecurityLabel("http://terminology.hl7.org/CodeSystem/v3-Confidentiality", "N"),
            ],
            ignoreOrder: true);
        four.ComposerName.ShouldBe("Tenant four composer");
        four.Language.ShouldBe("de");
        four.Territory.ShouldBe("DE");
        four.Setting.ShouldBe("228");
        settings.TryGetTenant(new TenantId(7), out FhirIntegrationTenant? seven).ShouldBeTrue();
        seven.SourceBaseUrl.ShouldBe("https://fhir.example.org");
        seven.ComposerName.ShouldBe(FhirIntegrationTenantOptions.DefaultComposerName);
        seven.Language.ShouldBe(FhirIntegrationTenantOptions.DefaultLanguage);
        seven.Territory.ShouldBe(FhirIntegrationTenantOptions.DefaultTerritory);
        seven.Setting.ShouldBe(FhirIntegrationTenantOptions.DefaultSetting);
        seven.CarriedSecurityLabels.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNoFhirIntegrationSection_WhenHostStarts_ThenNoTenantIsServed()
    {
        await using var factory = new WebFactory();
        using HttpClient client = factory.CreateClient();

        FhirIntegrationSettings settings = factory.Services.GetRequiredService<FhirIntegrationSettings>();

        settings.BootstrapPath.ShouldBeNull();
        settings.Tenants.ShouldBeEmpty();
    }

    // The setup binds setting by setting and refuses unknown keys, so a tenant option added without a setting could not
    // be configured at all; this lists what the setup binds and fails when the options gain a property.
    [Fact]
    public void GivenTheFhirIntegrationOptionTypes_WhenListed_ThenEveryPublicPropertyHasASetting()
    {
        typeof(FhirIntegrationOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name)
            .ShouldBe([nameof(FhirIntegrationOptions.BootstrapPath), nameof(FhirIntegrationOptions.Tenants)], ignoreOrder: true);
        typeof(FhirIntegrationTenantOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name)
            .ShouldBe(
                [
                    nameof(FhirIntegrationTenantOptions.TenantId),
                    nameof(FhirIntegrationTenantOptions.SourceBaseUrl),
                    nameof(FhirIntegrationTenantOptions.CarriedSecurityLabels),
                    nameof(FhirIntegrationTenantOptions.ComposerName),
                    nameof(FhirIntegrationTenantOptions.Language),
                    nameof(FhirIntegrationTenantOptions.Territory),
                    nameof(FhirIntegrationTenantOptions.Setting),
                ],
                ignoreOrder: true);
    }

    // The Application's rules (FhirIntegrationOptionsValidator), reported under the section with the option path.
    [Theory]
    [InlineData("Tenants:0:SourceBaseUrl", "https://fhir.example.org/Zq7Secret/", "OpenEhr:FhirIntegration:Tenants[0].SourceBaseUrl: the source base URL must be written in its canonical form")]
    [InlineData("Tenants:0:SourceBaseUrl", "https://FHIR.example.org/Zq7Secret", "OpenEhr:FhirIntegration:Tenants[0].SourceBaseUrl: the source base URL must be written in its canonical form")]
    [InlineData("Tenants:0:CarriedSecurityLabels:0", "Zq7Secret", "OpenEhr:FhirIntegration:Tenants[0].CarriedSecurityLabels[0]: a carried security label must be 'system|code'")]
    [InlineData("Tenants:0:Language", "Zq7Secret", "OpenEhr:FhirIntegration:Tenants[0].Language: the language must be an ISO 639-1 code")]
    [InlineData("Tenants:0:TenantId", "0", "OpenEhr:FhirIntegration:Tenants[0].TenantId: tenant numbers are positive")]
    [InlineData("BootstrapPath", " ", "OpenEhr:FhirIntegration:BootstrapPath: the bootstrap path is blank")]
    public void GivenAnInvalidFhirIntegrationValue_WhenHostStarts_ThenFailsNamingTheOptionButNotTheValue(string key, string value, string expected)
    {
        using WebFactory factory = ValidTenant().WithSetting($"{Section}:{key}", value);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain(expected);
        failure.ShouldNotContain(Secret);
    }

    // The shape of the section: unknown keys, values where a section or list belongs, children under a single value and
    // list keys that are not indices from 0 are refused rather than ignored.
    [Theory]
    [InlineData("Unknown", "1", "OpenEhr:FhirIntegration:Unknown is not a setting of OpenEhr:FhirIntegration.")]
    [InlineData("Tenants:0:Unknown", "1", "OpenEhr:FhirIntegration:Tenants:0:Unknown is not a setting of a FHIR integration tenant.")]
    [InlineData("Tenants:x:TenantId", "5", "OpenEhr:FhirIntegration:Tenants:x is not a list index.")]
    [InlineData("Tenants:01:TenantId", "5", "OpenEhr:FhirIntegration:Tenants:01 is not a list index.")]
    [InlineData("Tenants:2:TenantId", "5", "OpenEhr:FhirIntegration:Tenants must be a list indexed from 0 without gaps.")]
    [InlineData("Tenants", Secret, "OpenEhr:FhirIntegration:Tenants must be a list.")]
    [InlineData("Tenants:0", Secret, "OpenEhr:FhirIntegration:Tenants:0 must be a section of settings.")]
    [InlineData("Tenants:0:TenantId", "four", "OpenEhr:FhirIntegration:Tenants:0:TenantId must be an integer.")]
    [InlineData("Tenants:0:TenantId", "4\0", "OpenEhr:FhirIntegration:Tenants:0:TenantId must be an integer.")]
    [InlineData("Tenants:0:TenantId:x", Secret, "OpenEhr:FhirIntegration:Tenants:0:TenantId must be an integer.")]
    [InlineData("Tenants:0:SourceBaseUrl:x", Secret, "OpenEhr:FhirIntegration:Tenants:0:SourceBaseUrl must be a single value.")]
    [InlineData("Tenants:0:CarriedSecurityLabels", Secret, "OpenEhr:FhirIntegration:Tenants:0:CarriedSecurityLabels must be a list.")]
    [InlineData("Tenants:0:CarriedSecurityLabels:0:x", Secret, "OpenEhr:FhirIntegration:Tenants:0:CarriedSecurityLabels:0 must be a single value.")]
    [InlineData("BootstrapPath:x", Secret, "OpenEhr:FhirIntegration:BootstrapPath must be a single value.")]
    public void GivenAMalformedFhirIntegrationSection_WhenHostStarts_ThenFailsNamingTheKeyButNotTheValue(string key, string value, string expected)
    {
        using WebFactory factory = ValidTenant().WithSetting($"{Section}:{key}", value);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain(expected);
        failure.ShouldNotContain(Secret);
    }

    [Fact]
    public void GivenAValueOnTheFhirIntegrationSection_WhenHostStarts_ThenFailsNamingTheSection()
    {
        using WebFactory factory = new WebFactory().WithSetting(Section, Secret);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain("OpenEhr:FhirIntegration must be a section of settings.");
        failure.ShouldNotContain(Secret);
    }

    public void Dispose() => Directory.Delete(_bootstrapPath, recursive: true);

    private WebFactory ValidTenant() => BootstrapFolder.Serve(new WebFactory(), 4)
        .WithSetting($"{Section}:BootstrapPath", _bootstrapPath)
        .WithSetting($"{Section}:Tenants:0:TenantId", "4")
        .WithSetting($"{Section}:Tenants:0:SourceBaseUrl", "https://fhir.example.org/r4");
}
