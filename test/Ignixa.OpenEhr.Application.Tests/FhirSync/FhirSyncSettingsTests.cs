// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

public sealed class FhirSyncSettingsTests
{
    [Fact]
    public void GivenAValidTenant_WhenSnapshotted_ThenEveryFieldIsCopiedWithTheIntegrationSource()
    {
        FhirSyncTenantOptions options = FhirSyncTestSettings.ClientCredentialsTenant();
        options.Enabled = false;
        options.Interval = TimeSpan.FromMinutes(2);
        options.Overlap = TimeSpan.FromMinutes(3);
        options.Skew = TimeSpan.FromSeconds(4);
        options.PageSize = 50;
        options.MaxPagesPerRun = 6;
        options.MaxResponseBytes = 1024;
        options.RequestTimeout = TimeSpan.FromSeconds(7);
        options.RunTimeout = TimeSpan.FromMinutes(8);
        options.MaxAttempts = 9;
        options.DeleteMode = FhirSyncDeleteMode.Delete;

        FhirSyncSettings settings = FhirSyncTestSettings.Settings(null, options);

        settings.TryGetTenant(new TenantId(FhirSyncTestSettings.HttpsTenant), out FhirSyncTenant? tenant).ShouldBeTrue();
        tenant.TenantId.ShouldBe(new TenantId(FhirSyncTestSettings.HttpsTenant));
        tenant.Source.SourceBaseUrl.ShouldBe(FhirSyncTestSettings.HttpsSource);
        tenant.Enabled.ShouldBeFalse();
        tenant.Interval.ShouldBe(TimeSpan.FromMinutes(2));
        tenant.Overlap.ShouldBe(TimeSpan.FromMinutes(3));
        tenant.Skew.ShouldBe(TimeSpan.FromSeconds(4));
        tenant.InitialStart.ShouldBe(FhirSyncTestSettings.InitialStart);
        tenant.PageSize.ShouldBe(50);
        tenant.MaxPagesPerRun.ShouldBe(6);
        tenant.MaxResponseBytes.ShouldBe(1024);
        tenant.RequestTimeout.ShouldBe(TimeSpan.FromSeconds(7));
        tenant.RunTimeout.ShouldBe(TimeSpan.FromMinutes(8));
        tenant.MaxAttempts.ShouldBe(9);
        tenant.DeleteMode.ShouldBe(FhirSyncDeleteMode.Delete);
        tenant.TemplateId.ShouldBe(FhirSyncTestSettings.TemplateId);
        tenant.Auth.Mode.ShouldBe(FhirSyncAuthMode.ClientCredentials);
        tenant.Auth.TokenEndpoint.ShouldBe(new Uri("https://login.example.org/oauth2/token"));
        tenant.Auth.ClientId.ShouldBe("sync-client");
        tenant.Auth.ClientSecret.ShouldBe(FhirSyncOptionsValidatorTests.Marker);
        tenant.Auth.Scope.ShouldBe("system/*.read");
        tenant.Auth.BearerToken.ShouldBeNull();
    }

    [Fact]
    public void GivenDefaults_WhenSnapshotted_ThenTheDocumentedDefaultsApply()
    {
        FhirSyncSettings settings = FhirSyncTestSettings.Settings(null, FhirSyncTestSettings.ValidTenant());

        FhirSyncTenant tenant = settings.Tenants.ShouldHaveSingleItem();
        tenant.Enabled.ShouldBeTrue();
        tenant.Interval.ShouldBe(TimeSpan.FromMinutes(1));
        tenant.Overlap.ShouldBe(TimeSpan.FromMinutes(5));
        tenant.Skew.ShouldBe(TimeSpan.FromSeconds(30));
        tenant.PageSize.ShouldBe(100);
        tenant.MaxPagesPerRun.ShouldBe(100);
        tenant.MaxResponseBytes.ShouldBe(8 * 1024 * 1024);
        tenant.RequestTimeout.ShouldBe(TimeSpan.FromSeconds(30));
        tenant.RunTimeout.ShouldBe(TimeSpan.FromMinutes(10));
        tenant.MaxAttempts.ShouldBe(5);
        tenant.DeleteMode.ShouldBe(FhirSyncDeleteMode.Ignore);
        tenant.Auth.Mode.ShouldBe(FhirSyncAuthMode.None);
        tenant.Auth.TokenEndpoint.ShouldBeNull();
    }

    [Fact]
    public void GivenABearerTenant_WhenSnapshotted_ThenOnlyTheTokenIsKept()
    {
        FhirSyncTenantOptions options = FhirSyncTestSettings.ValidTenant();
        options.Auth.Mode = FhirSyncAuthMode.Bearer;
        options.Auth.BearerToken = "token-1";
        options.Auth.ClientSecret = "unused";

        FhirSyncAuth auth = FhirSyncTestSettings.Settings(null, options).Tenants.ShouldHaveSingleItem().Auth;

        auth.BearerToken.ShouldBe("token-1");
        auth.ClientSecret.ShouldBeNull();
        auth.ToString()!.ShouldNotContain("token-1");
    }

    [Fact]
    public void GivenOptionsChangedAfterTheSnapshot_WhenReading_ThenTheSnapshotIsUnchanged()
    {
        FhirSyncTenantOptions options = FhirSyncTestSettings.ValidTenant();
        FhirSyncSettings settings = FhirSyncTestSettings.Settings(null, options);

        options.PageSize = 7;
        options.TemplateId = "other";

        FhirSyncTenant tenant = settings.Tenants.ShouldHaveSingleItem();
        tenant.PageSize.ShouldBe(100);
        tenant.TemplateId.ShouldBe(FhirSyncTestSettings.TemplateId);
    }

    [Fact]
    public void GivenATenantWithoutSync_WhenLookingItUp_ThenItIsNotFound()
    {
        FhirSyncSettings settings = FhirSyncTestSettings.Settings(null, FhirSyncTestSettings.ValidTenant());

        settings.TryGetTenant(new TenantId(FhirSyncTestSettings.LoopbackIpv4Tenant), out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenInvalidOptions_WhenConstructing_ThenItThrowsListingEveryFailureWithoutAnyValue()
    {
        FhirSyncTenantOptions tenant = FhirSyncTestSettings.ClientCredentialsTenant();
        tenant.TemplateId = null;
        tenant.Auth.TokenEndpoint = $"https://user:{FhirSyncOptionsValidatorTests.Marker}@login.example.org/token";

        InvalidOperationException thrown = Should.Throw<InvalidOperationException>(() => FhirSyncTestSettings.Settings(null, tenant));

        thrown.Message.ShouldBe(
            "The FHIR sync options are invalid:" + Environment.NewLine
            + "Tenants[0].TemplateId: the template id is blank." + Environment.NewLine
            + "Tenants[0].Auth.TokenEndpoint: the ClientCredentials mode needs a token endpoint: an absolute https URL (http only for a loopback host) without user information or fragment.");
        thrown.Message.ShouldNotContain(FhirSyncOptionsValidatorTests.Marker);
    }

    [Fact]
    public void GivenATenantTheIntegrationDoesNotServe_WhenConstructing_ThenItThrows()
    {
        FhirIntegrationSettings integration = new(new FhirIntegrationOptions());

        Should.Throw<InvalidOperationException>(() => FhirSyncTestSettings.Settings(integration, FhirSyncTestSettings.ValidTenant()))
            .Message.ShouldContain("Tenants[0].TenantId: the tenant is not served by the FHIR integration");
    }
}
