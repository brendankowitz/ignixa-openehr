// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.Metrics;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// The FHIR sync job's metrics, on the <see cref="MeterName"/> meter for the host to export: the
/// <see cref="ItemsInstrument"/> counter of history entries by <see cref="OutcomeTag"/> (the lower-case
/// <see cref="FhirSyncItemOutcome"/>: <c>committed</c>, <c>updated</c>, <c>replayed</c>, <c>deleted</c>,
/// <c>skipped</c>, <c>failed</c>, <c>poison</c>, <c>deferred</c>) and the <see cref="RunDurationInstrument"/> histogram of run durations
/// in seconds. Every measurement is tagged with <see cref="TenantTag"/>, the tenant number (an <see cref="int"/>), and
/// nothing else: no source value. Registered as a single instance; thread-safe; disposing it disposes the meter.
/// </summary>
public sealed class FhirSyncMetrics : IDisposable
{
    /// <summary>The meter's name.</summary>
    public const string MeterName = "Ignixa.OpenEhr.FhirSync";

    /// <summary>The counter of history entries, by outcome.</summary>
    public const string ItemsInstrument = "fhir_sync.items";

    /// <summary>The histogram of run durations, in seconds.</summary>
    public const string RunDurationInstrument = "fhir_sync.run.duration";

    /// <summary>The tag naming the tenant number.</summary>
    public const string TenantTag = "tenant";

    /// <summary>The tag naming an entry's outcome.</summary>
    public const string OutcomeTag = "outcome";

    private readonly Counter<long> _items;
    private readonly Histogram<double> _runDuration;

    /// <summary>Initializes a new instance of the <see cref="FhirSyncMetrics"/> class with its own meter.</summary>
    public FhirSyncMetrics()
    {
        Meter = new Meter(MeterName);
        _items = Meter.CreateCounter<long>(ItemsInstrument, "{entry}", "FHIR history entries handled by the sync job, by outcome.");
        _runDuration = Meter.CreateHistogram<double>(RunDurationInstrument, "s", "Duration of FHIR sync job runs.");
    }

    /// <summary>Gets the meter (a test listens to this instance alone).</summary>
    internal Meter Meter { get; }

    /// <inheritdoc />
    public void Dispose() => Meter.Dispose();

    internal void RecordItem(TenantId tenantId, FhirSyncItemOutcome outcome) =>
        _items.Add(1, new KeyValuePair<string, object?>(TenantTag, tenantId.Value), new KeyValuePair<string, object?>(OutcomeTag, Tag(outcome)));

    internal void RecordRun(TenantId tenantId, TimeSpan duration) =>
        _runDuration.Record(duration.TotalSeconds, new KeyValuePair<string, object?>(TenantTag, tenantId.Value));

    private static string Tag(FhirSyncItemOutcome outcome) => outcome switch
    {
        FhirSyncItemOutcome.Committed => "committed",
        FhirSyncItemOutcome.Updated => "updated",
        FhirSyncItemOutcome.Replayed => "replayed",
        FhirSyncItemOutcome.Deleted => "deleted",
        FhirSyncItemOutcome.Skipped => "skipped",
        FhirSyncItemOutcome.Failed => "failed",
        FhirSyncItemOutcome.Poison => "poison",
        FhirSyncItemOutcome.Deferred => "deferred",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "The outcome is not a FhirSyncItemOutcome."),
    };
}
