// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.Metrics;
using System.Globalization;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using NSubstitute;
using static Ignixa.OpenEhr.Application.Tests.FhirSync.FhirSyncRunHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

public sealed class RunFhirSyncHandlerTests : IAsyncLifetime, IDisposable
{
    private static readonly SubjectKey PatientOne = new(Base, "p1");

    private readonly FhirSyncRunHarness _harness = new();

    public Task InitializeAsync() => _harness.BootstrapAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenAWindowOfThreePages_WhenRun_ThenEveryEntryIsCommittedForItsPatientAndTheCheckpointAdvancesToTheWindowsEnd()
    {
        FhirSyncWindow window = await _harness.NextWindowAsync();
        await _harness.ServeHistoryAsync(
            [Upsert(Observation("bp-1", "1"))],
            [Upsert(Observation("bp-2", "1", minutes: 1))],
            [Upsert(Observation("bp-3", "1", minutes: 2))]);
        _harness.ServePatient("p1");

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldBe(new FhirSyncRunView(Tenant, FhirSyncRunOutcome.Completed, window, 3, FhirSyncCounts.None with { Committed = 3 }, true, null));
        (await CheckpointAsync()).ShouldBe(window.End);
        Guid ehrId = (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldNotBeNull();
        foreach (string id in (string[])["bp-1", "bp-2", "bp-3"])
        {
            (await ReceiptAsync(id, "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
            (await AssociationAsync(id)).ShouldNotBeNull().EhrId.ShouldBe(ehrId);
        }
    }

    [Fact]
    public async Task GivenAWindowAlreadyCommitted_WhenItsEntriesAreReadAgainByTheOverlappingRun_ThenAllAreReplayedWithoutANewVersionOrPatientRead()
    {
        FhirSyncWindow firstWindow = await _harness.NextWindowAsync();
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        FhirSyncWindow overlapping = await _harness.NextWindowAsync();
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.Source.ClearRequested();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        // The entry is inside both windows (in the overlap), and the walker keeps only entries inside the window it reads,
        // so the replay is the re-read of an in-window entry.
        overlapping.Start.ShouldBeLessThan(firstWindow.End);
        Updated.ShouldBeInRange(overlapping.Start, firstWindow.End.AddTicks(-1));
        Updated.ShouldBeGreaterThanOrEqualTo(firstWindow.Start);
        view.Window.ShouldBe(overlapping);
        view.Counts.ShouldBe(FhirSyncCounts.None with { Replayed = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        _harness.Source.Requested.ShouldNotContain(uri => uri.Contains("/Patient/", StringComparison.Ordinal));
        (await VersionsAsync("bp")).Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenANewVersionOfACommittedResource_WhenRun_ThenItsCompositionIsUpdated()
    {
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        await _harness.RunAsync();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2", minutes: 2))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Updated = 1 });
        IReadOnlyList<VersionRecord> versions = await VersionsAsync("bp");
        versions.Count.ShouldBe(2);
        versions[1].Data.ShouldBeOfType<Composition>().FeederAudit!.OriginatingSystemItemIds![0].Id.ShouldBe("Observation/bp/_history/2");
    }

    [Fact]
    public async Task GivenTwoVersionsOfAResourceNewestFirstAcrossPages_WhenRun_ThenTheOlderIsCommittedFirstAndTheNewerIsTheLatest()
    {
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2", minutes: 2))], [Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Updated = 1 });
        (await VersionsAsync("bp"))[^1].Data.ShouldBeOfType<Composition>().FeederAudit!.OriginatingSystemItemIds![0].Id
            .ShouldBe("Observation/bp/_history/2");
    }

    [Fact]
    public async Task GivenDeleteModeAndADeletionOfAnAssociatedResource_WhenRun_ThenItsCompositionIsDeletedWithTheDeletionsReceipt()
    {
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        await _harness.RunAsync();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "2")]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Deleted = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        IReadOnlyList<VersionRecord> versions = await VersionsAsync("bp");
        versions.Count.ShouldBe(2);
        versions[1].IsDeleted.ShouldBeTrue();
        (await ReceiptAsync("bp", "2")).ShouldNotBeNull().ShouldSatisfyAllConditions(
            r => r.State.ShouldBe(ReceiptState.Committed),
            r => r.ContributionUid.ShouldBe(versions[1].ContributionUid));
    }

    [Fact]
    public async Task GivenDeleteModeAndTheCompositionsEhrRelinkedToAnotherPatientOfTheSource_WhenTheDeletionIsRun_ThenTheCompositionStaysAndTheEntryFails()
    {
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        await _harness.RunAsync();
        await _harness.RelinkAsync(from: "p1", to: "p2");
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "2")]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        await ShouldHaveRefusedTheDeletionAsync(view);
    }

    [Fact]
    public async Task GivenDeleteModeAndTheEhrRelinkedToAnotherPatientBetweenTheDeletionsReadAndItsCommit_WhenTheDeletionIsRetried_ThenTheCompositionStaysAndTheEntryFails()
    {
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        await _harness.RunAsync();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "2")]);
        int relinks = 0;
        var relinking = new InterleavingUnitOfWork(_harness.Store, async () =>
        {
            // Once, before the first attempt's commit: the store refuses it, and the retry reads the EHR linked to p2.
            if (relinks++ == 0)
            {
                await _harness.RelinkAsync(from: "p1", to: "p2");
            }
        });

        FhirSyncRunView view = (await _harness.Handler(unitOfWork: relinking).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        await ShouldHaveRefusedTheDeletionAsync(view);
        relinks.ShouldBe(1);
    }

