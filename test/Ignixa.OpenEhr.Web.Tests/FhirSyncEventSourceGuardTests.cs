// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.Tracing;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// The FHIR sync job does not run while a process-wide HTTP EventSource that records its request URLs or headers is
/// enabled: <c>System.Net.Http</c> at Informational or more verbose (<c>RequestStart</c> carries the path, so a Patient
/// id), and <c>Private.InternalDiagnostics.System.Net.Http</c> or <c>Private.InternalDiagnostics.System.Net.Sockets</c>
/// at any level (the full URL and headers, the bearer token included; the raw bytes sent). It logs one fixed Error per
/// interval and runs again once the source is disabled.
/// </summary>
[Collection(ProcessWideHttpEventSources.Name)]
public sealed class FhirSyncEventSourceGuardTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    [Theory]
    [InlineData("System.Net.Http", EventLevel.Informational)]
    [InlineData("System.Net.Http", EventLevel.Verbose)]
    [InlineData("System.Net.Http", EventLevel.LogAlways)]
    [InlineData("Private.InternalDiagnostics.System.Net.Http", EventLevel.Critical)]
    [InlineData("Private.InternalDiagnostics.System.Net.Sockets", EventLevel.Critical)]
    public async Task GivenAnEnabledSensitiveEventSource_WhenTheJobWouldRun_ThenItSkipsTheRunWithAnErrorAndRunsOnceItIsDisabled(
        string name, EventLevel level)
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4));
        using (new EnablingEventListener(name, level))
        {
            await harness.Service.StartAsync(CancellationToken.None);
            harness.SignalStarted();
            await harness.Time.WaitForScheduledTimersAsync(1);
        }

        harness.Runs.ShouldBeEmpty();
        RecordedLogEntry entry = harness.ServiceLogs().ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Error);
        entry.EventId.Id.ShouldBe(5);
        entry.Exception.ShouldBeNull();
        entry.Message.ShouldBe(
            $"The FHIR sync job did not run for tenant 4: the {name} EventSource is enabled, and it would record the sync job's request URLs or headers. It tries again after its interval.");

        harness.Time.Advance(Interval);
        await harness.WaitForRunsAsync(1);
    }

    // While the source stays enabled each interval skips its one run with one Error, and nothing else is logged.
    [Fact]
    public async Task GivenASensitiveEventSourceThatStaysEnabled_WhenIntervalsPass_ThenEachIntervalLogsOneErrorAndNothingElse()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4), FhirSyncJobHarness.Tenant(7));
        using var listener = new EnablingEventListener("Private.InternalDiagnostics.System.Net.Http", EventLevel.Verbose);
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();

        for (int interval = 0; interval < 3; interval++)
        {
            await harness.Time.WaitForScheduledTimersAsync(2);
            harness.Time.Advance(Interval);
        }

        await harness.Time.WaitForScheduledTimersAsync(2);
        harness.Runs.ShouldBeEmpty();
        IReadOnlyList<RecordedLogEntry> logs = harness.ServiceLogs();
        logs.ShouldAllBe(entry => entry.EventId.Id == 5 && entry.Level == LogLevel.Error);
        logs.Count(entry => entry.StateValue("TenantId") == "4").ShouldBe(4);
        logs.Count(entry => entry.StateValue("TenantId") == "7").ShouldBe(4);
    }

    // A session below Informational (an EventCounters consumer at Warning, say) receives no RequestStart.
    [Theory]
    [InlineData(EventLevel.Warning)]
    [InlineData(EventLevel.Error)]
    [InlineData(EventLevel.Critical)]
    public async Task GivenSystemNetHttpEnabledBelowInformational_WhenTheJobRuns_ThenItRuns(EventLevel level)
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4));
        using var listener = new EnablingEventListener("System.Net.Http", level);
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();

        await harness.WaitForRunsAsync(1);

        harness.ServiceLogs().ShouldNotContain(entry => entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task GivenNoSensitiveEventSourceEnabled_WhenTheJobRuns_ThenItRuns()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4));
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();

        await harness.WaitForRunsAsync(1);

        harness.ServiceLogs().ShouldNotContain(entry => entry.Level >= LogLevel.Warning);
    }

    // The host's own telemetry (OpenTelemetry's HttpClient instrumentation uses ActivitySource, DiagnosticListener and the
    // System.Net.Http meter) registers no EventListener that would turn these sources on, even once a request was sent.
    [Fact]
    public async Task GivenTheRealHost_WhenAnOutboundRequestIsSent_ThenNoSensitiveEventSourceIsEnabled()
    {
        await using var factory = new WebFactory();
        using HttpClient client = factory.CreateClient();
        using var outbound = new HttpClient();
        await Should.ThrowAsync<HttpRequestException>(() => outbound.GetAsync(new Uri("http://127.0.0.1:1/")));

        EventSource[] sources = [.. EventSource.GetSources()];

        sources.Single(source => source.Name == "System.Net.Http").IsEnabled().ShouldBeFalse();
        sources.Single(source => source.Name == "Private.InternalDiagnostics.System.Net.Http").IsEnabled().ShouldBeFalse();
        sources.Single(source => source.Name == "Private.InternalDiagnostics.System.Net.Sockets").IsEnabled().ShouldBeFalse();
    }
}
