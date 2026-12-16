// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Reflection;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// <c>OpenEhr:FhirSync</c> is bound setting by setting to <see cref="FhirSyncOptions"/>, which the Application snapshots
/// into <see cref="FhirSyncSettings"/>; anything malformed fails startup naming the key, never the value.
/// </summary>
public sealed class FhirSyncOptionsTests : IDisposable
{
    private const string Section = "OpenEhr:FhirSync";
    private const string Secret = "Zq7Secret";

    private readonly BootstrapFolder _bootstrap = new();

    [Fact]
    public async Task GivenFhirSyncSettings_WhenHostStarts_ThenTheApplicationSnapshotsTheBoundValues()
    {
        await using WebFactory factory = _bootstrap.Configure(new WebFactory(), withBootstrapPath: true, 4, 7)
            .WithSetting($"{Section}:Tenants:0:TenantId", "4")
            .WithSetting($"{Section}:Tenants:0:Enabled", "FALSE")
            .WithSetting($"{Section}:Tenants:0:Interval", "00:02:00")
            .WithSetting($"{Section}:Tenants:0:Overlap", "00:10:00")
            .WithSetting($"{Section}:Tenants:0:Skew", "00:00:05.5")
            .WithSetting($"{Section}:Tenants:0:InitialStart", "2026-01-02T03:04:05.1234567+13:00")
            .WithSetting($"{Section}:Tenants:0:PageSize", "50")
            .WithSetting($"{Section}:Tenants:0:MaxPagesPerRun", "+20")
            .WithSetting($"{Section}:Tenants:0:MaxResponseBytes", "1048576")
            .WithSetting($"{Section}:Tenants:0:MaxWindowBytes", "4294967296")
            .WithSetting($"{Section}:Tenants:0:RequestTimeout", "00:00:10")
            .WithSetting($"{Section}:Tenants:0:RunTimeout", "1.00:00:00")
            .WithSetting($"{Section}:Tenants:0:MaxAttempts", "3")
            .WithSetting($"{Section}:Tenants:0:DeleteMode", "delete")
            .WithSetting($"{Section}:Tenants:0:TemplateId", BootstrapFolder.BloodPressureTemplateId)
            .WithSetting($"{Section}:Tenants:0:Auth:Mode", "clientcredentials")
            .WithSetting($"{Section}:Tenants:0:Auth:TokenEndpoint", "https://login.example.org/token")
            .WithSetting($"{Section}:Tenants:0:Auth:ClientId", "sync")
            .WithSetting($"{Section}:Tenants:0:Auth:ClientSecret", Secret)
            .WithSetting($"{Section}:Tenants:0:Auth:Scope", "system/*.read")
            .WithSetting($"{Section}:Tenants:1:TenantId", "7")
            .WithSetting($"{Section}:Tenants:1:Enabled", "false")
            .WithSetting($"{Section}:Tenants:1:InitialStart", "2026-12-01T00:00:00Z")
            .WithSetting($"{Section}:Tenants:1:TemplateId", BootstrapFolder.BloodPressureTemplateId)
            .WithSetting($"{Section}:Tenants:1:Auth:Mode", "Bearer")
            .WithSetting($"{Section}:Tenants:1:Auth:BearerToken", "abc.def-ghi==");
        using HttpClient client = factory.CreateClient();

        FhirSyncSettings settings = factory.Services.GetRequiredService<FhirSyncSettings>();

        factory.Services.GetRequiredService<FhirSyncOptions>()
            .ShouldBeSameAs(factory.Services.GetRequiredService<IOptions<FhirSyncOptions>>().Value);
        settings.Tenants.Select(t => t.TenantId.Value).ShouldBe([4, 7], ignoreOrder: true);
        settings.TryGetTenant(new TenantId(4), out FhirSyncTenant? four).ShouldBeTrue();
        four.Enabled.ShouldBeFalse();
        four.Interval.ShouldBe(TimeSpan.FromMinutes(2));
        four.Overlap.ShouldBe(TimeSpan.FromMinutes(10));
        four.Skew.ShouldBe(TimeSpan.FromSeconds(5.5));
        four.InitialStart.ShouldBe(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(13)).AddTicks(1234567));
        four.InitialStart.Offset.ShouldBe(TimeSpan.FromHours(13));
        four.PageSize.ShouldBe(50);
        four.MaxPagesPerRun.ShouldBe(20);
        four.MaxResponseBytes.ShouldBe(1048576);
        four.MaxWindowBytes.ShouldBe(4294967296L);
        four.RequestTimeout.ShouldBe(TimeSpan.FromSeconds(10));
        four.RunTimeout.ShouldBe(TimeSpan.FromDays(1));
        four.MaxAttempts.ShouldBe(3);
        four.DeleteMode.ShouldBe(FhirSyncDeleteMode.Delete);
        four.TemplateId.ShouldBe(BootstrapFolder.BloodPressureTemplateId);
        four.Auth.Mode.ShouldBe(FhirSyncAuthMode.ClientCredentials);
        settings.TryGetTenant(new TenantId(7), out FhirSyncTenant? seven).ShouldBeTrue();
        seven.Enabled.ShouldBeFalse();
        seven.Interval.ShouldBe(FhirSyncTenantOptions.DefaultInterval);
        seven.InitialStart.ShouldBe(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        seven.PageSize.ShouldBe(FhirSyncTenantOptions.DefaultPageSize);
        seven.MaxWindowBytes.ShouldBe(FhirSyncTenantOptions.DefaultMaxWindowBytes);
        seven.DeleteMode.ShouldBe(FhirSyncDeleteMode.Ignore);
        seven.Auth.Mode.ShouldBe(FhirSyncAuthMode.Bearer);

        FhirSyncAuthOptions auth = factory.Services.GetRequiredService<FhirSyncOptions>().Tenants[0].Auth;
        auth.TokenEndpoint.ShouldBe("https://login.example.org/token");
        auth.ClientId.ShouldBe("sync");
        auth.ClientSecret.ShouldBe(Secret);
        auth.Scope.ShouldBe("system/*.read");
        factory.Services.GetRequiredService<FhirSyncOptions>().Tenants[1].Auth.BearerToken.ShouldBe("abc.def-ghi==");
    }

