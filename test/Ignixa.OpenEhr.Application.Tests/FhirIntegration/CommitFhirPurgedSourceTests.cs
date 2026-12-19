// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Application.Tests.FhirIntegration.FhirIntegrationHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// <c>$commit</c> of a FHIR source a physical delete erased: the store refuses it (<see cref="CommitResult.SourcePurged"/>),
/// answered as <see cref="OpenEhrProblem.AlreadyExists"/> with a fixed text that names no source, nothing stored, for a
/// version, a later version, a source without a version id and a new EHR of an erased Patient; and the committer's
/// hardening against an EHR, a composition, an association or a receipt that a purge removes between its reads and its
/// commit (injected at the stores' read and commit hooks): every case ends in a typed answer, never an exception. The
/// store is the in-memory one with purge keys and the blood pressure OPT provisioned.
/// </summary>
public sealed class CommitFhirPurgedSourceTests : IAsyncLifetime, IDisposable
{
    private const string SourcePurged = "The FHIR source was physically deleted from this server and is not ingested again.";
    private const string PurgedAfterCommit = "The committed composition was physically deleted before it could be read back.";
    private const string Patient = "p1";
    private const string LogicalId = "bp";

    private static readonly SubjectKey Subject = new(SourceBaseUrl, Patient);
    private static readonly SourceResourceKey ResourceKey = new(SourceBaseUrl, "Observation", LogicalId);
    private static readonly PurgeAudit Audit = new("admin-7", PurgeReason.GdprErasure);

    private readonly TestPurgeKeyProvider _keys = new(TestPurgeKeyProvider.FirstKey);
    private readonly FhirIntegrationHarness _harness;
    private readonly RecordingUnitOfWork _unitOfWork;
    private readonly InterleavingIngestionStore _ingestion;
    private readonly InterleavingSubjectLinkStore _subjectLinks;
    private readonly CommitFhirHandler _handler;

    public CommitFhirPurgedSourceTests()
    {
        _harness = new FhirIntegrationHarness(purgeKeys: _keys);
        _unitOfWork = new RecordingUnitOfWork(_harness.Store);
        _ingestion = new InterleavingIngestionStore(_harness.Store);
        _subjectLinks = new InterleavingSubjectLinkStore(_harness.Store);
        _handler = Handler(_harness.Store);
    }

