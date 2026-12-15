// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// The validated FHIR sync configuration of one tenant (see <see cref="FhirSyncTenantOptions"/>), as
/// <see cref="FhirSyncSettings"/> snapshots it. Immutable.
/// </summary>
public sealed class FhirSyncTenant
{
    // Called only for validated options and the integration tenant they name.
    internal FhirSyncTenant(FhirSyncTenantOptions options, FhirIntegrationTenant source)
    {
        TenantId = source.TenantId;
        Source = source;
        Enabled = options.Enabled;
        Interval = options.Interval;
        Overlap = options.Overlap;
        Skew = options.Skew;
        InitialStart = options.InitialStart!.Value;
        PageSize = options.PageSize;
        MaxPagesPerRun = options.MaxPagesPerRun;
        MaxResponseBytes = options.MaxResponseBytes;
        MaxWindowBytes = options.MaxWindowBytes;
        RequestTimeout = options.RequestTimeout;
        RunTimeout = options.RunTimeout;
        MaxAttempts = options.MaxAttempts;
        DeleteMode = options.DeleteMode;
        TemplateId = options.TemplateId!;
        Auth = new FhirSyncAuth(options.Auth);
    }

    /// <summary>Gets the tenant.</summary>
    public TenantId TenantId { get; }

    /// <summary>
    /// Gets the tenant's FHIR integration configuration, whose <see cref="FhirIntegrationTenant.SourceBaseUrl"/> is the
    /// base the sync job polls (<c>https</c>, or <c>http</c> only for a loopback host).
    /// </summary>
    public FhirIntegrationTenant Source { get; }

    /// <summary>Gets whether the host runs the sync job for the tenant.</summary>
    public bool Enabled { get; }

    /// <summary>Gets the time between runs.</summary>
    public TimeSpan Interval { get; }

    /// <summary>Gets how far before the checkpoint a window starts.</summary>
    public TimeSpan Overlap { get; }

    /// <summary>Gets how far before the current time a window ends.</summary>
    public TimeSpan Skew { get; }

    /// <summary>Gets where the first window starts when the tenant has no checkpoint.</summary>
    public DateTimeOffset InitialStart { get; }

    /// <summary>Gets the FHIR <c>_count</c> of each history page.</summary>
    public int PageSize { get; }

    /// <summary>Gets the most history pages one run reads.</summary>
    public int MaxPagesPerRun { get; }

    /// <summary>Gets the largest response body read from the source or the token endpoint, in bytes.</summary>
    public int MaxResponseBytes { get; }

    /// <summary>Gets the most bytes of history pages one run reads, in all.</summary>
    public long MaxWindowBytes { get; }

    /// <summary>Gets the timeout of each request.</summary>
    public TimeSpan RequestTimeout { get; }

    /// <summary>Gets the timeout of one run.</summary>
    public TimeSpan RunTimeout { get; }

    /// <summary>Gets how many failed attempts make a source version failed.</summary>
    public int MaxAttempts { get; }

    /// <summary>Gets what the sync job does with a deletion.</summary>
    public FhirSyncDeleteMode DeleteMode { get; }

    /// <summary>Gets the template the tenant's sources are converted to.</summary>
    public string TemplateId { get; }

    /// <summary>Gets how the sync job authenticates to the source.</summary>
    public FhirSyncAuth Auth { get; }

    /// <summary>
    /// Whether <paramref name="uri"/> is under the tenant's source base URL, the only place the sync job sends a request
    /// or accepts a <c>next</c> link to: absolute, without user information or percent-encoding in its path, and, in
    /// System.Uri's canonical form (lower-case scheme and host, no default port, no dot segments), the base itself or
    /// below it at a <c>/</c> boundary (<see cref="FhirIntegrationTenant.SourceRestBase"/> is a prefix of its scheme,
    /// authority and path). So the scheme, host and port are the base's, <c>{base}x</c> is not under <c>{base}</c>, and an
    /// escaped segment (<c>%2e%2e</c>, <c>%2f</c>) that a server might decode into another path is refused.
    /// </summary>
    public bool IsUnderSourceBase(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri || uri.UserInfo.Length > 0 || uri.AbsolutePath.Contains('%', StringComparison.Ordinal))
        {
            return false;
        }

        // GetLeftPart(Path) is the canonical scheme, authority and path; SourceRestBase is the base's, ending in '/'.
        string path = uri.GetLeftPart(UriPartial.Path);
        return path.StartsWith(Source.SourceRestBase, StringComparison.Ordinal)
            || string.Equals(path + "/", Source.SourceRestBase, StringComparison.Ordinal);
    }
}