    [Fact]
    public async Task GivenNoFhirSyncSection_WhenHostStarts_ThenNoTenantIsSynced()
    {
        await using var factory = new WebFactory();
        using HttpClient client = factory.CreateClient();

        factory.Services.GetRequiredService<FhirSyncSettings>().Tenants.ShouldBeEmpty();
    }

    // The setup binds setting by setting and refuses unknown keys, so an option added without a setting could not be
    // configured at all; this lists what the setup binds and fails when the options gain a property.
    [Fact]
    public void GivenTheFhirSyncOptionTypes_WhenListed_ThenEveryPublicPropertyHasASetting()
    {
        typeof(FhirSyncOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name)
            .ShouldBe([nameof(FhirSyncOptions.Tenants)]);
        typeof(FhirSyncTenantOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name)
            .ShouldBe(
                [
                    nameof(FhirSyncTenantOptions.TenantId),
                    nameof(FhirSyncTenantOptions.Enabled),
                    nameof(FhirSyncTenantOptions.Interval),
                    nameof(FhirSyncTenantOptions.Overlap),
                    nameof(FhirSyncTenantOptions.Skew),
                    nameof(FhirSyncTenantOptions.InitialStart),
                    nameof(FhirSyncTenantOptions.PageSize),
                    nameof(FhirSyncTenantOptions.MaxPagesPerRun),
                    nameof(FhirSyncTenantOptions.MaxResponseBytes),
                    nameof(FhirSyncTenantOptions.MaxWindowBytes),
                    nameof(FhirSyncTenantOptions.RequestTimeout),
                    nameof(FhirSyncTenantOptions.RunTimeout),
                    nameof(FhirSyncTenantOptions.MaxAttempts),
                    nameof(FhirSyncTenantOptions.DeleteMode),
                    nameof(FhirSyncTenantOptions.TemplateId),
                    nameof(FhirSyncTenantOptions.Auth),
                ],
                ignoreOrder: true);
        typeof(FhirSyncAuthOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name)
            .ShouldBe(
                [
                    nameof(FhirSyncAuthOptions.Mode),
                    nameof(FhirSyncAuthOptions.BearerToken),
                    nameof(FhirSyncAuthOptions.TokenEndpoint),
                    nameof(FhirSyncAuthOptions.ClientId),
                    nameof(FhirSyncAuthOptions.ClientSecret),
                    nameof(FhirSyncAuthOptions.Scope),
                ],
                ignoreOrder: true);
    }

