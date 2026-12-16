// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.Tracing;
using Ignixa.OpenEhr.Web.Composition;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// The FHIR sync job does not run while a process-wide HTTP EventSource that records its request URLs or headers is
/// enabled: <c>System.Net.Http</c> at any level (<c>RequestStart</c> carries the path, so a Patient id, and no public API
/// tells whether some session receives it), <c>Private.InternalDiagnostics.System.Net.Http</c>,
/// <c>Private.InternalDiagnostics.System.Net.Sockets</c> or <c>Private.InternalDiagnostics.System.Net.Security</c> at any
/// level (the full URL and headers, the bearer token included; the raw bytes sent; the plaintext of every TLS record),
/// and, as defence in depth, <c>.Quic</c> at any level. It logs one fixed Error per interval and runs again once the
/// source is disabled.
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
    [InlineData("Private.InternalDiagnostics.System.Net.Security", EventLevel.Critical)]
    [InlineData("Private.InternalDiagnostics.System.Net.Security", EventLevel.Verbose)]
    [InlineData("Private.InternalDiagnostics.System.Net.Quic", EventLevel.Critical)]
    [InlineData("Private.InternalDiagnostics.System.Net.Quic", EventLevel.Verbose)]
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

    // EventSource merges its sessions into one level, the larger number, and LogAlways is 0: a LogAlways session beside a
    // Warning one leaves IsEnabled(Informational) false while the LogAlways session still receives RequestStart. No public
    // API reports each session's level, so any session on System.Net.Http pauses the job, whatever its level.
    [Theory]
    [InlineData(EventLevel.Warning)]
    [InlineData(EventLevel.Error)]
    [InlineData(EventLevel.Critical)]
    public async Task GivenSystemNetHttpEnabledBelowInformational_WhenTheJobWouldRun_ThenItSkipsTheRun(EventLevel level)
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4));
        using var listener = new EnablingEventListener("System.Net.Http", level);
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();
        await harness.Time.WaitForScheduledTimersAsync(1);

        harness.Runs.ShouldBeEmpty();
        harness.ServiceLogs().ShouldHaveSingleItem().EventId.Id.ShouldBe(5);
    }

    [Fact]
    public async Task GivenALogAlwaysAndAWarningSessionOnSystemNetHttp_WhenTheJobWouldRun_ThenItSkipsTheRun()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4));
        using var everything = new EnablingEventListener("System.Net.Http", EventLevel.LogAlways);
        using var warnings = new EnablingEventListener("System.Net.Http", EventLevel.Warning);
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();
        await harness.Time.WaitForScheduledTimersAsync(1);

        harness.Runs.ShouldBeEmpty();
        RecordedLogEntry entry = harness.ServiceLogs().ShouldHaveSingleItem();
        entry.EventId.Id.ShouldBe(5);
        entry.StateValue("EventSource").ShouldBe("System.Net.Http");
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

        // The guard's own check, so every guarded source exists (it creates them) and each is found disabled.
        string? enabled = SensitiveHttpEventSources.FirstEnabled(out bool missing);

        enabled.ShouldBeNull();
        missing.ShouldBeFalse();
        EventSource.GetSources().Single(source => source.Name == "Private.InternalDiagnostics.System.Net.Security").IsEnabled().ShouldBeFalse();
    }
}
