// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using NSubstitute;
using static Ignixa.OpenEhr.Application.Tests.FhirSync.FhirSyncRunHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

public sealed class RunFhirSyncHandlerTests : IAsyncLifetime, IDisposable
{
    // The receipt texts the README documents, as literals (a change to a handler constant must fail these tests).
    private const string RefusedText = "The FHIR resource version was refused: not admitted, no Patient of this source, or not conformant to the template.";
    private const string PatientNotAdmittedText = "The FHIR Connect engine did not admit the FHIR source's Patient.";

    // The FHIR Connect engine's cap on a source's UTF-8 bytes as written compactly (SourceLimits.MaxSourceBytes, internal
    // to Core): a source past it is refused whole as a limit (input-limit).
    private const int EngineCompactInputBytes = 4 * 1024 * 1024;

    // A Patient p1 whose meta carries a security label: the engine withholds it, alone and in a Bundle.
    private const string SecurityLabelledPatient =
        """{"resourceType":"Patient","id":"p1","meta":{"versionId":"1","security":[{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"R"}]},"name":[{"family":"A"}]}""";

    private static readonly SubjectKey PatientOne = new(Base, "p1");

    // Only bounds a wait that the test's own steps make finish; a wall-clock guard against a hang, never what is tested.
    private static readonly TimeSpan HangGuard = TimeSpan.FromSeconds(10);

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

        view.ShouldBe(new FhirSyncRunView(Tenant, FhirSyncRunOutcome.Completed, window, 3, FhirSyncCounts.None with { Committed = 3, Lossy = 3 }, true, null)
        {
            IssueCategories = FhirSyncIssueCategories.None.Add(FhirConnectIssueCategory.Configuration, 12).Add(FhirConnectIssueCategory.SourceData, 30),
        });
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

