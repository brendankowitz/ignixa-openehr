// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

/// <summary>
/// Every malformed entry of <see cref="FhirSyncOptions"/> is reported by tenant index and field, and no message quotes a
/// configured value (each malformed value, and every credential, carries <see cref="Marker"/>).
/// </summary>
public sealed class FhirSyncOptionsValidatorTests
{
    public const string Marker = "Zq7Secret";

    private const string BadInterval = "Tenants[0].Interval: the interval must be positive and at most 49 days.";
    private const string BadRequestTimeout = "Tenants[0].RequestTimeout: the request timeout must be positive and at most 49 days.";
    private const string BadRunTimeout = "Tenants[0].RunTimeout: the run timeout must be positive and at most 49 days.";
    private const string BadOverlap = "Tenants[0].Overlap: the overlap must be from 0 to 1 day.";
    private const string BadSkew = "Tenants[0].Skew: the skew must be from 0 to 1 day.";
    private const string BadPageSize = "Tenants[0].PageSize: the page size must be 1 to 1000.";
    private const string BadBearer =
        "Tenants[0].Auth.BearerToken: the Bearer mode needs a bearer token: an RFC 6750 b64token (letters, digits and -._~+/, then any '=' padding).";

    private const string BadTokenEndpoint =
        "Tenants[0].Auth.TokenEndpoint: the ClientCredentials mode needs a token endpoint: an absolute https URL (http only for a loopback host) without user information or fragment.";

    public static TheoryData<string, string> MalformedTenants => new()
    {
        { "tenant-zero", "Tenants[0].TenantId: tenant numbers are positive; tenant 0 is reserved and never addressable." },
        { "tenant-not-integrated", "Tenants[0].TenantId: the tenant is not served by the FHIR integration (OpenEhr:FhirIntegration:Tenants), whose source base URL the sync job polls." },
        { "tenant-http-source", "Tenants[0].TenantId: the tenant's FHIR integration source base URL must use https unless its host is loopback." },
        { "interval-zero", BadInterval },
        { "interval-negative", BadInterval },
        { "interval-too-long", BadInterval },
        { "overlap-negative", BadOverlap },
        { "skew-negative", BadSkew },
        { "overlap-too-long", BadOverlap },
        { "skew-too-long", BadSkew },
        { "initial-start-missing", "Tenants[0].InitialStart: the initial start is required: where the first window starts when the tenant has no checkpoint." },
        { "page-size-zero", BadPageSize },
        { "page-size-too-large", BadPageSize },
        { "max-pages-zero", "Tenants[0].MaxPagesPerRun: the most pages per run must be positive." },
        { "max-response-bytes-zero", "Tenants[0].MaxResponseBytes: the response bound must be positive." },
        { "max-window-bytes-zero", "Tenants[0].MaxWindowBytes: the window bound must be positive." },
        { "request-timeout-zero", BadRequestTimeout },
        { "request-timeout-too-long", BadRequestTimeout },
        { "run-timeout-zero", BadRunTimeout },
        { "run-timeout-shorter-than-request", "Tenants[0].RunTimeout: the run timeout must be at least the request timeout." },
        { "max-attempts-zero", "Tenants[0].MaxAttempts: the most attempts must be positive." },
        { "delete-mode-undefined", "Tenants[0].DeleteMode: the delete mode must be Ignore or Delete." },
        { "template-missing", "Tenants[0].TemplateId: the template id is blank." },
        { "template-blank", "Tenants[0].TemplateId: the template id is blank." },
        { "auth-mode-undefined", "Tenants[0].Auth.Mode: the authentication mode must be None, Bearer or ClientCredentials." },
        { "bearer-missing", BadBearer },
        { "bearer-blank", BadBearer },
        { "bearer-header-injection", BadBearer },
        { "bearer-space", BadBearer },
        { "client-endpoint-missing", BadTokenEndpoint },
        { "client-endpoint-relative", BadTokenEndpoint },
        { "client-endpoint-http", BadTokenEndpoint },
        { "client-endpoint-ftp", BadTokenEndpoint },
        { "client-endpoint-user-info", BadTokenEndpoint },
        { "client-endpoint-fragment", BadTokenEndpoint },
        { "client-id-missing", "Tenants[0].Auth.ClientId: the ClientCredentials mode needs a client id that is not blank." },
        { "client-secret-blank", "Tenants[0].Auth.ClientSecret: the ClientCredentials mode needs a client secret that is not blank." },
        { "client-scope-blank", "Tenants[0].Auth.Scope: the scope is blank; leave it unset to request none." },
    };

