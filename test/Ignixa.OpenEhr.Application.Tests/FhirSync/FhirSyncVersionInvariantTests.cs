// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirSync;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Application.Tests.FhirSync.FhirSyncRunHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

/// <summary>
/// The VERSIONED_COMPOSITION invariants on the FHIR sync job: an update the committer refuses because its composition
/// changes the archetype of the version it follows fails the entry with a fixed receipt text of its own, so the failed
/// receipts listing says which rule refused it (never the content); the failure stays retryable, so once the cause is
/// corrected a later run commits the version.
/// </summary>
public sealed class FhirSyncVersionInvariantTests : IAsyncLifetime, IDisposable
{
    // The receipt text the README documents, as a literal.
    private const string ArchetypeChangedText =
        "The composition's archetype is not its versioned object's: every version of a composition keeps the archetype of the first.";

    private const string OtherArchetypeId = "openEHR-EHR-COMPOSITION.other.v1";

    private static readonly SourceVersionKey SecondVersion = new(new SourceResourceKey(Base, "Observation", "bp"), "2");

    private readonly FhirSyncRunHarness _harness = new();

    private string? _bloodPressureArchetypeId;

    public Task InitializeAsync() => _harness.BootstrapAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenAnAssociatedCompositionOfAnotherArchetype_WhenANewSourceVersionIsSynced_ThenTheEntryFailsWithTheArchetypeRuleAndNoVersionIsWritten()
    {
        await CommitFirstThenDriftAsync();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Failed = 1 });
        view.CheckpointAdvanced.ShouldBeFalse();
        (await ReceiptAsync()).ShouldBe(new SourceReceipt(SecondVersion, ReceiptState.Pending, 1, ArchetypeChangedText, null));
        (await _harness.SourceVersionsAsync("bp")).ShouldBe(["Observation/bp/_history/1", "Observation/bp/_history/1"]);
    }

    [Fact]
    public async Task GivenAVersionThatFailedForGoodOnTheArchetypeRule_WhenTheFailedReceiptsAreListed_ThenTheReceiptNamesThatRule()
    {
        _harness.Options.MaxAttempts = 1;
        await CommitFirstThenDriftAsync();

        FhirSyncRunView view = (await _harness.RunAsync()).Value;
        FailedFhirReceiptsView listed = (await new ListFailedFhirReceiptsHandler(_harness.Integration.Settings, _harness.Store)
            .HandleAsync(new ListFailedFhirReceiptsQuery(Tenant, 10, After: null), CancellationToken.None)).Value;

        view.Counts.ShouldBe(FhirSyncCounts.None with { Poison = 1 });
        listed.Receipts.ShouldBe([new FailedFhirReceiptView(SecondVersion, 1, ArchetypeChangedText)]);
    }

    [Fact]
    public async Task GivenAnEntryThatFailedOnTheArchetypeRule_WhenTheCauseIsCorrectedBeforeTheNextRun_ThenTheNextRunCommitsIt()
    {
        await CommitFirstThenDriftAsync();
        (await _harness.RunAsync()).Value.Counts.Failed.ShouldBe(1);
        (Guid ehrId, Guid compositionUid) = await AssociationAsync();
        await SeededCompositionVersions.AppendAsync(_harness.Store, Tenant, ehrId, compositionUid, c => c.ArchetypeNodeId = _bloodPressureArchetypeId);
        _harness.Time.Advance(TimeSpan.FromMinutes(1));

        FhirSyncRunView view = (await _harness.RunAsync()).Value;

        // The blood pressure fixture's conversion reports a lossy issue, so the update counts as lossy too.
        view.Counts.ShouldBe(FhirSyncCounts.None with { Updated = 1, Lossy = 1 });
        (await ReceiptAsync()).ShouldNotBeNull().State.ShouldBe(ReceiptState.Committed);
        (await _harness.SourceVersionsAsync("bp")).Last().ShouldBe("Observation/bp/_history/2");
    }

    // Syncs version 1 of Observation/bp, then changes its composition's archetype straight in the store (as data stored
    // before the rule, or a conversion that a mapping change turned into another archetype); the next window serves
    // version 2 of the resource.
    private async Task CommitFirstThenDriftAsync()
    {
        await _harness.ServeHistoryAsync([Upsert(Observation("bp", "1"))]);
        _harness.ServePatient("p1");
        (await _harness.RunAsync()).Value.Counts.Committed.ShouldBe(1);
        (Guid ehrId, Guid compositionUid) = await AssociationAsync();
        await SeededCompositionVersions.AppendAsync(_harness.Store, Tenant, ehrId, compositionUid, composition =>
        {
            _bloodPressureArchetypeId = composition.ArchetypeNodeId;
            composition.ArchetypeNodeId = OtherArchetypeId;
            composition.ArchetypeDetails!.ArchetypeId = new ArchetypeId { Value = OtherArchetypeId };
        });
        _harness.Time.Advance(TimeSpan.FromMinutes(1));
        _harness.ServeHistorySource(Upsert(Observation("bp", "2", minutes: 2)));
    }

    private async Task<(Guid EhrId, Guid CompositionUid)> AssociationAsync()
    {
        SourceAssociation association = (await _harness.Store.GetAssociationAsync(Tenant, SecondVersion.Resource, CancellationToken.None))
            .ShouldNotBeNull();
        return (association.EhrId, association.VersionedObjectUid);
    }

    private Task<SourceReceipt?> ReceiptAsync() => _harness.Store.GetReceiptAsync(Tenant, SecondVersion, CancellationToken.None);
}
