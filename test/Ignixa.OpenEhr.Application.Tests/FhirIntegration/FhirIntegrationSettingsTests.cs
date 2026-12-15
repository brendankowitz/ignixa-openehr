// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Autofac;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.FhirConnect;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// Ruling 7: <see cref="FhirIntegrationSettings"/> is the validated snapshot of <see cref="FhirIntegrationOptions"/>,
/// whose security labels are parsed exactly, and the container fails to build on malformed options.
/// </summary>
public sealed class FhirIntegrationSettingsTests
{
    private const string Marker = "Zq7Secret";
    private const string Confidentiality = "http://terminology.hl7.org/CodeSystem/v3-Confidentiality";
    private static readonly TenantId Tenant = new(4);

    [Fact]
    public void GivenAValidTenant_WhenSnapshotted_ThenItsFieldsAreKeptAndItsLabelsParsedExactly()
    {
        var tenantOptions = new FhirIntegrationTenantOptions
        {
            TenantId = 4,
            SourceBaseUrl = "https://fhir.example.org/r4",
            ComposerName = "Composer",
            Language = "de",
            Territory = "DE",
            Setting = "228",
        };
        AddAll(tenantOptions.CarriedSecurityLabels, 
            [$"{Confidentiality}|R", $"{Confidentiality}|r", "urn:example:labels|a b", "urn:example:labels|x:y"]);
        var options = new FhirIntegrationOptions { BootstrapPath = "/bootstrap" };
        options.Tenants.Add(tenantOptions);

        var settings = new FhirIntegrationSettings(options);

        settings.BootstrapPath.ShouldBe("/bootstrap");
        settings.TryGetTenant(Tenant, out FhirIntegrationTenant? tenant).ShouldBeTrue();
        tenant.ShouldSatisfyAllConditions(
            t => t.TenantId.ShouldBe(Tenant),
            t => t.SourceBaseUrl.ShouldBe("https://fhir.example.org/r4"),
            t => t.ComposerName.ShouldBe("Composer"),
            t => t.Language.ShouldBe("de"),
            t => t.Territory.ShouldBe("DE"),
            t => t.Setting.ShouldBe("228"),
            t => t.SettingRubric.ShouldBe("primary medical care"));
        IReadOnlySet<SecurityLabel> labels = settings.CarriedSecurityLabels(Tenant);
        labels.SetEquals(
        [
            new SecurityLabel(Confidentiality, "R"),
            new SecurityLabel(Confidentiality, "r"),
            new SecurityLabel("urn:example:labels", "a b"),
            new SecurityLabel("urn:example:labels", "x:y"),
        ]).ShouldBeTrue();
        labels.Contains(new SecurityLabel(Confidentiality.ToUpperInvariant(), "R")).ShouldBeFalse();
        labels.ShouldBeSameAs(tenant.CarriedSecurityLabels);
        settings.Tenants.ShouldHaveSingleItem().ShouldBeSameAs(tenant);
    }

    [Fact]
    public void GivenATenantWithDefaults_WhenSnapshotted_ThenTheDefaultsAreEnglishUnitedStatesAndOtherCare()
    {
        var options = new FhirIntegrationOptions();
        options.Tenants.Add(new FhirIntegrationTenantOptions { TenantId = 4, SourceBaseUrl = "http://fhir.example" });

        new FhirIntegrationSettings(options).TryGetTenant(Tenant, out FhirIntegrationTenant? tenant).ShouldBeTrue();

        tenant.ShouldSatisfyAllConditions(
            t => t.ComposerName.ShouldBe("Ignixa openEHR FHIR integration"),
            t => t.Language.ShouldBe("en"),
            t => t.Territory.ShouldBe("US"),
            t => t.Setting.ShouldBe("238"),
            t => t.SettingRubric.ShouldBe("other care"),
            t => t.CarriedSecurityLabels.ShouldBeEmpty());
    }

    [Theory]
    [InlineData("https://fhir.example.org/r4", "https://fhir.example.org/r4/")]
    [InlineData("https://fhir.example.org", "https://fhir.example.org/")]
    [InlineData("http://fhir.example.org:8080", "http://fhir.example.org:8080/")]
    [InlineData("https://[::1]/fhir", "https://[::1]/fhir/")]
    public void GivenASourceBaseUrl_WhenSnapshotted_ThenItIsKeptAsConfiguredAndComparedByItsCanonicalRestBase(string configured, string restBase)
    {
        var options = new FhirIntegrationOptions();
        options.Tenants.Add(new FhirIntegrationTenantOptions { TenantId = 4, SourceBaseUrl = configured });

        new FhirIntegrationSettings(options).TryGetTenant(Tenant, out FhirIntegrationTenant? tenant).ShouldBeTrue();

        tenant.SourceBaseUrl.ShouldBe(configured);
        tenant.SourceRestBase.ShouldBe(restBase);
        tenant.IsSourceRestBase(restBase).ShouldBeTrue();
        tenant.IsSourceRestBase(restBase.TrimEnd('/')).ShouldBeFalse();
        tenant.IsSourceRestBase(restBase.ToUpperInvariant()).ShouldBeFalse();
        tenant.IsSourceRestBase(restBase + "other/").ShouldBeFalse();
    }