        view.Counts.ShouldBe(FhirSyncCounts.None with { Updated = 1, Lossy = 1 });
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

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Updated = 1, Lossy = 2 });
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
    public async Task GivenAnEntryWhoseFullUrlIsAnotherServers_WhenRun_ThenTheItemFailsWithNothingCommittedAndTheRunCompletes()
    {
        // Kite ITEM1.
        await _harness.ServeHistoryAsync([WithFullUrl(Upsert(Observation("bp", "1")), "https://other.example/fhir/Observation/bp")]);
        _harness.ServePatient("p1");

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Completed),
            v => v.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 }),
            v => v.CheckpointAdvanced.ShouldBeTrue(),
            v => v.Reason.ShouldBeNull(),
            v => v.ForeignEntryError.ShouldBe("The history entry's fullUrl is not the FHIR source's URL of its resource."));
        (await ReceiptAsync("bp", "1")).ShouldBeNull();
        (await AssociationAsync("bp")).ShouldBeNull();
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
        _harness.Source.Requested.ShouldNotContain(uri => uri.Contains("/Patient/", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("https://fhir.example.org/r4/Observation/bp/")]
    [InlineData("https://fhir.example.org/r4/Observation/other")]
    [InlineData("https://fhir.example.org/r4/Observation/bp/_history/2")]
    [InlineData("https://fhir.example.org/r4/Patient/bp")]
    [InlineData("https://FHIR.example.org/r4/Observation/bp")]
    [InlineData("https://fhir.example.org/r4/./Observation/bp")]
    [InlineData("Observation/other")]
    [InlineData("Patient/bp")]
    [InlineData("Observation/bp/_history/2")]
    [InlineData("/Observation/bp")]
    [InlineData("urn:uuid:00000000-0000-0000-0000-0000000000e0")]
    [InlineData("urn:uuid:5c5f3c3e-6bde-4b4a-9f39-8a2d7a8f7b10")]
    [InlineData("")]
    public async Task GivenAnEntryWhoseFullUrlIsNotExactlyTheSourcesUrlOfItsResource_WhenRun_ThenTheItemFailsAndNothingIsCommitted(string fullUrl)
    {
        await _harness.ServeHistoryAsync([WithFullUrl(Upsert(Observation("bp", "1")), fullUrl)]);
        _harness.ServePatient("p1");

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.ForeignEntryError.ShouldBe("The history entry's fullUrl is not the FHIR source's URL of its resource.");
        (await ReceiptAsync("bp", "1")).ShouldBeNull();
        (await AssociationAsync("bp")).ShouldBeNull();
    }

    [Theory]
    [InlineData("https://fhir.example.org/r4/Observation/bp")]
    [InlineData("https://fhir.example.org/r4/Observation/bp/_history/1")]
    [InlineData("Observation/bp")]
    [InlineData("Observation/bp/_history/1")]
    public async Task GivenAnEntryWhoseFullUrlIsExactlyTheSourcesUrlOfItsResourceOrVersion_WhenRun_ThenItIsCommitted(string fullUrl)
    {
        await _harness.ServeHistoryAsync([WithFullUrl(Upsert(Observation("bp", "1")), fullUrl)]);
        _harness.ServePatient("p1");

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Lossy = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("bp", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenDeleteModeAndIgnixaFhirsHistoryEntriesWithTheirRelativeFullUrl_WhenRun_ThenTheVersionIsCommittedAndTheDeletionApplied()
    {
        // The entry shape Ignixa FHIR writes: fullUrl "{Type}/{id}" (relative, version-agnostic), the request, and a
        // response with status, lastModified (round-trip format) and a weak etag.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([IgnixaEntry(Upsert(Observation("bp", "1")), "PUT", "200", "1", Updated)]);

        FhirSyncRunView created = (await _harness.RunAsync()).Value;

        created.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Lossy = 1 });
        created.CheckpointAdvanced.ShouldBeTrue();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([IgnixaEntry(Delete("Observation", "bp", "2"), "DELETE", "204", "2", Updated.AddMinutes(1))]);

        FhirSyncRunView deleted = (await _harness.RunAsync()).Value;

        deleted.Counts.ShouldBe(FhirSyncCounts.None with { Deleted = 1 });
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "DELETED"]);
    }

    [Fact]
    public async Task GivenDeleteModeAndADeletionWhoseFullUrlIsAnotherServers_WhenRun_ThenTheItemFailsAndTheCompositionStays()
    {
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        await _harness.RunAsync();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([WithFullUrl(Delete("Observation", "bp", "2"), "https://other.example/fhir/Observation/bp")]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.ForeignEntryError.ShouldBe(RunFhirSyncHandler.ForeignFullUrlError);
        (await VersionsAsync("bp")).ShouldHaveSingleItem().IsDeleted.ShouldBeFalse();
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAForeignEntryNamingACommittedVersionWithALaterInstant_WhenRunWithAValidNewerVersion_ThenTheValidVersionIsAppliedAndTheForeignEntryFailsWithoutTouchingTheReceipt()
    {
        // v3 is committed by an earlier run. The window holds the valid v4 (04:03) and another server's entry claiming to
        // be bp v3 at 04:04: as walk evidence its committed receipt would make v4 look superseded. A foreign entry is no
        // evidence, fails as an item (never replayed), and the committed receipt of the real v3 stays as it was.
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "3"))]);
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        SourceReceipt committed = (await ReceiptAsync("bp", "3")).ShouldNotBeNull();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([
            Upsert(Observation("bp", "4", minutes: 1)),
            WithFullUrl(Upsert(Observation("bp", "3", minutes: 2)), "https://other.example/fhir/Observation/bp")]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Updated = 1, Failed = 1, Lossy = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        view.ForeignEntryError.ShouldBe(RunFhirSyncHandler.ForeignFullUrlError);
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/3", "Observation/bp/_history/4"]);
        (await ReceiptAsync("bp", "3")).ShouldBe(committed);
    }

    [Fact]
    public async Task GivenAForeignEntryOfAResource_WhenItFailsAndAValidNewerVersionFollows_ThenTheNewerVersionIsAppliedNotDeferred()
    {
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([
            WithFullUrl(Upsert(Observation("bp", "1")), "https://other.example/fhir/Observation/bp"),
            Upsert(Observation("bp", "2", minutes: 1))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Failed = 1, Lossy = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("bp", "1")).ShouldBeNull();
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/2"]);
    }

    [Fact]
    public async Task GivenOneAttemptAndAForeignEntryAloneClaimingAKey_WhenRunAndThenTheValidVersionArrives_ThenNoReceiptIsWrittenAndTheValidVersionCommits()
    {
        // Kite R24b: another server's entry claiming to be bp v2, alone in run 1 (no valid entry of the key in the walk),
        // must not spend the key's only attempt: run 2 then holds the real bp v2, which must commit, not be skipped as a
        // receipt that failed for good.
        _harness.Options.MaxAttempts = 1;
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([WithFullUrl(Upsert(Observation("bp", "2")), "https://other.example/fhir/Observation/bp")]);

        FhirSyncRunView first = (await _harness.RunAsync()).Value;

        first.ShouldSatisfyAllConditions(
            v => v.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 }),
            v => v.CheckpointAdvanced.ShouldBeTrue(),
            v => v.Reason.ShouldBeNull(),
            v => v.ForeignEntryError.ShouldBe(RunFhirSyncHandler.ForeignFullUrlError));
        (await ReceiptAsync("bp", "2")).ShouldBeNull();

        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2", minutes: 1))]);

        FhirSyncRunView second = (await _harness.RunAsync()).Value;

        second.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Lossy = 1 });
        second.ForeignEntryError.ShouldBeNull();
        (await ReceiptAsync("bp", "2")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/2"]);
    }

    [Fact]
    public async Task GivenAForeignEntrySharingAValidEntrysKeyWithOneAttempt_WhenTheForeignEntrySortsFirst_ThenTheValidEntryCommitsAndTheForeignOneRecordsNothing()
    {
        // The walk holds another server's entry claiming to be bp v2 (04:02, so it is handled first) and the real bp v2
        // (04:03), with one attempt per receipt. The foreign entry must not spend that attempt and fail the receipt for
        // good, which would make the real v2 skipped.
        _harness.Options.MaxAttempts = 1;
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([
            WithFullUrl(Upsert(Observation("bp", "2")), "https://other.example/fhir/Observation/bp"),
            Upsert(Observation("bp", "2", minutes: 1))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Completed),
            v => v.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Failed = 1, Lossy = 1 }),
            v => v.CheckpointAdvanced.ShouldBeTrue(),
            v => v.Reason.ShouldBeNull(),
            v => v.ForeignEntryError.ShouldBe(RunFhirSyncHandler.ForeignFullUrlError));
        (await ReceiptAsync("bp", "2")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/2"]);
    }

    [Fact]
    public async Task GivenAnUnrecordedForeignEntryAndAnUnrelatedEntryThatFailsAndHoldsTheCheckpoint_WhenRun_ThenReasonIsTheCheckpointBlockerAndTheForeignEntryIsReportedSeparately()
    {
        // A foreign entry and its valid sibling share bp v1's key (the foreign one counts failed, recording nothing), and an
        // unrelated entry whose Patient is missing fails and holds the checkpoint: no receipt carries the foreign diagnosis,
        // so the run view must, next to the checkpoint blocker rather than in its place.
        _harness.ServePatient("p1");
        _harness.Source.Serve(new Uri($"{Base}/Patient/ghost"), new FhirSourceRead.NotFound());
        await _harness.ServeHistoryAsync([
            WithFullUrl(Upsert(Observation("bp", "1")), "https://other.example/fhir/Observation/bp"),
            Upsert(Observation("bp", "1", minutes: 1)),
            Upsert(Observation("bp-ghost", "1", patient: "ghost", minutes: 2))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Completed),
            v => v.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Failed = 2, Lossy = 1 }),
            v => v.CheckpointAdvanced.ShouldBeFalse(),
            v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures),
            v => v.ForeignEntryError.ShouldBe(RunFhirSyncHandler.ForeignFullUrlError));
        (await ReceiptAsync("bp", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenIgnoreModeAndADeletionWhoseFullUrlIsAnotherServers_WhenRun_ThenTheItemFailsRatherThanBeingSkipped()
    {
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        await _harness.RunAsync();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([WithFullUrl(Delete("Observation", "bp", "2"), "https://other.example/fhir/Observation/bp")]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        view.ForeignEntryError.ShouldBe(RunFhirSyncHandler.ForeignFullUrlError);
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
        (await VersionsAsync("bp")).ShouldHaveSingleItem().IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenDeleteModeAndADeletionWhoseFullUrlIsTheSourcesUrlOfItsResource_WhenRun_ThenItsCompositionIsDeleted()
    {
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        await _harness.RunAsync();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([WithFullUrl(Delete("Observation", "bp", "2"), $"{Base}/Observation/bp")]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Deleted = 1 });
        (await VersionsAsync("bp"))[^1].IsDeleted.ShouldBeTrue();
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
    public async Task GivenDeleteModeAndTheEhrSubjectsSchemeChangedWithTheSameKeyBetweenTheDeletionsChecksAndItsWrite_WhenRun_ThenTheStoreRefusesItAndTheCompositionStays()
    {
        // F163 (C-DOMAIN@2): the store's subject precondition is the whole FHIR Patient link (key, scheme and party type),
        // so an EHR_STATUS change to an "mrn" id with the same namespace and id after the job checked the link refuses the
        // write, and the retry finds the EHR no longer linked to the Patient's FHIR Patient link.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        await _harness.RunAsync();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "2")]);
        int writes = 0;
        var rescheming = new InterleavingUnitOfWork(_harness.Store, async () =>
        {
            if (writes++ == 0)
            {
                await _harness.ChangeSubjectSchemeAsync("p1", "mrn");
            }
        });

        FhirSyncRunView view = (await _harness.Handler(unitOfWork: rescheming).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        await ShouldHaveRefusedTheDeletionAsync(view);
        writes.ShouldBe(1);
    }

    [Fact]
    public async Task GivenTheEhrSubjectsSchemeChangedWithTheSameKeyBetweenTheUpsertsChecksAndItsWrite_WhenRun_ThenTheStoreRefusesItAndTheEntryFailsWithoutANewVersion()
    {
        // F163 (C-DOMAIN@2), as for the deletion: the retry finds the EHR by the Patient's key but not a FHIR Patient link.
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2", minutes: 2))]);
        int writes = 0;
        var rescheming = new InterleavingUnitOfWork(_harness.Store, async () =>
        {
            if (writes++ == 0)
            {
                await _harness.ChangeSubjectSchemeAsync("p1", "mrn");
            }
        });

        FhirSyncRunView view = (await _harness.Handler(unitOfWork: rescheming).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        (await VersionsAsync("bp")).ShouldHaveSingleItem();
        (await ReceiptAsync("bp", "2")).ShouldBe(new SourceReceipt(Key("bp", "2"), ReceiptState.Pending, 1, RunFhirSyncHandler.RefusedError, null));
        writes.ShouldBe(1);
    }

    [Fact]
    public async Task GivenAnEhrLinkThatOscillatesSoTheStoreRefusesEveryDeletionAttemptForTheSubject_WhenTheRetriesRunOut_ThenTheRelinkRefusalStandsAndALaterRunNeverDeletesTheNewPatientsComposition()
    {
        // Before every write the EHR is relinked to p2 (the store answers SubjectLinkMismatch) and after it restored to p1
        // (each replan finds p1 again, so no attempt refuses on its own reads). Running out of attempts on a subject
        // mismatch is the relink refusal, which stands, not generic contention a later run would plan afresh after.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        string deletion = Delete("Observation", "bp", "4");
        await _harness.ServeHistoryAsync([deletion]);
        int writes = 0;
        var oscillating = new InterleavingUnitOfWork(
            _harness.Store,
            async () =>
            {
                writes++;
                await _harness.RelinkAsync(from: "p1", to: "p2");
            },
            () => _harness.RelinkAsync(from: "p2", to: "p1"));

        FhirSyncRunView first = (await _harness.Handler(unitOfWork: oscillating).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        writes.ShouldBe(FhirSourceCommitter.MaxAttempts);
        first.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        first.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(Key("bp", "4"), ReceiptState.Pending, 1, RunFhirSyncHandler.PatientRelinkedError, null));
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1"]);

        // The EHR is now p2's and $commit stores v3 for p2, older than the deletion: the audit and the link agree on p2, so
        // a run that planned afresh would delete p2's composition.
        await _harness.RelinkAsync(from: "p1", to: "p2");
        (await _harness.CommitAsync(Observation("bp", "3", patient: "p2"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([deletion]);

        FhirSyncRunView next = (await _harness.RunAsync()).Value;

        next.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        next.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(Key("bp", "4"), ReceiptState.Pending, 2, RunFhirSyncHandler.PatientRelinkedError, null));
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/3"]);
    }

    [Fact]
    public async Task GivenTheStoreRefusedADeletionAttemptForTheSubjectAndALaterAttemptEndsWithAnotherProblem_WhenTheDeletionFails_ThenTheRelinkRefusalStandsAndALaterRunNeverDeletesTheNewPatientsComposition()
    {
        // Before the first attempt's write the EHR is relinked to p2 (the store answers SubjectLinkMismatch); after it the
        // link is restored to p1 and the EHR locked, so the second attempt plans against p1 and ends NotModifiable. An
        // attempt that observed the relink keeps the relink refusal, which stands, on any later answer but success: a
        // non-standing error would leave a later run to plan afresh against whatever the audit and the link agree on.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        string deletion = Delete("Observation", "bp", "4");
        await _harness.ServeHistoryAsync([deletion]);
        int relinks = 0;
        int locks = 0;
        var interleaving = new InterleavingUnitOfWork(
            _harness.Store,
            async () =>
            {
                if (relinks++ == 0)
                {
                    await _harness.RelinkAsync(from: "p1", to: "p2");
                }
            },
            async () =>
            {
                if (locks++ == 0)
                {
                    await _harness.RelinkAsync(from: "p2", to: "p1");
                    await _harness.SetModifiableAsync("p1", isModifiable: false);
                }
            });

        FhirSyncRunView first = (await _harness.Handler(unitOfWork: interleaving).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        first.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        first.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(Key("bp", "4"), ReceiptState.Pending, 1, RunFhirSyncHandler.PatientRelinkedError, null));
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1"]);

        // The EHR is unlocked and now p2's, and $commit stores v3 for p2, older than the deletion: the audit and the link
        // agree on p2, so a run that planned afresh would delete p2's composition.
        await _harness.SetModifiableAsync("p1", isModifiable: true);
        await _harness.RelinkAsync(from: "p1", to: "p2");
        (await _harness.CommitAsync(Observation("bp", "3", patient: "p2"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([deletion]);

        FhirSyncRunView next = (await _harness.RunAsync()).Value;

        next.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        next.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(Key("bp", "4"), ReceiptState.Pending, 2, RunFhirSyncHandler.PatientRelinkedError, null));
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/3"]);
    }

    [Fact]
    public async Task GivenOneEhrStatusUpdateRelinksAndLocksTheEhrAfterTheDeletionsLinkCheckAndBeforeItsPlan_WhenThePlanIsRefusedAsNotModifiable_ThenTheRelinkRefusalStandsAndALaterRunNeverDeletesTheNewPatientsComposition()
    {
        // The deletion checks the link (p1) and pins p1; right after that read, before planning reads the EHR_STATUS again,
        // one update relinks the EHR to p2 and locks it. Planning answers NotModifiable before the store's atomic subject
        // check could, so the store never refuses the attempt for the subject. A pinned deletion answers no problem without
        // the link re-verified as the pinned Patient's: here it is p2's, so the answer is the relink refusal, which stands.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        string deletion = Delete("Observation", "bp", "4");
        await _harness.ServeHistoryAsync([deletion]);
        var statuses = new InterleavingVersionedObjectStore(_harness.Store);
        bool interleaved = false;
        statuses.AfterNextLatestRead(await _harness.EhrStatusUidAsync("p1"), async () =>
        {
            interleaved = true;
            await _harness.RelinkAndLockAsync(from: "p1", to: "p2");
        });

        FhirSyncRunView first = (await _harness.Handler(versionedObjects: statuses).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        interleaved.ShouldBeTrue();
        first.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        first.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(Key("bp", "4"), ReceiptState.Pending, 1, RunFhirSyncHandler.PatientRelinkedError, null));
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1"]);

        // The EHR is unlocked, still p2's, and $commit stores v3 for p2, older than the deletion: the audit and the link
        // agree on p2, so a run that planned afresh would delete p2's composition.
        await _harness.SetModifiableAsync("p2", isModifiable: true);
        (await _harness.CommitAsync(Observation("bp", "3", patient: "p2"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([deletion]);

        FhirSyncRunView next = (await _harness.RunAsync()).Value;

        next.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        next.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(Key("bp", "4"), ReceiptState.Pending, 2, RunFhirSyncHandler.PatientRelinkedError, null));
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/3"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenAPinnedDeletionAttemptEndingWithAnotherProblem_WhenTheLinkMovedOrNot_ThenItIsTheRelinkRefusalOnlyWhenTheLinkIsNoLongerThePinnedPatients(
        bool retriesRunOut)
    {
        // The store answers every write with one result and writes nothing: a problem the committer maps
        // (ContributionAlreadyExists), or an association conflict every attempt replans after until the attempts run out
        // (contention). When the EHR is relinked to p2 at the last write, after that attempt's link check and pin, the answer
        // is the relink refusal; when the link is still p1's, the problem is returned unchanged.
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        CommitResult answer = retriesRunOut ? new CommitResult.AssociationConflict(null) : new CommitResult.ContributionAlreadyExists(Guid.NewGuid());
        int lastWrite = retriesRunOut ? FhirSourceCommitter.MaxAttempts : 1;
        bool relink = false;
        int writes = 0;
        IEnforcesSubjectLinkIdentity store = Substitute.For<IEnforcesSubjectLinkIdentity>();
        store.CommitAsync(Arg.Any<TenantId>(), Arg.Any<ContributionWrite>(), Arg.Any<IngestionWrite?>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                if (++writes == lastWrite && relink)
                {
                    await _harness.RelinkAsync(from: "p1", to: "p2");
                }

                return answer;
            });
        FhirSourceCommitter committer = _harness.Committer(unitOfWork: store);
        DateTimeOffset lastUpdated = Updated.AddMinutes(1);

        OpenEhrResult<FhirSourceDeletion> unmoved = await committer.DeleteAsync(Tenant, Key("bp", "4"), lastUpdated, refusedBefore: false, CancellationToken.None);

        writes.ShouldBe(lastWrite);
        unmoved.IsSuccess.ShouldBeFalse();
        OpenEhrProblem.AlreadyExists problem = unmoved.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>();
        if (!retriesRunOut)
        {
            problem.ShouldBe(ContributionCommitter.Map(answer).Problem);
        }

        writes = 0;
        relink = true;

        OpenEhrResult<FhirSourceDeletion> moved = await committer.DeleteAsync(Tenant, Key("bp", "4"), lastUpdated, refusedBefore: false, CancellationToken.None);

        writes.ShouldBe(lastWrite);
        moved.IsSuccess.ShouldBeFalse();
        moved.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>();
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1"]);
    }

    [Theory]
    [InlineData("scheme", false)]
    [InlineData("scheme", true)]
    [InlineData("party type", false)]
    [InlineData("party type", true)]
    public async Task GivenAPinnedDeletionAttemptEndingWithAnotherProblem_WhenTheLinksSchemeOrPartyTypeChangedKeepingItsKey_ThenTheRelinkRefusalIsOnTheReceipt(
        string change, bool retriesRunOut)
    {
        // F193a: as above, but the last write changes only the EHR subject's id scheme (fhir to mrn) or party type (PERSON
        // to ORGANISATION), keeping its namespace and id, so the EHR is still found by the Patient's key. The settlement
        // re-reads the whole FHIR Patient link, not the key alone: the subject is no longer the pinned Patient's link, so
        // the attempt's problem (the committer's, or contention) is the relink refusal, which stands on the receipt.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "4")]);
        CommitResult answer = retriesRunOut ? new CommitResult.AssociationConflict(null) : new CommitResult.ContributionAlreadyExists(Guid.NewGuid());
        int lastWrite = retriesRunOut ? FhirSourceCommitter.MaxAttempts : 1;
        int writes = 0;
        IEnforcesSubjectLinkIdentity store = Substitute.For<IEnforcesSubjectLinkIdentity>();
        store.CommitAsync(Arg.Any<TenantId>(), Arg.Any<ContributionWrite>(), Arg.Any<IngestionWrite?>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                if (++writes == lastWrite)
                {
                    await (change == "scheme"
                        ? _harness.ChangeSubjectSchemeAsync("p1", "mrn")
                        : _harness.ChangeSubjectPartyTypeAsync("p1", "ORGANISATION"));
                }

                return answer;
            });

        FhirSyncRunView view = (await _harness.Handler(unitOfWork: store).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        writes.ShouldBe(lastWrite);
        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(
            Key("bp", "4"),
            ReceiptState.Pending,
            1,
            "The deleted FHIR resource's EHR is no longer linked to the Patient its composition was committed for.",
            null));
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1"]);
    }

    [Fact]
    public async Task GivenDeleteModeAndTheEhrRelinkedAndTheCompositionRecommittedForTheNewPatientBeforeTheDeletionsCommit_WhenTheDeletionIsRetried_ThenTheCompositionStaysAndTheEntryFails()
    {
        // $commit's version (3) is older than the deletion (4), so the deletion is not superseded and reaches the Patient
        // checks; with a newer $commit version it would be skipped as superseded before them.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        await _harness.RunAsync();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "4")]);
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
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(Key("bp", "4"), ReceiptState.Pending, 1, RunFhirSyncHandler.PatientRelinkedError, null));
        interleaved.ShouldBe(1);
    }

    [Fact]
    public async Task GivenADeletionRetryFindingTheEhrRelinkedAndANativeUpdateWithoutASourceVersion_WhenDollarCommitThenRestoresTheAuditForTheNewPatient_ThenEveryRunRefusesItForTheRelinkAndNothingIsDeleted()
    {
        // Kite R24b: attempt 1 plans the deletion (v4) for p1 against v1's composition; before its commit the EHR is
        // relinked to p2 and the composition is updated through the composition API without a FEEDER_AUDIT, so the store
        // refuses it and attempt 2 finds no readable source version. The pin is checked before that ordering refusal, so
        // the attempt records the standing relink refusal rather than a refusal a later run would not keep; once $commit
        // stores v3 for p2 (older than the deletion), the next run must not plan afresh and delete p2's composition.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        string deletion = Delete("Observation", "bp", "4");
        await _harness.ServeHistoryAsync([deletion]);
        int interleaved = 0;
        var interleaving = new InterleavingUnitOfWork(_harness.Store, async () =>
        {
            if (interleaved++ == 0)
            {
                await _harness.RelinkAsync(from: "p1", to: "p2");
                await _harness.UpdateCompositionAsync("bp", composition => composition.FeederAudit = null);
            }
        });

        FhirSyncRunView first = (await _harness.Handler(unitOfWork: interleaving).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        first.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        interleaved.ShouldBe(1);
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(Key("bp", "4"), ReceiptState.Pending, 1, RunFhirSyncHandler.PatientRelinkedError, null));

        (await _harness.CommitAsync(Observation("bp", "3", patient: "p2"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([deletion]);

        FhirSyncRunView next = (await _harness.RunAsync()).Value;

        next.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        next.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(Key("bp", "4"), ReceiptState.Pending, 2, RunFhirSyncHandler.PatientRelinkedError, null));
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "none", "Observation/bp/_history/3"]);
    }

    [Fact]
    public async Task GivenADeletionRetryFindingANativeUpdateForTheSamePatientWithoutAReadableSourceVersion_WhenDollarCommitThenRestoresTheAudit_ThenEveryRunRefusesItAsOvertakenAndNothingIsDeleted()
    {
        // As above without a relink: the native update keeps the Patient (p1) but names a version id that is not a FHIR id.
        // Attempt 2 finds the pinned Patient and a composition version the deletion was not planned against: the standing
        // overtaken refusal, checked before the ordering refusal. A later run must not plan afresh against v3's composition.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        string deletion = Delete("Observation", "bp", "4");
        await _harness.ServeHistoryAsync([deletion]);
        int interleaved = 0;
        var interleaving = new InterleavingUnitOfWork(_harness.Store, async () =>
        {
            if (interleaved++ == 0)
            {
                await _harness.UpdateCompositionAsync(
                    "bp", composition => composition.FeederAudit!.OriginatingSystemItemIds![0].Id = "Observation/bp/_history/1 2");
            }
        });

        FhirSyncRunView first = (await _harness.Handler(unitOfWork: interleaving).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        first.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        interleaved.ShouldBe(1);
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(Key("bp", "4"), ReceiptState.Pending, 1, RunFhirSyncHandler.DeletionOvertakenError, null));

        (await _harness.CommitAsync(Observation("bp", "3"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([deletion]);

        FhirSyncRunView next = (await _harness.RunAsync()).Value;

        next.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(Key("bp", "4"), ReceiptState.Pending, 2, RunFhirSyncHandler.DeletionOvertakenError, null));
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/1 2", "Observation/bp/_history/3"]);
    }

    [Fact]
    public async Task GivenADeletionWhoseCompositionDollarCommitUpdatesWithANewerVersionBeforeItsCommit_WhenTheWriteConflicts_ThenTheReplanSkipsItAsSupersededAndTheNewerCompositionStays()
    {
        // Before the deletion's first commit (planned against v1's composition), $commit updates the composition with v3,
        // which is not in this walk. The store refuses the deletion as stale; the replan reads v3 and finds it newer.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        await _harness.RunAsync();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "2")]);
        int interleaved = 0;
        var updating = new InterleavingUnitOfWork(_harness.Store, async () =>
        {
            if (interleaved++ == 0)
            {
                (await _harness.CommitAsync(Observation("bp", "3", minutes: 4))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
            }
        });

        FhirSyncRunView view = (await _harness.Handler(unitOfWork: updating).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/3"]);
        interleaved.ShouldBe(1);
    }

    [Fact]
    public async Task GivenADeletionOvertakenByAnOlderVersionForTheSamePatient_WhenRetriedAcrossRuns_ThenTheCompositionStaysUntilANewerVersionSupersedesIt()
    {
        const string Overtaken = "The deleted FHIR resource's composition got a newer version after the deletion was planned.";
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        DateTimeOffset checkpoint = (await _harness.RunAsync()).Value.Window.End;
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        string deletion = Delete("Observation", "bp", "5");
        await _harness.ServeHistoryAsync([deletion]);
        int interleaved = 0;
        var updating = new InterleavingUnitOfWork(_harness.Store, async () =>
        {
            // Once, before the first attempt's commit (planned against v1's composition): $commit updates the composition
            // with v3, older than the deletion (5), so the replan is not superseded; it finds a composition version the
            // deletion was not planned against, and must not delete it.
            if (interleaved++ == 0)
            {
                (await _harness.CommitAsync(Observation("bp", "3"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
            }
        });

        FhirSyncRunView view = (await _harness.Handler(unitOfWork: updating).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        string[] overtaken = ["Observation/bp/_history/1", "Observation/bp/_history/3"];
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(overtaken);
        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("bp", "5")).ShouldBe(new SourceReceipt(Key("bp", "5"), ReceiptState.Pending, 1, Overtaken, null));
        interleaved.ShouldBe(1);

        // A fresh run must not plan the pending deletion against v3's composition.
        _harness.Time.Advance(TimeSpan.FromSeconds(10));
        await _harness.ServeHistoryAsync([deletion]);

        FhirSyncRunView next = (await _harness.RunAsync()).Value;

        (await _harness.SourceVersionsAsync("bp")).ShouldBe(overtaken);
        next.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        next.CheckpointAdvanced.ShouldBeFalse();
        (await CheckpointAsync()).ShouldBe(checkpoint);
        var pending = new SourceReceipt(Key("bp", "5"), ReceiptState.Pending, 2, Overtaken, null);
        (await ReceiptAsync("bp", "5")).ShouldBe(pending);

        // $commit commits v6, newer than the deletion, which the walk now holds: it supersedes the deletion before a third
        // attempt would poison it.
        string newer = Observation("bp", "6", minutes: 4);
        (await _harness.CommitAsync(newer)).Outcome.ShouldBe(CommitFhirOutcome.Updated);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([deletion, Upsert(newer)]);

        FhirSyncRunView last = (await _harness.RunAsync()).Value;

        last.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1, Replayed = 1 });
        last.CheckpointAdvanced.ShouldBeTrue();
        (await CheckpointAsync()).ShouldBe(last.Window.End);
        (await ReceiptAsync("bp", "5")).ShouldBe(pending);
        (await _harness.SourceVersionsAsync("bp")).ShouldBe([.. overtaken, "Observation/bp/_history/6"]);
    }
    [Fact]
    public async Task GivenADeletionRefusedForARelinkAndARecommitForTheNewPatient_WhenLaterRunsReadItAgain_ThenTheyRefuseItWithoutDeletingUntilItIsPoison()
    {
        // Kite R24 ITEM2, with $commit's version (3) older than the deletion (4) so the deletion is not superseded (with v2
        // and v3 it is, see the next test). Run 1 refuses the deletion for the relink; a later run must not plan it afresh,
        // or it would find the audit and the link agreeing on p2 and delete p2's composition.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        await _harness.RunAsync();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        string deletion = Delete("Observation", "bp", "4");
        await _harness.ServeHistoryAsync([deletion]);
        int interleaved = 0;
        var relinking = new InterleavingUnitOfWork(_harness.Store, async () =>
        {
            if (interleaved++ == 0)
            {
                await _harness.RelinkAsync(from: "p1", to: "p2");
                (await _harness.CommitAsync(Observation("bp", "3", patient: "p2"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
            }
        });
        FhirSyncRunView first = (await _harness.Handler(unitOfWork: relinking).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;
        first.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        string[] recommitted = ["Observation/bp/_history/1", "Observation/bp/_history/3"];

        for (int attempt = 2; attempt <= 3; attempt++)
        {
            _harness.Time.Advance(TimeSpan.FromMinutes(1));
            await _harness.ServeHistoryAsync([deletion]);

            FhirSyncRunView view = (await _harness.RunAsync()).Value;

            (await _harness.SourceVersionsAsync("bp")).ShouldBe(recommitted);
            bool poison = attempt == _harness.Options.MaxAttempts;
            view.Counts.ShouldBe(poison ? FhirSyncCounts.None with { Poison = 1 } : FhirSyncCounts.None with { Failed = 1 });
            view.CheckpointAdvanced.ShouldBe(poison);
            (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(
                Key("bp", "4"),
                poison ? ReceiptState.Failed : ReceiptState.Pending,
                attempt,
                RunFhirSyncHandler.PatientRelinkedError,
                null));
        }
    }

    [Fact]
    public async Task GivenADeletionRefusedForARelinkAndARecommitForTheNewPatientOfANewerVersion_WhenRunAgain_ThenTheDeletionIsSupersededAndTheCompositionStays()
    {
        // Kite R24 ITEM2 as probed: $commit's version (3) is newer than the deletion (2), so the deletion is superseded on
        // the replan of run 1 and in every later run.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        await _harness.RunAsync();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "2")]);
        int interleaved = 0;
        var relinking = new InterleavingUnitOfWork(_harness.Store, async () =>
        {
            if (interleaved++ == 0)
            {
                await _harness.RelinkAsync(from: "p1", to: "p2");
                (await _harness.CommitAsync(Observation("bp", "3", patient: "p2"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
            }
        });

        FhirSyncRunView first = (await _harness.Handler(unitOfWork: relinking).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "2")]);
        FhirSyncRunView second = (await _harness.RunAsync()).Value;

        first.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        second.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/3"]);
    }

    [Fact]
    public async Task GivenADeletionRefusedForARelink_WhenLaterAttemptsFailForAnotherReasonOrFindAnOlderStoredVersion_ThenEachRecordsTheRelinkRefusalUntilPoisonAndNothingIsDeleted()
    {
        // Kite R24 round 2: run 1 refuses the deletion (v4) for the relink. Before run 2, $commit stores an opaque version
        // (x) for p2, which cannot be ordered against the deletion: run 2 fails it, and must record the relink refusal, not
        // its own reason. Before run 3, $commit stores v3 for p2, older than the deletion: run 3 must still refuse it
        // (it would otherwise plan afresh, find the audit and the link agreeing on p2, and delete p2's composition).
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        await _harness.RelinkAsync(from: "p1", to: "p2");
        string deletion = Delete("Observation", "bp", "4");
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([deletion]);

        FhirSyncRunView first = (await _harness.RunAsync()).Value;

        first.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(Key("bp", "4"), ReceiptState.Pending, 1, RunFhirSyncHandler.PatientRelinkedError, null));

        (await _harness.CommitAsync(Observation("bp", "x", patient: "p2"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([deletion]);

        FhirSyncRunView second = (await _harness.RunAsync()).Value;

        second.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        second.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(Key("bp", "4"), ReceiptState.Pending, 2, RunFhirSyncHandler.PatientRelinkedError, null));

        (await _harness.CommitAsync(Observation("bp", "3", patient: "p2"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([deletion]);

        FhirSyncRunView third = (await _harness.RunAsync()).Value;

        third.Counts.ShouldBe(FhirSyncCounts.None with { Poison = 1 });
        (await ReceiptAsync("bp", "4")).ShouldBe(new SourceReceipt(Key("bp", "4"), ReceiptState.Failed, 3, RunFhirSyncHandler.PatientRelinkedError, null));
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/x", "Observation/bp/_history/3"]);
    }

    [Fact]
    public async Task GivenADeletionRefusedForARelink_WhenDollarCommitThenCommitsANewerVersion_ThenTheNextRunSkipsTheDeletionAsSuperseded()
    {
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.CommitAsync(Observation("bp", "1"));
        await _harness.RelinkAsync(from: "p1", to: "p2");
        string deletion = Delete("Observation", "bp", "2");
        await _harness.ServeHistoryAsync([deletion]);
        await ShouldHaveRefusedTheDeletionAsync((await _harness.RunAsync()).Value);

        // A newer version (not in the window) for the Patient the EHR is now linked to: the deletion is older than what is
        // stored, which releases the stored refusal.
        (await _harness.CommitAsync(Observation("bp", "3", patient: "p2"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([deletion]);
        FhirSyncRunView next = (await _harness.RunAsync()).Value;

        next.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        next.CheckpointAdvanced.ShouldBeTrue();
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/3"]);
        (await ReceiptAsync("bp", "2")).ShouldNotBeNull().ShouldSatisfyAllConditions(r => r.State.ShouldBe(ReceiptState.Pending), r => r.Attempts.ShouldBe(1));
    }

    [Fact]
    public async Task GivenAPendingDeletionRefusedForARelink_WhenTheOriginalPatientLinkIsRestored_ThenTheNextRunStillRefusesItWithoutDeleting()
    {
        // The refusal is durable: it is released by a newer version superseding the deletion, or ends as poison.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.CommitAsync(Observation("bp", "1"));
        await _harness.RelinkAsync(from: "p1", to: "p2");
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "2")]);
        await ShouldHaveRefusedTheDeletionAsync((await _harness.RunAsync()).Value);

        await _harness.RelinkAsync(from: "p2", to: "p1");
        FhirSyncRunView next = (await _harness.RunAsync()).Value;

        next.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        next.CheckpointAdvanced.ShouldBeFalse();
        (await VersionsAsync("bp")).ShouldHaveSingleItem().IsDeleted.ShouldBeFalse();
        (await ReceiptAsync("bp", "2")).ShouldBe(new SourceReceipt(Key("bp", "2"), ReceiptState.Pending, 2, RunFhirSyncHandler.PatientRelinkedError, null));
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

        second.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Updated = 1, Lossy = 2 });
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

        view.Counts.ShouldBe(FhirSyncCounts.None with { Poison = 1, Committed = 1, Lossy = 1 });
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
    public async Task GivenDollarCommitCommittedANewerVersionTheWalkDoesNotHold_WhenAnOlderVersionIsSynced_ThenItIsSkippedAsSupersededAndTheNewerStaysTheLatest()
    {
        // Kite R24 ITEM3: the newer version's receipt is not in the walk, so only the stored composition's own source version
        // (its FEEDER_AUDIT) can tell that the walk's version is older.
        string newer = Observation("bp", "3");
        (await _harness.CommitAsync(newer)).Outcome.ShouldBe(CommitFhirOutcome.Created);
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2"))]);
        _harness.ServePatient("p1");

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/3"]);

        // The newer version entering a later window is a replay of what is stored, not a restore.
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2")), Upsert(Observation("bp", "3", minutes: 1))]);

        (await _harness.RunAsync()).Value.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1, Replayed = 1 });
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/3"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenDollarCommitStoredANewerVersionForARelinkedPatientAndTheWalkHoldsOnlyAnOlderOne_WhenRun_ThenTheOlderIsSkippedWithoutReadingItsPatientAndTheCheckpointAdvances(
        bool patientExists)
    {
        // v1 was synced for p1; the EHR was relinked to p2 and $commit stored v3 for p2. The walk holds only v2, of p1: its
        // Patient read would answer 404 (patientExists false), or p1, who no longer has the composition's EHR (true, the
        // committer's EHR refusal). Either would fail v2 and hold the checkpoint until poison, though v3 supersedes it.
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        await _harness.RelinkAsync(from: "p1", to: "p2");
        (await _harness.CommitAsync(Observation("bp", "3", patient: "p2"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
        if (!patientExists)
        {
            _harness.Source.Serve(new Uri($"{Base}/Patient/p1"), new FhirSourceRead.NotFound());
        }

        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        string[] pages = await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2"))]);
        _harness.Source.ClearRequested();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await CheckpointAsync()).ShouldBe(view.Window.End);
        _harness.Source.Requested.ShouldBe(pages);
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/3"]);
    }

    [Fact]
    public async Task GivenARelinkAndANewerDollarCommitForTheNewPatientWhileAnOlderVersionsPatientIsRead_WhenTheOlderIsCommitted_ThenItIsSkippedAsSupersededRatherThanRefusedForItsEhr()
    {
        // The pre-check finds v1 stored (older), so v2's Patient is read; during that read the EHR is relinked to p2 and
        // $commit stores v3 for p2. The commit orders v2 before its EHR checks: superseded, not refused because p1 no longer
        // has the composition's EHR.
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2"))]);
        int reads = 0;
        _harness.Source.ServeAwaiting(new Uri($"{Base}/Patient/p1"), async () =>
        {
            if (reads++ == 0)
            {
                await _harness.RelinkAsync(from: "p1", to: "p2");
                (await _harness.CommitAsync(Observation("bp", "3", patient: "p2"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
            }

            return new FhirSourceRead.Succeeded(FhirIntegration.FhirIntegrationHarness.Utf8(Patient("p1")));
        });

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        reads.ShouldBe(1);
        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/3"]);
    }

    [Theory]
    [InlineData("not found")]
    [InlineData("gone")]
    [InlineData("too large")]
    public async Task GivenARelinkAndANewerDollarCommitWhileAnOlderVersionsPatientReadFails_WhenRun_ThenTheOlderIsSkippedAsSupersededWithoutAReceiptAndTheCheckpointAdvances(
        string failure)
    {
        // The pre-check finds v1 stored (older), so v2's Patient is read; during that read the EHR is relinked to p2 and
        // $commit stores v3 for p2, and the read then fails. v2 never reaches the commit's ordered write, yet v3 supersedes
        // it: recording the failure would hold the checkpoint (or the run) for a version that will never be applied.
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2"))]);
        int reads = 0;
        _harness.Source.ServeAwaiting(new Uri($"{Base}/Patient/p1"), async () =>
        {
            reads++;
            await _harness.RelinkAsync(from: "p1", to: "p2");
            (await _harness.CommitAsync(Observation("bp", "3", patient: "p2"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
            return failure switch
            {
                "not found" => new FhirSourceRead.NotFound(),
                "gone" => new FhirSourceRead.Gone(),
                "too large" => new FhirSourceRead.TooLarge(),
                _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, null),
            };
        });

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        reads.ShouldBe(1);
        view.Outcome.ShouldBe(FhirSyncRunOutcome.Completed);
        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await CheckpointAsync()).ShouldBe(view.Window.End);
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/3"]);
    }

    [Fact]
    public async Task GivenARelinkAndANewerDollarCommitWhileAnOlderVersionsPatientReadFailsInTransport_WhenRun_ThenTheRunStopsWithTheClientReasonAndCheckpointUnchanged()
    {
        const string Reason = "The FHIR source could not be reached, or broke off its response.";
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        DateTimeOffset checkpoint = (await CheckpointAsync()).ShouldNotBeNull();
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2"))]);
        int reads = 0;
        _harness.Source.ServeAwaiting(new Uri($"{Base}/Patient/p1"), async () =>
        {
            reads++;
            await _harness.RelinkAsync(from: "p1", to: "p2");
            (await _harness.CommitAsync(Observation("bp", "3", patient: "p2"))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
            return new FhirSourceRead.Failed(Reason);
        });

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        reads.ShouldBe(1);
        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Failed),
            v => v.Reason.ShouldBe(Reason),
            v => v.CheckpointAdvanced.ShouldBeFalse());
        (await CheckpointAsync()).ShouldBe(checkpoint);
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/3"]);
    }

    [Fact]
    public async Task GivenDeleteModeAndDollarCommitCommittedANewerVersionTheWalkDoesNotHold_WhenAnOlderDeletionIsSynced_ThenItIsSkippedAsSupersededAndTheCompositionStays()
    {
        // Kite R24 ITEM3b.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        (await _harness.CommitAsync(Observation("bp", "3"))).Outcome.ShouldBe(CommitFhirOutcome.Created);
        await _harness.ServeHistoryAsync([Delete("Observation", "bp", "2")]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/3"]);
    }

    [Fact]
    public async Task GivenDollarCommitCommitsANewerVersionTheWalkDoesNotHoldBetweenTheSyncsReadOfTheLatestVersionAndItsWrite_WhenTheWriteConflicts_ThenTheReplanSkipsItAsSuperseded()
    {
        // The barrier is the sync's commit: it has read the composition's latest version (v1) and planned v2 after it, then
        // $commit commits v3 (not in the walk) before the write. The write's preceding version is stale, so the store refuses
        // it; the replan reads v3 and finds the walk's version older.
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2", minutes: 1))]);
        int commits = 0;
        var interleaving = new InterleavingUnitOfWork(_harness.Store, async () =>
        {
            if (commits++ == 0)
            {
                (await _harness.CommitAsync(Observation("bp", "3", minutes: 2))).Outcome.ShouldBe(CommitFhirOutcome.Updated);
            }
        });

        FhirSyncRunView view = (await _harness.Handler(unitOfWork: interleaving).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/3"]);
        commits.ShouldBe(1);
    }

    [Fact]
    public async Task GivenTheAssociatedCompositionsLatestVersionNamesNoFhirSourceVersion_WhenANewerVersionIsSynced_ThenTheEntryFailsAndNothingIsWritten()
    {
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        await _harness.UpdateCompositionAsync("bp", composition => composition.FeederAudit = null);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2", minutes: 1))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("bp", "2")).ShouldBe(new SourceReceipt(
            Key("bp", "2"),
            ReceiptState.Pending,
            1,
            "The stored composition names no FHIR source version of this resource to order this one against.",
            null));
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "none"]);
    }

    [Fact]
    public async Task GivenTheAssociatedCompositionsAuditNamesAVersionIdThatIsNotAFhirIdWithAValidTime_WhenANewerVersionIsSynced_ThenTheEntryFailsAndNothingIsWritten()
    {
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        await _harness.UpdateCompositionAsync("bp", composition => composition.FeederAudit!.OriginatingSystemItemIds![0].Id = "Observation/bp/_history/1 2");
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2", minutes: 1))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        (await ReceiptAsync("bp", "2")).ShouldNotBeNull().LastError
            .ShouldBe("The stored composition names no FHIR source version of this resource to order this one against.");
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/1 2"]);
    }

    [Fact]
    public async Task GivenAStoredVersionWithoutAnInstantAndBothVersionIdsIntegers_WhenAnOlderVersionIsSynced_ThenTheyAreOrderedAsNumbers()
    {
        // As strings "9" is after "10"; as numbers it is before, so v9 is superseded.
        (await _harness.CommitAsync(Observation("bp", "10"))).Outcome.ShouldBe(CommitFhirOutcome.Created);
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "9"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/10"]);
    }

    [Fact]
    public async Task GivenAStoredVersionWithoutAnInstantAndAVersionIdThatIsNotAnInteger_WhenAnotherVersionIsSynced_ThenTheEntryFailsAndNothingIsWritten()
    {
        (await _harness.CommitAsync(Observation("bp", "b"))).Outcome.ShouldBe(CommitFhirOutcome.Created);
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "c"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("bp", "c")).ShouldBe(new SourceReceipt(
            Key("bp", "c"),
            ReceiptState.Pending,
            1,
            "The stored composition's FHIR source version cannot be ordered against this one.",
            null));
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/b"]);
    }

    [Fact]
    public async Task GivenAVersionTheSyncJobCommittedWithItsInstant_WhenAnOlderAndThenANewerVersionTheWalkAloneHoldsAreSynced_ThenTheyAreOrderedByInstant()
    {
        // Version ids that are not numbers: only the instants the FEEDER_AUDIT records order them.
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "b", minutes: 1))]);
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);

        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "a"))]);
        FhirSyncRunView older = (await _harness.RunAsync()).Value;

        older.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        (await ReceiptAsync("bp", "a")).ShouldBeNull();

        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "c", minutes: 2))]);
        FhirSyncRunView newer = (await _harness.RunAsync()).Value;

        newer.Counts.ShouldBe(FhirSyncCounts.None with { Updated = 1, Lossy = 1 });
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/b", "Observation/bp/_history/c"]);

        // The instant is the history entry's meta.lastUpdated, in originating_system_audit.time.
        IReadOnlyList<VersionRecord> versions = await VersionsAsync("bp");
        versions.Select(v => DateTimeOffset.Parse(
                ((Composition)v.Data!).FeederAudit!.OriginatingSystemAudit!.Time!.Value!, CultureInfo.InvariantCulture))
            .ShouldBe([Updated.AddMinutes(1), Updated.AddMinutes(2)]);
    }

    [Fact]
    public async Task GivenDeleteModeAndADeletionSkippedForWantOfAnAssociationBeforeANewerVersionCreatedOne_WhenBothAreReadAgainInTheOverlap_ThenTheNewerCompositionIsNotDeleted()
    {
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        _harness.ServePatient("p1");
        string[] versions = [Delete("Observation", "bp", "2"), Upsert(Observation("bp", "3", minutes: 2))];
        await _harness.ServeHistoryAsync(versions);
        (await _harness.RunAsync()).Value.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1, Committed = 1, Lossy = 1 });
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync(versions);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1, Replayed = 1 });
        (await VersionsAsync("bp")).ShouldHaveSingleItem().IsDeleted.ShouldBeFalse();
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenARunThatDeletedAResourceAndStoppedBeforeTheCheckpoint_WhenTheRetrysShrunkWindowHoldsALateOlderVersionButNotTheDeletion_ThenTheOlderVersionIsSupersededAndTheCompositionStaysDeleted()
    {
        // Run 1 commits v1 (04:02) and applies the deletion v3 (04:04), then stops on a later entry whose Patient read
        // fails in the network, before the checkpoint moves. v2 (04:03), made between them, becomes visible late: the
        // retry's window holds four entries, more than one walk reads, so the run shrinks it to [04:02, 04:03:18.3945),
        // which holds v1 and v2 but not the deletion. v2 must be ordered against the deletion the composition's deleted
        // version records, not against the v1 it removed, or it would re-create the composition the source deleted.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        _harness.Options.MaxPagesPerRun = 3;
        _harness.Options.PageSize = 1;
        _harness.Options.InitialStart = Updated;
        _harness.ServePatient("p1");
        _harness.Source.Serve(new Uri($"{Base}/Patient/p9"), new FhirSourceRead.Failed("The FHIR source could not be reached, or broke off its response."));
        string v1 = Upsert(Observation("bp", "1"));
        string v2 = Upsert(Observation("bp", "2", minutes: 1));
        string v3 = Delete("Observation", "bp", "3", minutes: 2);
        string stopping = Upsert(Observation("bp-x", "9", patient: "p9", minutes: 2));
        _harness.ServeHistorySource(v1, v3, stopping);

        FhirSyncRunView first = (await _harness.RunAsync()).Value;

        first.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Failed),
            v => v.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Deleted = 1, Lossy = 1 }));
        (await CheckpointAsync()).ShouldBeNull();
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "DELETED"]);

        _harness.ServeHistorySource(v1, v2, v3, stopping);

        FhirSyncRunView retry = (await _harness.RunAsync()).Value;

        var shrunk = new FhirSyncWindow(Updated, Updated.AddSeconds(78).AddTicks(3_945_000));
        retry.ShouldBe(new FhirSyncRunView(
            Tenant, FhirSyncRunOutcome.Completed, shrunk, 5, FhirSyncCounts.None with { Replayed = 1, Skipped = 1 }, true, null));
        (await CheckpointAsync()).ShouldBe(shrunk.End);
        (await ReceiptAsync("bp", "2")).ShouldBeNull();
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "DELETED"]);

        // A run whose window holds the deletion again (the bounds raised so it is not shrunk) replays it, and v2 is
        // superseded by it in the walk.
        _harness.Options.MaxPagesPerRun = 10;
        _harness.ServePatient("p9");
        _harness.Time.Advance(TimeSpan.FromMinutes(1));

        FhirSyncRunView next = (await _harness.RunAsync()).Value;

        next.Counts.ShouldBe(FhirSyncCounts.None with { Replayed = 2, Skipped = 1, Committed = 1, Lossy = 1 });
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "DELETED"]);

        // The deletion's source version is on its composition version's commit audit, written with the deletion.
        (await VersionsAsync("bp"))[^1].CommitAudit.Description.ShouldNotBeNull().Value
            .ShouldBe("FHIR source deletion Observation/bp/_history/3 lastUpdated 2026-12-15T04:04:00.0000000+00:00");
    }

    [Fact]
    public async Task GivenDeleteModeAndADeletionTheJobApplied_WhenAVersionNewerThanTheDeletionIsSynced_ThenTheCompositionIsRecreated()
    {
        // The source re-created the resource after deleting it: ordered against the deletion's own source version (v2 at
        // 04:03), v3 (04:05) is newer and follows the deleted version.
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1")), Delete("Observation", "bp", "2")]);
        (await _harness.RunAsync()).Value.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Deleted = 1, Lossy = 1 });
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "3", minutes: 3))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Updated = 1, Lossy = 1 });
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "DELETED", "Observation/bp/_history/3"]);
    }

    [Fact]
    public async Task GivenACompositionDeletedThroughTheCompositionApi_WhenVersionsOlderAndNewerThanTheOneItRemovedAreSynced_ThenTheyAreOrderedAgainstTheRemovedVersion()
    {
        // A deletion the job did not make records no source version: the older version is superseded by the version the
        // deletion removed, and a newer one re-creates the composition, whatever the deletion's time.
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2", minutes: 1))]);
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        await _harness.DeleteCompositionAsync("bp");
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1")), Upsert(Observation("bp", "3", minutes: 2))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1, Updated = 1, Lossy = 1 });
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/2", "DELETED", "Observation/bp/_history/3"]);
    }

    [Theory]
    [InlineData("9")]
    [InlineData("2")]
    public async Task GivenACompositionApiDeletionWhoseDescriptionIsTheJobsFormNamingALaterTime_WhenANewerVersionIsSynced_ThenItIsOrderedAgainstTheRemovedVersionAndApplied(string named)
    {
        // A caller can write any description, including the job's form naming a time after every version. The form is
        // proof of the job's deletion only with the committed receipt of the version it names, from the contribution that
        // made the deleted version: none for "9", and "2"'s receipt is the commit of v2, not of the deletion. Without it
        // the deletion is any other deletion, and v3 (04:04) is ordered against the v2 (04:03) it removed.
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "2", minutes: 1))]);
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        await _harness.DeleteCompositionAsync("bp", $"FHIR source deletion Observation/bp/_history/{named} lastUpdated 2026-12-15T04:10:00.0000000+00:00");
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "3", minutes: 2))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Updated = 1, Lossy = 1 });
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/2", "DELETED", "Observation/bp/_history/3"]);
    }

    [Fact]
    public async Task GivenDeleteModeAndADeletionAlreadyApplied_WhenReadAgain_ThenItIsReplayed()
    {
        _harness.Options.DeleteMode = FhirSyncDeleteMode.Delete;
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))], [Delete("Observation", "bp", "2")]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Deleted = 1, Lossy = 1 });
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
    public async Task GivenResourcesTheTemplateMapsNothingOfAndNoPatientOfTheSourceToRead_WhenRun_ThenTheyAreSkippedWithoutAPatientReadOrAnythingStored()
    {
        // Neither names a readable Patient of the source (the Observation has no subject, the Patient is the resource
        // itself), so each is decided on its probe alone: it maps nothing and reports no loss.
        await _harness.ServeHistoryAsync([Upsert(OtherObservation("hr", "1", subject: null)), Upsert(Patient("p1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 2 });
        view.CheckpointAdvanced.ShouldBeTrue();
        _harness.Source.Requested.Count.ShouldBe(1);
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
        (await ReceiptAsync("hr", "1")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAResourceTheTemplateMapsNothingOfWithAReadablePatient_WhenRun_ThenItIsSkippedAfterThePatientReadWithNothingStored()
    {
        // F215b: the engine names a readable Patient of the source, so the entry is decided on its hydrated conversion,
        // which maps nothing and reports no loss either.
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(OtherObservation("hr", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        _harness.Source.Requested.Count.ShouldBe(2);
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
        (await ReceiptAsync("hr", "1")).ShouldBeNull();
    }

    [Theory]
    [InlineData("an undeclared member", """{"fooBar":1}""", true)]
    [InlineData("a quantity value that is not a number", """{"valueQuantity":{"value":"abc"}}""", true)]
    [InlineData("an issued that is not an instant", """{"issued":"yesterday"}""", true)]
    [InlineData("a note text that is not a string", """{"note":[{"text":5}]}""", true)]
    [InlineData("an undeclared member", """{"fooBar":1}""", false)]
    [InlineData("a quantity value that is not a number", """{"valueQuantity":{"value":"abc"}}""", false)]
    [InlineData("an issued that is not an instant", """{"issued":"yesterday"}""", false)]
    [InlineData("a note text that is not a string", """{"note":[{"text":5}]}""", false)]
    public async Task GivenAResourceTheTemplateMapsNothingOfWithContentTheEngineDoesNotCarryAndNoMappingReads_WhenRun_ThenItIsSkippedWithNothingStored(
        string content, string members, bool readablePatient)
    {
        // F219: the engine's whole-resource scan reports the element (SourceData, no MappingName), yet no mapping reads it,
        // so no mapping lost it: the resource is unmapped, hydrated (a readable Patient) or decided on its probe (none).
        if (readablePatient)
        {
            _harness.ServePatient("p1");
        }

        JsonObject observation = JsonNode.Parse(OtherObservation("hr", "1", readablePatient ? "Patient/p1" : null))!.AsObject();
        foreach ((string name, JsonNode? value) in JsonNode.Parse(members)!.AsObject().ToList())
        {
            observation[name] = value!.DeepClone();
        }

        await _harness.ServeHistoryAsync([Upsert(observation.ToJsonString())]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 }, content);
        view.CheckpointAdvanced.ShouldBeTrue();
        _harness.Source.Requested.Count.ShouldBe(readablePatient ? 2 : 1);
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
        (await ReceiptAsync("hr", "1")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAMappingThatReadsThePatientEntryOfTheHydrationBundle_WhenRun_ThenTheResourceIsCommittedWithThePatientsFamilyName()
    {
        // F215b: the mapping reads the Bundle's Patient entry directly, following no reference, so the resource alone maps
        // nothing and reports no unresolved reference; hydrated with its Patient it maps the Patient's family name. Deciding
        // on the probe would skip it as unmapped.
        await _harness.MapTheBundlesPatientFamilyNameAsync();
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", family: "Bundled"));
        await _harness.ServeHistoryAsync([Upsert(OtherObservation("hr", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        (view.Counts with { Lossy = 0 }).ShouldBe(FhirSyncCounts.None with { Committed = 1 });
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        OpenEhrJson.Serialize((await VersionsAsync("hr")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>()).ShouldContain("\"Bundled\"");
        (await ReceiptAsync("hr", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    /// <summary>
    /// Patient reads of <c>p1</c> that give no usable bytes of that Patient, before anything is converted with it: the
    /// source has no such Patient (404, 410), its answer is too large, or it is another Patient. They fail the entry when
    /// its probe maps something or reports a loss, and skip it otherwise (F220).
    /// </summary>
    public static TheoryData<string> PatientReadFailures() => ["404", "410", "too large", "another Patient"];

    /// <summary>
    /// Patient reads of <c>p1</c> that succeed but that the engine does not admit, with the text the entry fails with
    /// whatever its probe maps (F220-r2: an admission refusal fails closed): a security label it withholds (the hydration
    /// Bundle is refused as a whole, so the committer's refusal) and a <c>meta</c> with a duplicate member (the Patient is
    /// not admitted alone, F201).
    /// </summary>
    public static TheoryData<string, string> PatientAdmissionRefusals() => new()
    {
        { "a security label", RefusedText },
        { "a meta the engine does not admit", PatientNotAdmittedText },
    };

    [Theory]
    [MemberData(nameof(PatientReadFailures))]
    public async Task GivenAResourceTheTemplateMapsNothingOfWhosePatientCannotBeRead_WhenRun_ThenItIsSkippedAsUnmappedWithNothingStored(string failure)
    {
        // F220: the probe maps nothing and reports no loss, so its Patient could matter only to a mapping that reads the
        // hydration Bundle's Patient entry, and a Patient read that gives no usable bytes of it adds nothing to it: the
        // entry is skipped as it was before every named Patient was read (bcc92ad8), not failed for a Patient read nothing
        // needs.
        ServeFailedPatientRead(failure);
        await _harness.ServeHistoryAsync([Upsert(OtherObservation("hr", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 }, failure);
        view.CheckpointAdvanced.ShouldBeTrue();
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
        (await ReceiptAsync("hr", "1")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAResourceTheTemplateMapsNothingOfWhosePatientHasADuplicatedNameMember_WhenRun_ThenItIsSkippedAsUnmappedWithNothingStored()
    {
        // F219 guard (passes before F220 too; moved out of the F220 theory, as it is no Patient failure): the Patient is read
        // and admitted, alone and in the Bundle; the engine's whole-resource scan reports the duplicated member with a
        // SourceData issue no mapping raised, so the hydrated conversion maps nothing, reports no loss and is skipped.
        _harness.Source.Serve($"{Base}/Patient/p1", """{"resourceType":"Patient","id":"p1","meta":{"versionId":"1"},"name":[{"family":"A","family":"B"}]}""");
        await _harness.ServeHistoryAsync([Upsert(OtherObservation("hr", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        (await ReceiptAsync("hr", "1")).ShouldBeNull();
    }

    [Theory]
    [InlineData("404")]
    [InlineData("410")]
    [InlineData("too large")]
    [InlineData("another Patient")]
    public async Task GivenAMappingThatReadsThePatientEntryOfTheHydrationBundleAndAPatientThatCannotBeRead_WhenRun_ThenTheResourceIsSkipped(string failure)
    {
        // F220: the only content would be the Bundle's Patient entry, which a Patient read that gives no usable bytes of it
        // does not supply, and no hydration Bundle is built; the probe maps nothing and reports no loss, so the entry is
        // skipped.
        await _harness.MapTheBundlesPatientFamilyNameAsync();
        ServeFailedPatientRead(failure);
        await _harness.ServeHistoryAsync([Upsert(OtherObservation("hr", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await AssociationAsync("hr")).ShouldBeNull();
        (await ReceiptAsync("hr", "1")).ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(PatientAdmissionRefusals))]
    public async Task GivenAResourceTheTemplateMapsNothingAndAPatientTheEngineDoesNotAdmit_WhenRun_ThenTheEntryFailsClosedAndHoldsTheCheckpoint(string failure, string error)
    {
        // F220-r2: the Patient is read, so the hydration Bundle is built and converted, and whatever the engine refuses
        // there it may have refused with content or a limit beside the Patient's own refusal: an admission refusal is
        // never taken as "the Patient adds nothing". The entry fails with the text it failed with before F220, though the
        // probe maps nothing and reports no loss (a known over-fail, visible on the receipt).
        ServeFailedPatientRead(failure);
        await _harness.ServeHistoryAsync([Upsert(OtherObservation("hr", "1"))]);
        DateTimeOffset? checkpoint = await CheckpointAsync();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 }, failure);
        view.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
        (await CheckpointAsync()).ShouldBe(checkpoint);
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        (await ReceiptAsync("hr", "1")).ShouldBe(new SourceReceipt(Key("hr", "1"), ReceiptState.Pending, 1, error, null));
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(PatientAdmissionRefusals))]
    public async Task GivenAMappingThatReadsThePatientEntryOfTheHydrationBundleAndAPatientTheEngineDoesNotAdmit_WhenRun_ThenTheEntryFailsClosed(string failure, string error)
    {
        // F220-r2: as above, with a mapping that would read the Patient entry: an admission refusal fails the entry.
        await _harness.MapTheBundlesPatientFamilyNameAsync();
        ServeFailedPatientRead(failure);
        await _harness.ServeHistoryAsync([Upsert(OtherObservation("hr", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 }, failure);
        view.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("hr", "1")).ShouldBe(new SourceReceipt(Key("hr", "1"), ReceiptState.Pending, 1, error, null));
        (await AssociationAsync("hr")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAMappingThatReadsThePatientEntryOfTheHydrationBundleASecurityLabelledPatientAndAResourceWithinTheEnginesSizeLimitOnlyAlone_WhenRun_ThenTheEntryFailsAsRefused()
    {
        // F220-r2 regression (review of F220-r1, Critical 1): the resource alone is admitted (just under the engine's
        // compact-input cap) and maps nothing; the hydration Bundle is past the cap, and the engine refuses it as a limit
        // before it looks at the Patient's security label. The Patient alone is not admitted either (withheld), so F220-r1
        // took the refusal for the Patient's and skipped the entry, hiding the limit. It fails with the committer's refusal.
        await _harness.MapTheBundlesPatientFamilyNameAsync();
        ServeFailedPatientRead("a security label");
        string observation = OtherObservationOfSize("hr", "1", EngineCompactInputBytes - 64);
        (await ConvertAloneAsync(observation)).SourceAdmitted.ShouldBeTrue();
        (await ConvertAloneAsync(SecurityLabelledPatient)).SourceAdmitted.ShouldBeFalse();
        await _harness.ServeHistoryAsync([Upsert(observation)]);
        DateTimeOffset? checkpoint = await CheckpointAsync();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
        (await CheckpointAsync()).ShouldBe(checkpoint);
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        (await ReceiptAsync("hr", "1")).ShouldBe(new SourceReceipt(Key("hr", "1"), ReceiptState.Pending, 1, RefusedText, null));
        (await AssociationAsync("hr")).ShouldBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenAMappingOfTheResourcesOwnEntryInTheHydrationBundle_WhenRun_ThenItCommitsWithAnAdmittedPatientAndFailsClosedWithOneTheEngineDropsFromTheBundle(
        bool duplicateMeta)
    {
        // F220-r2 regression (review of F220-r1, Critical 2): a Bundle-start mapping reads the entry whose fullUrl is the
        // resource's source URL, which exists only in the real hydration Bundle, so the probe maps nothing and reports no
        // loss. With an admitted Patient the hydration maps the resource's id and time and commits. With a Patient whose
        // meta has a duplicate member the engine drops just that entry and admits the Bundle, which still maps the
        // resource's content; the Patient alone is not admitted, and F220-r1 skipped the entry before looking at that
        // content. It fails with PatientNotAdmittedError (F201), never skipped and never committed without its Patient.
        await _harness.MapTheBundlesEntryAsync($"{Base}/Observation/hr");
        string patient = duplicateMeta
            ? """{"resourceType":"Patient","id":"p1","meta":{"versionId":"1","source":"a","source":"b"},"name":[{"family":"A"}]}"""
            : Patient("p1", family: "Bundled");
        _harness.Source.Serve($"{Base}/Patient/p1", patient);
        string observation = OtherObservation("hr", "1");
        FhirConnectResult<Composition> alone = await ConvertAloneAsync(observation);
        alone.ShouldSatisfyAllConditions(r => r.SourceAdmitted.ShouldBeTrue(), r => (r.Value.ShouldNotBeNull().Content is null or []).ShouldBeTrue());
        FhirConnectResult<Composition> hydration = await ConvertHydrationAsync(observation, patient);
        hydration.ShouldSatisfyAllConditions(r => r.SourceAdmitted.ShouldBeTrue(), r => r.Value.ShouldNotBeNull().Content.ShouldNotBeEmpty());
        (await ConvertAloneAsync(patient)).SourceAdmitted.ShouldBe(!duplicateMeta);
        await _harness.ServeHistoryAsync([Upsert(observation)]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        if (duplicateMeta)
        {
            view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
            view.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
            (await ReceiptAsync("hr", "1")).ShouldBe(new SourceReceipt(Key("hr", "1"), ReceiptState.Pending, 1, PatientNotAdmittedText, null));
            (await AssociationAsync("hr")).ShouldBeNull();
        }
        else
        {
            // Lossy: the engine reports issues for this conversion; only that it commits the entry's content matters here.
            view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Lossy = 1 });
            (await ReceiptAsync("hr", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
        }
    }

    [Fact]
    public async Task GivenAResourceTheTemplateMapsNothingOfWhoseNestedVersionedReferenceTheCurrentPatientIsNot_WhenRun_ThenItIsSkipped()
    {
        // F220 on the F201-r1 path: the current Patient (version 2) is read and admitted, but the contained Observation's
        // subject names version 1, so the hydrated conversion names no subject. With a mapping that maps it, that is the
        // committer's refusal; with none (the probe maps nothing and reports no loss) it is skipped.
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", family: "Current", version: "2"));
        await _harness.ServeHistoryAsync([Upsert(ObservationOfFocus("obs", "1", InnerObservation("Patient/p1/_history/1")))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Skipped = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        (await ReceiptAsync("obs", "1")).ShouldBeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAMappingThatReadsThePatientEntryOfTheHydrationBundleAndANestedVersionedReferenceTheCurrentPatientIsNot_WhenRun_ThenTheEntryFailsAsRefusedAndHoldsTheCheckpoint(
        bool content)
    {
        // F220-r1: the probe maps nothing and reports no loss, and the current Patient (version 2) is read and admitted, but
        // the contained Observation names version 1, so the hydrated conversion names no subject. The Bundle mapping reads
        // the Patient entry: with its family and meta.lastUpdated the hydration has content; with a family that is a number
        // and no meta.lastUpdated it maps nothing and reports what it could not carry. Either way it is not a Patient that
        // adds nothing, so it fails with the committer's refusal for want of a subject of the source (F220 skipped it with no
        // receipt), never committed against a Patient version it does not name.
        await _harness.MapTheBundlesPatientFamilyNameAsync();
        _harness.Source.Serve(
            $"{Base}/Patient/p1",
            content ? Patient("p1", family: "Current", version: "2") : """{"resourceType":"Patient","id":"p1","meta":{"versionId":"2"},"name":[{"family":123}]}""");
        await _harness.ServeHistoryAsync([Upsert(ObservationOfFocus("obs", "1", InnerObservation("Patient/p1/_history/1")))]);
        DateTimeOffset? checkpoint = await CheckpointAsync();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
        (await CheckpointAsync()).ShouldBe(checkpoint);
        (await ReceiptAsync("obs", "1")).ShouldBe(new SourceReceipt(Key("obs", "1"), ReceiptState.Pending, 1, RunFhirSyncHandler.RefusedError, null));
        (await AssociationAsync("obs")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAMappingThatReadsThePatientEntryOfTheHydrationBundleAndAResourceWithinTheEnginesSizeLimitOnlyAlone_WhenRun_ThenTheEntryFailsAsRefusedAndHoldsTheCheckpoint()
    {
        // F220-r1: the resource alone is admitted (just under the engine's compact-input cap) and maps nothing; with the
        // Bundle envelope and a small, valid Patient the hydration is past the cap, so the engine refuses the whole Bundle as
        // a limit. The Bundle mapping could have read the Patient, and the entry fails with the committer's refusal (F220
        // skipped it with no receipt). F220-r2: a hydration not admitted is refused whatever the Patient alone gives.
        await _harness.MapTheBundlesPatientFamilyNameAsync();
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", family: "Bundled"));
        string observation = OtherObservationOfSize("hr", "1", EngineCompactInputBytes - 64);
        (await ConvertAloneAsync(observation)).SourceAdmitted.ShouldBeTrue();
        await _harness.ServeHistoryAsync([Upsert(observation)]);
        DateTimeOffset? checkpoint = await CheckpointAsync();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
        (await CheckpointAsync()).ShouldBe(checkpoint);
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        (await ReceiptAsync("hr", "1")).ShouldBe(new SourceReceipt(Key("hr", "1"), ReceiptState.Pending, 1, RunFhirSyncHandler.RefusedError, null));
        (await AssociationAsync("hr")).ShouldBeNull();
    }

    [Theory]
    [InlineData("404", RunFhirSyncHandler.PatientMissingError)]
    [InlineData("410", RunFhirSyncHandler.PatientMissingError)]
    [InlineData("too large", RunFhirSyncHandler.PatientTooLargeError)]
    [InlineData("another Patient", RunFhirSyncHandler.NotThePatientError)]
    [InlineData("a security label", RunFhirSyncHandler.RefusedError)]
    [InlineData("a meta the engine does not admit", RunFhirSyncHandler.PatientNotAdmittedError)]
    public async Task GivenAMappedResourceWhosePatientCannotBeRead_WhenRun_ThenTheEntryStillFailsWithThatPatientsText(string failure, string error)
    {
        // F220 guard: the probe maps the readings, so the Patient read decides as before.
        ServeFailedPatientRead(failure);
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 }, failure);
        view.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("bp", "1")).ShouldBe(new SourceReceipt(Key("bp", "1"), ReceiptState.Pending, 1, error, null));
        (await AssociationAsync("bp")).ShouldBeNull();
    }

    [Theory]
    [InlineData("404", RunFhirSyncHandler.PatientMissingError)]
    [InlineData("a security label", RunFhirSyncHandler.RefusedError)]
    public async Task GivenAResourceThatMapsNothingWhileItReportsALossAndAPatientThatCannotBeRead_WhenRun_ThenTheEntryStillFailsWithThatPatientsText(
        string failure, string error)
    {
        // F220 guard: the probe reports a loss (its mapped code.text a number), so the Patient read decides as before.
        ServeFailedPatientRead(failure);
        JsonObject observation = JsonNode.Parse(ObservationWithoutReadings("po", "1"))!.AsObject();
        observation["code"] = JsonNode.Parse("""{"text":123}""");
        await _harness.ServeHistoryAsync([Upsert(observation.ToJsonString())]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("po", "1")).ShouldBe(new SourceReceipt(Key("po", "1"), ReceiptState.Pending, 1, error, null));
    }

    [Fact]
    public async Task GivenAMappingThatReadsThePatientEntryOfTheHydrationBundleAndAPatientWhoseFamilyItCannotCarry_WhenRun_ThenTheEntryFailsAsLostData()
    {
        // F220 guard: the probe maps nothing and reports no loss, but the Patient is read and admitted, and the hydrated
        // conversion maps nothing (no meta.lastUpdated for the event time, a family name that is a number) while the Bundle
        // mappings report what they could not carry.
        await _harness.MapTheBundlesPatientFamilyNameAsync();
        _harness.Source.Serve($"{Base}/Patient/p1", """{"resourceType":"Patient","id":"p1","meta":{"versionId":"1"},"name":[{"family":123}]}""");
        await _harness.ServeHistoryAsync([Upsert(OtherObservation("hr", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("hr", "1")).ShouldBe(new SourceReceipt(Key("hr", "1"), ReceiptState.Pending, 1, RunFhirSyncHandler.SourceDataLossError, null));
    }

    [Fact]
    public async Task GivenAMappingThatReadsThePatientEntryOfTheHydrationBundleAndAPatientWithSomeContent_WhenRun_ThenTheLossyContentIsCommitted()
    {
        // F220 guard: the hydrated conversion is decided before any skip, so content goes to the committer as before even
        // when the probe maps nothing and some of the Patient's mapped data is lost (its family name a number).
        await _harness.MapTheBundlesPatientFamilyNameAsync();
        JsonObject patient = JsonNode.Parse(Patient("p1", family: "Bundled"))!.AsObject();
        patient["name"]![0]!["family"] = 123;
        _harness.Source.Serve($"{Base}/Patient/p1", patient.ToJsonString());
        await _harness.ServeHistoryAsync([Upsert(OtherObservation("hr", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Lossy = 1 });
        (await ReceiptAsync("hr", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenAResourceTheTemplateMapsNothingOfWhosePatientReadFailsInTransport_WhenRun_ThenTheRunStopsWithTheClientReasonAndNothingRecorded()
    {
        // F220 guard: a transport failure is the source's or the network's, retryable, so it still stops the run.
        const string Reason = "The FHIR source could not be reached, or broke off its response.";
        _harness.Source.Serve(new Uri($"{Base}/Patient/p1"), new FhirSourceRead.Failed(Reason));
        await _harness.ServeHistoryAsync([Upsert(OtherObservation("hr", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Failed),
            v => v.Reason.ShouldBe(Reason),
            v => v.Counts.ShouldBe(FhirSyncCounts.None),
            v => v.CheckpointAdvanced.ShouldBeFalse());
        (await ReceiptAsync("hr", "1")).ShouldBeNull();
        (await CheckpointAsync()).ShouldBeNull();
    }

    private void ServeFailedPatientRead(string failure)
    {
        var uri = new Uri($"{Base}/Patient/p1");
        switch (failure)
        {
            case "404":
                _harness.Source.Serve(uri, new FhirSourceRead.NotFound());
                break;
            case "410":
                _harness.Source.Serve(uri, new FhirSourceRead.Gone());
                break;
            case "too large":
                _harness.Source.Serve(uri, new FhirSourceRead.TooLarge());
                break;
            case "another Patient":
                _harness.Source.Serve(uri.AbsoluteUri, Patient("p1", servedId: "p2"));
                break;
            case "a security label":
                _harness.Source.Serve(uri.AbsoluteUri, SecurityLabelledPatient);
                break;
            case "a meta the engine does not admit":
                _harness.Source.Serve(uri.AbsoluteUri, """{"resourceType":"Patient","id":"p1","meta":{"versionId":"1","source":"a","source":"b"},"name":[{"family":"A"}]}""");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(failure), failure, null);
        }
    }

    [Fact]
    public async Task GivenAResourceWhoseOnlyMappedContentComesFromItsPatient_WhenRun_ThenThePatientIsReadAndTheHydratedCompositionIsCommitted()
    {
        await _harness.MapDescriptionFromPatientAsync();
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(ObservationWithoutReadings("po", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Lossy = 1 });
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        Composition composition = (await VersionsAsync("po")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>();
        composition.Content.ShouldNotBeNull().ShouldNotBeEmpty();
        (await ReceiptAsync("po", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenTheEngineReloadedDuringAnEntrysPatientRead_WhenRun_ThenTheEntryIsConvertedOnlyByTheRunsEngineAndTheRunStopsBeforeTheNextEntry()
    {
        // F192: a run converts with the engine it was admitted with. The reload during po's Patient read reads po's
        // description from its Patient's family name, which this Patient has none of: a hydrated conversion with the new
        // engine would map nothing (skipped), while the run's engine maps code.text into it, so po committed with content
        // shows that its probe and its hydrated conversion used the same engine. bp is about to be converted while the
        // registry holds another engine, so the run stops before it with nothing converted, read or recorded for it.
        int patientReads = 0;
        _harness.Source.ServeAwaiting(new Uri($"{Base}/Patient/p1"), async () =>
        {
            if (patientReads++ == 0)
            {
                await _harness.MapDescriptionFromPatientAsync();
            }

            return new FhirSourceRead.Succeeded(FhirIntegration.FhirIntegrationHarness.Utf8(Patient("p1", family: null)));
        });
        await _harness.ServeHistoryAsync([Upsert(ObservationWithoutReadings("po", "1")), Upsert(Observation("bp", "1", minutes: 1))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Failed),
            v => v.Reason.ShouldBe(RunFhirSyncHandler.ConfigurationChanged),
            v => v.CheckpointAdvanced.ShouldBeFalse(),
            v => (v.Counts with { Lossy = 0 }).ShouldBe(FhirSyncCounts.None with { Committed = 1 }));
        patientReads.ShouldBe(1);
        (await VersionsAsync("po")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>().Content.ShouldNotBeNull().ShouldNotBeEmpty();
        (await ReceiptAsync("po", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
        (await ReceiptAsync("bp", "1")).ShouldBeNull();
        (await AssociationAsync("bp")).ShouldBeNull();
        (await CheckpointAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task GivenTheTenantsEngineWasRemovedDuringAnEntrysPatientRead_WhenRun_ThenThePatientAdmissionCheckUsesTheRunsEngineAndTheNextEntryIsNotConverted()
    {
        // F240: the Patient alone is converted (the admission check) with the run's engine snapshot, like the probe and
        // the hydration. The engine is removed while po's Patient is read, so converting the Patient through the tenant
        // (the live registry) would find no engine and fail po: po commits only because all three conversions share
        // run.Engine. bp is then about to be converted while the registry holds no engine, so the run stops before it
        // with nothing converted, read or recorded for it, and the checkpoint stays.
        int patientReads = 0;
        _harness.Source.Serve(new Uri($"{Base}/Patient/p1"), () =>
        {
            if (patientReads++ == 0)
            {
                FhirConnectEngineRegistry registry = _harness.Integration.Registry;
                registry.TryInstall(Tenant, registry.NextTicket(), engine: null, new Dictionary<string, Domain.Templates.TemplateRevision>()).ShouldBeTrue();
            }

            return new FhirSourceRead.Succeeded(FhirIntegration.FhirIntegrationHarness.Utf8(Patient("p1", family: null)));
        });
        await _harness.ServeHistoryAsync([Upsert(Observation("po", "1")), Upsert(Observation("bp", "1", minutes: 1))]);
        DateTimeOffset? checkpoint = await CheckpointAsync();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        _harness.Integration.Registry.TryGet(Tenant, out _).ShouldBeFalse();
        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Failed),
            v => v.Reason.ShouldBe(RunFhirSyncHandler.ConfigurationChanged),
            v => v.CheckpointAdvanced.ShouldBeFalse(),
            v => (v.Counts with { Lossy = 0 }).ShouldBe(FhirSyncCounts.None with { Committed = 1 }));
        patientReads.ShouldBe(1);
        (await VersionsAsync("po")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>().Content.ShouldNotBeNull().ShouldNotBeEmpty();
        (await ReceiptAsync("po", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
        (await ReceiptAsync("bp", "1")).ShouldBeNull();
        (await AssociationAsync("bp")).ShouldBeNull();
        (await CheckpointAsync()).ShouldBe(checkpoint);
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

    /// <summary>
    /// Patients whose name the description mapping (<see cref="FhirSyncRunHarness.MapDescriptionFromPatientAsync"/>)
    /// reads, each in a form the engine does not carry: an invalid value of the Patient (source data), or more names than
    /// one read may match (a limit).
    /// </summary>
    public static TheoryData<string, string> PatientsWhoseMappedNameIsNotCarried()
    {
        string names = string.Join(",", Enumerable.Range(0, 1100).Select(i => string.Create(CultureInfo.InvariantCulture, $"{{\"family\":\"F{i}\"}}")));
        return new()
        {
            { "a number", """{"resourceType":"Patient","id":"p1","name":[{"family":123}]}""" },
            { "an empty string", """{"resourceType":"Patient","id":"p1","name":[{"family":""}]}""" },
            { "a duplicated member", """{"resourceType":"Patient","id":"p1","name":[{"family":"Smith","family":"Jones"}]}""" },
            { "an empty name", """{"resourceType":"Patient","id":"p1","name":[{}]}""" },
            { "an unpaired surrogate", """{"resourceType":"Patient","id":"p1","name":[{"family":"\ud800"}]}""" },
            { "an array", """{"resourceType":"Patient","id":"p1","name":[{"family":["Smith"]}]}""" },
            { "a name that is an object", """{"resourceType":"Patient","id":"p1","name":{"family":"Smith"}}""" },
            { "1100 names", $$"""{"resourceType":"Patient","id":"p1","name":[{{names}}]}""" },
        };
    }

    [Theory]
    [MemberData(nameof(PatientsWhoseMappedNameIsNotCarried))]
    public async Task GivenAHydratedConversionThatMapsNothingWhileItReportsLostData_WhenRun_ThenTheEntryFailsAndHoldsTheCheckpoint(string family, string patient)
    {
        // F215: the only content is the Patient's family name, which this Patient holds in a form the engine does not carry
        // (an invalid-value or mapping-limit issue), so the hydrated conversion maps nothing. That is not an unmapped
        // resource (the Patient without a name, above): skipping it would advance the checkpoint past lost data with no
        // receipt.
        await _harness.MapDescriptionFromPatientAsync();
        _harness.Source.Serve($"{Base}/Patient/p1", patient);
        await _harness.ServeHistoryAsync([Upsert(ObservationWithoutReadings("po", "1"))]);
        DateTimeOffset? checkpoint = await CheckpointAsync();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 }, family);
        view.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
        (await CheckpointAsync()).ShouldBe(checkpoint);
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        (await ReceiptAsync("po", "1")).ShouldBe(new SourceReceipt(
            Key("po", "1"),
            ReceiptState.Pending,
            1,
            "The FHIR resource version maps nothing, and its conversion reports source data it did not carry.",
            null));
        (await AssociationAsync("po")).ShouldBeNull();
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
    }

    [Theory]
    [InlineData("123")]
    [InlineData("\"\"")]
    public async Task GivenAResourceThatMapsNothingWhileItReportsAnInvalidValueOfItsOwn_WhenRun_ThenTheEntryFailsAfterItsPatientRead(string codeText)
    {
        // F215: the default description mapping reads code.text, which is not a string or is empty (invalid-value). F215b:
        // the engine names a readable Patient, so the entry is decided on its hydrated conversion, which still maps nothing
        // and reports that loss: the entry fails after the Patient read, rather than being skipped as unmapped past the
        // checkpoint.
        _harness.ServePatient("p1");
        JsonObject observation = JsonNode.Parse(ObservationWithoutReadings("po", "1"))!.AsObject();
        observation["code"] = JsonNode.Parse($$"""{"text":{{codeText}}}""");
        await _harness.ServeHistoryAsync([Upsert(observation.ToJsonString())]);
        DateTimeOffset? checkpoint = await CheckpointAsync();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
        (await CheckpointAsync()).ShouldBe(checkpoint);
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        (await ReceiptAsync("po", "1")).ShouldBe(new SourceReceipt(
            Key("po", "1"),
            ReceiptState.Pending,
            1,
            "The FHIR resource version maps nothing, and its conversion reports source data it did not carry.",
            null));
        (await AssociationAsync("po")).ShouldBeNull();
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
    }

    [Theory]
    [InlineData("https://elsewhere.example.org/r4/Patient/p1")]
    [InlineData(null)]
    public async Task GivenAnUnmappedResourceWithoutAReadablePatientWhoseScanIssuesOverflowTheIssueList_WhenRun_ThenTheEntryFailsAsLostWithoutAPatientRead(string? subject)
    {
        // F238: every note text is a number, so the engine's whole-resource scan reports each as a SourceData issue no mapping
        // raised (F219: not a loss alone). Past the list's cap (SourceLimits.MaxIssues, 256) the list ends in a summary: a
        // Limit issue with no MappingName, which IsLoss counts (it may hide a mapping's issue), so the entry fails. No
        // readable Patient is named (another server's Patient, or no subject), so the bare probe decides.
        await ServeOverflowingNotesAsync(subject);
        DateTimeOffset? checkpoint = await CheckpointAsync();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        await AssertFailedAsLostDataAsync(view, checkpoint);
        _harness.Source.Requested.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenAnUnmappedResourceWithAReadablePatientWhoseScanIssuesOverflowTheIssueList_WhenRun_ThenTheEntryFailsAsLostAfterThePatientRead()
    {
        // F238: as above, decided on the hydrated conversion, whose scan overflows the list the same way.
        _harness.ServePatient("p1");
        await ServeOverflowingNotesAsync("Patient/p1");
        DateTimeOffset? checkpoint = await CheckpointAsync();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        await AssertFailedAsLostDataAsync(view, checkpoint);
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
    }

    private async Task ServeOverflowingNotesAsync(string? subject)
    {
        // More than SourceLimits.MaxIssues (256) numbers where a note text must be a string.
        const int Notes = 300;
        JsonObject observation = JsonNode.Parse(OtherObservation("hr", "1", subject))!.AsObject();
        var notes = new JsonArray();
        for (int i = 0; i < Notes; i++)
        {
            notes.Add(new JsonObject { ["text"] = i });
        }

        observation["note"] = notes;
        await _harness.ServeHistoryAsync([Upsert(observation.ToJsonString())]);
    }

    private async Task AssertFailedAsLostDataAsync(FhirSyncRunView view, DateTimeOffset? checkpoint)
    {
        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
        (await CheckpointAsync()).ShouldBe(checkpoint);
        (await ReceiptAsync("hr", "1")).ShouldBe(new SourceReceipt(
            Key("hr", "1"),
            ReceiptState.Pending,
            1,
            "The FHIR resource version maps nothing, and its conversion reports source data it did not carry.",
            null));
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
    }

    [Theory]
    [InlineData("https://elsewhere.example.org/r4/Patient/p1")]
    [InlineData(null)]
    public async Task GivenAResourceWithoutAReadablePatientThatMapsNothingWhileItReportsAnInvalidValue_WhenRun_ThenTheEntryFailsWithoutAPatientRead(string? subject)
    {
        // F215b: no readable Patient of the source is named (another server's Patient, or no subject), so the probe decides:
        // it maps nothing and reports an invalid value of its own (code.text a number) but no unresolved reference.
        JsonObject observation = JsonNode.Parse(ObservationWithoutReadings("po", "1"))!.AsObject();
        observation["code"] = JsonNode.Parse("""{"text":123}""");
        if (subject is null)
        {
            observation.Remove("subject");
        }
        else
        {
            observation["subject"] = new JsonObject { ["reference"] = subject };
        }

        await _harness.ServeHistoryAsync([Upsert(observation.ToJsonString())]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
        _harness.Source.Requested.Count.ShouldBe(1);
        (await ReceiptAsync("po", "1")).ShouldBe(new SourceReceipt(
            Key("po", "1"),
            ReceiptState.Pending,
            1,
            "The FHIR resource version maps nothing, and its conversion reports source data it did not carry.",
            null));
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
        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Failed = 1, Lossy = 1 });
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
    public async Task GivenAValidEntryWhosePatientReadFailsInTheNetworkBeforeAForeignEntry_WhenRun_ThenTheRunFailsWithTheClientsReasonAndReportsTheForeignEntry()
    {
        // Kite R24b-r2: the completed walk already holds the foreign entry (04:03), so the run view reports it although the
        // run stops at the valid entry before it (04:02), whose Patient read fails in transport.
        const string Reason = "The FHIR source did not answer within the request timeout.";
        _harness.Source.Serve(new Uri($"{Base}/Patient/p1"), new FhirSourceRead.Failed(Reason));
        await _harness.ServeHistoryAsync([
            Upsert(Observation("bp", "1")),
            WithFullUrl(Upsert(Observation("bp-other", "1", minutes: 1)), "https://other.example/fhir/Observation/bp-other")]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Failed),
            v => v.Reason.ShouldBe(Reason),
            v => v.ForeignEntryError.ShouldBe(RunFhirSyncHandler.ForeignFullUrlError),
            v => v.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 }),
            v => v.CheckpointAdvanced.ShouldBeFalse());
        (await ReceiptAsync("bp", "1")).ShouldBeNull();
        (await ReceiptAsync("bp-other", "1")).ShouldBeNull();
        (await CheckpointAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAPatientReadLargerThanOneResponse_WhenRun_ThenTheEntryFailsWithTheFixedTextHoldingTheCheckpointAndTheRunCompletes()
    {
        // Kite R24b-r2: the client's typed TooLarge for a Patient is the entry's failure (that Patient answers the same
        // every time), not the run's: the rest of the window is applied.
        _harness.Source.Serve(new Uri($"{Base}/Patient/p1"), new FhirSourceRead.TooLarge());
        _harness.ServePatient("p2");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1")), Upsert(Observation("bp-2", "1", patient: "p2", minutes: 1))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Completed),
            v => v.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Failed = 1, Lossy = 1 }),
            v => v.CheckpointAdvanced.ShouldBeFalse(),
            v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
        (await ReceiptAsync("bp", "1")).ShouldNotBeNull().LastError
            .ShouldBe("The FHIR source's response is larger than the sync job reads (MaxResponseBytes).");
        (await ReceiptAsync("bp-2", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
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
    public async Task GivenABacklogOfMorePagesThanOneRunReads_WhenRunRepeatedly_ThenEveryRunAdvancesTheCheckpointToItsWindowsEndUntilEveryEntryIsCommitted()
    {
        // Kite ITEM10: one page per run and one entry per page, so a window holding both entries never fits one run; a
        // run that always walked the whole window from the checkpoint stopped every time and never moved it.
        _harness.Options.MaxPagesPerRun = 1;
        _harness.Options.PageSize = 1;
        _harness.ServePatient("p1");
        _harness.ServeHistorySource(Upsert(Observation("bp-a", "1", minutes: -60)), Upsert(Observation("bp-b", "1")));
        DateTimeOffset? checkpoint = null;
        int runs = 0;

        while ((await ReceiptAsync("bp-a", "1"))?.State != ReceiptState.Committed || (await ReceiptAsync("bp-b", "1"))?.State != ReceiptState.Committed)
        {
            (++runs).ShouldBeLessThanOrEqualTo(20);
            FhirSyncRunView view = (await _harness.RunAsync()).Value;

            view.ShouldSatisfyAllConditions(
                v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Completed),
                v => v.CheckpointAdvanced.ShouldBeTrue(),
                v => v.Reason.ShouldBeNull());
            DateTimeOffset reached = (await CheckpointAsync()).ShouldNotBeNull();
            reached.ShouldBe(view.Window.End);
            reached.ShouldBeGreaterThan(checkpoint ?? DateTimeOffset.MinValue);
            checkpoint = reached;
            _harness.Time.Advance(TimeSpan.FromMinutes(1));
        }

        // Each run halves its span after the checkpoint until it holds at most one entry, the overlap included.
        runs.ShouldBe(10);
        (await VersionsAsync("bp-a")).ShouldHaveSingleItem();
        (await VersionsAsync("bp-b")).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task GivenAWindowWithMorePagesThanOneRunReads_WhenRun_ThenItsSpanAfterTheCheckpointIsHalvedUntilItFitsAndTheCheckpointIsTheShrunkEnd()
    {
        // Both entries are at 04:02 on 15 December: the first window (from 1 December, the initial start, to 04:04:36.789)
        // holds two pages; its first half, to 02:02:18.3945 on 8 December, holds none.
        _harness.Options.MaxPagesPerRun = 1;
        _harness.Options.PageSize = 1;
        _harness.ServeHistorySource(Upsert(Observation("bp-a", "1")), Upsert(Observation("bp-b", "1")));
        var shrunk = new FhirSyncWindow(
            new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 8, 2, 2, 18, TimeSpan.Zero).AddTicks(3_945_000));

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldBe(new FhirSyncRunView(Tenant, FhirSyncRunOutcome.Completed, shrunk, 2, FhirSyncCounts.None, true, null));
        (await CheckpointAsync()).ShouldBe(shrunk.End);
        _harness.Source.Requested.Count.ShouldBe(2);
    }

    [Fact]
    public async Task GivenACheckpointWithABacklogJustAfterIt_WhenTheWindowIsShrunk_ThenItsEndIsHalvedTowardTheCheckpointNotTheOverlapsStartAndTheCheckpointAdvances()
    {
        // The window runs from 03:56:50 (the checkpoint, 04:01:50, minus the 5-minute overlap) to 04:04:36.789, with
        // entries at 04:02 and 04:03 and room for one. Its span after the checkpoint, 166.789 s, halves to 04:03:13.3945
        // (both entries) and then to 04:02:31.69725 (one). Halving toward the window's start instead would end it before
        // the checkpoint, where completing it could never move the checkpoint.
        var checkpoint = new DateTimeOffset(2026, 12, 15, 4, 1, 50, TimeSpan.Zero);
        (await _harness.Store.TryAdvanceCheckpointAsync(Tenant, Base, null, checkpoint, CancellationToken.None)).ShouldBeTrue();
        _harness.Options.MaxPagesPerRun = 1;
        _harness.Options.PageSize = 1;
        _harness.ServePatient("p1");
        _harness.ServeHistorySource(Upsert(Observation("bp-a", "1")), Upsert(Observation("bp-b", "1", minutes: 1)));
        var shrunk = new FhirSyncWindow(checkpoint.AddMinutes(-5), new DateTimeOffset(2026, 12, 15, 4, 2, 31, TimeSpan.Zero).AddTicks(6_972_500));

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldBe(new FhirSyncRunView(Tenant, FhirSyncRunOutcome.Completed, shrunk, 3, FhirSyncCounts.None with { Committed = 1, Lossy = 1 }, true, null)
        {
            IssueCategories = FhirSyncIssueCategories.None.Add(FhirConnectIssueCategory.Configuration, 4).Add(FhirConnectIssueCategory.SourceData, 10),
        });
        (await CheckpointAsync()).ShouldBe(shrunk.End);
        (await ReceiptAsync("bp-a", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
        (await ReceiptAsync("bp-b", "1")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAWindowLargerThanMaxWindowBytes_WhenRun_ThenItIsShrunkUntilItFitsAndTheCheckpointIsTheShrunkEnd()
    {
        string first = Upsert(Observation("bp-a", "1"));
        _harness.Options.MaxWindowBytes = FhirIntegration.FhirIntegrationHarness.Utf8(HistoryPage(null, first)).Length;
        _harness.ServeHistorySource(first, Upsert(Observation("bp-b", "1")));
        var shrunk = new FhirSyncWindow(
            new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 8, 2, 2, 18, TimeSpan.Zero).AddTicks(3_945_000));

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldBe(new FhirSyncRunView(Tenant, FhirSyncRunOutcome.Completed, shrunk, 2, FhirSyncCounts.None, true, null));
        (await CheckpointAsync()).ShouldBe(shrunk.End);
    }

    [Fact]
    public async Task GivenMoreEntriesAtOneInstantThanOneRunReads_WhenTheWindowIsShrunkToItsMinimumSpan_ThenTheRunFailsWithTheCheckpointUnchangedAndNothingCommitted()
    {
        // The window starts at the entries' instant and spans 156.789 s: halved five times (78.3945, 39.19725, 19.598625,
        // 9.7993125, then the 5 s minimum rather than 4.89965625) it still holds both, so six walks of one page each.
        _harness.Options.MaxPagesPerRun = 1;
        _harness.Options.PageSize = 1;
        _harness.Options.InitialStart = Updated;
        _harness.ServePatient("p1");
        _harness.ServeHistorySource(Upsert(Observation("bp-a", "1")), Upsert(Observation("bp-b", "1")));

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldBe(new FhirSyncRunView(
            Tenant,
            FhirSyncRunOutcome.Failed,
            new FhirSyncWindow(Updated, Updated.AddSeconds(5)),
            6,
            FhirSyncCounts.None,
            false,
            "The history after the checkpoint does not fit one run's bounds even in the shortest window a run reads; raise MaxPagesPerRun, PageSize or MaxWindowBytes."));
        _harness.Source.Requested.Count.ShouldBe(6);
        (await CheckpointAsync()).ShouldBeNull();
        (await ReceiptAsync("bp-a", "1")).ShouldBeNull();
        (await ReceiptAsync("bp-b", "1")).ShouldBeNull();
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAPageLargerThanMaxResponseBytesInTheWholeWindowButNotInAShrunkOne_WhenRunRepeatedly_ThenEveryRunAdvancesTheCheckpointUntilEveryEntryIsCommitted()
    {
        // Two entries fit one page (PageSize 2) but not one response (MaxResponseBytes holds a page of one), so the
        // window holding both can never be read; one holding a single entry can. The harness answers the larger page with
        // the client's typed FhirSourceRead.TooLarge, and the run shrinks the window as for too many pages or bytes, so
        // the backlog is caught up over successive runs instead of failing every run.
        string first = Upsert(Observation("bp-a", "1", minutes: -60));
        string second = Upsert(Observation("bp-b", "1"));
        _harness.Options.PageSize = 2;
        _harness.Options.MaxResponseBytes = FhirIntegration.FhirIntegrationHarness.Utf8(HistoryPage(null, first)).Length;
        FhirIntegration.FhirIntegrationHarness.Utf8(HistoryPage(null, second, first)).Length.ShouldBeGreaterThan(_harness.Options.MaxResponseBytes);
        _harness.ServePatient("p1");
        _harness.ServeHistorySource(first, second);
        DateTimeOffset? checkpoint = null;
        int runs = 0;

        while ((await ReceiptAsync("bp-a", "1"))?.State != ReceiptState.Committed || (await ReceiptAsync("bp-b", "1"))?.State != ReceiptState.Committed)
        {
            (++runs).ShouldBeLessThanOrEqualTo(20);
            FhirSyncRunView view = (await _harness.RunAsync()).Value;

            view.ShouldSatisfyAllConditions(
                v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Completed),
                v => v.CheckpointAdvanced.ShouldBeTrue(),
                v => v.Reason.ShouldBeNull());
            DateTimeOffset reached = (await CheckpointAsync()).ShouldNotBeNull();
            reached.ShouldBe(view.Window.End);
            reached.ShouldBeGreaterThan(checkpoint ?? DateTimeOffset.MinValue);
            checkpoint = reached;
            _harness.Time.Advance(TimeSpan.FromMinutes(1));
        }

        (await VersionsAsync("bp-a")).ShouldHaveSingleItem();
        (await VersionsAsync("bp-b")).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task GivenAPageLargerThanMaxResponseBytesEvenInTheMinimumSpan_WhenRun_ThenTheRunFailsWithThePageTextTheCheckpointUnchangedAndNothingCommitted()
    {
        // Both entries are at one instant, so every shrunk window still answers them in one page, which is larger than one
        // response: after the 5 s minimum span the run fails with the text naming the operator's action for a page.
        string first = Upsert(Observation("bp-a", "1"));
        _harness.Options.PageSize = 2;
        _harness.Options.MaxResponseBytes = FhirIntegration.FhirIntegrationHarness.Utf8(HistoryPage(null, first)).Length;
        _harness.Options.InitialStart = Updated;
        _harness.ServePatient("p1");
        _harness.ServeHistorySource(first, Upsert(Observation("bp-b", "1")));

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.ShouldBe(new FhirSyncRunView(
            Tenant,
            FhirSyncRunOutcome.Failed,
            new FhirSyncWindow(Updated, Updated.AddSeconds(5)),
            6,
            FhirSyncCounts.None,
            false,
            "A history page is larger than MaxResponseBytes even in the shortest window a run reads; lower PageSize or raise MaxResponseBytes."));
        (await CheckpointAsync()).ShouldBeNull();
        (await ReceiptAsync("bp-a", "1")).ShouldBeNull();
        (await ReceiptAsync("bp-b", "1")).ShouldBeNull();
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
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
        rerun.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 2, Lossy = 2 });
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
        rerun.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Replayed = 1, Lossy = 1 });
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

        // One run commits the version. The other read no committed receipt before the winner's commit, then either met the
        // winner's receipt at its own write (replayed) or read the winner's association after it and ordered the version
        // against the equal stored one (superseded, skipped): both are allowed interleavings, and neither writes anything.
        FhirSyncCounts[] counts = [.. views.Select(v => v.Counts).OrderByDescending(c => c.Committed)];
        counts[0].ShouldBe(FhirSyncCounts.None with { Committed = 1, Lossy = 1 });
        counts[1].ShouldBeOneOf(FhirSyncCounts.None with { Replayed = 1 }, FhirSyncCounts.None with { Skipped = 1 });

        // Exactly one run's checkpoint compare-and-set succeeded, whichever committed.
        views.Select(v => (v.CheckpointAdvanced, v.Reason)).OrderBy(v => v.CheckpointAdvanced).ShouldBe(
            [(false, RunFhirSyncHandler.CheckpointMoved), (true, null)]);
        (await VersionsAsync("bp")).ShouldHaveSingleItem();
        (await ReceiptAsync("bp", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
        (await CheckpointAsync()).ShouldBe(window.End);
    }


    [Fact]
    public async Task GivenARunWhoseDeadlinePassesWhileTheSourceHoldsAPage_WhenRun_ThenTheRunFailsWithTheTimeoutWithoutRequestingTheNextPageAndTheCheckpointStays()
    {
        string[] uris = await _harness.ServeHistoryAsync([Upsert(Observation("bp-1", "1"))], [Upsert(Observation("bp-2", "1"))]);
        var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.Source.ServeAwaiting(new Uri(uris[0]), async cancellationToken =>
        {
            // The source does not answer the first page until the run cancels the read.
            reading.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("The read was not canceled.");
        });
        var clock = new TimerClock(_harness.Time);
        TimeSpan runTimeout = _harness.Options.RunTimeout;

        Task<OpenEhrResult<FhirSyncRunView>> running = _harness.Handler(timeProvider: clock).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None);
        await reading.Task.WaitAsync(HangGuard);
        clock.Advance(runTimeout - TimeSpan.FromTicks(1));
        running.IsCompleted.ShouldBeFalse();
        clock.Advance(TimeSpan.FromTicks(1));
        FhirSyncRunView view = (await running.WaitAsync(HangGuard)).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(FhirSyncRunOutcome.Failed),
            v => v.Reason.ShouldBe(RunFhirSyncHandler.RunTimedOut),
            v => v.CheckpointAdvanced.ShouldBeFalse());
        _harness.Source.Requested.ShouldBe([uris[0]]);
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
    public async Task GivenAUnitOfWorkThatEnforcesTheCommitPreconditionsButNotTheWholeSubjectLink_WhenRun_ThenRefusedBeforeAnyRead()
    {
        // A store that compares only the subject key would let an EHR_STATUS change of the link's scheme or party type with
        // the same key pass the precondition (F163), so it cannot run the job either.
        IEnforcesCommitPreconditions keyOnly = Substitute.For<IEnforcesCommitPreconditions>();
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");

        OpenEhrResult<FhirSyncRunView> result = await _harness.Handler(unitOfWork: keyOnly)
            .HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("This server's storage cannot run the FHIR sync job safely."));
        _harness.Source.Requested.ShouldBeEmpty();
        keyOnly.ReceivedCalls().ShouldBeEmpty();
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
    public async Task GivenAnIngestionStoreWithTheCheckpointPortButWithoutTheReceiptQuery_WhenRun_ThenRefusedBeforeAnyRead()
    {
        // Every port but the receipt query: the failed receipts a run leaves behind could not be listed for an operator.
        IIngestionStore ingestion = Substitute.For<IIngestionStore, IIngestionCheckpointStore>();
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");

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
    public async Task GivenLossyConversionsCommittedAndUpdated_WhenRun_ThenTheMeterCountsTheirFidelityAndIssueCategoriesAndNoSourceValue()
    {
        List<(string Instrument, double Value, Dictionary<string, object?> Tags)> measurements = [];
        using MeterListener listener = Listen(measurements);
        _harness.ServePatient("p1");

        // The vendored blood pressure Observation of the $commit and $toopenehr tests: its conversion with its Patient is
        // lossy (4 configuration and 10 source-data warnings each time), committed, then its next version updated.
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1")), Upsert(Observation("bp", "2", minutes: 1))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        measurements.Where(m => m.Instrument == "fhir_sync.fidelity")
            .Select(m => (m.Value, Fidelity: m.Tags["fidelity"], Tenant: m.Tags["tenant"], m.Tags.Count))
            .ShouldBe([(1d, (object?)"lossy", (object?)3, 2), (1d, "lossy", 3, 2)]);
        measurements.Where(m => m.Instrument == "fhir_sync.issues")
            .GroupBy(m => (string)m.Tags["category"]!, StringComparer.Ordinal)
            .Select(g => (Category: g.Key, Issues: g.Sum(m => m.Value), Tags: g.Max(m => m.Tags.Count), Tenant: g.Select(m => m.Tags["tenant"]).Distinct().Single()))
            .OrderBy(g => g.Category, StringComparer.Ordinal)
            .ShouldBe([("configuration", 8d, 2, (object?)3), ("source-data", 20d, 2, 3)]);
        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Updated = 1, Lossy = 2 });
        view.IssueCategories.ShouldBe(FhirSyncIssueCategories.None
            .Add(FhirConnectIssueCategory.Configuration, 8)
            .Add(FhirConnectIssueCategory.SourceData, 20));
        view.IssueCategories.Keys.ShouldBe(["configuration", "source-data"]);
    }

    [Fact]
    public async Task GivenALosslessConversion_WhenCommitted_ThenTheMeterCountsItLosslessWithNoIssue()
    {
        List<(string Instrument, double Value, Dictionary<string, object?> Tags)> measurements = [];
        using MeterListener listener = Listen(measurements);
        await _harness.MapOnlyTheSubjectsFamilyNameAsync();
        _harness.ServePatient("p1");
        await _harness.ServeHistoryAsync([Upsert(ObservationOfPatient("obs", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        measurements.Where(m => m.Instrument == "fhir_sync.fidelity")
            .Select(m => (m.Value, Fidelity: m.Tags["fidelity"], Tenant: m.Tags["tenant"], m.Tags.Count))
            .ShouldBe([(1d, (object?)"lossless", (object?)3, 2)]);
        measurements.ShouldNotContain(m => m.Instrument == "fhir_sync.issues");
        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1 });
        view.IssueCategories.ShouldBe(FhirSyncIssueCategories.None);
        view.IssueCategories.Count.ShouldBe(0);
    }

    [Theory]
    [InlineData("Patient/p1/_history/1")]
    [InlineData(Base + "/Patient/p1/_history/1")]
    public async Task GivenAVersionedSubjectReferenceAndANewerCurrentPatient_WhenRun_ThenThatVersionIsReadAndItsContentIsCommitted(string reference)
    {
        // F196: the reference names version 1; the source's current Patient is version 2. The mapping follows the
        // reference, which resolves only to the version it names, so hydrating with the current Patient maps nothing.
        await _harness.MapOnlyTheSubjectsFamilyNameAsync();
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", family: "Current", version: "2"));
        _harness.Source.Serve($"{Base}/Patient/p1/_history/1", Patient("p1", family: "Original", version: "1"));
        await _harness.ServeHistoryAsync([Upsert(ObservationOfSubject("obs", "1", reference))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1 });
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1/_history/1");
        _harness.Source.Requested.ShouldNotContain($"{Base}/Patient/p1");
        string composition = OpenEhrJson.Serialize((await VersionsAsync("obs")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>());
        composition.ShouldContain("\"Original\"");
        composition.ShouldNotContain("Current");
        (await ReceiptAsync("obs", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Theory]
    [InlineData("2")]
    [InlineData(null)]
    public async Task GivenAVersionedSubjectReference_WhenTheVersionedReadAnswersAnotherVersion_ThenTheEntryFailsAsNotThePatient(string? servedVersion)
    {
        // The source answers the versioned read with another version (or none): it is not the Patient the reference names.
        await _harness.MapOnlyTheSubjectsFamilyNameAsync();
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", family: "Current", version: "2"));
        string served = Patient("p1", family: "Original", version: servedVersion ?? "1");
        JsonObject patient = JsonNode.Parse(served)!.AsObject();
        if (servedVersion is null)
        {
            patient["meta"]!.AsObject().Remove("versionId");
        }

        _harness.Source.Serve($"{Base}/Patient/p1/_history/1", patient.ToJsonString());
        await _harness.ServeHistoryAsync([Upsert(ObservationOfSubject("obs", "1", "Patient/p1/_history/1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        _harness.Source.Requested.ShouldNotContain($"{Base}/Patient/p1");
        (await ReceiptAsync("obs", "1")).ShouldBe(new SourceReceipt(Key("obs", "1"), ReceiptState.Pending, 1, RunFhirSyncHandler.NotThePatientError, null));
        (await AssociationAsync("obs")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnUnversionedSubjectReference_WhenRun_ThenTheCurrentPatientIsReadWhateverItsVersion()
    {
        await _harness.MapOnlyTheSubjectsFamilyNameAsync();
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", family: "Current", version: "2"));
        await _harness.ServeHistoryAsync([Upsert(ObservationOfPatient("obs", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1 });
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        _harness.Source.Requested.ShouldNotContain(uri => uri.Contains("/_history/", StringComparison.Ordinal));
        OpenEhrJson.Serialize((await VersionsAsync("obs")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>()).ShouldContain("\"Current\"");
    }

    [Fact]
    public async Task GivenAnUnversionedSubjectAndAPatientMemberTheEngineIgnoresNamingAnOlderVersion_WhenRun_ThenTheCurrentPatientIsRead()
    {
        // F196-r1: Observation has no `patient` element, so the engine's subject is only the unversioned `subject`. The
        // extra member naming version 1 must not make hydration read (and commit) that older version.
        await _harness.MapOnlyTheSubjectsFamilyNameAsync();
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", family: "Current", version: "2"));
        _harness.Source.Serve($"{Base}/Patient/p1/_history/1", Patient("p1", family: "Original", version: "1"));
        JsonObject observation = JsonNode.Parse(ObservationOfPatient("obs", "1"))!.AsObject();
        observation["patient"] = new JsonObject { ["reference"] = "Patient/p1/_history/1" };
        await _harness.ServeHistoryAsync([Upsert(observation.ToJsonString())]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        // Lossy: the engine reports the member Observation does not have as unmapped.
        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Lossy = 1 });
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        _harness.Source.Requested.ShouldNotContain(uri => uri.Contains("/_history/", StringComparison.Ordinal));
        string composition = OpenEhrJson.Serialize((await VersionsAsync("obs")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>());
        composition.ShouldContain("\"Current\"");
        composition.ShouldNotContain("Original");
    }

    [Theory]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"1","\ud800 an undecodable name":"x"},"name":[{"family":"Original"}]}""")]
    [InlineData("""{"resourceType":"Patient","id":"p1","meta":{"versionId":"2","versionId":"1"},"name":[{"family":"Original"}]}""")]
    [InlineData("""{"resourceType":"Patient","id":"other","id":"p1","meta":{"versionId":"1"},"name":[{"family":"Original"}]}""")]
    public async Task GivenAVersionedReadWhoseIdentityFieldsAreMalformed_WhenRun_ThenTheEntryFailsAsNotThePatientAndTheRunContinues(string served)
    {
        // F196-r1: an undecodable member name under meta, a duplicate meta.versionId or a duplicate id: the identity
        // cannot be read for certain, so the answer is not the Patient (an item failure), never an exception that ends
        // the run, nor the last duplicate's value.
        await _harness.MapOnlyTheSubjectsFamilyNameAsync();
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", family: "Current", version: "2"));
        _harness.Source.Serve($"{Base}/Patient/p1/_history/1", served);
        await _harness.ServeHistoryAsync([Upsert(ObservationOfSubject("obs", "1", "Patient/p1/_history/1")), Upsert(ObservationOfPatient("next", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Failed = 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync("obs", "1")).ShouldBe(new SourceReceipt(Key("obs", "1"), ReceiptState.Pending, 1, RunFhirSyncHandler.NotThePatientError, null));
        (await AssociationAsync("obs")).ShouldBeNull();
        (await ReceiptAsync("next", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenAVersionedSubjectReferenceWithTheSourcesDefaultPortWritten_WhenRun_ThenThatVersionIsRead()
    {
        // F196-r1: the engine compares the reference's base canonically (default port removed), so it is the source's
        // Patient, and the version it names is the one read, from the configured base.
        await _harness.MapOnlyTheSubjectsFamilyNameAsync();
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", family: "Current", version: "2"));
        _harness.Source.Serve($"{Base}/Patient/p1/_history/1", Patient("p1", family: "Original", version: "1"));
        await _harness.ServeHistoryAsync([Upsert(ObservationOfSubject("obs", "1", "https://fhir.example.org:443/r4/Patient/p1/_history/1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1 });
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1/_history/1");
        _harness.Source.Requested.ShouldNotContain($"{Base}/Patient/p1");
        string composition = OpenEhrJson.Serialize((await VersionsAsync("obs")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>());
        composition.ShouldContain("\"Original\"");
        composition.ShouldNotContain("Current");
    }

    [Fact]
    public async Task GivenAVersionedSubjectAndAContainedParametersWhoseObservationNamesThePatientUnversioned_WhenRun_ThenTheVersionTheSubjectNamesIsRead()
    {
        // F196-r2: the version is read only from the entry resource's own top-level subject element. The contained
        // Parameters (its group ends in null, which the engine drops) holds an Observation naming the Patient without a
        // version; nested references do not affect the version read.
        await _harness.MapOnlyTheSubjectsFamilyNameAsync();
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", family: "Current", version: "2"));
        _harness.Source.Serve($"{Base}/Patient/p1/_history/1", Patient("p1", family: "Original", version: "1"));
        JsonObject observation = JsonNode.Parse(ObservationOfSubject("obs", "1", "Patient/p1/_history/1"))!.AsObject();
        observation["contained"] = JsonNode.Parse(
            """[{"resourceType":"Parameters","id":"ps","parameter":[{"name":"x","resource":{"resourceType":"Observation","id":"inner","status":"final","code":{"text":"x"},"subject":{"reference":"Patient/p1"}}},null]}]""");
        await _harness.ServeHistoryAsync([Upsert(observation.ToJsonString())]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1/_history/1");
        _harness.Source.Requested.ShouldNotContain($"{Base}/Patient/p1");

        // Lossy: the conversion reports content it does not map.
        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Lossy = 1 });
        string composition = OpenEhrJson.Serialize((await VersionsAsync("obs")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>());
        composition.ShouldContain("\"Original\"");
        composition.ShouldNotContain("Current");
    }

    [Fact]
    public async Task GivenALatestReadWhosePatientHasADuplicateVersionId_WhenRun_ThenTheEntryFailsAsNotThePatientAndTheRunContinues()
    {
        // F196-r2: a latest read requires no version, but a meta.versionId it supplies is read strictly (once,
        // decodable, a FHIR id): a duplicate is not the Patient, rather than a bundle whose Patient the engine drops.
        await _harness.MapOnlyTheSubjectsFamilyNameAsync();
        _harness.Source.Serve(
            $"{Base}/Patient/p1", """{"resourceType":"Patient","id":"p1","meta":{"versionId":"2","versionId":"2"},"name":[{"family":"Current"}]}""");
        _harness.Source.Serve($"{Base}/Patient/p2", Patient("p2", family: "Next", version: "1"));
        await _harness.ServeHistoryAsync([Upsert(ObservationOfPatient("obs", "1")), Upsert(ObservationOfPatient("next", "1", patient: "p2"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Failed = 1 });
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        (await ReceiptAsync("obs", "1")).ShouldBe(new SourceReceipt(Key("obs", "1"), ReceiptState.Pending, 1, RunFhirSyncHandler.NotThePatientError, null));
        (await AssociationAsync("obs")).ShouldBeNull();
        (await ReceiptAsync("next", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Theory]
    [InlineData("Patient/p1", """{"resourceType":"Patient","id":"p1","meta":{},"name":[{"family":"Current"}]}""")]
    [InlineData("Patient/p1", """{"resourceType":"Patient","id":"p1","meta":{"source":"a","source":"b"},"name":[{"family":"Current"}]}""")]
    [InlineData("Patient/p1/_history/1", """{"resourceType":"Patient","id":"p1","meta":{"versionId":"1","tag":[{}]},"name":[{"family":"Current"}]}""")]
    [InlineData("Patient/p1/_history/1", """{"resourceType":"Patient","id":"p1","meta":{"versionId":"1","source":"a","source":"b"},"name":[{"family":"Current"}]}""")]
    public async Task GivenAPatientWhoseMetaTheEngineDoesNotAdmit_WhenRun_ThenTheEntryFailsAsNotAdmittedAndHoldsTheCheckpoint(string subject, string patient)
    {
        // F201: the job's identity checks accept these Patients (their id and version read for certain), but the engine's
        // admission refuses a resource whose meta holds an empty object or a duplicate member, so it drops the Patient
        // from the hydration Bundle. The hydrated conversion then maps nothing; it is not unmapped (its Patient was never
        // read), so the entry fails with a receipt and holds the checkpoint instead of being skipped past it.
        await _harness.MapOnlyTheSubjectsFamilyNameAsync();
        string path = subject.Replace("Patient/", string.Empty, StringComparison.Ordinal);
        _harness.Source.Serve($"{Base}/Patient/{path}", patient);
        await _harness.ServeHistoryAsync([Upsert(ObservationOfSubject("obs", "1", subject))]);
        DateTimeOffset? checkpoint = await CheckpointAsync();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
        (await CheckpointAsync()).ShouldBe(checkpoint);
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/{path}");
        (await ReceiptAsync("obs", "1")).ShouldBe(new SourceReceipt(Key("obs", "1"), ReceiptState.Pending, 1, RunFhirSyncHandler.PatientNotAdmittedError, null));
        (await AssociationAsync("obs")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAVersionedReadWhosePatientHasAnEmptyMeta_WhenRun_ThenTheEntryFailsAsNotThePatientBeforeConversion()
    {
        // F201: an empty meta on a versioned read supplies no version, so the job's own version check refuses it before
        // the engine sees it.
        await _harness.MapOnlyTheSubjectsFamilyNameAsync();
        _harness.Source.Serve($"{Base}/Patient/p1/_history/1", """{"resourceType":"Patient","id":"p1","meta":{},"name":[{"family":"Current"}]}""");
        await _harness.ServeHistoryAsync([Upsert(ObservationOfSubject("obs", "1", "Patient/p1/_history/1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        (await ReceiptAsync("obs", "1")).ShouldBe(new SourceReceipt(Key("obs", "1"), ReceiptState.Pending, 1, RunFhirSyncHandler.NotThePatientError, null));
    }

    [Fact]
    public async Task GivenABloodPressureObservationWhosePatientTheEngineDoesNotAdmit_WhenRun_ThenTheEntryFailsAsNotAdmittedRatherThanAsRefused()
    {
        // F201: the hydrated conversion still maps the readings but names no subject once the engine drops the Patient;
        // the entry fails with the Patient's fixed text, not the committer's generic refusal.
        _harness.Source.Serve($"{Base}/Patient/p1", """{"resourceType":"Patient","id":"p1","meta":{},"name":[{"family":"Current"}]}""");
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        (await ReceiptAsync("bp", "1")).ShouldBe(new SourceReceipt(Key("bp", "1"), ReceiptState.Pending, 1, RunFhirSyncHandler.PatientNotAdmittedError, null));
        (await AssociationAsync("bp")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenALatestReadWhosePatientHasNoMeta_WhenRun_ThenTheEntryCommitsWithThePatientsContent()
    {
        // F201 guard: a Patient without meta is admitted and establishes the subject, so the entry commits.
        await _harness.MapOnlyTheSubjectsFamilyNameAsync();
        _harness.Source.Serve($"{Base}/Patient/p1", """{"resourceType":"Patient","id":"p1","name":[{"family":"Current"}]}""");
        await _harness.ServeHistoryAsync([Upsert(ObservationOfPatient("obs", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("obs", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
        OpenEhrJson.Serialize((await VersionsAsync("obs")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>()).ShouldContain("\"Current\"");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAValidPatientPaddedWithWhitespacePastTheEnginesRawLimitUnderARaisedMaxResponseBytes_WhenRun_ThenTheEntryCommits(bool leading)
    {
        // F201-r2: MaxResponseBytes has no upper bound (the validator only requires it positive), so a tenant may read a
        // body past the engine's 8 MiB raw input limit (SourceLimits.MaxRawBytes), formatting included. Only the Patient's
        // JSON value, without that whitespace, is embedded in the hydration Bundle, so the engine admits it there; probing
        // the whole response alone hit the raw limit and failed the entry (and held the checkpoint) as not admitted.
        const int Padding = 8 * 1024 * 1024 + 1024;
        const string Json = """{"resourceType":"Patient","id":"p1","name":[{"family":"Current"}]}""";
        string padded = leading ? new string(' ', Padding) + Json : Json + new string(' ', Padding);
        await _harness.MapOnlyTheSubjectsFamilyNameAsync();
        _harness.Options.MaxResponseBytes = 16 * 1024 * 1024;
        _harness.Source.Serve($"{Base}/Patient/p1", padded);
        await _harness.ServeHistoryAsync([Upsert(ObservationOfPatient("obs", "1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("obs", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
        OpenEhrJson.Serialize((await VersionsAsync("obs")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>()).ShouldContain("\"Current\"");
    }

    [Fact]
    public async Task GivenAPatientTheEngineDropsWhileANestedReferenceStillNamesItAsTheSubject_WhenRun_ThenTheEntryFailsAsNotAdmittedAndHoldsTheCheckpoint()
    {
        // F201-r1: the mapping reads the Patient through `focus`, which is not a subject element, and the only subject is
        // an absolute reference to that Patient inside a contained Bundle. With meta:{} the engine drops the Patient entry
        // from the hydration Bundle, yet the nested literal still establishes Patient/p1 as the subject, so the subject
        // alone cannot tell; the conversion maps nothing. The entry fails on the Patient's admission instead of being
        // skipped without a receipt.
        await _harness.MapOnlyTheSubjectsFamilyNameAsync("focus");
        _harness.Source.Serve($"{Base}/Patient/p1", """{"resourceType":"Patient","id":"p1","meta":{},"name":[{"family":"Current"}]}""");
        await _harness.ServeHistoryAsync([Upsert(ObservationOfFocus("obs", "1", NestedBundle(InnerObservation($"{Base}/Patient/p1"))))]);
        DateTimeOffset? checkpoint = await CheckpointAsync();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
        (await CheckpointAsync()).ShouldBe(checkpoint);
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        (await ReceiptAsync("obs", "1")).ShouldBe(new SourceReceipt(Key("obs", "1"), ReceiptState.Pending, 1, RunFhirSyncHandler.PatientNotAdmittedError, null));
        (await AssociationAsync("obs")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAPatientTheEngineAdmitsAndANestedReferenceNamingItAsTheSubject_WhenRun_ThenTheEntryCommitsWithTheFocusPatientsContent()
    {
        // F201-r1 guard for the case above: with a Patient the engine admits, the same Observation maps the Patient read
        // through `focus` and commits.
        await _harness.MapOnlyTheSubjectsFamilyNameAsync("focus");
        _harness.Source.Serve($"{Base}/Patient/p1", """{"resourceType":"Patient","id":"p1","name":[{"family":"Current"}]}""");
        await _harness.ServeHistoryAsync([Upsert(ObservationOfFocus("obs", "1", NestedBundle(InnerObservation($"{Base}/Patient/p1"))))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.Failed.ShouldBe(0);
        (view.Counts.Committed + view.Counts.Updated).ShouldBe(1);
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("obs", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
        OpenEhrJson.Serialize((await VersionsAsync("obs")).ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>()).ShouldContain("\"Current\"");
    }

    [Fact]
    public async Task GivenAnAdmittedPatientThatANestedVersionedReferenceDoesNotResolveTo_WhenRun_ThenTheEntryFailsAsRefusedRatherThanAsNotAdmitted()
    {
        // F201-r1: the resource's own top-level subject elements name no version (it has none; the mapping reads `focus`),
        // so the current Patient (version 2) is read, and the engine admits it, alone as in the Bundle. The contained
        // Observation's subject names version 1, which the Patient entry is not, so the engine establishes no subject.
        // That is not a Patient the engine dropped: the entry fails with the committer's refusal for want of a subject
        // (at 24f95ac7 it failed with the dropped-Patient text).
        await _harness.MapOnlyTheSubjectsFamilyNameAsync("focus");
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", family: "Current", version: "2"));
        await _harness.ServeHistoryAsync([Upsert(ObservationOfFocus("obs", "1", InnerObservation("Patient/p1/_history/1")))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1");
        _harness.Source.Requested.ShouldNotContain(uri => uri.Contains("/_history/", StringComparison.Ordinal));
        (await ReceiptAsync("obs", "1")).ShouldBe(new SourceReceipt(Key("obs", "1"), ReceiptState.Pending, 1, RunFhirSyncHandler.RefusedError, null));
        (await AssociationAsync("obs")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAHydratedConversionThatMapsNothingWhileAReferenceStaysUnresolved_WhenRun_ThenTheEntryFailsAndHoldsTheCheckpoint()
    {
        // FINAL1-1: the subject names version 1, so version 1 is read (F196) and the subject resolves; the only mapping
        // follows `focus`, which names version 2, so it stays unresolved and the hydrated conversion maps nothing. That is
        // not an unmapped resource: skipping it would advance the checkpoint past it with no receipt. The unresolved
        // reference is lost data like any other (F215), so it fails with the same text.
        await _harness.MapOnlyTheSubjectsFamilyNameAsync("focus");
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", family: "Current", version: "2"));
        _harness.Source.Serve($"{Base}/Patient/p1/_history/1", Patient("p1", family: "Original", version: "1"));
        JsonObject observation = JsonNode.Parse(ObservationOfSubject("obs", "1", "Patient/p1/_history/1"))!.AsObject();
        observation["focus"] = new JsonArray(new JsonObject { ["reference"] = "Patient/p1/_history/2" });
        await _harness.ServeHistoryAsync([Upsert(observation.ToJsonString())]);
        DateTimeOffset? checkpoint = await CheckpointAsync();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.ShouldSatisfyAllConditions(v => v.CheckpointAdvanced.ShouldBeFalse(), v => v.Reason.ShouldBe(RunFhirSyncHandler.PendingFailures));
        (await CheckpointAsync()).ShouldBe(checkpoint);
        _harness.Source.Requested.ShouldContain($"{Base}/Patient/p1/_history/1");
        _harness.Source.Requested.ShouldNotContain($"{Base}/Patient/p1");
        (await ReceiptAsync("obs", "1")).ShouldBe(new SourceReceipt(
            Key("obs", "1"),
            ReceiptState.Pending,
            1,
            "The FHIR resource version maps nothing, and its conversion reports source data it did not carry.",
            null));
        (await AssociationAsync("obs")).ShouldBeNull();
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAVersionedSubjectReferenceWithAnUpperCaseSchemeAndHost_WhenRun_ThenTheEngineEstablishesNoPatientAndNothingIsHydrated()
    {
        // F196-r2: the job compares a written base canonically (scheme and host case-insensitive), but the engine's
        // written-reference grammar for a subject (FhirConnect's SubjectLiteral) is lower-case in scheme and host, so it
        // establishes no Patient from this literal: no Patient is read, whatever version the job would have chosen, and
        // the probe, which maps nothing without the Patient, fails as depending on a subject the job does not read.
        await _harness.MapOnlyTheSubjectsFamilyNameAsync();
        _harness.Source.Serve($"{Base}/Patient/p1", Patient("p1", family: "Current", version: "2"));
        _harness.Source.Serve($"{Base}/Patient/p1/_history/1", Patient("p1", family: "Original", version: "1"));
        await _harness.ServeHistoryAsync([Upsert(ObservationOfSubject("obs", "1", "HTTPS://FHIR.Example.ORG/r4/Patient/p1/_history/1"))]);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        (await ReceiptAsync("obs", "1")).ShouldBe(new SourceReceipt(Key("obs", "1"), ReceiptState.Pending, 1, RunFhirSyncHandler.UnreadSubjectError, null));
        _harness.Source.Requested.ShouldNotContain(uri => uri.Contains("/Patient/", StringComparison.Ordinal));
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
    public async Task GivenDollarCommitCommitsTheSameVersionWhileTheRunWaitsOnItsFailingPatientRead_WhenTheRunOrdersItAgain_ThenItIsReplayedWithoutRecordingAFailure()
    {
        List<(string Instrument, double Value, Dictionary<string, object?> Tags)> measurements = [];
        using MeterListener listener = Listen(measurements);
        string version = Observation("bp", "1", patient: "ghost");
        _harness.Source.ServeAwaiting(new Uri($"{Base}/Patient/ghost"), async () =>
        {
            // While the run waits on the Patient read (which then 404s), $commit commits the same source version: the
            // supersession check after the read finds this very version stored, so no failure is recorded at all.
            await _harness.CommitAsync(version);
            return new FhirSourceRead.NotFound();
        });
        await _harness.ServeHistoryAsync([Upsert(version)]);
        var store = new CountingIngestionStore(_harness.Store);

        FhirSyncRunView view = (await _harness.Handler(ingestion: store).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Replayed = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        store.Recorded.ShouldBeEmpty();
        measurements.Where(m => m.Instrument == "fhir_sync.items").Select(m => (string)m.Tags["outcome"]!).ShouldBe(["replayed"]);
        (await ReceiptAsync("bp", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenDollarCommitCommitsTheSameVersionAfterTheRunOrderedItsFailureAgainAndBeforeRecordingIt_WhenTheStoreAnswersCommitted_ThenItIsCountedReplayedNotPoisonAndTheCheckpointAdvances()
    {
        // One attempt: a failure recorded for this version is its last, so the entry would be poison unless the store's
        // Committed answer makes it replayed.
        _harness.Options.MaxAttempts = 1;
        List<(string Instrument, double Value, Dictionary<string, object?> Tags)> measurements = [];
        using MeterListener listener = Listen(measurements);
        string version = Observation("bp", "1", patient: "ghost");
        _harness.Source.Serve(new Uri($"{Base}/Patient/ghost"), new FhirSourceRead.NotFound());
        FhirSyncWindow window = await _harness.NextWindowAsync();
        await _harness.ServeHistoryAsync([Upsert(version)]);
        int commits = 0;

        // The Patient read 404s and nothing stored supersedes the entry when the run orders it again; then, after that
        // check and before the failure is written, $commit commits this very version, so the store keeps the committed
        // receipt when the run records the failure.
        var store = new CountingIngestionStore(_harness.Store, async () =>
        {
            commits++;
            await _harness.CommitAsync(version);
        });

        FhirSyncRunView view = (await _harness.Handler(ingestion: store).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        commits.ShouldBe(1);
        store.Recorded.ShouldHaveSingleItem().State.ShouldBe(ReceiptState.Committed);
        view.Counts.ShouldBe(FhirSyncCounts.None with { Replayed = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        view.Reason.ShouldBeNull();
        (await CheckpointAsync()).ShouldBe(window.End);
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

    [Fact]
    public async Task GivenAWalkOfFiveThousandVersionsOfOneResourceNoneCommitted_WhenRun_ThenTheStoreReadsAreLinearInTheWalk()
    {
        // The oldest version fails (its Patient is missing), so every newer one is deferred and nothing is committed: a
        // supersession check that read every newer version's receipt for every entry would read n(n-1)/2 receipts here
        // (about 12.5 million).
        const int Count = 5_000;
        _harness.Options.PageSize = 1_000;
        _harness.Source.Serve(new Uri($"{Base}/Patient/p1"), new FhirSourceRead.NotFound());
        string[] versions = [.. Enumerable.Range(1, Count).Select(v => Upsert(Observation("bp", v.ToString(CultureInfo.InvariantCulture))))];
        await _harness.ServeHistoryAsync([.. versions.Chunk(1_000)]);
        var counting = new CountingIngestionStore(_harness.Store);

        FhirSyncRunView view = (await _harness.Handler(ingestion: counting).HandleAsync(new RunFhirSyncCommand(Tenant), CancellationToken.None)).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1, Deferred = Count - 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        (counting.ReceiptReads + counting.AssociationReads).ShouldBeLessThanOrEqualTo(3 * Count);
    }

    private static SourceVersionKey Key(string id, string version) => new(new SourceResourceKey(Base, "Observation", id), version);

    // The run's conversion of `resource` alone with the tenant's engine (the probe, or a Patient as the handler checks it).
    private async Task<FhirConnectResult<Composition>> ConvertAloneAsync(string resource)
    {
        OpenEhrResult<FhirConversion> converted = await _harness.Committer()
            .ConvertAsync(Tenant, FhirIntegration.FhirIntegrationHarness.Utf8(resource), Ignixa.Abstractions.FhirVersion.R4, FhirIntegration.FhirIntegrationHarness.BloodPressureTemplateId, CancellationToken.None);
        return converted.Value.Result;
    }

    // The conversion of the hydration Bundle the run builds for the Observation `resource` (an upsert of version 1 in the
    // fixture's window) and the Patient read `patient` of p1.
    private async Task<FhirConnectResult<Composition>> ConvertHydrationAsync(string resource, string patient)
    {
        JsonObject json = JsonNode.Parse(resource)!.AsObject();
        var entry = new FhirHistoryEntry(
            FhirHistoryOperation.Upsert,
            (string)json["resourceType"]!,
            (string)json["id"]!,
            (string)json["meta"]!["versionId"]!,
            Updated,
            FhirIntegration.FhirIntegrationHarness.Utf8(resource),
            HasForeignFullUrl: false);
        FhirHydrationBundle.TryCreate(Base, entry, "p1", patientVersion: null, FhirIntegration.FhirIntegrationHarness.Utf8(patient), out byte[]? bundle, out _, out _)
            .ShouldBeTrue();
        OpenEhrResult<FhirConversion> converted = await _harness.Committer()
            .ConvertAsync(Tenant, bundle, Ignixa.Abstractions.FhirVersion.R4, FhirIntegration.FhirIntegrationHarness.BloodPressureTemplateId, CancellationToken.None);
        return converted.Value.Result;
    }

    // An OtherObservation of exactly `bytes` UTF-8 bytes as System.Text.Json's default writer emits it (the engine's
    // measure), padded with a note no mapping reads.
    private static string OtherObservationOfSize(string id, string version, int bytes)
    {
        JsonObject observation = JsonNode.Parse(OtherObservation(id, version))!.AsObject();
        observation["note"] = new JsonArray(new JsonObject { ["text"] = string.Empty });
        int padding = bytes - FhirIntegration.FhirIntegrationHarness.Utf8(observation.ToJsonString()).Length;
        observation["note"]![0]!["text"] = new string('x', padding);
        string json = observation.ToJsonString();
        FhirIntegration.FhirIntegrationHarness.Utf8(json).Length.ShouldBe(bytes);
        return json;
    }

    // An Observation whose Patient is its `focus` (Patient/p1; it has no subject element of its own) and which contains
    // the resource given, whose subject is the only one the engine sees.
    private static string ObservationOfFocus(string id, string version, JsonObject contained)
    {
        JsonObject observation = JsonNode.Parse(ObservationOfPatient(id, version))!.AsObject();
        observation.Remove("subject");
        observation["focus"] = new JsonArray(new JsonObject { ["reference"] = "Patient/p1" });
        observation["contained"] = new JsonArray(contained);
        return observation.ToJsonString();
    }

    // An Observation to contain whose subject is written as the reference given.
    private static JsonObject InnerObservation(string subject) => new()
    {
        ["resourceType"] = "Observation",
        ["id"] = "inner",
        ["status"] = "final",
        ["code"] = new JsonObject { ["text"] = "x" },
        ["subject"] = new JsonObject { ["reference"] = subject },
    };

    // A collection Bundle to contain, holding the resource given.
    private static JsonObject NestedBundle(JsonObject resource) => new()
    {
        ["resourceType"] = "Bundle",
        ["id"] = "nested",
        ["type"] = "collection",
        ["entry"] = new JsonArray(new JsonObject { ["resource"] = resource }),
    };

    private static string WithFullUrl(string entry, string fullUrl)
    {
        JsonObject json = JsonNode.Parse(entry)!.AsObject();
        json["fullUrl"] = fullUrl;
        return json.ToJsonString();
    }

    // The entry as Ignixa FHIR writes it to a history Bundle: fullUrl and request.url "Observation/bp" (relative), and a
    // response with the status, lastModified in the round-trip format and the weak etag of the version.
    private static string IgnixaEntry(string entry, string method, string status, string version, DateTimeOffset lastModified)
    {
        JsonObject json = JsonNode.Parse(entry)!.AsObject();
        json["fullUrl"] = "Observation/bp";
        json["request"] = new JsonObject { ["method"] = method, ["url"] = "Observation/bp" };
        json["response"] = new JsonObject
        {
            ["status"] = status,
            ["lastModified"] = lastModified.ToString("o", CultureInfo.InvariantCulture),
            ["etag"] = $"W/\"{version}\"",
        };
        return json.ToJsonString();
    }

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

    // The in-memory store's ingestion, checkpoint and receipt query ports, counting receipt and association reads and
    // failures recorded; beforeRecordFailure, when set, runs before each failure is recorded (another writer landing
    // after the handler's last read of the entry and before its write), and Recorded holds the receipts the store answered.
    private sealed class CountingIngestionStore(InMemoryOpenEhrStore inner, Func<Task>? beforeRecordFailure = null)
        : IIngestionStore, IIngestionCheckpointStore, IIngestionReceiptQuery
    {
        private readonly List<SourceReceipt> _recorded = [];
        private int _receiptReads;
        private int _associationReads;

        public int ReceiptReads => Volatile.Read(ref _receiptReads);

        public int AssociationReads => Volatile.Read(ref _associationReads);

        public IReadOnlyList<SourceReceipt> Recorded
        {
            get
            {
                lock (_recorded)
                {
                    return [.. _recorded];
                }
            }
        }

        public Task<SourceReceipt?> GetReceiptAsync(TenantId tenantId, SourceVersionKey key, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _receiptReads);
            return inner.GetReceiptAsync(tenantId, key, cancellationToken);
        }

        public async Task<SourceReceipt> RecordFailureAsync(
            TenantId tenantId, SourceVersionKey key, string errorMessage, int maxAttempts, CancellationToken cancellationToken)
        {
            if (beforeRecordFailure is not null)
            {
                await beforeRecordFailure();
            }

            SourceReceipt receipt = await inner.RecordFailureAsync(tenantId, key, errorMessage, maxAttempts, cancellationToken);
            lock (_recorded)
            {
                _recorded.Add(receipt);
            }

            return receipt;
        }

        public Task<SourceAssociation?> GetAssociationAsync(TenantId tenantId, SourceResourceKey key, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _associationReads);
            return inner.GetAssociationAsync(tenantId, key, cancellationToken);
        }

        public Task<DateTimeOffset?> GetCheckpointAsync(TenantId tenantId, string sourceEndpoint, CancellationToken cancellationToken) =>
            inner.GetCheckpointAsync(tenantId, sourceEndpoint, cancellationToken);

        public Task<bool> TryAdvanceCheckpointAsync(
            TenantId tenantId, string sourceEndpoint, DateTimeOffset? expected, DateTimeOffset nextCheckpoint, CancellationToken cancellationToken) =>
            inner.TryAdvanceCheckpointAsync(tenantId, sourceEndpoint, expected, nextCheckpoint, cancellationToken);

        public Task<IReadOnlyList<SourceReceipt>> ListReceiptsAsync(
            TenantId tenantId, ReceiptState state, string? sourceEndpoint, int limit, SourceVersionKey? after, CancellationToken cancellationToken) =>
            inner.ListReceiptsAsync(tenantId, state, sourceEndpoint, limit, after, cancellationToken);
    }

    // The harness's clock with timers that fire only when Advance moves the clock to or past their due time, so a deadline
    // the handler sets through its TimeProvider (CancellationTokenSource(delay, timeProvider)) passes exactly when the test
    // says and never by the wall clock. One-shot timers only (what a deadline uses); a callback runs on Advance's thread.
    private sealed class TimerClock(ManualTimeProvider clock) : TimeProvider
    {
        private readonly List<ManualTimer> _pending = [];

        public override DateTimeOffset GetUtcNow() => clock.GetUtcNow();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            return timer;
        }

        public void Advance(TimeSpan by)
        {
            clock.Advance(by);
            ManualTimer[] due;
            lock (_pending)
            {
                due = [.. _pending.Where(timer => timer.DueAt <= clock.Now)];
                _pending.RemoveAll(timer => timer.DueAt <= clock.Now);
            }

            foreach (ManualTimer timer in due)
            {
                timer.Fire();
            }
        }

        private void Schedule(ManualTimer timer, TimeSpan dueTime)
        {
            lock (_pending)
            {
                _pending.Remove(timer);
                if (dueTime != Timeout.InfiniteTimeSpan)
                {
                    timer.DueAt = clock.Now + dueTime;
                    _pending.Add(timer);
                }
            }
        }

        private sealed class ManualTimer(TimerClock owner, TimerCallback callback, object? state) : ITimer
        {
            public DateTimeOffset DueAt { get; set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (period != Timeout.InfiniteTimeSpan)
                {
                    throw new NotSupportedException("The test clock has one-shot timers only.");
                }

                owner.Schedule(this, dueTime);
                return true;
            }

            public void Fire() => callback(state);

            public void Dispose() => owner.Schedule(this, Timeout.InfiniteTimeSpan);

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