    // The Application's rules (FhirSyncOptionsValidator), reported under the section with the option path.
    [Theory]
    [InlineData("Tenants:0:Interval", "00:00:00", "OpenEhr:FhirSync:Tenants[0].Interval: the interval must be positive and at most 49 days.")]
    [InlineData("Tenants:0:Interval", "00:00:00.0000001", "OpenEhr:FhirSync:Tenants[0].Interval: the interval must be at least 00:00:01.")]
    [InlineData("Tenants:0:Interval", "00:00:00.9999999", "OpenEhr:FhirSync:Tenants[0].Interval: the interval must be at least 00:00:01.")]
    [InlineData("Tenants:0:PageSize", "1001", "OpenEhr:FhirSync:Tenants[0].PageSize: the page size must be 1 to 1000.")]
    [InlineData("Tenants:0:TemplateId", " ", "OpenEhr:FhirSync:Tenants[0].TemplateId: the template id is blank.")]
    [InlineData("Tenants:0:Auth:BearerToken", "Zq7Secret\r\nX-Injected: 1", "OpenEhr:FhirSync:Tenants[0].Auth.BearerToken: the Bearer mode needs a bearer token")]
    [InlineData("Tenants:0:Auth:BearerToken", "Zq7Secret Zq7Secret", "OpenEhr:FhirSync:Tenants[0].Auth.BearerToken: the Bearer mode needs a bearer token")]
    public void GivenAnInvalidFhirSyncValue_WhenHostStarts_ThenFailsNamingTheOptionButNotTheValue(string key, string value, string expected)
    {
        using WebFactory factory = ValidBearerTenant().WithSetting($"{Section}:{key}", value);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain(expected);
        failure.ShouldNotContain(Secret);
    }

    [Fact]
    public void GivenAnIntervalOfOneSecond_WhenHostStarts_ThenItIsAccepted()
    {
        using WebFactory factory = ValidTenant().WithSetting($"{Section}:Tenants:0:Interval", "00:00:01");
        using HttpClient client = factory.CreateClient();

        factory.Services.GetRequiredService<FhirSyncSettings>().Tenants.ShouldHaveSingleItem().Interval.ShouldBe(TimeSpan.FromSeconds(1));
    }

    // An interval that is not positive is the Application's failure alone; the host's floor is not repeated.
    [Fact]
    public void GivenAZeroInterval_WhenHostStarts_ThenOnlyTheApplicationsRuleIsReported()
    {
        using WebFactory factory = ValidTenant().WithSetting($"{Section}:Tenants:0:Interval", "00:00:00");

        string failure = factory.StartupFailure();

        failure.ShouldContain("OpenEhr:FhirSync:Tenants[0].Interval: the interval must be positive and at most 49 days.");
        failure.ShouldNotContain("must be at least 00:00:01");
    }

