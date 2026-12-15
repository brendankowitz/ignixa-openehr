// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// Validates <see cref="FhirSyncOptions"/> against the FHIR integration's tenants. Every failure is reported, in option
/// order: each tenant entry by its index, its fields in declaration order, then its <c>Auth</c> fields. A message names
/// the option (<c>Tenants[i].Field</c>, <c>Tenants[i].Auth.Field</c>) and the rule, and never quotes a configured value:
/// a token, a secret or a URL can carry a credential or an internal host name.
/// </summary>
/// <remarks>
/// Rules: the tenant is positive, configured once, and served by the FHIR integration, whose source base URL (the base
/// the sync job polls) uses <c>https</c> unless its host is loopback (<c>localhost</c> or a loopback IP address);
/// <c>Interval</c>, <c>RequestTimeout</c> and <c>RunTimeout</c> are positive and at most 49 days (the longest delay a
/// .NET timer supports is about 49.7 days), and <c>RunTimeout</c> is at least <c>RequestTimeout</c>; <c>Overlap</c> and
/// <c>Skew</c> are from 0 to 1 day; <c>InitialStart</c> is set; <c>PageSize</c> is 1 to 1000; <c>MaxPagesPerRun</c>,
/// <c>MaxResponseBytes</c>, <c>MaxWindowBytes</c> and <c>MaxAttempts</c> are positive; <c>DeleteMode</c> and <c>Auth.Mode</c> are defined;
/// <c>TemplateId</c> is not blank. Only the credentials of the configured mode are checked: Bearer needs an RFC 6750
/// <c>b64token</c> (so it cannot inject a header); ClientCredentials needs an absolute <c>https</c> token endpoint
/// (<c>http</c> only for a loopback host) without user information or fragment, a client id and a client secret that
/// are not blank, and a scope that is not blank when set. A disabled entry is validated like any other.
/// </remarks>
public static partial class FhirSyncOptionsValidator
{
    private static readonly TimeSpan MaxDelay = TimeSpan.FromDays(49);

    // Overlap and Skew move a window's bounds back from the checkpoint and the clock. A day is far beyond any useful
    // re-read (default 5 minutes) or settling time (default 30 seconds); more is a misconfiguration.
    private static readonly TimeSpan MaxWindowShift = TimeSpan.FromDays(1);

    /// <summary>Returns every failure of <paramref name="options"/>; empty when they are valid.</summary>
    /// <param name="options">The sync options.</param>
    /// <param name="integration">The FHIR integration settings, which must serve every sync tenant.</param>
    public static IReadOnlyList<string> Validate(FhirSyncOptions options, FhirIntegrationSettings integration)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(integration);
        List<string> failures = [];

        // Tenant number -> index of the first entry that configures it.
        Dictionary<int, int> firstEntry = [];
        for (int i = 0; i < options.Tenants.Count; i++)
        {
            string name = Name($"Tenants[{i}]");
            if (options.Tenants[i] is not { } tenant)
            {
                failures.Add($"{name}: the tenant entry is not set.");
                continue;
            }

            ValidateTenantId(tenant.TenantId, name, i, integration, firstEntry, failures);
            ValidateSchedule(tenant, name, failures);
            ValidateBounds(tenant, name, failures);
            ValidateAuth(tenant.Auth, name, failures);
        }

