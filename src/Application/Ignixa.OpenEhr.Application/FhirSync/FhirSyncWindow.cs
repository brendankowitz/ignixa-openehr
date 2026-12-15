// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;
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
    /// <summary>
    /// The shortest span after the checkpoint a run shrinks its window to (<see cref="TryShrink"/>): five seconds. A
    /// window this short that still does not fit one run's bounds fails the run.
    /// </summary>
    public static readonly TimeSpan MinimumSpan = TimeSpan.FromSeconds(5);

    /// <summary>Gets whether the window holds no instant (<see cref="End"/> is not after <see cref="Start"/>), so a run reads nothing.</summary>
    public bool IsEmpty => End <= Start;

    /// <summary>Whether <paramref name="instant"/> is in the window: not before <see cref="Start"/> and before <see cref="End"/>.</summary>
    public bool Contains(DateTimeOffset instant) => Start <= instant && instant < End;

    /// <summary>
    /// Plans the window of <paramref name="tenant"/>: from <paramref name="checkpoint"/> minus the tenant's
    /// <see cref="FhirSyncTenant.Overlap"/>, or from its <see cref="FhirSyncTenant.InitialStart"/> when there is no
    /// checkpoint, to the current time minus its <see cref="FhirSyncTenant.Skew"/>. A bound that would fall before
    /// <see cref="DateTimeOffset.MinValue"/> is that instant: a start then reads more, never less, and an end makes the
    /// window empty.
    /// </summary>
    public static FhirSyncWindow Plan(FhirSyncTenant tenant, DateTimeOffset? checkpoint, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(timeProvider);
        DateTimeOffset start = checkpoint is { } reached ? Before(reached, tenant.Overlap) : tenant.InitialStart;
        return new FhirSyncWindow(start, Before(timeProvider.GetUtcNow(), tenant.Skew));
    }

    /// <summary>
    /// The window with the same <see cref="Start"/> and half its span after <paramref name="floor"/> (the checkpoint, or
    /// <see cref="Start"/> when there is none), but at least <see cref="MinimumSpan"/>; false when that span is already
    /// <see cref="MinimumSpan"/> or less. The start stays, so the overlap before the checkpoint is always read again;
    /// the end shrinks toward the floor and never reaches it, so a run that completes the shrunk window moves the
    /// checkpoint past where it was. A window is shrunk at most <c>ceil(log2((End - floor) / MinimumSpan))</c> times.
    /// </summary>
    internal bool TryShrink(DateTimeOffset floor, [NotNullWhen(true)] out FhirSyncWindow? shrunk)
    {
        TimeSpan span = End - floor;
        if (span <= MinimumSpan)
        {
            shrunk = null;
            return false;
        }

        TimeSpan half = span / 2;
        shrunk = this with { End = floor + (half > MinimumSpan ? half : MinimumSpan) };
        return true;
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
                $"{tenant.HistoryUrl}?_since={Instant(Start)}&_until={Instant(End)}&_count={tenant.PageSize}"),
            UriKind.Absolute);
    }

    /// <summary>
    /// Whether <paramref name="next"/>, a <c>next</c> link of this window's history, keeps the window's bounds: each
    /// <c>_since</c> and <c>_until</c> parameter it has (names and values percent-decoded, names in any case, since the
    /// source reads them case-insensitively) is an instant equal to
    /// <see cref="Start"/> and <see cref="End"/>, in whatever format or offset. A link without them (an opaque
    /// continuation) keeps them as far as can be seen; the walker enforces the window on every entry regardless
    /// (<see cref="Contains"/>).
    /// </summary>
    internal bool KeepsBounds(Uri next)
    {
        ArgumentNullException.ThrowIfNull(next);
        foreach (string parameter in next.Query.TrimStart('?').Split('&'))
        {
            string[] pair = parameter.Split('=', 2);
            string name = Uri.UnescapeDataString(pair[0]);

            // The source reads query names case-insensitively (as ASP.NET Core does), so _SINCE or _Until is a bound too.
            DateTimeOffset? bound =
                string.Equals(name, "_since", StringComparison.OrdinalIgnoreCase) ? Start
                : string.Equals(name, "_until", StringComparison.OrdinalIgnoreCase) ? End
                : null;
            if (bound is { } expected
                && !(pair.Length == 2
                    && DateTimeOffset.TryParse(Uri.UnescapeDataString(pair[1]), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset written)
                    && written == expected))
            {
                return false;
            }
        }

        return true;
    }

    // instant - span (span is a validated Overlap or Skew, not negative), clamped to the earliest instant. Subtracted in
    // UTC: subtracting from a value with a negative offset can take its local clock time out of range when its UTC time
    // is not.
    private static DateTimeOffset Before(DateTimeOffset instant, TimeSpan span) =>
        instant.UtcTicks - DateTimeOffset.MinValue.UtcTicks < span.Ticks ? DateTimeOffset.MinValue : instant.ToUniversalTime() - span;

    private static string Instant(DateTimeOffset instant) =>
        Uri.EscapeDataString(instant.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
}