    [Fact]
    public async Task GivenDeleteModeAndTheEhrRelinkedAndTheCompositionRecommittedForTheNewPatientBeforeTheDeletionsCommit_WhenTheDeletionIsRetried_ThenTheCompositionStaysAndTheEntryFails()
    {
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        await _harness.RunAsync();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "2")]);
        int interleaved = 0;
        var relinking = new InterleavingUnitOfWork(_harness.Store, async () =>
        {
            // Once, before the first attempt's commit (planned for p1): the EHR is relinked to p2 and $commit updates the
            // same composition for p2, so its latest FEEDER_AUDIT names p2 too. The store refuses the first attempt; the
            // retry must not adopt p2.
            if (interleaved++ == 0)
            {
                await _harness.RelinkAsync(from: "p1", to: "p2");
                (await _harness.CommitAsync(Observation("bp", "3", patient: "p2"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
            }
        });

        FhirSyncRunView view = (await _harness.Handler(unitOfWork: relinking).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        IReadOnlyList<VersionRecord> versions = await VersionsAsync("bp");
        versions.Count.ShouldBe(2);
        versions[^1].IsDeleted.ShouldBeFalse();
        versions[^1].Data.ShouldBeOfType<Composition>().FeederAudit!.OriginatingSystemItemIds![0].Id.ShouldBe("Observation/bp/_history/3");
        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("bp", "2")).ShouldBe(new SourceReceipt(Key("bp", "2"), ReceiptState.Pending, 1, RunFhirSyncHandler.PatientRelinkedError, null));
        interleaved.ShouldBe(1);
    }

    [Fact]
    public async Task GivenADeletionOvertakenByAnUpdateForTheSamePatient_WhenRetriedAcrossRuns_ThenTheNewerCompositionStaysUntilAndAfterSupersession()
    {
        const string Overtaken = "The deleted FHIR resource's composition got a newer version after the deletion was planned.";
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        DateTimeOffset checkpoint = (await _harness.RunAsync()).Value.Window.End;
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        string deletion = Delete("Observation", "bp", "2");
        string newer = Observation("bp", "3", minutes: 4);
        DateTimeOffset newerTime = Updated.AddMinutes(4);
        await _harness.ServeHistoryAsync([deletion]);
        int interleaved = 0;
        var updating = new InterleavingUnitOfWork(_harness.Store, async () =>
        {
            // Once, before the first attempt's commit (planned against v1's composition): $commit updates the composition
            // with v3 for the same Patient, and v3 is not in this walk, so nothing supersedes the deletion. The store
            // refuses the first attempt as stale; the retry must not delete v3's composition.
            if (interleaved++ == 0)
            {
                (await _harness.CommitAsync(newer)).Outcome.ShouldBe(CommitFhirOutcome.Updated);
            }
        });

        FhirSyncRunView view = (await _harness.Handler(unitOfWork: updating).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        IReadOnlyList<VersionRecord> versions = await VersionsAsync("bp");
        versions.Count.ShouldBe(2);
        versions[^1].IsDeleted.ShouldBeFalse();
        versions[^1].Data.ShouldBeOfType<Composition>().FeederAudit!.OriginatingSystemItemIds![0].Id.ShouldBe("Observation/bp/_history/3");
        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        view.Window.End.ShouldBeLessThan(newerTime);
        newerTime.ShouldBeLessThan(_harness.Time.GetUtcNow());
        (await ReceiptAsync("bp", "2")).ShouldBe(new SourceReceipt(Key("bp", "2"), ReceiptState.Pending, 1, Overtaken, null));
        interleaved.ShouldBe(1);

        // v3 is still inside the skew. A fresh run must not plan the pending deletion against it.
        _harness.Time.Advance(TimeSpan.FromSeconds(10));
        await _harness.ServeHistoryAsync([deletion]);

        FhirSyncRunView next = (await _harness.RunAsync()).Value;

        next.Window.End.ShouldBeLessThan(newerTime);
        (await VersionsAsync("bp"))[^1].IsDeleted.ShouldBeFalse();
        next.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        next.CheckpointAdvanced.ShouldBeFalse();
        (await CheckpointAsync()).ShouldBe(checkpoint);
        var pending = new SourceReceipt(Key("bp", "2"), ReceiptState.Pending, 2, Overtaken, null);
        (await ReceiptAsync("bp", "2")).ShouldBe(pending);

        // Now v3 is in the walk: its committed receipt supersedes the deletion before a third attempt would poison it.
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([deletion, Upsert(newer)]);

        FhirSyncRunView last = (await _harness.RunAsync()).Value;

        last.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1, Replayed = 1 });
        last.CheckpointAdvanced.ShouldBeTrue();
        (await CheckpointAsync()).ShouldBe(last.Window.End);
        (await ReceiptAsync("bp", "2")).ShouldBe(pending);
        (await VersionsAsync("bp"))[^1].Uid.Value.ShouldBe(versions[^1].Uid.Value);
    }

    [Fact]
    public async Task GivenAPendingDeletionRefusedForARelink_WhenTheOriginalPatientLinkIsRestored_ThenTheNextRunDeletesTheComposition()
    {
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.CommitAsync(Observation("bp", "1"));
        await _harness.RelinkAsync(from: "p1", to: "p2");
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "2")]);
        await ShouldHaveRefusedTheDeletionAsync((await _harness.RunAsync()).Value);

        await _harness.RelinkAsync(from: "p2", to: "p1");
        FhirSyncRunView next = (await _harness.RunAsync()).Value;

        next.Counts.ShouldBe(FhirSyncCounts.None with { Deleted = 1 });
        next.CheckpointAdvanced.ShouldBeTrue();
        (await VersionsAsync("bp"))[^1].IsDeleted.ShouldBeTrue();
        (await ReceiptAsync("bp", "2")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenAVersionThatFailsAndANewerVersionOfTheSameResource_WhenRun_ThenTheNewerIsDeferredHoldingTheCheckpointAndTheNextRunAppliesBothInOrder()
    {
        // The Patient read fails once (v1's), then succeeds: without deferral v2 would be committed before v1.
        int patientReads = 0;
        _harness.Source.Serve(new Uri($"{Base}/Patient/p1"), () => patientReads++ == 0
            ? new FhirSourceRead.NotFound()
            : new FhirSourceRead.Succeeded(FhirIntegration.FhirIntegrationHarness.Utf8(Patient("p1"))));
        string[] versions = [Upsert(Observation("bp", "1")), Upsert(Observation("bp", "2", minutes: 1))];
        await _harness.ServeHistoryAsync(versions);

        FhirSyncRunView first = (await _harness.RunAsync()).Value;

        first.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1, Deferred = 1 });
        first.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
        (await AssociationAsync("bp")).ShouldBeNull();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync(versions);

        FhirSyncRunView second = (await _harness.RunAsync()).Value;

        second.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Updated = 1 });
        second.CheckpointAdvanced.ShouldBeTrue();
        (await VersionsAsync("bp"))[^1].Data.ShouldBeOfType<Composition>().FeederAudit!.OriginatingSystemItemIds![0].Id
            .ShouldBe("Observation/bp/_history/2");
    }

    [Fact]
    public async Task GivenAVersionThatFailsForGoodAndANewerVersionOfTheSameResource_WhenRun_ThenTheNewerIsCommitted()
    {
        _harness.Options.MaxAttempts = 1;
        int patientReads = 0;
        _harness.Source.Serve(new Uri($"{Base}/Patient/p1"), () => patientReads++ == 0
            ? new FhirSourceRead.NotFound()
            : new FhirSourceRead.Succeeded(FhirIntegration.FhirIntegrationHarness.Utf8(Patient("p1"))));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1")), Upsert(Observation("bp", "2", minutes: 1))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Poison = 1, Committed = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("bp", "2")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenANewerVersionCommittedByAnEarlierRun_WhenALateOlderVersionIsReadWithItInTheOverlap_ThenTheOlderIsSkippedAndTheNewerStaysTheLatest()
    {
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2", minutes: 1))]);
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1")), Upsert(Observation("bp", "2", minutes: 1))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1, Replayed = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("bp", "1")).ShouldBeNull();
        (await VersionsAsync("bp")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>().FeederAudit!.OriginatingSystemItemIds![0].Id
            .ShouldBe("Observation/bp/_history/2");
    }

    [Fact]
    public async Task GivenDollarCommitCommitsTheNewerVersionAfterTheWalkWhileTheOlderIsBeingApplied_WhenRun_ThenTheOlderIsSkippedAndTheNewerStaysTheLatest()
    {
        // The older version's Patient read is the barrier: the walk is done and the run has decided what to apply, then
        // $commit (a separate writer) commits the newer version before the older one is committed.
        string newer = Observation("bp", "2", minutes: 1);
        int patientReads = 0;
        _harness.Source.ServeAwaiting(new Uri($"{Base}/Patient/p1"), async () =>
        {
            if (patientReads++ == 0)
            {
                (await _harness.CommitAsync(newer)).Outcome.ShouldBe(CommitFhirOutcome.Created);
            }

            return new FhirSourceRead.Succeeded(FhirIntegration.FhirIntegrationHarness.Utf8(Patient("p1")));
        });
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1")), Upsert(newer)]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        patientReads.ShouldBe(1);
        await ShouldHaveSkippedTheOlderVersionAsync(view);
    }

    [Fact]
    public async Task GivenDollarCommitCommitsTheNewerVersionBetweenTheOldersReadAndItsCommit_WhenTheOlderIsReplanned_ThenItIsSkippedAndTheNewerStaysTheLatest()
    {
        // Before the older version's first commit, $commit commits the newer one: the store refuses the older's commit
        // (its preconditions no longer hold), and the replanned attempt must find the newer version committed.
        string newer = Observation("bp", "2", minutes: 1);
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1")), Upsert(newer)]);
        int commits = 0;
        var interleaving = new InterleavingUnitOfWork(_harness.Store, async () =>
        {
            if (commits++ == 0)
            {
                await _harness.CommitAsync(newer);
            }
        });

        FhirSyncRunView view = (await _harness.Handler(unitOfWork: interleaving).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        await ShouldHaveSkippedTheOlderVersionAsync(view);
        commits.ShouldBe(1);
    }

    [Fact]
    public async Task GivenDeleteModeAndADeletionSkippedForWantOfAnAssociationBeforeANewerVersionCreatedOne_WhenBothAreReadAgainInTheOverlap_ThenTheNewerCompositionIsNotDeleted()
    {
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        _harness.ServePatient("p1");
        string[] versions = [Delete("Observation", "bp", "2"), Upsert(Observation("bp", "3", minutes: 2))];
        await _harness.ServeHistoryAsync(versions);
        (await _harness.RunAsync()).Value.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1, Committed = 1 });
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync(versions);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1, Replayed = 1 });
        (await VersionsAsync("bp")).ShouldHaveSingleItem().IsDeleted.ShouldBeFalse();
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenDeleteModeAndADeletionAlreadyApplied_WhenReadAgain_ThenItIsReplayed()
    {
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))], [Delete("Observation", "bp", "2")]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Deleted = 1 });
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "2")]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Replayed = 1 });
        (await VersionsAsync("bp")).Count.ShouldBe(2);
    }

    [Fact]
    public async Task GivenDeleteModeAndADeletionOfAResourceWithoutAnAssociation_WhenRun_ThenItIsSkippedWithNothingRecorded()
    {
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Delete("Observation", "never-committed", "2")]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("never-committed", "2")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenIgnoreModeAndADeletionOfAnAssociatedResource_WhenRun_ThenItIsSkippedAndTheCompositionStays()
    {
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        await _harness.RunAsync();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "2")]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        (await VersionsAsync("bp")).ShouldHaveSingleItem().IsDeleted.ShouldBeFalse();
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenResourcesTheTemplateMapsNothingOf_WhenRun_ThenTheyAreSkippedWithoutAPatientReadOrAnythingStored()
    {
        await _harness.ServeHistoryAsync([Upsert(OtherObservation("hr", "1")), Upsert(Patient("p1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 2 });
        view.CheckpointAdvanced.ShouldBeTrue();
        _harness.Source.Requested.Count.ShouldBe(1);
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
        (await ReceiptAsync("hr", "1")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAResourceWhoseOnlyMappedContentComesFromItsPatient_WhenRun_ThenThePatientIsReadAndTheHydratedCompositionIsCommitted()
    {
        await _harness.MapDescriptionFromPatientAsync();
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(ObservationWithoutReadings("po", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1 });
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        Composition composition = (await VersionsAsync("po")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>();
        composition.Content.ShouldNotBeNull().ShouldNotBeEmpty();
        (await ReceiptAsync("po", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenAResourceWhoseContentComesFromItsPatientAndAPatientWithoutIt_WhenRun_ThenItIsSkippedAfterThePatientReadWithNothingStored()
    {
        await _harness.MapDescriptionFromPatientAsync();
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", family: null));
        await _harness.ServeHistoryAsync([Upsert(ObservationWithoutReadings("po", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
        (await ReceiptAsync("po", "1")).ShouldBeNull();
    }

    [Theory]
    [InlineData("https://elsewhere.example.org/r4/Patient/p1")]
    [InlineData("Group/g1")]
    public async Task GivenAResourceWhoseContentComesFromASubjectTheJobDoesNotRead_WhenRun_ThenTheEntryFailsAndHoldsTheCheckpoint(string subject)
    {
        // The probe maps nothing and reports the unresolved reference, so hydration could change it, but the subject is
        // not a Patient of this source and is never read: the entry cannot be decided, so it fails rather than being
        // skipped as unmapped past the checkpoint.
        await _harness.MapDescriptionFromPatientAsync();
        await _harness.ServeHistoryAsync([Upsert(ObservationWithoutReadings("po", "1", subject))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
        _harness.Source.Requested.Count.ShouldBe(1);
        (await ReceiptAsync("po", "1")).ShouldBe(new SourceReceipt(
            Key("po", "1"),
            ReceiptState.Pending,
            1,
            "The FHIR resource's content depends on a subject the sync job does not read from its source.",
            null));
    }

    [Fact]
    public async Task GivenAnEntryWhosePatientTheSourceDoesNotHave_WhenRunUntilItFailsForGood_ThenItHoldsTheCheckpointUntilThenAndIsPoisonAfter()
    {
        _harness.Source.Serve(new Uri($"{Base}/Patient/ghost"), new FhirSourceRead.NotFound());

        // Attempts 1 and 2 of 3: the receipt is pending, so the checkpoint stays and the next run reads the entry again.
        for (int attempt = 1; attempt < 3; attempt++)
        {
            await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1", patient: "ghost"))]);

            FhirSyncRunView pending = (await _harness.RunAsync()).Value;

            pending.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
            pending.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
            (await CheckpointAsync()).ShouldBeNull();
            (await ReceiptAsync("bp", "1")).ShouldBe(new SourceReceipt(Key("bp", "1"), ReceiptState.Pending, attempt, RunFhirSyncHandler.PatientMissingError, null));
            _harness.Time.Advance(TimeSpan.FromMinutes(1));
        }

        // Attempt 3: the receipt fails for good, counted poison, and no longer holds the checkpoint.
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1", patient: "ghost"))]);
        FhirSyncRunView last = (await _harness.RunAsync()).Value;
        last.Counts.ShouldBe(FhirSyncCounts.None with { Poison = 1 });
        last.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("bp", "1"))!.State.ShouldBe(ReceiptState.Failed);

        // A later run that reads it again in the overlap skips it, without reading the Patient or counting a new poison.
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1", patient: "ghost"))]);
        _harness.Source.ClearRequested();
        FhirSyncRunView poison = (await _harness.RunAsync()).Value;
        poison.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        poison.CheckpointAdvanced.ShouldBeTrue();
        _harness.Source.Requested.ShouldHaveSingleItem();

        // The operator finds it in the failed receipts.
        FailedFhirReceiptsView failed = (await new ListFailedFhirReceiptsHandler(_harness.Integration.Settings, _harness.Store)
            .HandleAsync(new ListFailedFhirReceiptsQuery(Tenant, 10, After: null), CancellationToken.None)).Value;
        failed.Receipts.ShouldBe([new FailedFhirReceiptView(Key("bp", "1"), 3, RunFhirSyncHandler.PatientMissingError)]);
    }

    [Fact]
    public async Task GivenAFailingEntryAndAGoodOne_WhenRun_ThenTheGoodOneIsCommittedAndTheRunCompletes()
    {
        _harness.Source.Serve(new Uri($"{Base}/Patient/ghost"), new FhirSourceRead.Gone());
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp-ghost", "1", patient: "ghost")), Upsert(Observation("bp", "1", minutes: 1))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Outcome.ShouldBe(FhirSyncRunOutcome.Completed);
        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Failed = 1 });
        (await ReceiptAsync("bp", "1"))!.State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenAPatientReadThatIsAnotherResource_WhenRun_ThenTheEntryFailsAndNothingIsCommitted()
    {
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", servedId: "p2"));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        (await ReceiptAsync("bp", "1"))!.LastError.ShouldBe(RunFhirSyncHandler.NotThePatientError);
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAPatientReadThatFailsInTheNetwork_WhenRun_ThenTheRunFailsWithTheClientsReasonAndNothingIsRecordedForTheEntry()
    {
        const string Reason = "The FHIR source did not answer within the request timeout.";
        _harness.Source.Serve(new Uri($"{Base}/Patient/p1"), new FhirSourceRead.Failed(Reason));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Failed),
            v => v.Reason.ShouldBe(Reason),
            v => v.CheckpointAdvanced.ShouldBeFalse());
        (await ReceiptAsync("bp", "1")).ShouldBeNull();
        (await CheckpointAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAPageWithMoreEntriesThanThePageSize_WhenRun_ThenTheRunFailsWithTheWalkersReasonAndNothingIsCommitted()
    {
        _harness.Options.PageSize = 1;
        _harness.ServePatient("p1");
        _harness.ServePatient("p2");
        FhirSyncWindow window = await _harness.NextWindowAsync();
        await _harness.ServeHistoryAsync([Upsert(Observation("bp-1", "1")), Upsert(Observation("bp-2", "1", patient: "p2", minutes: 1))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldBe(new FhirSyncRunView(Tenant, FhirSyncRunOutcome.Failed, window, 1, FhirSyncCounts.None, false, FhirHistoryWalker.TooManyEntries));
        (await CheckpointAsync()).ShouldBeNull();
        (await ReceiptAsync("bp-1", "1")).ShouldBeNull();
        _harness.Source.Requested.ShouldNotContain(uri => uri.Contains("/Patient/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GivenANextLinkToAnotherOrigin_WhenRun_ThenTheRunFailsWithTheWalkersReasonAndNothingIsCommitted()
    {
        FhirSyncWindow window = await _harness.NextWindowAsync();
        string first = (await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]))[0];
        _harness.Source.Serve(first, HistoryPage("https://elsewhere.example.org/r4/_history?page=2", Upsert(Observation("bp", "1"))));

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldBe(new FhirSyncRunView(Tenant, FhirSyncRunOutcome.Failed, window, 1, FhirSyncCounts.None, false, FhirHistoryWalker.BadNextLink));
        (await CheckpointAsync()).ShouldBeNull();
        (await ReceiptAsync("bp", "1")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenTheSourceCrashesOnPageTwo_WhenRun_ThenTheExceptionPropagatesWithTheCheckpointUnchangedAndACleanRerunCommitsOnce()
    {
        await _harness.ServeHistoryAsync([Upsert(Observation("bp-1", "1"))], [Upsert(Observation("bp-2", "1", minutes: 1))]);
        _harness.ServePatient("p1");
        _harness.Source.Serve(new Uri(PageUri(2)), () => throw new InvalidOperationException("crash"));

        await Should.ThrowAsync<InvalidOperationException>(() => _harness.RunAsync());

        (await CheckpointAsync()).ShouldBeNull();
        (await ReceiptAsync("bp-1", "1")).ShouldBeNull();
        await _harness.ServeHistoryAsync([Upsert(Observation("bp-1", "1"))], [Upsert(Observation("bp-2", "1", minutes: 1))]);
        FhirSyncRunView rerun = (await _harness.RunAsync()).Value;
        rerun.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 2 });
        (await VersionsAsync("bp-1")).Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenACrashAfterTheFirstEntryWasCommitted_WhenRerun_ThenTheFirstIsReplayedAndTheSecondCommittedOnce()
    {
        _harness.ServePatient("p1");
        _harness.Source.Serve(new Uri($"{Base}/Patient/p2"), () => throw new InvalidOperationException("crash"));
        string[] page = [Upsert(Observation("bp-1", "1")), Upsert(Observation("bp-2", "1", patient: "p2", minutes: 1))];
        await _harness.ServeHistoryAsync(page);

        await Should.ThrowAsync<InvalidOperationException>(() => _harness.RunAsync());

        (await CheckpointAsync()).ShouldBeNull();
        (await ReceiptAsync("bp-1", "1"))!.State.ShouldBe(ReceiptState.Committed);
        _harness.ServePatient("p2");
        await _harness.ServeHistoryAsync(page);
        FhirSyncRunView rerun = (await _harness.RunAsync()).Value;
        rerun.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Replayed = 1 });
        rerun.CheckpointAdvanced.ShouldBeTrue();
        (await VersionsAsync("bp-1")).Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenAnotherRunAdvancesTheCheckpointDuringThisRun_WhenThisRunEnds_ThenItDoesNotAdvanceItAndSaysWhy()
    {
        DateTimeOffset theirs = Updated.AddDays(1);
        string first = (await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]))[0];
        string page = HistoryPage(null, Upsert(Observation("bp", "1")));
        _harness.Source.Serve(new Uri(first), () =>
        {
            // The in-memory store completes synchronously.
            _harness.Store.TryAdvanceCheckpointAsync(Tenant, Base, null, theirs, CancellationToken.None).GetAwaiter().GetResult().ShouldBeTrue();
            return new FhirSourceRead.Succeeded(FhirIntegration.FhirIntegrationHarness.Utf8(page));
        });
        _harness.ServePatient("p1");

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Completed),
            v => v.Counts.Committed.ShouldBe(1),
            v => v.CheckpointAdvanced.ShouldBeFalse(),
            v => v.Reason.ShouldBe(RunFhirSyncHandler.CheckpointMoved));
        (await CheckpointAsync()).ShouldBe(theirs);
    }

    [Fact]
    public async Task GivenTwoRunsOfTheSameWindowAtOnce_WhenBothCommitTheSameVersion_ThenItIsCommittedOnceAndOnlyOneAdvancesTheCheckpoint()
    {
        FhirSyncWindow window = await _harness.NextWindowAsync();
        string first = (await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]))[0];
        string page = HistoryPage(null, Upsert(Observation("bp", "1")));

        // Both runs read the checkpoint and the page before either goes on, and both read the receipt (none yet) before
        // either commits: they race on the commit and then on the checkpoint.
        _harness.Source.ServeAwaiting(new Uri(first), Barrier(2, page));
        _harness.Source.ServeAwaiting(new Uri($"{Base}/Patient/p1"), Barrier(2, Patient("p1")));

        FhirSyncRunView[] views = await Task.WhenAll(
            Task.Run(async () => (await _harness.RunAsync()).Value),
            Task.Run(async () => (await _harness.RunAsync()).Value));

        views.ShouldAllBe(v => v.Outcome == FhirSyncRunOutcome.Completed && v.Window == window);
        views.Select(v => v.Counts).OrderBy(c => c.Committed).ShouldBe(
            [FhirSyncCounts.None with { Replayed = 1 }, FhirSyncCounts.None with { Committed = 1 }]);
        views.Select(v => (v.CheckpointAdvanced, v.Reason)).OrderBy(v => v.CheckpointAdvanced).ShouldBe(
            [(false, RunFhirSyncHandler.CheckpointMoved), (true, null)]);
        (await VersionsAsync("bp")).ShouldHaveSingleItem();
        (await ReceiptAsync("bp", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
        (await CheckpointAsync()).ShouldBe(window.End);
    }

    [Fact]
    public async Task GivenARunThatOutlivesItsRunTimeout_WhenRun_ThenTheRunFailsWithTheTimeoutAndTheCheckpointStays()
    {
        _harness.Options.RequestTimeout = TimeSpan.FromMilliseconds(50);
        _harness.Options.RunTimeout = TimeSpan.FromMilliseconds(50);
        string[] uris = await _harness.ServeHistoryAsync([Upsert(Observation("bp-1", "1"))], [Upsert(Observation("bp-2", "1"))]);
        string first = HistoryPage(uris[1], Upsert(Observation("bp-1", "1")));
        _harness.Source.Serve(new Uri(uris[0]), () =>
        {
            // The source is slow: the run's deadline passes before the next page is requested.
            Thread.Sleep(TimeSpan.FromMilliseconds(500));
            return new FhirSourceRead.Succeeded(FhirIntegration.FhirIntegrationHarness.Utf8(first));
        });

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Failed),
            v => v.Reason.ShouldBe(RunFhirSyncHandler.RunTimedOut),
            v => v.CheckpointAdvanced.ShouldBeFalse());
        (await CheckpointAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task GivenTheCallerCancels_WhenRun_ThenTheCancellationPropagates()
    {
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(
            () => _harness.Handler().HandleAsync(new RunFhirSyncCommand(Tenant), canceled.Token));

        (await CheckpointAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAWindowThatHoldsNoInstantYet_WhenRun_ThenNothingIsReadAndTheCheckpointStaysUnset()
    {
        _harness.Options.InitialStart = _harness.Time.GetUtcNow();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Completed),
            v => v.Counts.ShouldBe(FhirSyncCounts.None),
            v => v.PagesRead.ShouldBe(0),
            v => v.CheckpointAdvanced.ShouldBeFalse(),
            v => v.Reason.ShouldBe(RunFhirSyncHandler.EmptyWindow));
        _harness.Source.Requested.ShouldBeEmpty();
        (await CheckpointAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAUnitOfWorkThatDoesNotEnforceTheCommitPreconditions_WhenRun_ThenRefusedBeforeAnyRead()
    {
        IOpenEhrUnitOfWork unsafeUnitOfWork = Substitute.For<IOpenEhrUnitOfWork>();

        OpenEhrResult<FhirSyncRunView> result = await _harness.Handler(unitOfWork: unsafeUnitOfWork)
            .HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("This server's storage cannot run the FHIR sync job safely."));
        _harness.Source.Requested.ShouldBeEmpty();
        await unsafeUnitOfWork.DidNotReceiveWithAnyArgs().CommitAsync(default, null!, null, default);
    }

    [Fact]
    public async Task GivenAnIngestionStoreWithoutTheCheckpointPort_WhenRun_ThenRefusedBeforeAnyRead()
    {
        IIngestionStore ingestion = Substitute.For<IIngestionStore>();

        OpenEhrResult<FhirSyncRunView> result = await _harness.Handler(ingestion: ingestion)
            .HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("This server's storage cannot run the FHIR sync job safely."));
        _harness.Source.Requested.ShouldBeEmpty();
        ingestion.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenADisabledTenant_WhenRun_ThenNotSupportedBeforeAnyRead()
    {
        _harness.Options.Enabled = false;

        OpenEhrResult<FhirSyncRunView> result = await _harness.RunAsync();

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported(RunFhirSyncHandler.NotEnabled));
        _harness.Source.Requested.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATenantWithoutASyncConfiguration_WhenRun_ThenNotSupported()
    {
        OpenEhrResult<FhirSyncRunView> result = await _harness.RunAsync(new TenantId(FhirSyncTestSettings.NotIntegratedTenant));

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported(RunFhirSyncHandler.NotEnabled));
    }

    [Fact]
    public async Task GivenASyncTemplateTheTenantsEngineDoesNotMapTo_WhenRun_ThenInvalidBeforeAnyRead()
    {
        _harness.Options.TemplateId = "Not A Template";

        OpenEhrResult<FhirSyncRunView> result = await _harness.RunAsync();

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The templateId is not a template this tenant's FHIR Connect mappings convert to."]);
        _harness.Source.Requested.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenEntriesOfSeveralOutcomes_WhenRun_ThenEachIsCountedOnTheMeterWithTheTenantAndTheRunDurationIsRecorded()
    {
        List<(string Instrument, double Value, Dictionary<string, object?> Tags)> measurements = [];
        using MeterListener listener = Listen(measurements);
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1")), Upsert(OtherObservation("hr", "1"))]);

        await _harness.RunAsync();

        measurements.Where(m => m.Instrument == "fhir_sync.items")
            .Select(m => (m.Value, Outcome: m.Tags["outcome"], Tenant: m.Tags["tenant"], m.Tags.Count))
            .OrderBy(m => (string)m.Outcome!, StringComparer.Ordinal)
            .ShouldBe([(1d, (object?)"committed", (object?)3, 2), (1d, "skipped", 3, 2)]);
        (double seconds, Dictionary<string, object?> runTags) = measurements.Where(m => m.Instrument == "fhir_sync.run.duration")
            .Select(m => (m.Value, m.Tags))
            .ShouldHaveSingleItem();
        seconds.ShouldBeGreaterThanOrEqualTo(0);
        runTags.ShouldBe(new Dictionary<string, object?> { ["tenant"] = 3 });
    }

    [Fact]
    public async Task GivenAnEntryWhoseReceiptFailsForGood_WhenRunAndReadAgainByLaterRuns_ThenPoisonIsCountedOnceOnTheAttemptThatFailedItAndNotAgain()
    {
        List<(string Instrument, double Value, Dictionary<string, object?> Tags)> measurements = [];
        using MeterListener listener = Listen(measurements);
        _harness.Source.Serve(new Uri($"{Base}/Patient/ghost"), new FhirSourceRead.NotFound());
        List<FhirSyncCounts> counts = [];

        // Attempts 1 to 3 (MaxAttempts): the third makes the receipt Failed; a fourth run reads it again in the overlap.
        for (int run = 1; run <= 4; run++)
        {
            await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1", patient: "ghost"))]);
            counts.Add((await _harness.RunAsync()).Value.Counts);
            _harness.Time.Advance(TimeSpan.FromMinutes(1));
        }

        counts.ShouldBe(
        [
            FhirSyncCounts.None with { Failed = 1 },
            FhirSyncCounts.None with { Failed = 1 },
            FhirSyncCounts.None with { Poison = 1 },
            FhirSyncCounts.None with { Skipped = 1 },
        ]);
        measurements.Where(m => m.Instrument == "fhir_sync.items").Select(m => (string)m.Tags["outcome"]!)
            .ShouldBe(["failed", "failed", "poison", "skipped"]);
    }

    [Fact]
    public async Task GivenDollarCommitCommitsTheSameVersionWhileTheRunWaitsOnItsFailingPatientRead_WhenTheFailureIsRecorded_ThenItIsCountedReplayedNotPoison()
    {
        List<(string Instrument, double Value, Dictionary<string, object?> Tags)> measurements = [];
        using MeterListener listener = Listen(measurements);
        string version = Observation("bp", "1", patient: "ghost");
        _harness.Source.ServeAwaiting(new Uri($"{Base}/Patient/ghost"), async () =>
        {
            // While the run waits on the Patient read (which then 404s), $commit commits the same source version: the
            // store keeps the committed receipt when the run records its failure.
            await _harness.CommitAsync(version);
            return new FhirSourceRead.NotFound();
        });
        await _harness.ServeHistoryAsync([Upsert(version)]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Replayed = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        measurements.Where(m => m.Instrument == "fhir_sync.items").Select(m => (string)m.Tags["outcome"]!).ShouldBe(["replayed"]);
        (await ReceiptAsync("bp", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenAWalkOfTwoThousandVersionsOfOneResourceWhoseNewestIsCommitted_WhenRun_ThenEveryOlderVersionIsSupersededWithOneReceiptReadEach()
    {
        const int Count = 2_000;
        _harness.Options.PageSize = 1_000;
        string[] versions = [.. Enumerable.Range(1, Count).Select(v => Upsert(Observation("bp", v.ToString(CultureInfo.InvariantCulture))))];
        (await _harness.CommitAsync(Observation("bp", "2000"))).Outcome.ShouldBe(CommitFhirOutcome.Created);
        await _harness.ServeHistoryAsync(versions[..1_000], versions[1_000..]);
        var counting = new CountingIngestionStore(_harness.Store);

        FhirSyncRunView view = (await _harness.Handler(ingestion: counting).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = Count - 1, Replayed = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();

        // Each entry's own receipt, and the newest version's once: its committed answer serves every older version.
        counting.ReceiptReads.ShouldBe(Count + 1);
        (await VersionsAsync("bp")).ShouldHaveSingleItem();
    }

    private static SourceVersionKey Key(string id, string version) => new(new SourceResourceKey(Base, "Observation", id), version);

    // An answer that waits until `parties` requests are waiting for it, then gives each the JSON (or fails the test after
    // ten seconds, when a party never arrives).
    private static Func<Task<FhirSourceRead>> Barrier(int parties, string json)
    {
        int arrived = 0;
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return async () =>
        {
            if (Interlocked.Increment(ref arrived) == parties)
            {
                all.SetResult();
            }

            await all.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return new FhirSourceRead.Succeeded(FhirIntegration.FhirIntegrationHarness.Utf8(json));
        };
    }

    // The older version bp/1 was skipped as superseded by bp/2, which $commit committed during the run: nothing of bp/1
    // is recorded, bp/2 is replayed, and bp/2 is the composition's only and latest version.
    private async Task ShouldHaveSkippedTheOlderVersionAsync(FhirSyncRunView view)
    {
        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1, Replayed = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("bp", "1")).ShouldBeNull();
        (await VersionsAsync("bp")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>().FeederAudit!.OriginatingSystemItemIds![0].Id
            .ShouldBe("Observation/bp/_history/2");
    }

    // A deletion refused because its composition's EHR is no longer its Patient's: nothing deleted, the entry failed and
    // pending (so the checkpoint stays), with the fixed text.
    private async Task ShouldHaveRefusedTheDeletionAsync(FhirSyncRunView view)
    {
        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        (await VersionsAsync("bp")).ShouldHaveSingleItem().IsDeleted.ShouldBeFalse();
        (await ReceiptAsync("bp", "2")).ShouldBe(new SourceReceipt(
            Key("bp", "2"),
            ReceiptState.Pending,
            1,
            "The deleted FHIR resource's EHR is no longer linked to the Patient its composition was committed for.",
            null));
    }

    // Listens to this harness's meter alone, copying every measurement with its tags into measurements.
    private MeterListener Listen(List<(string Instrument, double Value, Dictionary<string, object?> Tags)> measurements)
    {
        var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (ReferenceEquals(instrument.Meter, _harness.Metrics.Meter))
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Record(instrument, value, tags));
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Record(instrument, value, tags));
        listener.Start();
        return listener;

        void Record(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            Dictionary<string, object?> copy = [];
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                copy[tag.Key] = tag.Value;
            }

            lock (measurements)
            {
                measurements.Add((instrument.Name, value, copy));
            }
        }
    }

    private Task<DateTimeOffset?> CheckpointAsync() => _harness.Store.GetCheckpointAsync(Tenant, Base, CancellationToken.None);

    private Task<SourceReceipt?> ReceiptAsync(string id, string version) =>
        _harness.Store.GetReceiptAsync(Tenant, Key(id, version), CancellationToken.None);

    private Task<SourceAssociation?> AssociationAsync(string id) =>
        _harness.Store.GetAssociationAsync(Tenant, new SourceResourceKey(Base, "Observation", id), CancellationToken.None);

    private async Task<IReadOnlyList<VersionRecord>> VersionsAsync(string id)
    {
        SourceAssociation association = (await AssociationAsync(id)).ShouldNotBeNull();
        return await _harness.Store.GetVersionsAsync(Tenant, association.EhrId, association.VersionedObjectUid, CancellationToken.None);
    }

    // The in-memory store's ingestion and checkpoint ports, counting receipt reads.
    private sealed class CountingIngestionStore(InMemoryOpenEhrStore inner) : IIngestionStore, IIngestionCheckpointStore
    {
        private int _receiptReads;

        public int ReceiptReads => Volatile.Read(ref _receiptReads);

        public Task<SourceReceipt?> GetReceiptAsync(TenantId tenantId, SourceVersionKey key, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _receiptReads);
            return inner.GetReceiptAsync(tenantId, key, cancellationToken);
        }

        public Task<SourceReceipt> RecordFailureAsync(
            TenantId tenantId, SourceVersionKey key, string errorMessage, int maxAttempts, CancellationToken cancellationToken) =>
            inner.RecordFailureAsync(tenantId, key, errorMessage, maxAttempts, cancellationToken);

        public Task<SourceAssociation?> GetAssociationAsync(TenantId tenantId, SourceResourceKey key, CancellationToken cancellationToken) =>
            inner.GetAssociationAsync(tenantId, key, cancellationToken);

        public Task<DateTimeOffset?> GetCheckpointAsync(TenantId tenantId, string sourceEndpoint, CancellationToken cancellationToken) =>
            inner.GetCheckpointAsync(tenantId, sourceEndpoint, cancellationToken);

        public Task<bool> TryAdvanceCheckpointAsync(
            TenantId tenantId, string sourceEndpoint, DateTimeOffset? expected, DateTimeOffset nextCheckpoint, CancellationToken cancellationToken) =>
            inner.TryAdvanceCheckpointAsync(tenantId, sourceEndpoint, expected, nextCheckpoint, cancellationToken);
    }
}