        return failures;
    }

    private static void ValidateTenantId(
        int tenantId, string name, int index, FhirIntegrationSettings integration, Dictionary<int, int> firstEntry, List<string> failures)
    {
        if (tenantId <= 0)
        {
            failures.Add($"{name}.TenantId: tenant numbers are positive; tenant 0 is reserved and never addressable.");
        }
        else if (!firstEntry.TryAdd(tenantId, index))
        {
            failures.Add(Name($"{name}.TenantId: the tenant is already configured by Tenants[{firstEntry[tenantId]}]."));
        }
        else if (!integration.TryGetTenant(new TenantId(tenantId), out FhirIntegrationTenant? source))
        {
            failures.Add(
                $"{name}.TenantId: the tenant is not served by the FHIR integration (OpenEhr:FhirIntegration:Tenants), whose source base URL the sync job polls.");
        }
        else if (!IsHttpsOrLoopback(new Uri(source.SourceBaseUrl, UriKind.Absolute)))
        {
            failures.Add($"{name}.TenantId: the tenant's FHIR integration source base URL must use https unless its host is loopback.");
        }
    }

    private static void ValidateSchedule(FhirSyncTenantOptions tenant, string name, List<string> failures)
    {
        if (!IsDelay(tenant.Interval))
        {
            failures.Add($"{name}.Interval: the interval must be positive and at most 49 days.");
        }

        if (!IsWindowShift(tenant.Overlap))
        {
            failures.Add($"{name}.Overlap: the overlap must be from 0 to 1 day.");
        }

        if (!IsWindowShift(tenant.Skew))
        {
            failures.Add($"{name}.Skew: the skew must be from 0 to 1 day.");
        }

        if (tenant.InitialStart is null)
        {
            failures.Add($"{name}.InitialStart: the initial start is required: where the first window starts when the tenant has no checkpoint.");
        }
    }

    private static void ValidateBounds(FhirSyncTenantOptions tenant, string name, List<string> failures)
    {
        if (tenant.PageSize is < 1 or > FhirSyncTenantOptions.MaxPageSize)
        {
            failures.Add($"{name}.PageSize: the page size must be 1 to 1000.");
        }

        if (tenant.MaxPagesPerRun < 1)
        {
            failures.Add($"{name}.MaxPagesPerRun: the most pages per run must be positive.");
        }

        if (tenant.MaxResponseBytes < 1)
        {
            failures.Add($"{name}.MaxResponseBytes: the response bound must be positive.");
        }

        if (tenant.MaxWindowBytes < 1)
        {
            failures.Add($"{name}.MaxWindowBytes: the window bound must be positive.");
        }

        if (!IsDelay(tenant.RequestTimeout))
        {
            failures.Add($"{name}.RequestTimeout: the request timeout must be positive and at most 49 days.");
        }

        if (!IsDelay(tenant.RunTimeout))
        {
            failures.Add($"{name}.RunTimeout: the run timeout must be positive and at most 49 days.");
        }
        else if (IsDelay(tenant.RequestTimeout) && tenant.RunTimeout < tenant.RequestTimeout)
        {
            failures.Add($"{name}.RunTimeout: the run timeout must be at least the request timeout.");
        }

        if (tenant.MaxAttempts < 1)
        {
            failures.Add($"{name}.MaxAttempts: the most attempts must be positive.");
        }

        if (!Enum.IsDefined(tenant.DeleteMode))
        {
            failures.Add($"{name}.DeleteMode: the delete mode must be Ignore or Delete.");
        }

        if (string.IsNullOrWhiteSpace(tenant.TemplateId))
        {
            failures.Add($"{name}.TemplateId: the template id is blank.");
        }
    }

    private static void ValidateAuth(FhirSyncAuthOptions auth, string name, List<string> failures)
    {
        switch (auth.Mode)
        {
            case FhirSyncAuthMode.None:
                break;
            case FhirSyncAuthMode.Bearer:
                if (!IsB64Token(auth.BearerToken))
                {
                    failures.Add(
                        $"{name}.Auth.BearerToken: the Bearer mode needs a bearer token: an RFC 6750 b64token (letters, digits and -._~+/, then any '=' padding).");
                }

                break;
            case FhirSyncAuthMode.ClientCredentials:
                ValidateClientCredentials(auth, name, failures);
                break;
            default:
                failures.Add($"{name}.Auth.Mode: the authentication mode must be None, Bearer or ClientCredentials.");
                break;
        }
    }

    private static void ValidateClientCredentials(FhirSyncAuthOptions auth, string name, List<string> failures)
    {
        if (!IsTokenEndpoint(auth.TokenEndpoint))
        {
            failures.Add(
                $"{name}.Auth.TokenEndpoint: the ClientCredentials mode needs a token endpoint: an absolute https URL (http only for a loopback host) without user information or fragment.");
        }

        if (string.IsNullOrWhiteSpace(auth.ClientId))
        {
            failures.Add($"{name}.Auth.ClientId: the ClientCredentials mode needs a client id that is not blank.");
        }

        if (string.IsNullOrWhiteSpace(auth.ClientSecret))
        {
            failures.Add($"{name}.Auth.ClientSecret: the ClientCredentials mode needs a client secret that is not blank.");
        }

        if (auth.Scope is not null && string.IsNullOrWhiteSpace(auth.Scope))
        {
            failures.Add($"{name}.Auth.Scope: the scope is blank; leave it unset to request none.");
        }
    }

    /// <summary>
    /// Whether <paramref name="value"/> is an RFC 6750 <c>b64token</c>: the only bearer tokens the sync job sends, so a token
    /// can never break out of its <c>Authorization</c> header.
    /// </summary>
    internal static bool IsB64Token([NotNullWhen(true)] string? value) => value is not null && B64TokenPattern().IsMatch(value);

    // The client secret is posted to this endpoint, so it must be reached over TLS (or not leave the machine), and it
    // must carry no credential of its own (user information) or text the request would not send (a fragment).
    private static bool IsTokenEndpoint(string? endpoint) =>
        endpoint is not null
        && !endpoint.Contains('#', StringComparison.Ordinal)
        && Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? uri)
        && uri.UserInfo.Length == 0
        && IsHttpsOrLoopback(uri);

    private static bool IsDelay(TimeSpan delay) => delay > TimeSpan.Zero && delay <= MaxDelay;

    private static bool IsWindowShift(TimeSpan shift) => shift >= TimeSpan.Zero && shift <= MaxWindowShift;

    // https anywhere; http only when the host is this machine (localhost or a loopback IP address), where TLS protects
    // nothing the operating system does not.
    private static bool IsHttpsOrLoopback(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps
        || (uri.Scheme == Uri.UriSchemeHttp && IsLoopback(uri));

    private static bool IsLoopback(Uri uri) => uri.HostNameType switch
    {
        UriHostNameType.Dns => string.Equals(uri.IdnHost, "localhost", StringComparison.OrdinalIgnoreCase),
        UriHostNameType.IPv4 or UriHostNameType.IPv6 => IPAddress.TryParse(uri.IdnHost, out IPAddress? address) && IPAddress.IsLoopback(address),
        _ => false,
    };

    // RFC 6750 §2.1 b64token: 1*( ALPHA / DIGIT / "-" / "." / "_" / "~" / "+" / "/" ) *"=".
    [GeneratedRegex(@"\A[A-Za-z0-9\-._~+/]+=*\z", RegexOptions.CultureInvariant)]
    private static partial Regex B64TokenPattern();

    private static string Name(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