    [Fact]
    public void GivenAClientSecretThatIsBlank_WhenHostStarts_ThenFailsNamingTheOption()
    {
        using WebFactory factory = ValidTenant()
            .WithSetting($"{Section}:Tenants:0:Auth:Mode", "ClientCredentials")
            .WithSetting($"{Section}:Tenants:0:Auth:TokenEndpoint", "https://login.example.org/token")
            .WithSetting($"{Section}:Tenants:0:Auth:ClientId", "sync")
            .WithSetting($"{Section}:Tenants:0:Auth:ClientSecret", " ");

        string failure = factory.StartupFailure();

        failure.ShouldContain(
            "OpenEhr:FhirSync:Tenants[0].Auth.ClientSecret: the ClientCredentials mode needs a client secret that is not blank.");
    }

    // The shape of the section and strict scalars: unknown keys, values where a section or list belongs, children under a
    // single value, list keys that are not indices from 0, and values that are not exactly of their type are refused
    // rather than ignored or read loosely.
    [Theory]
    [InlineData("Unknown", "1", "OpenEhr:FhirSync:Unknown is not a setting of OpenEhr:FhirSync.")]
    [InlineData("Tenants:0:Unknown", "1", "OpenEhr:FhirSync:Tenants:0:Unknown is not a setting of a FHIR sync tenant.")]
    [InlineData("Tenants:0:Auth:Unknown", "1", "OpenEhr:FhirSync:Tenants:0:Auth:Unknown is not a setting of a FHIR sync tenant's Auth.")]
    [InlineData("Tenants:x:TenantId", "5", "OpenEhr:FhirSync:Tenants:x is not a list index.")]
    [InlineData("Tenants:01:TenantId", "5", "OpenEhr:FhirSync:Tenants:01 is not a list index.")]
    [InlineData("Tenants:2:TenantId", "5", "OpenEhr:FhirSync:Tenants must be a list indexed from 0 without gaps.")]
    [InlineData("Tenants", Secret, "OpenEhr:FhirSync:Tenants must be a list.")]
    [InlineData("Tenants:0", Secret, "OpenEhr:FhirSync:Tenants:0 must be a section of settings.")]
    [InlineData("Tenants:0:Auth", Secret, "OpenEhr:FhirSync:Tenants:0:Auth must be a section of settings.")]
    [InlineData("Tenants:0:TenantId", "four", "OpenEhr:FhirSync:Tenants:0:TenantId must be an integer.")]
    [InlineData("Tenants:0:TenantId", "4\0", "OpenEhr:FhirSync:Tenants:0:TenantId must be an integer.")]
    [InlineData("Tenants:0:TenantId", " 4", "OpenEhr:FhirSync:Tenants:0:TenantId must be an integer.")]
    [InlineData("Tenants:0:PageSize", "1e2", "OpenEhr:FhirSync:Tenants:0:PageSize must be an integer.")]
    [InlineData("Tenants:0:MaxPagesPerRun", "99999999999", "OpenEhr:FhirSync:Tenants:0:MaxPagesPerRun must be an integer.")]
    [InlineData("Tenants:0:MaxResponseBytes", "1.5", "OpenEhr:FhirSync:Tenants:0:MaxResponseBytes must be an integer.")]
    [InlineData("Tenants:0:MaxWindowBytes", "0x10", "OpenEhr:FhirSync:Tenants:0:MaxWindowBytes must be an integer.")]
    [InlineData("Tenants:0:MaxAttempts", "", "OpenEhr:FhirSync:Tenants:0:MaxAttempts must be an integer.")]
    [InlineData("Tenants:0:Enabled", "yes", "OpenEhr:FhirSync:Tenants:0:Enabled must be true or false.")]
    [InlineData("Tenants:0:Enabled", " true", "OpenEhr:FhirSync:Tenants:0:Enabled must be true or false.")]
    [InlineData("Tenants:0:Interval", "60", "OpenEhr:FhirSync:Tenants:0:Interval must be a time span ([d.]hh:mm:ss[.fffffff]).")]
    [InlineData("Tenants:0:Overlap", "0:05", "OpenEhr:FhirSync:Tenants:0:Overlap must be a time span ([d.]hh:mm:ss[.fffffff]).")]
    [InlineData("Tenants:0:Skew", "-00:00:30", "OpenEhr:FhirSync:Tenants:0:Skew must be a time span ([d.]hh:mm:ss[.fffffff]).")]
    [InlineData("Tenants:0:RequestTimeout", "PT30S", "OpenEhr:FhirSync:Tenants:0:RequestTimeout must be a time span ([d.]hh:mm:ss[.fffffff]).")]
    [InlineData("Tenants:0:RunTimeout", "00:10:00\0", "OpenEhr:FhirSync:Tenants:0:RunTimeout must be a time span ([d.]hh:mm:ss[.fffffff]).")]
    [InlineData("Tenants:0:Interval", "00:00:01.", "OpenEhr:FhirSync:Tenants:0:Interval must be a time span ([d.]hh:mm:ss[.fffffff]).")]
    [InlineData("Tenants:0:RunTimeout", "1.00:00:00.", "OpenEhr:FhirSync:Tenants:0:RunTimeout must be a time span ([d.]hh:mm:ss[.fffffff]).")]
    [InlineData("Tenants:0:InitialStart", "2026-12-01T00:00:00", "OpenEhr:FhirSync:Tenants:0:InitialStart must be an instant with an offset (yyyy-MM-ddTHH:mm:ss[.fffffff] then Z or +hh:mm or -hh:mm).")]
    [InlineData("Tenants:0:InitialStart", "2026-12-01", "OpenEhr:FhirSync:Tenants:0:InitialStart must be an instant with an offset (yyyy-MM-ddTHH:mm:ss[.fffffff] then Z or +hh:mm or -hh:mm).")]
    [InlineData("Tenants:0:InitialStart", "12/01/2026 00:00:00 +00:00", "OpenEhr:FhirSync:Tenants:0:InitialStart must be an instant with an offset (yyyy-MM-ddTHH:mm:ss[.fffffff] then Z or +hh:mm or -hh:mm).")]
    [InlineData("Tenants:0:InitialStart", "2026-12-01T00:00:00+0000", "OpenEhr:FhirSync:Tenants:0:InitialStart must be an instant with an offset (yyyy-MM-ddTHH:mm:ss[.fffffff] then Z or +hh:mm or -hh:mm).")]
    [InlineData("Tenants:0:InitialStart", "2026-12-01T00:00:00Z\0", "OpenEhr:FhirSync:Tenants:0:InitialStart must be an instant with an offset (yyyy-MM-ddTHH:mm:ss[.fffffff] then Z or +hh:mm or -hh:mm).")]
    [InlineData("Tenants:0:InitialStart", "2026-02-30T00:00:00Z", "OpenEhr:FhirSync:Tenants:0:InitialStart must be an instant with an offset (yyyy-MM-ddTHH:mm:ss[.fffffff] then Z or +hh:mm or -hh:mm).")]
    [InlineData("Tenants:0:DeleteMode", "1", "OpenEhr:FhirSync:Tenants:0:DeleteMode must be Ignore or Delete.")]
    [InlineData("Tenants:0:DeleteMode", "Remove", "OpenEhr:FhirSync:Tenants:0:DeleteMode must be Ignore or Delete.")]
    [InlineData("Tenants:0:Auth:Mode", "0", "OpenEhr:FhirSync:Tenants:0:Auth:Mode must be None, Bearer or ClientCredentials.")]
    [InlineData("Tenants:0:Auth:Mode", "Bearer,None", "OpenEhr:FhirSync:Tenants:0:Auth:Mode must be None, Bearer or ClientCredentials.")]
    [InlineData("Tenants:0:TemplateId:x", Secret, "OpenEhr:FhirSync:Tenants:0:TemplateId must be a single value.")]
    [InlineData("Tenants:0:Interval:x", Secret, "OpenEhr:FhirSync:Tenants:0:Interval must be a single value.")]
    [InlineData("Tenants:0:Auth:BearerToken:x", Secret, "OpenEhr:FhirSync:Tenants:0:Auth:BearerToken must be a single value.")]
    [InlineData("Tenants:0:Auth:ClientSecret:x", Secret, "OpenEhr:FhirSync:Tenants:0:Auth:ClientSecret must be a single value.")]
    public void GivenAMalformedFhirSyncSection_WhenHostStarts_ThenFailsNamingTheKeyButNotTheValue(string key, string value, string expected)
    {
        using WebFactory factory = ValidBearerTenant().WithSetting($"{Section}:{key}", value);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain(expected);
        failure.ShouldNotContain(Secret);
    }

