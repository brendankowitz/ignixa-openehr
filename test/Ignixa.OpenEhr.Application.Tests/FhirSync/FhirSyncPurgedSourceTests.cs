// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.Metrics;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using static Ignixa.OpenEhr.Application.Tests.FhirSync.FhirSyncRunHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

/// <summary>
/// The FHIR sync job over a history holding a FHIR source a physical delete erased: the store refuses the entry, at the
/// commit or at the failure record, and the job counts it <see cref="FhirSyncItemOutcome.Purged"/>, a terminal outcome
/// that records nothing (no receipt names the erased source), is not retried, holds no checkpoint and defers no newer
/// version, while the other entries are ingested. The store is the in-memory one with purge keys.
/// </summary>
public sealed class FhirSyncPurgedSourceTests : IAsyncLifetime, IDisposable
{
    private static readonly PurgeAudit Audit = new("admin-7", PurgeReason.GdprErasure);
    private static readonly SubjectKey PatientOne = new(Base, "p1");

    private readonly TestPurgeKeyProvider _keys = new(TestPurgeKeyProvider.FirstKey);
    private readonly FhirSyncRunHarness _harness;

    public FhirSyncPurgedSourceTests()
    {
        _harness = new FhirSyncRunHarness(_keys);
    }

    public Task InitializeAsync() => _harness.BootstrapAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenAHistoryHoldingAPurgedSource_WhenRun_ThenItIsCountedPurgedWithNoReceiptAndTheOtherEntriesAreIngested()
    {
        CommitFhirView committed = await _harness.CommitAsync(Observation("bp-a", "1"));
        await PurgeAsync(PurgeTarget.Composition(committed.EhrId, Guid.Parse(committed.VersionUid.ObjectIdPart)));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp-a", "2")), Upsert(Observation("bp-b", "1", minutes: 1))]);
        _harness.ServePatient("p1");
        List<string> outcomes = [];
        using MeterListener listener = ListenToItems(outcomes);

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Lossy = 1, Purged = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        outcomes.Order(StringComparer.Ordinal).ShouldBe(["committed", "purged"]);
        (await ReceiptAsync("bp-a", "2")).ShouldBeNull();
        (await _harness.Store.GetAssociationAsync(Tenant, Resource("bp-a"), CancellationToken.None)).ShouldBeNull();
        (await ReceiptAsync("bp-b", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenAPurgedSourceWhoseEntryFailsBeforeItsCommit_WhenRun_ThenNoFailureIsRecordedAndItNeitherHoldsTheCheckpointNorDefersItsNextVersion()
    {
        CommitFhirView committed = await _harness.CommitAsync(Observation("bp-a", "1"));
        await PurgeAsync(PurgeTarget.Composition(committed.EhrId, Guid.Parse(committed.VersionUid.ObjectIdPart)));

        // Version 2 names a Patient the source does not have, so it fails before any commit; version 3 is the Patient's.
        await _harness.ServeHistoryAsync(
            [Upsert(Observation("bp-a", "2", patient: "p9")), Upsert(Observation("bp-a", "3", minutes: 1)), Upsert(Observation("bp-b", "1", minutes: 2))]);
        _harness.ServePatient("p1");
        _harness.Source.Serve(new Uri($"{Base}/Patient/p9"), new FhirSourceRead.NotFound());

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Lossy = 1, Purged = 2 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("bp-a", "2")).ShouldBeNull();
        (await ReceiptAsync("bp-a", "3")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAPatientWhoseEhrWasPurged_WhenRunOverAnotherSourceOfThatPatient_ThenItIsCountedPurgedAndNoEhrIsCreated()
    {
        CommitFhirView committed = await _harness.CommitAsync(Observation("bp-a", "1"));
        await PurgeAsync(PurgeTarget.Ehr(committed.EhrId));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp-c", "1")), Upsert(Observation("bp-d", "1", patient: "p2", minutes: 1))]);
        _harness.ServePatient("p1");
        _harness.ServePatient("p2");

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Committed = 1, Lossy = 1, Purged = 1 });
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
        (await ReceiptAsync("bp-c", "1")).ShouldBeNull();
        (await ReceiptAsync("bp-d", "1")).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenTheAssociatedCompositionPurgedAfterTheAssociationRead_WhenItsDeletionIsApplied_ThenItIsReplannedAndHasNoAssociation()
    {
        CommitFhirView committed = await _harness.CommitAsync(Observation("bp-a", "1"));
        var ingestion = new InterleavingIngestionStore(_harness.Store);
        ingestion.AfterNextAssociationRead(() => PurgeAsync(PurgeTarget.Composition(committed.EhrId, Guid.Parse(committed.VersionUid.ObjectIdPart))));

        OpenEhrResult<FhirSourceDeletion> deleted = await _harness.Committer(ingestion: ingestion)
            .DeleteAsync(Tenant, new SourceVersionKey(Resource("bp-a"), "2"), Updated.AddMinutes(1), refusedBefore: false, CancellationToken.None);

        deleted.Value.ShouldBe(FhirSourceDeletion.NoAssociation);
        (await ReceiptAsync("bp-a", "2")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenTheAssociatedCompositionPurgedAfterTheAssociationRead_WhenItsSupersessionIsAsked_ThenItIsNotSuperseded()
    {
        CommitFhirView committed = await _harness.CommitAsync(Observation("bp-a", "1"));
        var ingestion = new InterleavingIngestionStore(_harness.Store);
        ingestion.AfterNextAssociationRead(() => PurgeAsync(PurgeTarget.Composition(committed.EhrId, Guid.Parse(committed.VersionUid.ObjectIdPart))));

        (await _harness.Committer(ingestion: ingestion)
            .IsSupersededAsync(Tenant, new SourceVersionKey(Resource("bp-a"), "2"), Updated.AddMinutes(1), CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenASourceErasedUnderARetainedKeyWhileAnotherRetainedKeyIsMissing_WhenRun_ThenTheRunFailsClosedAndTheCheckpointStays()
    {
        CommitFhirView committed = await _harness.CommitAsync(Observation("bp-a", "1"));
        await PurgeAsync(PurgeTarget.Composition(committed.EhrId, Guid.Parse(committed.VersionUid.ObjectIdPart)));
        _keys.Rotate(TestPurgeKeyProvider.SecondKey);
        CommitFhirView other = await _harness.CommitAsync(Observation("bp-z", "1"));
        await PurgeAsync(PurgeTarget.Composition(other.EhrId, Guid.Parse(other.VersionUid.ObjectIdPart)));
        _keys.Forget(TestPurgeKeyProvider.SecondKey.KeyId);
        await _harness.ServeHistoryAsync([Upsert(Observation("bp-a", "2"))]);
        _harness.ServePatient("p1");
        DateTimeOffset? before = await _harness.Store.GetCheckpointAsync(Tenant, Base, CancellationToken.None);

        await Should.ThrowAsync<PurgeKeyUnavailableException>(() => _harness.RunAsync());

        (await _harness.Store.GetCheckpointAsync(Tenant, Base, CancellationToken.None)).ShouldBe(before);
        (await ReceiptAsync("bp-a", "2")).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnErasedOlderVersionAndASurvivingNewerOneInTheWindow_WhenRun_ThenTheOlderIsSkippedAsSupersededNotPurgedAndNothingIsWritten()
    {
        // Version 1 went with its composition; version 2, committed into another composition the association moved to,
        // survives. Supersession comes first, so version 1 never reaches the store: Purged counts store refusals only.
        CommitFhirView committed = await _harness.CommitAsync(Observation("bp-a", "1"));
        var newer = Guid.NewGuid();
        (await _harness.Store.CommitAsync(
            Tenant,
            OpenEhrTestWrites.CreateComposition(committed.EhrId, newer, _harness.Time.GetUtcNow()),
            new IngestionWrite(new SourceVersionKey(Resource("bp-a"), "2"), new SourceAssociation(Resource("bp-a"), committed.EhrId, newer), checkpoint: null),
            CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();
        await PurgeAsync(PurgeTarget.Composition(committed.EhrId, Guid.Parse(committed.VersionUid.ObjectIdPart)));
        await _harness.ServeHistoryAsync([Upsert(Observation("bp-a", "1")), Upsert(Observation("bp-a", "2", minutes: 1))]);
        _harness.ServePatient("p1");

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Replayed = 1, Skipped = 1 });
        view.CheckpointAdvanced.ShouldBeTrue();
        (await ReceiptAsync("bp-a", "1")).ShouldBeNull();
        (await _harness.Store.GetVersionsAsync(Tenant, committed.EhrId, newer, CancellationToken.None)).Count.ShouldBe(1);
        (await _harness.Store.GetAssociationAsync(Tenant, Resource("bp-a"), CancellationToken.None)).ShouldNotBeNull().VersionedObjectUid.ShouldBe(newer);
    }

    private static SourceResourceKey Resource(string id) => new(Base, "Observation", id);

    private async Task PurgeAsync(PurgeTarget target) =>
        (await _harness.Store.PurgeAsync(Tenant, target, Audit, int.MaxValue, CancellationToken.None)).ShouldBeOfType<PurgeResult.Purged>();

    private Task<SourceReceipt?> ReceiptAsync(string id, string version) =>
        _harness.Store.GetReceiptAsync(Tenant, new SourceVersionKey(Resource(id), version), CancellationToken.None);

    // The outcome tag of every fhir_sync.items measurement of this harness's meter.
    private MeterListener ListenToItems(List<string> outcomes)
    {
        var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (ReferenceEquals(instrument.Meter, _harness.Metrics.Meter) && instrument.Name == "fhir_sync.items")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
        {
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == "outcome")
                {
                    lock (outcomes)
                    {
                        outcomes.Add((string)tag.Value!);
                    }
                }
            }
        });
        listener.Start();
        return listener;
    }
}
