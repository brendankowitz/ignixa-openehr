// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data.Common;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Web.Composition;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// <see cref="FhirSyncHostedService"/> runs <see cref="RunFhirSyncCommand"/> for every enabled sync tenant once the host
/// has started and then every interval after each run ends, one loop per tenant, logging each run's summary, a refusal
/// or an exception's types and frames, and keeps going until the host stops.
/// </summary>
[Collection(ProcessWideHttpEventSources.Name)]
public sealed class FhirSyncHostedServiceTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task GivenTwoEnabledTenants_WhenTheHostHasStarted_ThenEachRunsAtOnceInItsOwnScope()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4), FhirSyncJobHarness.Tenant(7));
        await harness.Service.StartAsync(CancellationToken.None);

        harness.Runs.ShouldBeEmpty();
        harness.SignalStarted();
        await harness.WaitForRunsAsync(2);

        harness.Runs.ShouldBe([4, 7], ignoreOrder: true);
        harness.Scopes.ShouldBe(2);
    }

    [Fact]
    public async Task GivenADisabledTenant_WhenIntervalsPass_ThenOnlyTheEnabledTenantRuns()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4), FhirSyncJobHarness.Tenant(7, enabled: false));
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();

        for (int run = 1; run <= 3; run++)
        {
            await harness.WaitForRunsAsync(run);
            await harness.Time.WaitForScheduledTimersAsync(1);
            harness.Time.Advance(Interval);
        }

        await harness.WaitForRunsAsync(4);
        harness.Runs.ShouldAllBe(tenant => tenant == 4);
    }

    [Fact]
    public async Task GivenARunEnded_WhenLessThanTheIntervalPasses_ThenTheNextRunWaitsForTheWholeInterval()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4, interval: TimeSpan.FromMinutes(3)));
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();
        await harness.WaitForRunsAsync(1);
        await harness.Time.WaitForScheduledTimersAsync(1);

        harness.Time.Advance(TimeSpan.FromMinutes(3) - TimeSpan.FromTicks(1));
        harness.Runs.Count.ShouldBe(1);
        harness.Time.Advance(TimeSpan.FromTicks(1));

        await harness.WaitForRunsAsync(2);
    }

    // The interval is measured from the end of a run: a run longer than the interval is never overlapped by the next.
    [Fact]
    public async Task GivenARunLongerThanTheInterval_WhenItEnds_ThenTheNextStartsOneIntervalLaterAndNeverOverlaps()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int active = 0;
        int mostActive = 0;
        harness.Run = async (command, _) =>
        {
            int now = Interlocked.Increment(ref active);
            InterlockedMax(ref mostActive, now);
            if (harness.Runs.Count == 1)
            {
                await release.Task;
            }

            Interlocked.Decrement(ref active);
            return FhirSyncJobHarness.Completed(command.TenantId.Value);
        };
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();
        await harness.WaitForRunsAsync(1);

        harness.Time.Advance(Interval * 5);
        harness.Time.ScheduledTimers.ShouldBe(0);
        harness.Runs.Count.ShouldBe(1);
        release.SetResult();
        await harness.Time.WaitForScheduledTimersAsync(1);
        harness.Runs.Count.ShouldBe(1);
        harness.Time.Advance(Interval);

        await harness.WaitForRunsAsync(2);
        mostActive.ShouldBe(1);
    }

    [Fact]
    public async Task GivenACompletedRun_WhenItEnds_ThenItsSummaryIsLoggedAtInformation()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4));
        harness.Run = (command, _) => Task.FromResult<OpenEhrResult<FhirSyncRunView>>(FhirSyncJobHarness.Completed(4) with
        {
            Outcome = FhirSyncRunOutcome.Failed,
            CheckpointAdvanced = false,
            Reason = "The run took longer than its RunTimeout.",
            ForeignEntryError = "The history entry's fullUrl is not the FHIR source's URL of its resource.",
        });
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();

        await harness.Logs.WaitForAsync(entry => entry.EventId.Id == 1, 1, TimeSpan.FromSeconds(5));

        RecordedLogEntry entry = harness.ServiceLogs().ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Information);
        entry.Message.ShouldBe(
            "FHIR sync run of tenant 4: Failed, window 2026-12-15T23:55:00.0000000+00:00 to 2026-12-15T23:59:30.0000000+00:00, "
            + "2 pages read; 1 committed, 2 updated, 3 replayed, 4 deleted, 5 skipped, 6 failed, 7 poison, 8 deferred, 9 lossy; "
            + "checkpoint advanced False. Reason: The run took longer than its RunTimeout. "
            + "Foreign entry error: The history entry's fullUrl is not the FHIR source's URL of its resource.");
        entry.StateValue("TenantId").ShouldBe("4");
        entry.StateValue("Deferred").ShouldBe("8");
        entry.StateValue("Lossy").ShouldBe("9");
        entry.Exception.ShouldBeNull();
    }

    [Fact]
    public async Task GivenARefusedRun_WhenTheIntervalPasses_ThenTheRefusalIsLoggedAtWarningAndTheRunIsTriedAgain()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4));
        harness.Run = (_, _) => Task.FromResult<OpenEhrResult<FhirSyncRunView>>(new OpenEhrProblem.NotSupported("This server's storage cannot run the FHIR sync job safely."));
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();
        await harness.WaitForRunsAsync(1);
        await harness.Time.WaitForScheduledTimersAsync(1);

        harness.Time.Advance(Interval);
        await harness.WaitForRunsAsync(2);
        await harness.Time.WaitForScheduledTimersAsync(1);

        IReadOnlyList<RecordedLogEntry> logs = harness.ServiceLogs();
        logs.Count.ShouldBe(2);
        logs.ShouldAllBe(entry => entry.Level == LogLevel.Warning && entry.EventId.Id == 2 && entry.Exception == null);
        logs[0].Message.ShouldBe(
            "The FHIR sync job did not run for tenant 4; it tries again after its interval. This server's storage cannot run the FHIR sync job safely.");
    }

    [Fact]
    public async Task GivenARunRefusedAsInvalid_WhenLogged_ThenTheFixedErrorsAreTheMessage()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4));
        harness.Run = (_, _) => Task.FromResult<OpenEhrResult<FhirSyncRunView>>(
            new OpenEhrProblem.Invalid(["The templateId is not a template this tenant's FHIR Connect mappings convert to."]));
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();

        await harness.Logs.WaitForAsync(entry => entry.EventId.Id == 2, 1, TimeSpan.FromSeconds(5));

        harness.ServiceLogs().ShouldHaveSingleItem().Message.ShouldEndWith(
            "it tries again after its interval. The templateId is not a template this tenant's FHIR Connect mappings convert to.");
    }

    // A crashing BackgroundService would stop the host; the job logs the failure without its text and tries again.
    [Fact]
    public async Task GivenARunThatThrows_WhenTheIntervalPasses_ThenTheTypesAndFramesAreLoggedWithoutTheTextAndTheRunIsTriedAgain()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4));
        harness.Run = (_, _) => throw new InvalidOperationException("Zq7 the store failed for Patient/zq7", new FormatException("Zq7 inner"));
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();
        await harness.WaitForRunsAsync(1);
        await harness.Time.WaitForScheduledTimersAsync(1);

        harness.Time.Advance(Interval);
        await harness.WaitForRunsAsync(2);

        RecordedLogEntry entry = harness.ServiceLogs()[0];
        entry.Level.ShouldBe(LogLevel.Error);
        entry.EventId.Id.ShouldBe(3);
        entry.Exception.ShouldBeNull();
        entry.Message.ShouldStartWith(
            "The FHIR sync run of tenant 4 failed; it tries again after its interval. Exception types: System.InvalidOperationException, System.FormatException. Stack frames:");
        entry.Message.ShouldContain("   at ");
        entry.Texts.ShouldAllBe(text => !text.Contains("Zq7", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task GivenAWrappedStoredTemplateFailure_WhenSyncLogsTheFailure_ThenItIncludesTheEscapedIdButNotTheOpt()
    {
        const string templateId = "legacy\nopt";
        var tenantId = new TenantId(4);
        ITemplateStore store = Substitute.For<ITemplateStore>();
        store.GetAsync(tenantId, templateId, Arg.Any<CancellationToken>()).Returns(
            new TemplateRecord(templateId, "<template><concept>Zq7SecretOpt", null, null, DateTimeOffset.UnixEpoch));
        var catalog = new TemplateCatalog(store, new OpenEhrApplicationOptions());
        StoredTemplateUnparseableException failure = await Should.ThrowAsync<StoredTemplateUnparseableException>(
            () => catalog.GetAsync(tenantId, templateId, CancellationToken.None));
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4));
        harness.Run = (_, _) => throw new InvalidOperationException("Zq7SecretWrapper", failure);
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();

        await harness.Logs.WaitForAsync(entry => entry.Level == LogLevel.Error, 1, TimeSpan.FromSeconds(5));

        RecordedLogEntry entry = harness.ServiceLogs().ShouldHaveSingleItem();
        entry.EventId.Id.ShouldBe(8);
        entry.StateValue("TemplateId").ShouldBe(@"legacy\u000Aopt");
        entry.Message.ShouldContain(@"Template id: legacy\u000Aopt.");
        entry.Exception.ShouldBeNull();
        entry.Texts.ShouldAllBe(text => !text.Contains("Zq7Secret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GivenARunThatFailsInTheDatabase_WhenLogged_ThenTheErrorNumbersAreLoggedInsteadOfTheFrames()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4));
        var failure = new FakeDbException("Zq7 server zq7.example.org");
        harness.DatabaseErrors.ErrorNumbers(failure).Returns([1205]);
        harness.Run = (_, _) => throw failure;
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();

        await harness.Logs.WaitForAsync(entry => entry.EventId.Id == 4, 1, TimeSpan.FromSeconds(5));

        RecordedLogEntry entry = harness.ServiceLogs().ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Error);
        entry.Message.ShouldBe(
            $"The FHIR sync run of tenant 4 failed; it tries again after its interval. Exception types: {typeof(FakeDbException).FullName}. Database error numbers: 1205.");
        entry.Texts.ShouldAllBe(text => !text.Contains("Zq7", StringComparison.OrdinalIgnoreCase));
    }

    // A log sink that throws (once) while the run's summary (Information) or its failure (Error) is logged would otherwise
    // end the tenant's loop, and with one tenant fault ExecuteAsync and stop the host. The iteration's fault is logged as
    // its types and frames instead, and the loop goes on.
    [Theory]
    [InlineData(LogLevel.Information)]
    [InlineData(LogLevel.Error)]
    public async Task GivenALogSinkThatThrows_WhenARunIsLogged_ThenTheFaultIsLoggedAsItsTypesAndTheLoopGoesOn(LogLevel level)
    {
        using var sink = new OnceThrowingLoggerProvider(typeof(FhirSyncHostedService).FullName!, level);
        await using var harness = new FhirSyncJobHarness(sink, FhirSyncJobHarness.Tenant(4));
        if (level == LogLevel.Error)
        {
            harness.Run = (_, _) => throw new InvalidOperationException("Zq7 the store failed");
        }

        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();
        await harness.Time.WaitForScheduledTimersAsync(1);
        harness.Time.Advance(Interval);
        await harness.WaitForRunsAsync(2);

        harness.Service.ExecuteTask!.IsCompleted.ShouldBeFalse();
        RecordedLogEntry fault = harness.ServiceLogs().Where(entry => entry.EventId.Id == 7).ShouldHaveSingleItem();
        fault.Level.ShouldBe(LogLevel.Error);
        fault.Exception.ShouldBeNull();
        fault.Message.ShouldStartWith(
            "The FHIR sync job's turn for tenant 4 faulted unexpectedly; it tries again after its interval. Exception types: System.AggregateException, System.InvalidOperationException. Stack frames:");
        harness.Logs.Entries.SelectMany(entry => entry.Texts)
            .ShouldAllBe(text => !text.Contains("Zq7", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task GivenARunThatFailsWithAStoreErrorBecauseTheHostStops_WhenStopped_ThenTheLoopEndsWithoutAnError()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4));
        harness.Run = async (_, cancellationToken) =>
        {
            // A store canceling its command throws its own exception (a SqlException, say), not a cancellation.
            await Task.Delay(Timeout.Infinite, cancellationToken).ContinueWith(_ => { }, TaskScheduler.Default);
            throw new FakeDbException("Zq7 operation cancelled by user");
        };
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();
        await harness.WaitForRunsAsync(1);

        await harness.Service.StopAsync(CancellationToken.None);

        harness.Service.ExecuteTask!.IsCompletedSuccessfully.ShouldBeTrue();
        harness.ServiceLogs().ShouldBeEmpty();
        harness.Time.ScheduledTimers.ShouldBe(0);
    }

    [Fact]
    public async Task GivenARunInProgress_WhenTheHostStops_ThenTheRunIsCanceledAndTheLoopEndsWithoutAnError()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4), FhirSyncJobHarness.Tenant(7));
        harness.Run = async (command, cancellationToken) =>
        {
            if (command.TenantId.Value == 4)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return FhirSyncJobHarness.Completed(command.TenantId.Value);
        };
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();
        await harness.WaitForRunsAsync(2);
        await harness.Time.WaitForScheduledTimersAsync(1);

        await harness.Service.StopAsync(CancellationToken.None);

        harness.Service.ExecuteTask!.IsCompletedSuccessfully.ShouldBeTrue();
        harness.Time.ScheduledTimers.ShouldBe(0);
        harness.ServiceLogs().ShouldAllBe(entry => entry.Level < LogLevel.Warning);
        harness.Runs.Count.ShouldBe(2);
    }

    [Fact]
    public async Task GivenTheHostStopsBeforeItHasStarted_WhenStopped_ThenNothingRuns()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4));
        await harness.Service.StartAsync(CancellationToken.None);

        await harness.Service.StopAsync(CancellationToken.None);

        // .NET 10 and later start ExecuteAsync on the thread pool, so a stop this early may cancel it before it runs.
        harness.Service.ExecuteTask!.IsCompleted.ShouldBeTrue();
        harness.Runs.ShouldBeEmpty();
        harness.ServiceLogs().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenNoEnabledTenant_WhenTheHostStartsAndStops_ThenNothingRunsOrIsLogged()
    {
        await using var harness = new FhirSyncJobHarness(FhirSyncJobHarness.Tenant(4, enabled: false));
        await harness.Service.StartAsync(CancellationToken.None);
        harness.SignalStarted();

        await harness.Service.StopAsync(CancellationToken.None);

        // .NET 10 and later start ExecuteAsync on the thread pool, so a stop this early may cancel it before it runs.
        harness.Service.ExecuteTask!.IsCompleted.ShouldBeTrue();
        harness.Runs.ShouldBeEmpty();
        harness.Logs.Entries.ShouldBeEmpty();
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current = Volatile.Read(ref target);
        while (value > current && Interlocked.CompareExchange(ref target, value, current) != current)
        {
            current = Volatile.Read(ref target);
        }
    }

    private sealed class FakeDbException(string message) : DbException(message);
}
