// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using Ignixa.OpenEhr.Application.FhirSync;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Metrics;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// The host's OpenTelemetry meter provider exports the FHIR sync job's meter (<see cref="FhirSyncMetrics.MeterName"/>):
/// a run the hosted job makes reaches an exporter added to the host's own pipeline.
/// </summary>
[Collection(ProcessWideHttpEventSources.Name)]
public sealed class FhirSyncMetricsExportTests : IDisposable
{
    private readonly BootstrapFolder _bootstrap = new();

    // InitialStart in the future: the window holds no instant, so the run reads nothing from the source, completes, and
    // records its duration.
    [Fact]
    public async Task GivenTheHostRunsTheSyncJob_WhenTheMeterProviderIsFlushed_ThenTheRunDurationIsExported()
    {
        _bootstrap.CopyBloodPressure(4);
        using var exporter = new RecordingMetricExporter();
        await using WebFactory factory = _bootstrap.Configure(new WebFactory(), withBootstrapPath: true, 4)
            .WithSetting("OpenEhr:FhirSync:Tenants:0:TenantId", "4")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:Interval", "01:00:00")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:InitialStart", "2100-01-01T00:00:00Z")
            .WithSetting("OpenEhr:FhirSync:Tenants:0:TemplateId", BootstrapFolder.BloodPressureTemplateId)
            .WithServices(services => services.ConfigureOpenTelemetryMeterProvider(
                metrics => metrics.AddReader(new BaseExportingMetricReader(exporter))));
        using HttpClient client = factory.CreateClient();
        (await factory.Logs.WaitForAsync(entry => entry.Message.StartsWith("FHIR sync run of tenant 4: Completed", StringComparison.Ordinal), 1, TimeSpan.FromSeconds(10)))
            .ShouldBe(1);

        factory.Services.GetRequiredService<MeterProvider>().ForceFlush().ShouldBeTrue();

        exporter.Exported.ShouldContain((FhirSyncMetrics.MeterName, FhirSyncMetrics.RunDurationInstrument));
    }

    public void Dispose() => _bootstrap.Dispose();

    private sealed class RecordingMetricExporter : BaseExporter<Metric>
    {
        public ConcurrentBag<(string Meter, string Instrument)> Exported { get; } = [];

        public override ExportResult Export(in Batch<Metric> batch)
        {
            foreach (Metric metric in batch)
            {
                Exported.Add((metric.MeterName, metric.Name));
            }

            return ExportResult.Success;
        }
    }
}
