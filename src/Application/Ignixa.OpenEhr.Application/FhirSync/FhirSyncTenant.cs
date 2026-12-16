// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// The validated FHIR sync configuration of one tenant (see <see cref="FhirSyncTenantOptions"/>), as
/// <see cref="FhirSyncSettings"/> snapshots it. Immutable.
/// </summary>
public sealed class FhirSyncTenant
{
    private static readonly char[] PathStart = ['/', '?', '#'];
    private static readonly char[] PathEnd = ['?', '#'];

    // The path of HistoryUrl in System.Uri's form, which a next link must spell exactly.
    private readonly string _historyPath;

    // Called only for validated options and the integration tenant they name.
    internal FhirSyncTenant(FhirSyncTenantOptions options, FhirIntegrationTenant source)
    {
        TenantId = source.TenantId;
        Source = source;
        HistoryUrl = source.SourceBaseUrl + "/_history";
        _historyPath = new Uri(HistoryUrl, UriKind.Absolute).AbsolutePath;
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

    /// <summary>
    /// Gets the tenant's system-level history, <c>{SourceBaseUrl}/_history</c>: the first page of a window is this URL
    /// with its query (<see cref="FhirSyncWindow.FirstPageUri"/>), and every <c>next</c> link must continue it
    /// (<see cref="IsHistoryContinuation"/>).
    /// </summary>
    internal string HistoryUrl { get; }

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

    /// <summary>Gets the most history pages one walk of a window reads (a run shrinks a window with more and walks it again).</summary>
    public int MaxPagesPerRun { get; }

    /// <summary>Gets the largest response body read from the source or the token endpoint, in bytes.</summary>
    public int MaxResponseBytes { get; }

    /// <summary>Gets the most bytes of history pages one walk of a window reads, in all (a run shrinks a larger window and walks it again).</summary>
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

    /// <summary>
    /// Whether <paramref name="url"/>, a <c>next</c> link as the source wrote it, continues the tenant's system history,
    /// and if so its URI: under the source base (<see cref="IsUnderSourceBase"/>: the same origin, compared canonically,
    /// and no user information), and with exactly the path of <see cref="HistoryUrl"/> as written, before its query. The
    /// path is compared as written because <see cref="Uri"/> rewrites it (it resolves dot segments, turns <c>\</c> into
    /// <c>/</c> and decodes <c>%2e</c>), while a server or a proxy in front of it may read the original as another path:
    /// so <c>;</c> parameters, percent-encoding, dot segments, backslashes and empty segments are all refused, and only
    /// the query may differ from the first page's.
    /// </summary>
    internal bool IsHistoryContinuation(string url, [NotNullWhen(true)] out Uri? next)
    {
        next = null;
        if (url.Contains('\\', StringComparison.Ordinal)
            || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            || !IsUnderSourceBase(uri)
            || !string.Equals(WrittenPath(url, uri.Scheme), _historyPath, StringComparison.Ordinal))
        {
            return false;
        }

        next = uri;
        return true;
    }

    // The path as written: after "{scheme}://" and the authority, up to the query or the fragment; null when the URL does
    // not start with "{scheme}://" (System.Uri also accepts leading white space and other spellings).
    private static string? WrittenPath(string url, string scheme)
    {
        string prefix = scheme + "://";
        if (!url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        int start = url.IndexOfAny(PathStart, prefix.Length);
        if (start < 0)
        {
            return string.Empty;
        }

        int end = url.IndexOfAny(PathEnd, start);
        return url[start..(end < 0 ? url.Length : end)];
    }
}