    [Fact]
    public void GivenAValueOnTheFhirSyncSection_WhenHostStarts_ThenFailsNamingTheSection()
    {
        using WebFactory factory = new WebFactory().WithSetting(Section, Secret);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain("OpenEhr:FhirSync must be a section of settings.");
        failure.ShouldNotContain(Secret);
    }

    // The host serves tenants 4 and 9, the FHIR integration only 4: the Application's rule names the integration.
    [Fact]
    public void GivenASyncTenantTheFhirIntegrationDoesNotServe_WhenHostStarts_ThenFailsNamingTheIntegration()
    {
        using WebFactory factory = _bootstrap.ConfigureFhirIntegration(BootstrapFolder.Serve(new WebFactory(), 4, 9), withBootstrapPath: true, 4)
            .WithSetting($"{Section}:Tenants:0:TenantId", "9")
            .WithSetting($"{Section}:Tenants:0:InitialStart", "2026-12-01T00:00:00Z")
            .WithSetting($"{Section}:Tenants:0:TemplateId", BootstrapFolder.BloodPressureTemplateId);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OpenEhr:FhirSync:Tenants[0].TenantId: the tenant is not served by the FHIR integration");
        failure.ShouldNotContain("the tenant is not served by this host.");
    }

    // A tenant the host does not serve is never a FHIR integration tenant either (the integration refuses one), so the
    // Application's rule would name the integration: the host's message names the cause instead, once.
    [Fact]
    public void GivenASyncTenantThisHostDoesNotServe_WhenHostStarts_ThenFailsNamingTheHostOnly()
    {
        using WebFactory factory = ValidTenant()
            .WithSetting($"{Section}:Tenants:1:TenantId", "5")
            .WithSetting($"{Section}:Tenants:1:InitialStart", "2026-12-01T00:00:00Z")
            .WithSetting($"{Section}:Tenants:1:TemplateId", BootstrapFolder.BloodPressureTemplateId);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain("OpenEhr:FhirSync:Tenants[1].TenantId: the tenant is not served by this host.");
        failure.ShouldNotContain("Tenants[1].TenantId: the tenant is not served by the FHIR integration");
        failure.ShouldNotContain("Tenants[0]");
    }

    public void Dispose() => _bootstrap.Dispose();

    // Disabled, so the host never runs the job for it: these tests are about binding.
    private WebFactory ValidTenant() => _bootstrap.Configure(new WebFactory(), withBootstrapPath: true, 4)
        .WithSetting($"{Section}:Tenants:0:TenantId", "4")
        .WithSetting($"{Section}:Tenants:0:Enabled", "false")
        .WithSetting($"{Section}:Tenants:0:InitialStart", "2026-12-01T00:00:00Z")
        .WithSetting($"{Section}:Tenants:0:TemplateId", BootstrapFolder.BloodPressureTemplateId);

    private WebFactory ValidBearerTenant() => ValidTenant()
        .WithSetting($"{Section}:Tenants:0:Auth:Mode", "Bearer")
        .WithSetting($"{Section}:Tenants:0:Auth:BearerToken", "Zq7Secret");
}
