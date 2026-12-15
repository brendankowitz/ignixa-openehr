// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// The FHIR sync configuration of one tenant (see <see cref="FhirSyncOptions"/>). The tenant must be served by the FHIR
/// integration: the sync job polls the integration's <c>SourceBaseUrl</c> for the tenant, which must use <c>https</c>
/// unless its host is loopback. Each run reads one window of the source's system-level history,
/// <c>[checkpoint - Overlap, now - Skew]</c>, or from <see cref="InitialStart"/> when the tenant has no checkpoint yet.
/// </summary>
public sealed class FhirSyncTenantOptions
{
    /// <summary>The default <see cref="PageSize"/>.</summary>
    public const int DefaultPageSize = 100;

    /// <summary>The largest <see cref="PageSize"/>.</summary>
    public const int MaxPageSize = 1000;

    /// <summary>The default <see cref="MaxPagesPerRun"/>.</summary>
    public const int DefaultMaxPagesPerRun = 100;

    /// <summary>The default <see cref="MaxResponseBytes"/>: 8 MiB, the FHIR Connect engine's raw input bound.</summary>
    public const int DefaultMaxResponseBytes = 8 * 1024 * 1024;

    /// <summary>The default <see cref="MaxWindowBytes"/>: 64 MiB.</summary>
    public const long DefaultMaxWindowBytes = 64L * 1024 * 1024;

    /// <summary>The default <see cref="MaxAttempts"/>.</summary>
    public const int DefaultMaxAttempts = 5;

    /// <summary>The default <see cref="Interval"/>: one minute.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(1);

    /// <summary>The default <see cref="Overlap"/>: five minutes.</summary>
    public static readonly TimeSpan DefaultOverlap = TimeSpan.FromMinutes(5);

    /// <summary>The default <see cref="Skew"/>: thirty seconds.</summary>
    public static readonly TimeSpan DefaultSkew = TimeSpan.FromSeconds(30);

    /// <summary>The default <see cref="RequestTimeout"/>: thirty seconds.</summary>
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The default <see cref="RunTimeout"/>: ten minutes.</summary>
    public static readonly TimeSpan DefaultRunTimeout = TimeSpan.FromMinutes(10);

    /// <summary>Gets or sets the tenant number: a tenant the FHIR integration serves (tenant 0 is reserved).</summary>
    public int TenantId { get; set; }

    /// <summary>
    /// Gets or sets whether the host runs the sync job for the tenant (default true). A disabled entry is still validated,
    /// so it can be enabled without new failures.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the time between runs; positive.</summary>
    public TimeSpan Interval { get; set; } = DefaultInterval;

    /// <summary>
    /// Gets or sets how far before the checkpoint a window starts, so versions the source made visible late are read
    /// again (receipts make the re-read a no-op); zero or more.
    /// </summary>
    public TimeSpan Overlap { get; set; } = DefaultOverlap;

    /// <summary>
    /// Gets or sets how far before the current time a window ends, so versions the source has not finished writing are
    /// left to the next run; zero or more.
    /// </summary>
    public TimeSpan Skew { get; set; } = DefaultSkew;

    /// <summary>
    /// Gets or sets where the first window starts when the tenant has no checkpoint; required. It is required rather
    /// than defaulted so how much history the first run reads is always the operator's decision (the start of time would
    /// read the source's whole history). Ignored once a checkpoint exists.
    /// </summary>
    public DateTimeOffset? InitialStart { get; set; }

    /// <summary>Gets or sets the FHIR <c>_count</c> of each history page: 1 to <see cref="MaxPageSize"/>.</summary>
    public int PageSize { get; set; } = DefaultPageSize;

    /// <summary>
    /// Gets or sets the most history pages one walk of a window reads; positive. A window with more pages is shrunk and
    /// walked again (<see cref="FhirSyncWindow.TryShrink"/>), so a run may walk several times: at most
    /// <c>1 + ceil(log2(span / FhirSyncWindow.MinimumSpan))</c> walks of at most this many pages each, the span being
    /// from the checkpoint (or the initial start) to the window's end. One run holds the entries of the window it
    /// completed, at most <see cref="MaxWindowBytes"/> of pages. A run also reads at most <c>MaxPagesPerRun × PageSize</c>
    /// Patients (one per entry of an honest window).
    /// </summary>
    public int MaxPagesPerRun { get; set; } = DefaultMaxPagesPerRun;

    /// <summary>
    /// Gets or sets the largest response body the sync job reads from the source, in bytes; positive. A window with a
    /// history page larger than this is shrunk and walked again like one with too many pages.
    /// </summary>
    public int MaxResponseBytes { get; set; } = DefaultMaxResponseBytes;

    /// <summary>
    /// Gets or sets the most bytes of history pages one walk of a window reads, in all; positive. A window whose pages add
    /// up to more is shrunk and walked again like one with too many pages, so what a run holds is bounded by this rather
    /// than by <c>MaxPagesPerRun × MaxResponseBytes</c> (800 MiB with the defaults).
    /// </summary>
    public long MaxWindowBytes { get; set; } = DefaultMaxWindowBytes;

    /// <summary>Gets or sets the timeout of each request to the source or the token endpoint; positive.</summary>
    public TimeSpan RequestTimeout { get; set; } = DefaultRequestTimeout;

    /// <summary>Gets or sets the timeout of one run; positive and at least <see cref="RequestTimeout"/>.</summary>
    public TimeSpan RunTimeout { get; set; } = DefaultRunTimeout;

    /// <summary>Gets or sets how many failed attempts make a source version failed (poison); positive.</summary>
    public int MaxAttempts { get; set; } = DefaultMaxAttempts;

    /// <summary>Gets or sets what the sync job does with a deletion (default <see cref="FhirSyncDeleteMode.Ignore"/>).</summary>
    public FhirSyncDeleteMode DeleteMode { get; set; } = FhirSyncDeleteMode.Ignore;

    /// <summary>
    /// Gets or sets the template the tenant's sources are converted to; required, not blank. A sync maps to one template
    /// per tenant (v0.1). Whether the tenant's FHIR Connect engine maps to it is known only once the engine is
    /// bootstrapped, so it is checked by each run, not at startup.
    /// </summary>
    public string? TemplateId { get; set; }

    /// <summary>Gets how the sync job authenticates to the source (default: no credentials).</summary>
    public FhirSyncAuthOptions Auth { get; } = new();
}