    [Fact]
    public void GivenDefaults_WhenValidated_ThenThereIsNoFailure()
    {
        FhirSyncOptionsValidator.Validate(new FhirSyncOptions(), FhirSyncTestSettings.Integration()).ShouldBeEmpty();
    }

    [Fact]
    public void GivenAValidTenantWithDefaults_WhenValidated_ThenThereIsNoFailure()
    {
        FhirSyncOptionsValidator.Validate(Options(FhirSyncTestSettings.ValidTenant()), FhirSyncTestSettings.Integration()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(FhirSyncTestSettings.LoopbackIpv4Tenant)]
    [InlineData(FhirSyncTestSettings.LoopbackIpv6Tenant)]
    [InlineData(FhirSyncTestSettings.LocalhostTenant)]
    public void GivenATenantWhoseHttpSourceIsLoopback_WhenValidated_ThenThereIsNoFailure(int tenantId)
    {
        FhirSyncOptionsValidator.Validate(Options(FhirSyncTestSettings.ValidTenant(tenantId)), FhirSyncTestSettings.Integration()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("https://login.example.org/oauth2/token")]
    [InlineData("https://login.example.org/oauth2/token?p=policy")]
    [InlineData("http://127.0.0.1:9000/token")]
    [InlineData("http://localhost/token")]
    [InlineData("http://[::1]:9000/token")]
    public void GivenClientCredentialsWithAnAcceptableTokenEndpoint_WhenValidated_ThenThereIsNoFailure(string endpoint)
    {
        FhirSyncTenantOptions tenant = FhirSyncTestSettings.ClientCredentialsTenant();
        tenant.Auth.TokenEndpoint = endpoint;

        FhirSyncOptionsValidator.Validate(Options(tenant), FhirSyncTestSettings.Integration()).ShouldBeEmpty();
    }

    [Fact]
    public void GivenAValidBearerTenantWithPaddedB64Token_WhenValidated_ThenThereIsNoFailure()
    {
        FhirSyncTenantOptions tenant = FhirSyncTestSettings.ValidTenant();
        tenant.Auth.Mode = FhirSyncAuthMode.Bearer;
        tenant.Auth.BearerToken = "abc-._~+/XYZ09==";

        FhirSyncOptionsValidator.Validate(Options(tenant), FhirSyncTestSettings.Integration()).ShouldBeEmpty();
    }

    [Fact]
    public void GivenZeroOverlapAndSkewAndEqualTimeouts_WhenValidated_ThenThereIsNoFailure()
    {
        FhirSyncTenantOptions tenant = FhirSyncTestSettings.ValidTenant();
        tenant.Overlap = TimeSpan.Zero;
        tenant.Skew = TimeSpan.Zero;
        tenant.RequestTimeout = TimeSpan.FromSeconds(5);
        tenant.RunTimeout = TimeSpan.FromSeconds(5);
        tenant.PageSize = 1000;

        FhirSyncOptionsValidator.Validate(Options(tenant), FhirSyncTestSettings.Integration()).ShouldBeEmpty();
    }

    [Fact]
    public void GivenAnOverlapAndASkewOfExactlyOneDay_WhenValidated_ThenThereIsNoFailure()
    {
        FhirSyncTenantOptions tenant = FhirSyncTestSettings.ValidTenant();
        tenant.Overlap = TimeSpan.FromDays(1);
        tenant.Skew = TimeSpan.FromDays(1);

        FhirSyncOptionsValidator.Validate(Options(tenant), FhirSyncTestSettings.Integration()).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(MalformedTenants))]
    public void GivenAMalformedTenantEntry_WhenValidated_ThenItIsReportedByIndexAndFieldWithoutItsValue(string malformation, string expected)
    {
        FhirSyncTenantOptions tenant = malformation.StartsWith("client-", StringComparison.Ordinal)
            ? FhirSyncTestSettings.ClientCredentialsTenant()
            : FhirSyncTestSettings.ValidTenant();
        Malform(tenant, malformation);

        IReadOnlyList<string> failures = FhirSyncOptionsValidator.Validate(Options(tenant), FhirSyncTestSettings.Integration());

        failures.ShouldBe([expected]);
        failures.ShouldAllBe(f => !f.Contains(Marker, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GivenTwoEntriesForOneTenant_WhenValidated_ThenTheLaterIsReportedNamingTheEarlier()
    {
        FhirSyncOptions options = Options(
            FhirSyncTestSettings.ValidTenant(),
            FhirSyncTestSettings.ValidTenant(FhirSyncTestSettings.LoopbackIpv4Tenant),
            FhirSyncTestSettings.ValidTenant());

        FhirSyncOptionsValidator.Validate(options, FhirSyncTestSettings.Integration())
            .ShouldBe(["Tenants[2].TenantId: the tenant is already configured by Tenants[0]."]);
    }

    [Fact]
    public void GivenANullTenantEntry_WhenValidated_ThenItIsReported()
    {
        FhirSyncOptions options = Options(FhirSyncTestSettings.ValidTenant());
        options.Tenants.Add(null!);

        FhirSyncOptionsValidator.Validate(options, FhirSyncTestSettings.Integration()).ShouldBe(["Tenants[1]: the tenant entry is not set."]);
    }

    [Fact]
    public void GivenADisabledMalformedEntry_WhenValidated_ThenItIsStillReported()
    {
        FhirSyncTenantOptions tenant = FhirSyncTestSettings.ValidTenant();
        tenant.Enabled = false;
        tenant.TemplateId = null;

        FhirSyncOptionsValidator.Validate(Options(tenant), FhirSyncTestSettings.Integration())
            .ShouldBe(["Tenants[0].TemplateId: the template id is blank."]);
    }

    [Fact]
    public void GivenCredentialsOfAnotherMode_WhenValidated_ThenTheyAreNotChecked()
    {
        FhirSyncTenantOptions tenant = FhirSyncTestSettings.ValidTenant();
        tenant.Auth.BearerToken = "not a token " + Marker;
        tenant.Auth.TokenEndpoint = "ftp://" + Marker;
        tenant.Auth.Scope = " ";

        FhirSyncOptionsValidator.Validate(Options(tenant), FhirSyncTestSettings.Integration()).ShouldBeEmpty();
    }

    [Fact]
    public void GivenSeveralMalformedEntries_WhenValidated_ThenEveryOneIsReportedInOrderWithoutAnyValue()
    {
        var first = new FhirSyncTenantOptions
        {
            TenantId = 0,
            Interval = TimeSpan.Zero,
            Overlap = TimeSpan.FromSeconds(-1),
            PageSize = 0,
            RequestTimeout = TimeSpan.FromMinutes(2),
            RunTimeout = TimeSpan.FromMinutes(1),
            TemplateId = " ",
        };
        first.Auth.Mode = FhirSyncAuthMode.ClientCredentials;
        first.Auth.TokenEndpoint = $"http://{Marker}.example.org/token";
        first.Auth.ClientSecret = Marker;
        FhirSyncTenantOptions second = FhirSyncTestSettings.ValidTenant(FhirSyncTestSettings.NotIntegratedTenant);
        second.Auth.Mode = FhirSyncAuthMode.Bearer;
        second.Auth.BearerToken = Marker + "\r\nX-Injected: 1";

        IReadOnlyList<string> failures = FhirSyncOptionsValidator.Validate(Options(first, second), FhirSyncTestSettings.Integration());

        failures.ShouldBe(
        [
            "Tenants[0].TenantId: tenant numbers are positive; tenant 0 is reserved and never addressable.",
            "Tenants[0].Interval: the interval must be positive and at most 49 days.",
            BadOverlap,
            "Tenants[0].InitialStart: the initial start is required: where the first window starts when the tenant has no checkpoint.",
            "Tenants[0].PageSize: the page size must be 1 to 1000.",
            "Tenants[0].RunTimeout: the run timeout must be at least the request timeout.",
            "Tenants[0].TemplateId: the template id is blank.",
            "Tenants[0].Auth.TokenEndpoint: the ClientCredentials mode needs a token endpoint: an absolute https URL (http only for a loopback host) without user information or fragment.",
            "Tenants[0].Auth.ClientId: the ClientCredentials mode needs a client id that is not blank.",
            "Tenants[1].TenantId: the tenant is not served by the FHIR integration (OpenEhr:FhirIntegration:Tenants), whose source base URL the sync job polls.",
            "Tenants[1].Auth.BearerToken: the Bearer mode needs a bearer token: an RFC 6750 b64token (letters, digits and -._~+/, then any '=' padding).",
        ]);
        failures.ShouldAllBe(f => !f.Contains(Marker, StringComparison.OrdinalIgnoreCase));
    }

    private static FhirSyncOptions Options(params FhirSyncTenantOptions[] tenants)
    {
        var options = new FhirSyncOptions();
        foreach (FhirSyncTenantOptions tenant in tenants)
        {
            options.Tenants.Add(tenant);
        }

        return options;
    }

    private static void Malform(FhirSyncTenantOptions tenant, string malformation)
    {
        switch (malformation)
        {
            case "tenant-zero": tenant.TenantId = 0; break;
            case "tenant-not-integrated": tenant.TenantId = FhirSyncTestSettings.NotIntegratedTenant; break;
            case "tenant-http-source": tenant.TenantId = FhirSyncTestSettings.PlainHttpTenant; break;
            case "interval-zero": tenant.Interval = TimeSpan.Zero; break;
            case "interval-negative": tenant.Interval = TimeSpan.FromSeconds(-1); break;
            case "interval-too-long": tenant.Interval = TimeSpan.FromDays(50); break;
            case "overlap-negative": tenant.Overlap = TimeSpan.FromTicks(-1); break;
            case "skew-negative": tenant.Skew = TimeSpan.FromTicks(-1); break;
            case "overlap-too-long": tenant.Overlap = TimeSpan.FromDays(1) + TimeSpan.FromTicks(1); break;
            case "skew-too-long": tenant.Skew = TimeSpan.FromDays(1) + TimeSpan.FromTicks(1); break;
            case "initial-start-missing": tenant.InitialStart = null; break;
            case "page-size-zero": tenant.PageSize = 0; break;
            case "page-size-too-large": tenant.PageSize = 1001; break;
            case "max-pages-zero": tenant.MaxPagesPerRun = 0; break;
            case "max-response-bytes-zero": tenant.MaxResponseBytes = 0; break;
            case "max-window-bytes-zero": tenant.MaxWindowBytes = 0; break;
            case "request-timeout-zero": tenant.RequestTimeout = TimeSpan.Zero; break;
            case "request-timeout-too-long": tenant.RequestTimeout = TimeSpan.FromDays(50); tenant.RunTimeout = TimeSpan.FromDays(49); break;
            case "run-timeout-zero": tenant.RunTimeout = TimeSpan.Zero; break;
            case "run-timeout-shorter-than-request": tenant.RunTimeout = tenant.RequestTimeout - TimeSpan.FromTicks(1); break;
            case "max-attempts-zero": tenant.MaxAttempts = 0; break;
            case "delete-mode-undefined": tenant.DeleteMode = (FhirSyncDeleteMode)7; break;
            case "template-missing": tenant.TemplateId = null; break;
            case "template-blank": tenant.TemplateId = "  "; break;
            case "auth-mode-undefined": tenant.Auth.Mode = (FhirSyncAuthMode)9; break;
            case "bearer-missing": tenant.Auth.Mode = FhirSyncAuthMode.Bearer; break;
            case "bearer-blank": tenant.Auth.Mode = FhirSyncAuthMode.Bearer; tenant.Auth.BearerToken = " "; break;
            case "bearer-header-injection": tenant.Auth.Mode = FhirSyncAuthMode.Bearer; tenant.Auth.BearerToken = Marker + "\r\nX: 1"; break;
            case "bearer-space": tenant.Auth.Mode = FhirSyncAuthMode.Bearer; tenant.Auth.BearerToken = Marker + " " + Marker; break;
            case "client-endpoint-missing": tenant.Auth.TokenEndpoint = null; break;
            case "client-endpoint-relative": tenant.Auth.TokenEndpoint = "/oauth2/" + Marker; break;
            case "client-endpoint-http": tenant.Auth.TokenEndpoint = $"http://{Marker}.example.org/token"; break;
            case "client-endpoint-ftp": tenant.Auth.TokenEndpoint = $"ftp://{Marker}.example.org/token"; break;
            case "client-endpoint-user-info": tenant.Auth.TokenEndpoint = $"https://user:{Marker}@login.example.org/token"; break;
            case "client-endpoint-fragment": tenant.Auth.TokenEndpoint = $"https://login.example.org/token#{Marker}"; break;
            case "client-id-missing": tenant.Auth.ClientId = null; break;
            case "client-secret-blank": tenant.Auth.ClientSecret = "\t"; break;
            case "client-scope-blank": tenant.Auth.Scope = " "; break;
            default: throw new ArgumentOutOfRangeException(nameof(malformation), malformation, "Unknown malformation.");
        }
    }
}