    // Each was accepted, and compared by its canonical REST base, before the written form had to be the canonical one.
    [Theory]
    [InlineData("https://fhir.example.org/r4/")]
    [InlineData("HTTPS://FHIR.Example.org:443/r4")]
    [InlineData("https://FHIR.example.org:443/r4/")]
    [InlineData("http://fhir.example.org:80/a/./b/../r4")]
    [InlineData("https://[0:0::1]/fhir")]
    public void GivenANonCanonicalSourceBaseUrl_WhenSnapshotted_ThenInvalidOperationWithoutTheValue(string configured)
    {
        var options = new FhirIntegrationOptions();
        options.Tenants.Add(new FhirIntegrationTenantOptions { TenantId = 4, SourceBaseUrl = configured });

        InvalidOperationException invalid = Should.Throw<InvalidOperationException>(() => new FhirIntegrationSettings(options));

        invalid.Message.ShouldContain("Tenants[0].SourceBaseUrl: the source base URL must be written in its canonical form");
        invalid.Message.ShouldNotContain("example.org", Case.Insensitive);
        invalid.Message.ShouldNotContain("::", Case.Insensitive);
    }

    [Fact]
    public void GivenATenantTheIntegrationDoesNotServe_WhenAsked_ThenItIsAbsentAndCarriesNoLabel()
    {
        var settings = new FhirIntegrationSettings(new FhirIntegrationOptions());

        settings.TryGetTenant(Tenant, out FhirIntegrationTenant? tenant).ShouldBeFalse();
        tenant.ShouldBeNull();
        settings.CarriedSecurityLabels(Tenant).ShouldBeEmpty();
        settings.Tenants.ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheOptionsChangeAfterTheSnapshot_WhenAsked_ThenTheSnapshotIsUnchanged()
    {
        var tenantOptions = new FhirIntegrationTenantOptions { TenantId = 4, SourceBaseUrl = "https://fhir.example" };
        tenantOptions.CarriedSecurityLabels.Add($"{Confidentiality}|R");
        var options = new FhirIntegrationOptions();
        options.Tenants.Add(tenantOptions);
        var settings = new FhirIntegrationSettings(options);

        tenantOptions.SourceBaseUrl = "https://other.example";
        tenantOptions.CarriedSecurityLabels.Add($"{Confidentiality}|V");
        options.Tenants.Add(new FhirIntegrationTenantOptions { TenantId = 5, SourceBaseUrl = "https://fhir.example" });

        settings.TryGetTenant(Tenant, out FhirIntegrationTenant? tenant).ShouldBeTrue();
        tenant.SourceBaseUrl.ShouldBe("https://fhir.example");
        settings.CarriedSecurityLabels(Tenant).ShouldBe([new SecurityLabel(Confidentiality, "R")]);
        settings.TryGetTenant(new TenantId(5), out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenMalformedOptions_WhenSnapshotted_ThenInvalidOperationListsEveryFailureWithoutTheValues()
    {
        InvalidOperationException invalid = Should.Throw<InvalidOperationException>(() => new FhirIntegrationSettings(MalformedOptions()));

        invalid.Message.ShouldContain("Tenants[0].TenantId: tenant numbers are positive; tenant 0 is reserved and never addressable.");
        invalid.Message.ShouldContain(
            "Tenants[0].CarriedSecurityLabels[0]: a carried security label must be 'system|code': exactly one '|' between a system and a code that are neither empty, white space alone, nor padded with white space.");
        invalid.Message.ShouldNotContain(Marker, Case.Insensitive);
    }

    [Fact]
    public void GivenMalformedOptionsRegistered_WhenBuildingTheContainer_ThenBuildFailsListingEveryFailure()
    {
        var builder = new ContainerBuilder();
        builder.RegisterInstance(MalformedOptions());
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();

        Exception thrown = Should.Throw<Exception>(() => builder.Build());

        InvalidOperationException invalid = Innermost<InvalidOperationException>(thrown);
        invalid.Message.ShouldContain("Tenants[0].TenantId: tenant numbers are positive; tenant 0 is reserved and never addressable.");
        invalid.Message.ShouldContain(
            "Tenants[0].CarriedSecurityLabels[0]: a carried security label must be 'system|code': exactly one '|' between a system and a code that are neither empty, white space alone, nor padded with white space.");
        invalid.Message.ShouldNotContain(Marker, Case.Insensitive);
    }

    [Fact]
    public void GivenNoFhirIntegrationOptions_WhenBuildingTheContainer_ThenTheSettingsServeNoTenant()
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();

        using IContainer container = builder.Build();

        FhirIntegrationSettings settings = container.Resolve<FhirIntegrationSettings>();
        settings.ShouldBeSameAs(container.Resolve<FhirIntegrationSettings>());
        settings.Tenants.ShouldBeEmpty();
    }

    [Fact]
    public void GivenValidOptionsRegistered_WhenBuildingTheContainer_ThenTheSettingsSnapshotThem()
    {
        var options = new FhirIntegrationOptions();
        options.Tenants.Add(new FhirIntegrationTenantOptions { TenantId = 4, SourceBaseUrl = "https://fhir.example" });
        var builder = new ContainerBuilder();
        builder.RegisterInstance(options);
        builder.RegisterModule<OpenEhrApplicationModule>();
        builder.RegisterModule<InMemoryDataLayerModule>();

        using IContainer container = builder.Build();

        container.Resolve<FhirIntegrationSettings>().TryGetTenant(Tenant, out _).ShouldBeTrue();
    }

    private static FhirIntegrationOptions MalformedOptions()
    {
        var tenant = new FhirIntegrationTenantOptions { TenantId = 0, SourceBaseUrl = "https://fhir.example" };
        tenant.CarriedSecurityLabels.Add(Marker);
        var options = new FhirIntegrationOptions();
        options.Tenants.Add(tenant);
        return options;
    }

    private static T Innermost<T>(Exception exception)
        where T : Exception
    {
        T? found = null;
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            found = current as T ?? found;
        }

        return found.ShouldNotBeNull();
    }

    private static void AddAll<T>(ICollection<T> list, IEnumerable<T> items)
    {
        foreach (T item in items)
        {
            list.Add(item);
        }
    }
}
