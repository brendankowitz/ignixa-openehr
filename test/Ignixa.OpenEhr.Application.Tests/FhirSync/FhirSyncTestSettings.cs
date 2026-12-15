// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

/// <summary>FHIR integration and sync configuration the FHIR sync tests share.</summary>
public static class FhirSyncTestSettings
{
    /// <summary>A tenant whose source is <see cref="HttpsSource"/>.</summary>
    public const int HttpsTenant = 3;

    /// <summary>A tenant whose source is <c>http://127.0.0.1:5000/fhir</c>.</summary>
    public const int LoopbackIpv4Tenant = 4;

    /// <summary>A tenant whose source is <c>http://[::1]/fhir</c>.</summary>
    public const int LoopbackIpv6Tenant = 6;

    /// <summary>A tenant whose source is <c>http://localhost:8080/fhir</c>.</summary>
    public const int LocalhostTenant = 7;

    /// <summary>A tenant whose source is <c>http://fhir.example.org/r4</c>: plain http on a host that is not loopback.</summary>
    public const int PlainHttpTenant = 8;

    /// <summary>A tenant the FHIR integration does not serve.</summary>
    public const int NotIntegratedTenant = 9;

    public const string HttpsSource = "https://fhir.example.org/r4";
    public const string TemplateId = "Blood Pressure";

    public static readonly DateTimeOffset InitialStart = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The FHIR integration serving the fixed tenants and any <paramref name="extra"/> (tenant, source) pairs.</summary>
    public static FhirIntegrationSettings Integration(params (int TenantId, string SourceBaseUrl)[] extra)
    {
        var options = new FhirIntegrationOptions();
        (int, string)[] tenants =
        [
            (HttpsTenant, HttpsSource),
            (LoopbackIpv4Tenant, "http://127.0.0.1:5000/fhir"),
            (LoopbackIpv6Tenant, "http://[::1]/fhir"),
            (LocalhostTenant, "http://localhost:8080/fhir"),
            (PlainHttpTenant, "http://fhir.example.org/r4"),
            .. extra,
        ];
        foreach ((int tenantId, string source) in tenants)
        {
            options.Tenants.Add(new FhirIntegrationTenantOptions { TenantId = tenantId, SourceBaseUrl = source });
        }

        return new FhirIntegrationSettings(options);
    }

    /// <summary>A valid sync entry for <paramref name="tenantId"/> with the defaults and no authentication.</summary>
    public static FhirSyncTenantOptions ValidTenant(int tenantId = HttpsTenant) =>
        new() { TenantId = tenantId, InitialStart = InitialStart, TemplateId = TemplateId };

    /// <summary>A valid client-credentials sync entry for <see cref="HttpsTenant"/>.</summary>
    public static FhirSyncTenantOptions ClientCredentialsTenant()
    {
        FhirSyncTenantOptions tenant = ValidTenant();
        tenant.Auth.Mode = FhirSyncAuthMode.ClientCredentials;
        tenant.Auth.TokenEndpoint = "https://login.example.org/oauth2/token";
        tenant.Auth.ClientId = "sync-client";
        tenant.Auth.ClientSecret = FhirSyncOptionsValidatorTests.Marker;
        tenant.Auth.Scope = "system/*.read";
        return tenant;
    }

    /// <summary>The sync settings of <paramref name="tenants"/> over <paramref name="integration"/> (default <see cref="Integration"/>).</summary>
    public static FhirSyncSettings Settings(FhirIntegrationSettings? integration, params FhirSyncTenantOptions[] tenants)
    {
        var options = new FhirSyncOptions();
        foreach (FhirSyncTenantOptions tenant in tenants)
        {
            options.Tenants.Add(tenant);
        }

        return new FhirSyncSettings(options, integration ?? Integration());
    }
}