    public async Task InitializeAsync()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenACommittedSourceThatWasPurged_WhenItsVersionOrALaterOneIsCommittedAgain_ThenAlreadyExistsWithTheFixedTextAndNothingIsStored()
    {
        CommitFhirView committed = (await HandleAsync(Body())).Value;
        await PurgeCompositionAsync(committed.EhrId, ObjectUid(committed));
        int commitsBefore = _unitOfWork.Commits.Count;

        OpenEhrResult<CommitFhirView> again = await HandleAsync(Body());
        OpenEhrResult<CommitFhirView> later = await HandleAsync(Body(versionId: "3"));

        again.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
        later.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
        _unitOfWork.Commits.Count.ShouldBe(commitsBefore + 2, "each request reached the store once and was refused there");
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("2"), CancellationToken.None)).ShouldBeNull();
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("3"), CancellationToken.None)).ShouldBeNull();
        (await _harness.Store.GetAssociationAsync(Tenant, ResourceKey, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAPurgedPatientEhr_WhenAnotherSourceOfThatPatientIsCommitted_ThenAlreadyExistsAndNoEhrIsCreated()
    {
        CommitFhirView committed = (await HandleAsync(Body())).Value;
        (await _harness.Store.PurgeAsync(Tenant, PurgeTarget.Ehr(committed.EhrId), Audit, int.MaxValue, CancellationToken.None))
            .ShouldBeOfType<PurgeResult.Purged>();

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Utf8(BloodPressureObservationWith("bp-other", "1", "Patient/" + Patient)));

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
        (await _harness.Store.FindEhrIdAsync(Tenant, Subject, CancellationToken.None)).ShouldBeNull();
        (await _harness.Store.GetAssociationAsync(Tenant, new SourceResourceKey(SourceBaseUrl, "Observation", "bp-other"), CancellationToken.None)).ShouldBeNull();

        // Another Patient is ingested.
        (await HandleAsync(Utf8(BloodPressureObservationWith("bp-p2", "1", "Patient/p2")))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenAPurgedSource_WhenItIsCommittedWithoutAVersionId_ThenTheResourceKeyIsCheckedAndAlreadyExists()
    {
        CommitFhirView committed = (await HandleAsync(Body())).Value;
        await PurgeCompositionAsync(committed.EhrId, ObjectUid(committed));

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body(versionId: null));

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
        _unitOfWork.Commits[^1].IngestedSource.ShouldBe(ResourceKey);

        // A versionless source never purged commits, its resource key stated for the store's check.
        (await HandleAsync(Utf8(BloodPressureObservationWith("fresh", null, "Patient/" + Patient)))).IsSuccess.ShouldBeTrue();
        _unitOfWork.Commits[^1].IngestedSource.ShouldBe(new SourceResourceKey(SourceBaseUrl, "Observation", "fresh"));
    }

    [Fact]
    public async Task GivenASourceFirstCommittedWithoutAVersionIdAndThenPurged_WhenItIsCommittedAgainWithOrWithoutOne_ThenBothAreRefusedWithNoReceipt()
    {
        CommitFhirView committed = (await HandleAsync(Body(versionId: null))).Value;
        committed.ReceiptRecorded.ShouldBeFalse();
        await PurgeCompositionAsync(committed.EhrId, ObjectUid(committed));

        OpenEhrResult<CommitFhirView> versionless = await HandleAsync(Body(versionId: null));
        OpenEhrResult<CommitFhirView> versioned = await HandleAsync(Body());

        versionless.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
        versioned.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("2"), CancellationToken.None)).ShouldBeNull();
        (await _harness.Store.GetAssociationAsync(Tenant, ResourceKey, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenASourceErasedUnderARetainedKeyWhileAnotherRetainedKeyIsMissing_WhenItIsCommittedAgain_ThenTheCommitFailsClosedWithNothingWritten()
    {
        // A server error (the Api answers 500), not the 409 a match under the first key alone would give.
        CommitFhirView committed = (await HandleAsync(Body())).Value;
        await PurgeCompositionAsync(committed.EhrId, ObjectUid(committed));
        _keys.Rotate(TestPurgeKeyProvider.SecondKey);
        CommitFhirView other = (await HandleAsync(Utf8(BloodPressureObservationWith("bp-other", "1", "Patient/" + Patient)))).Value;
        await PurgeCompositionAsync(other.EhrId, ObjectUid(other));
        _keys.Forget(TestPurgeKeyProvider.SecondKey.KeyId);

        await Should.ThrowAsync<PurgeKeyUnavailableException>(() => HandleAsync(Body()));

        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("2"), CancellationToken.None)).ShouldBeNull();
        (await _harness.Store.GetAssociationAsync(Tenant, ResourceKey, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenTheAssociatedCompositionPurgedAfterTheAssociationRead_WhenALaterVersionIsCommitted_ThenItIsReplannedAndAnsweredAsPurged()
    {
        CommitFhirView committed = (await HandleAsync(Body())).Value;
        _ingestion.AfterNextAssociationRead(() => PurgeCompositionAsync(committed.EhrId, ObjectUid(committed)));

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body(versionId: "3"));

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("3"), CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenTheAssociatedEhrPurgedAfterTheAssociationRead_WhenALaterVersionIsCommitted_ThenItIsReplannedAndAnsweredAsPurgedNotAsAnotherEhrs()
    {
        // The association read names the EHR; the subject lookup that follows finds none (purged), so the two disagree
        // only because the association went with the purge.
        CommitFhirView committed = (await HandleAsync(Body())).Value;
        _ingestion.AfterNextAssociationRead(async () =>
            (await _harness.Store.PurgeAsync(Tenant, PurgeTarget.Ehr(committed.EhrId), Audit, int.MaxValue, CancellationToken.None))
                .ShouldBeOfType<PurgeResult.Purged>());

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body(versionId: "3"));

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
        (await _harness.Store.FindEhrIdAsync(Tenant, Subject, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenThePatientsEhrPurgedAfterItsSubjectLinkWasRead_WhenASourceIsCommitted_ThenItIsReplannedAndAnsweredAsPurged()
    {
        CommitFhirView committed = (await HandleAsync(Utf8(BloodPressureObservationWith("bp-first", "1", "Patient/" + Patient)))).Value;
        _subjectLinks.AfterNextFind(async () =>
            (await _harness.Store.PurgeAsync(Tenant, PurgeTarget.Ehr(committed.EhrId), Audit, int.MaxValue, CancellationToken.None))
                .ShouldBeOfType<PurgeResult.Purged>());

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body());

        // The replan finds no EHR for the Patient and plans a new one, which the store refuses for the erased Patient.
        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
        (await _harness.Store.FindEhrIdAsync(Tenant, Subject, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenACommittedReceiptWhoseCompositionIsPurgedAfterTheReceiptRead_WhenReplayed_ThenAnsweredAsPurgedRatherThanAsAnotherPatients()
    {
        CommitFhirView committed = (await HandleAsync(Body())).Value;
        _ingestion.AfterNextReceiptRead(() => PurgeCompositionAsync(committed.EhrId, ObjectUid(committed)));

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body());

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
    }

    [Fact]
    public async Task GivenACommittedReceiptWhoseOwnContributionIsPurgedAfterTheReceiptRead_WhenReplayed_ThenAnsweredAsPurgedRatherThanAsAnotherPatients()
    {
        // The EHR exists before the commit, so the composition's contribution holds it alone and the purge removes it.
        await CreatePatientEhrAsync();
        CommitFhirView committed = (await HandleAsync(Body())).Value;
        _ingestion.AfterNextReceiptRead(() => PurgeCompositionAsync(committed.EhrId, ObjectUid(committed)));

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body());

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
    }

    [Fact]
    public async Task GivenAReceiptWithTwoCompositionsOneOfThemPurgedAfterTheReceiptRead_WhenReplayed_ThenTheSurvivorIsNotReplayedAndItIsAnsweredAsPurged()
    {
        // One receipt-bearing contribution created two compositions for the Patient (the storage contract allows it; it is
        // not replayable as such). A purge of one of them after the replay read the receipt trims the contribution to the
        // other and removes the receipt with it: the survivor now looks like a replayable shape, but the receipt it would be
        // attributed to is gone, so the commit goes on as for a source without one and the store refuses the erased version.
        Guid ehrId = await CreatePatientEhrAsync();
        var purged = Guid.NewGuid();
        var survivor = Guid.NewGuid();
        DateTimeOffset time = _harness.Time.GetUtcNow();
        (await _harness.Store.CommitAsync(
            Tenant,
            OpenEhrTestWrites.Contribution(
                ehrId,
                time,
                [ForPatient(OpenEhrTestWrites.CreateCompositionVersion(purged, time)), ForPatient(OpenEhrTestWrites.CreateCompositionVersion(survivor, time))]),
            new IngestionWrite(Receipt("2"), null, checkpoint: null),
            CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();
        _ingestion.AfterNextReceiptRead(() => PurgeCompositionAsync(ehrId, purged));

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body());

        result.IsSuccess.ShouldBeFalse($"the survivor must not be replayed as the receipt's, but was answered {(result.IsSuccess ? result.Value.Outcome : null)}");
        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("2"), CancellationToken.None)).ShouldBeNull();
        (await _harness.Store.GetLatestVersionAsync(Tenant, ehrId, survivor, CancellationToken.None)).ShouldNotBeNull("the survivor's data stays");
    }

    [Fact]
    public async Task GivenAReceiptCommittedConcurrentlyAndThenPurged_WhenTheCommitMeetsItAndReplays_ThenItIsReplannedAndAnsweredAsPurged()
    {
        // Another writer commits the very version after this commit's association read, so the store answers the receipt
        // committed; a purge then removes it before the replay reads it.
        Guid ehrId = await CreatePatientEhrAsync();
        var concurrent = Guid.NewGuid();
        _ingestion.AfterNextAssociationRead(async () =>
            (await _harness.Store.CommitAsync(
                Tenant,
                OpenEhrTestWrites.CreateComposition(ehrId, concurrent, _harness.Time.GetUtcNow()),
                new IngestionWrite(Receipt("2"), new SourceAssociation(ResourceKey, ehrId, concurrent), checkpoint: null),
                CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>());
        _unitOfWork.AfterNextCommit(_ => PurgeCompositionAsync(ehrId, concurrent));

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body());

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
    }

    [Fact]
    public async Task GivenACompositionPurgedRightAfterItsCommit_WhenItIsReadBack_ThenAReceiptBearingCommitIsReplannedAndAnsweredAsPurged()
    {
        _unitOfWork.AfterNextCommit(PurgeCommittedCompositionAsync);

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body());

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
    }

    [Fact]
    public async Task GivenAVersionlessCompositionPurgedRightAfterItsCommit_WhenItIsReadBack_ThenNotFoundWithAFixedTextAndNoSecondCommit()
    {
        _unitOfWork.AfterNextCommit(PurgeCommittedCompositionAsync);

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body(versionId: null));

        // Committing it again would re-create the erased data, which no digest refuses (it had no receipt).
        result.Problem.ShouldBe(new OpenEhrProblem.NotFound(PurgedAfterCommit));
        _unitOfWork.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenTheCompositionPurgedBetweenTheCommittersReadsAndPlanning_WhenALaterVersionIsCommitted_ThenItIsReplannedAndAnsweredAsPurged()
    {
        CommitFhirView committed = (await HandleAsync(Body())).Value;
        var versionedObjects = new InterleavingVersionedObjectStore(_harness.Store);
        versionedObjects.AfterNextLatestRead(ObjectUid(committed), () => PurgeCompositionAsync(committed.EhrId, ObjectUid(committed)));

        OpenEhrResult<CommitFhirView> result = await Handler(versionedObjects).HandleAsync(
            new CommitFhirCommand(Tenant, Body(versionId: "3"), FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SourcePurged));
    }

    [Fact]
    public async Task GivenTheCompositionPurgedRightBeforeTheCommitWhileTheSourceSurvives_WhenALaterVersionIsCommitted_ThenItIsReplannedAsANewComposition()
    {
        // Version 1 of the source has a committed receipt of its own (no association), so the purge erases version 2 only
        // and the source survives: the store answers the update's object as not found, and the replan creates anew.
        CommitFhirView committed = (await HandleAsync(Body())).Value;
        var other = Guid.NewGuid();
        (await _harness.Store.CommitAsync(
            Tenant,
            OpenEhrTestWrites.CreateComposition(committed.EhrId, other, _harness.Time.GetUtcNow()),
            new IngestionWrite(Receipt("1"), null, checkpoint: null),
            CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();
        _unitOfWork.BeforeNextCommit(_ => PurgeCompositionAsync(committed.EhrId, ObjectUid(committed)));

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body(versionId: "3"));

        CommitFhirView view = result.Value;
        view.Outcome.ShouldBe(CommitFhirOutcome.Created);
        ObjectUid(view).ShouldNotBe(ObjectUid(committed));
        (await _harness.Store.GetAssociationAsync(Tenant, ResourceKey, CancellationToken.None)).ShouldNotBeNull().VersionedObjectUid.ShouldBe(ObjectUid(view));
    }

    private static byte[] Body(string? versionId = "2") =>
        Utf8(BloodPressureObservationWith(LogicalId, versionId, "Patient/" + Patient));

    private static SourceVersionKey Receipt(string versionId) => new(ResourceKey, versionId);

    private static Guid ObjectUid(CommitFhirView view) => Guid.Parse(view.VersionUid.ObjectIdPart);

    // The composition's feeder audit names this source's version 2 and the Patient, as $commit's own would.
    private static VersionWrite ForPatient(VersionWrite version)
    {
        ((Composition)version.Data!).FeederAudit = FhirSourceFeederAudit.Create(SourceBaseUrl, ResourceKey.ResourceType, LogicalId, "2", Patient);
        return version;
    }

    private CommitFhirHandler Handler(IVersionedObjectStore versionedObjects)
    {
        var options = new OpenEhrApplicationOptions();
        return new CommitFhirHandler(
            _harness.Settings,
            _harness.Transformer,
            _harness.Time,
            _subjectLinks,
            _ingestion,
            _harness.Store,
            _harness.Store,
            versionedObjects,
            _unitOfWork,
            new ConfiguredSystemIdProvider(options),
            options,
            new TemplateCatalog(_harness.Store, options),
            new TenantCodeMembershipRegistry());
    }

    private Task<OpenEhrResult<CommitFhirView>> HandleAsync(byte[] body) =>
        _handler.HandleAsync(new CommitFhirCommand(Tenant, body, FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None);

    private async Task PurgeCompositionAsync(Guid ehrId, Guid compositionUid) =>
        (await _harness.Store.PurgeAsync(Tenant, PurgeTarget.Composition(ehrId, compositionUid), Audit, int.MaxValue, CancellationToken.None))
            .ShouldBeOfType<PurgeResult.Purged>();

    private Task PurgeCommittedCompositionAsync(ContributionWrite contribution) =>
        PurgeCompositionAsync(contribution.EhrId, contribution.Versions.Single(version => version.Kind == VersionedObjectKind.Composition).VersionedObjectUid);

    // The Patient's EHR, with its FHIR Patient link, created through the store (as an earlier $commit would have).
    private async Task<Guid> CreatePatientEhrAsync()
    {
        var ehrId = Guid.NewGuid();
        await _harness.Store.CommitAsync(
            Tenant,
            OpenEhrTestWrites.Contribution(
                ehrId,
                OpenEhrTestRm.At(0),
                [
                    OpenEhrTestWrites.CreateEhrStatusVersion(
                        Guid.NewGuid(), Subject, OpenEhrTestRm.At(0), scheme: SubjectLinkIdentity.FhirPatientScheme, partyType: SubjectLinkIdentity.FhirPatientPartyType),
                ],
                new NewEhrWrite(ehrId, OpenEhrTestRm.SystemId, OpenEhrTestRm.At(0))),
            null,
            CancellationToken.None);
        return ehrId;
    }
}
