// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// The span of source history one run reads: versions whose instant (<c>meta.lastUpdated</c>, or a deletion's
/// <c>response.lastModified</c>) is from <see cref="Start"/>, inclusive, to <see cref="End"/>, exclusive. The source's
/// <c>_since</c> and <c>_until</c> are both inclusive, so the walker drops what the source returns outside the window
/// (<see cref="Contains"/>): a version at <see cref="End"/> belongs to the next window, which starts at most there. The
/// overlap with the previous window is read again; receipts make the re-read a no-op.
/// </summary>
/// <param name="Start">Where the window starts: the checkpoint minus the overlap, or the initial start.</param>
/// <param name="End">Where the window ends: now minus the skew.</param>
public sealed record FhirSyncWindow(DateTimeOffset Start, DateTimeOffset End)
{
    /// <summary>Gets whether the window holds no instant (<see cref="End"/> is not after <see cref="Start"/>), so a run reads nothing.</summary>
    public bool IsEmpty => End <= Start;

    /// <summary>Whether <paramref name="instant"/> is in the window: not before <see cref="Start"/> and before <see cref="End"/>.</summary>
    public bool Contains(DateTimeOffset instant) => Start <= instant && instant < End;

    /// <summary>
    /// Plans the window of <paramref name="tenant"/>: from <paramref name="checkpoint"/> minus the tenant's
    /// <see cref="FhirSyncTenant.Overlap"/>, or from its <see cref="FhirSyncTenant.InitialStart"/> when there is no
    /// checkpoint, to the current time minus its <see cref="FhirSyncTenant.Skew"/>.
    /// </summary>
    public static FhirSyncWindow Plan(FhirSyncTenant tenant, DateTimeOffset? checkpoint, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(timeProvider);
        DateTimeOffset start = checkpoint is { } reached ? reached - tenant.Overlap : tenant.InitialStart;
        return new FhirSyncWindow(start, timeProvider.GetUtcNow() - tenant.Skew);
    }

    /// <summary>
    /// The first history page of the window on <paramref name="tenant"/>'s source: system-level history,
    /// <c>{SourceBaseUrl}/_history?_since={Start}&amp;_until={End}&amp;_count={PageSize}</c>, each instant in UTC in the
    /// round-trip (<c>o</c>) format, percent-encoded.
    /// </summary>
    public Uri FirstPageUri(FhirSyncTenant tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        return new Uri(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{tenant.Source.SourceBaseUrl}/_history?_since={Instant(Start)}&_until={Instant(End)}&_count={tenant.PageSize}"),
            UriKind.Absolute);
    }

    private static string Instant(DateTimeOffset instant) =>
        Uri.EscapeDataString(instant.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
}
