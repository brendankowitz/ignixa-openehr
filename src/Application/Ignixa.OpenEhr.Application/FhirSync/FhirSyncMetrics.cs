// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.Metrics;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.FhirConnect;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// The FHIR sync job's metrics, on the <see cref="MeterName"/> meter for the host to export: the
/// <see cref="ItemsInstrument"/> counter of history entries by <see cref="OutcomeTag"/> (the lower-case
/// <see cref="FhirSyncItemOutcome"/>: <c>committed</c>, <c>updated</c>, <c>replayed</c>, <c>deleted</c>,
/// <c>skipped</c>, <c>failed</c>, <c>poison</c>, <c>deferred</c>); the <see cref="FidelityInstrument"/> counter of the
/// committed and updated entries by <see cref="FidelityTag"/> (<c>lossless</c>, or <c>lossy</c> for any conversion that
/// reported an issue); the <see cref="IssuesInstrument"/> counter of those entries' engine issues by
/// <see cref="CategoryTag"/> (the F130 category codes alone: <c>configuration</c>, <c>source-data</c>, <c>limit</c>,
/// <c>unclassified</c>); and the <see cref="RunDurationInstrument"/> histogram of run durations
/// in seconds. Every measurement is tagged with <see cref="TenantTag"/>, the tenant number (an <see cref="int"/>), and
/// nothing else: no source value, and no issue code, text or path. Registered as a single instance; thread-safe;
/// disposing it disposes the meter.
/// </summary>
public sealed class FhirSyncMetrics : IDisposable
{
    /// <summary>The meter's name.</summary>
    public const string MeterName = "Ignixa.OpenEhr.FhirSync";

    /// <summary>The counter of history entries, by outcome.</summary>
    public const string ItemsInstrument = "fhir_sync.items";

    /// <summary>The counter of committed and updated history entries, by the fidelity of their conversion.</summary>
    public const string FidelityInstrument = "fhir_sync.fidelity";

    /// <summary>The counter of the engine issues of committed and updated history entries, by category.</summary>
    public const string IssuesInstrument = "fhir_sync.issues";

    /// <summary>The histogram of run durations, in seconds.</summary>
    public const string RunDurationInstrument = "fhir_sync.run.duration";

    /// <summary>The tag naming the tenant number.</summary>
    public const string TenantTag = "tenant";

    /// <summary>The tag naming an entry's outcome.</summary>
    public const string OutcomeTag = "outcome";

    /// <summary>The tag naming a committed entry's fidelity: <see cref="Lossless"/> or <see cref="Lossy"/>.</summary>
    public const string FidelityTag = "fidelity";

    /// <summary>The tag naming an issue's F130 category code.</summary>
    public const string CategoryTag = "category";

    /// <summary>The fidelity of a conversion that reported no issue.</summary>
    public const string Lossless = "lossless";

    /// <summary>
    /// The fidelity of a conversion that reported an issue: the engine's lossy, or its unmapped for part of the source (a
    /// committed composition always has content).
    /// </summary>
    public const string Lossy = "lossy";

    private readonly Counter<long> _items;
    private readonly Counter<long> _fidelity;
    private readonly Counter<long> _issues;
    private readonly Histogram<double> _runDuration;

    /// <summary>Initializes a new instance of the <see cref="FhirSyncMetrics"/> class with its own meter.</summary>
    public FhirSyncMetrics()
    {
        Meter = new Meter(MeterName);
        _items = Meter.CreateCounter<long>(ItemsInstrument, "{entry}", "FHIR history entries handled by the sync job, by outcome.");
        _fidelity = Meter.CreateCounter<long>(FidelityInstrument, "{entry}", "FHIR history entries the sync job committed, by the fidelity of their conversion.");
        _issues = Meter.CreateCounter<long>(IssuesInstrument, "{issue}", "Engine issues of the conversions the sync job committed, by category.");
        _runDuration = Meter.CreateHistogram<double>(RunDurationInstrument, "s", "Duration of FHIR sync job runs.");
    }

    /// <summary>Gets the meter (a test listens to this instance alone).</summary>
    internal Meter Meter { get; }

    /// <inheritdoc />
    public void Dispose() => Meter.Dispose();

    internal void RecordItem(TenantId tenantId, FhirSyncItemOutcome outcome) =>
        _items.Add(1, new KeyValuePair<string, object?>(TenantTag, tenantId.Value), new KeyValuePair<string, object?>(OutcomeTag, Tag(outcome)));

    // One committed or updated entry: its fidelity, and its issues by category (one measurement per category it has).
    internal void RecordConversion(TenantId tenantId, bool lossy, IReadOnlyList<FhirConnectIssue> issues)
    {
        var tenant = new KeyValuePair<string, object?>(TenantTag, tenantId.Value);
        _fidelity.Add(1, tenant, new KeyValuePair<string, object?>(FidelityTag, lossy ? Lossy : Lossless));
        foreach (IGrouping<FhirConnectIssueCategory, FhirConnectIssue> category in issues.GroupBy(issue => issue.Category))
        {
            _issues.Add(category.Count(), tenant, new KeyValuePair<string, object?>(CategoryTag, FhirConnectParametersJson.CategoryCode(category.Key)));
        }
    }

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
        FhirSyncItemOutcome.Purged => "purged",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "The outcome is not a FhirSyncItemOutcome."),
    };
}
