// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using NSubstitute;
using static Ignixa.OpenEhr.Application.Tests.FhirIntegration.FhirIntegrationHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// Rulings 4, 5, 6 and 10: <see cref="CommitFhirHandler"/> commits only an admitted, error-free conversion with a Patient
/// subject of the tenant's FHIR server; links it to the Patient's EHR (created with the composition when there is none);
/// records a receipt and the resource's association when the source root has a logical id and a version id, replaying a
/// committed receipt and updating the associated composition for a later version; and re-plans a commit a concurrent
/// writer invalidated, a bounded number of times. The conversion is a fake returning the real engine's blood pressure
/// COMPOSITION with a chosen summary; the store is the in-memory one with the blood pressure OPT provisioned, so the
/// template gate runs.
/// </summary>
public sealed class CommitFhirHandlerTests : IAsyncLifetime, IDisposable
{
    private const string Marker = "Zq7Secret";
    private const string Patient = "p1";
    private const string LogicalId = "bp";
    private const string NotIdempotent = "The source has no logical id and version id, so this commit is not idempotent and no receipt was recorded.";

    private static readonly byte[] Body = Utf8("""{"resourceType":"Observation"}""");
    private static readonly SubjectKey Subject = new(SourceBaseUrl, Patient);
    private static readonly SourceResourceKey ResourceKey = new(SourceBaseUrl, "Observation", LogicalId);

    private readonly FhirIntegrationHarness _harness = new();
    private readonly IFhirToOpenEhrTransformer _transformer = Substitute.For<IFhirToOpenEhrTransformer>();
    private readonly RecordingUnitOfWork _unitOfWork;
    private readonly InterleavingIngestionStore _ingestion;
    private readonly InterleavingSubjectLinkStore _subjectLinks;
    private readonly CommitFhirHandler _handler;
    private string _bloodPressure = string.Empty;

    public CommitFhirHandlerTests()
    {
        _unitOfWork = new RecordingUnitOfWork(_harness.Store);
        _ingestion = new InterleavingIngestionStore(_harness.Store);
        _subjectLinks = new InterleavingSubjectLinkStore(_harness.Store);
        _handler = Handler(_transformer);
    }

    public async Task InitializeAsync()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
        _harness.Settings.TryGetTenant(Tenant, out FhirIntegrationTenant? tenant).ShouldBeTrue();
        FhirToOpenEhrOutcome outcome = await _harness.Transformer.TransformAsync(
            Tenant, Utf8(BloodPressureObservation), FhirVersion.R4, BloodPressureTemplateId,
            tenant.CreateConstructionContext(BloodPressureTemplateId, _harness.Time.GetUtcNow()), CancellationToken.None);
        Composition composition = outcome.ShouldBeOfType<FhirToOpenEhrOutcome.Transformed>().Result.Value.ShouldNotBeNull();
        _bloodPressure = OpenEhrJson.Serialize(composition);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenTheRealEngineWhichReportsNoSummaryYet_WhenCommitting_ThenUnprocessableFailClosedAndNothingIsStored()
    {
        CommitFhirHandler handler = Handler(_harness.Transformer);

        OpenEhrResult<CommitFhirView> result = await handler.HandleAsync(
            new CommitFhirCommand(Tenant, Utf8(BloodPressureObservation), FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None);

        Errors(result).ShouldBe(["The FHIR source could not be confirmed as admitted."]);
        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenNoSourceSummary_WhenCommitting_ThenUnprocessableAndNothingIsStored()
    {
        Returns(summary: null);

        OpenEhrResult<CommitFhirView> result = await HandleAsync();

        Errors(result).ShouldBe(["The FHIR source could not be confirmed as admitted."]);
        await ShouldHaveStoredNothingAsync();
    }

    [Theory]
    [InlineData("not-admitted", "The FHIR source was not admitted.")]
    [InlineData("error-issue", "The conversion reported an error source-data issue (input-limit).")]
    [InlineData("fatal-issue", "The conversion reported a fatal source-data issue (template-constraint).")]
    public async Task GivenASourceThatIsNotAdmittable_WhenCommitting_ThenUnprocessableWithTheFixedReasonAndNothingIsStored(string refusal, string error)
    {
        switch (refusal)
        {
            case "not-admitted":
                Returns(Summary() with { SourceAdmitted = false });
                break;
            case "error-issue":
                Returns(Summary(), issues: [Issue(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.InputLimit)]);
                break;
            default:
                // A fatal issue is the engine's only way to produce no composition (FhirConnectResult's invariant).
                Returns(Summary(), composition: false, issues: [Issue(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.TemplateConstraint)]);
                break;
        }

        OpenEhrResult<CommitFhirView> result = await HandleAsync();

        Errors(result).ShouldBe([error]);
        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenEveryAdmissionFailure_WhenCommitting_ThenEachIsListedBySeverityCategoryAndCodeWithoutTheIssuesPathPointerOrMessage()
    {
        Returns(
            Summary() with { SourceAdmitted = false },
            composition: false,
            issues:
            [
                Issue(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnmappedSource),
                Issue(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.TemplateConstraint, FhirConnectIssueCategory.Configuration),
                Issue(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.InputLimit, FhirConnectIssueCategory.Limit),
                Issue(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.UnmappedSource, FhirConnectIssueCategory.SourceData),
                Issue(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.AmbiguousTemplate, FhirConnectIssueCategory.Unclassified),
            ]);

        OpenEhrResult<CommitFhirView> result = await HandleAsync();

        Errors(result).ShouldBe([
            "The FHIR source was not admitted.",
            "The conversion reported a fatal configuration issue (template-constraint).",
            "The conversion reported an error limit issue (input-limit).",
            "The conversion reported an error source-data issue (unmapped-source).",
            "The conversion reported an error unclassified issue (ambiguous-template).",
        ]);
        string.Concat(Errors(result)).ShouldNotContain(Marker);
    }

    [Fact]
    public async Task GivenASourceWithoutAPatientSubject_WhenCommitting_ThenUnprocessableAndNothingIsStored()
    {
        Returns(Summary() with { Subject = null });

        OpenEhrResult<CommitFhirView> result = await HandleAsync();

        Errors(result).ShouldBe(["The FHIR source names no Patient subject."]);
        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenAPatientOfAnotherFhirServer_WhenCommitting_ThenUnprocessableAndNothingIsStored()
    {
        Returns(Summary(absoluteBase: "https://other.example.org/fhir/" + Marker));

        OpenEhrResult<CommitFhirView> result = await HandleAsync();

        Errors(result).ShouldBe(["The FHIR source's Patient belongs to another FHIR server."]);
        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenAnAbsolutePatientReferenceToTheSourceServer_WhenCommitting_ThenCreated()
    {
        Returns(Summary(absoluteBase: SourceBaseUrl));

        (await HandleAsync()).Value.Outcome.ShouldBe(CommitFhirOutcome.Created);
    }

    [Fact]
    public async Task GivenAFirstCommit_WhenCommitting_ThenTheEhrIsCreatedWithTheSubjectAndTheCompositionReceiptAndAssociationInOneContribution()
    {
        FhirConnectIssue warning = Issue(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnmappedSource);
        Returns(Summary(), issues: [warning], fidelity: Fidelity.Lossy);

        CommitFhirView view = (await HandleAsync()).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(CommitFhirOutcome.Created),
            v => v.ReceiptRecorded.ShouldBeTrue(),
            v => v.Fidelity.ShouldBe(Fidelity.Lossy),
            v => v.Issues.ShouldBe([warning]),
            v => v.Warnings.ShouldBeEmpty(),
            v => v.VersionUid.TrunkVersion.ShouldBe(1));
        ContributionWrite contribution = _unitOfWork.Commits.ShouldHaveSingleItem();
        contribution.NewEhr.ShouldNotBeNull().EhrId.ShouldBe(view.EhrId);
        contribution.Versions.Select(v => v.Kind).ShouldBe([VersionedObjectKind.EhrStatus, VersionedObjectKind.Composition]);

        EhrView ehr = (await GetEhrBySubject().HandleAsync(new GetEhrBySubjectQuery(Tenant, Subject), CancellationToken.None)).Value;
        ehr.EhrId.ShouldBe(view.EhrId);
        PartyRef subject = ((EhrStatus)ehr.EhrStatus.Data!).Subject.ShouldBeOfType<PartySelf>().ExternalRef.ShouldNotBeNull();
        (subject.Namespace, subject.Type, subject.Id.ShouldBeOfType<GenericId>().Scheme, subject.Id!.Value).ShouldBe((SourceBaseUrl, "PERSON", "fhir", Patient));

        Composition stored = await StoredAsync(view);
        OpenEhrJson.Serialize(view.Composition).ShouldBe(OpenEhrJson.Serialize(stored));
        view.Composition.Uid.ShouldNotBeNull().Value.ShouldBe(view.VersionUid.Value);
        stored.Content.ShouldNotBeNull().ShouldAllBe(item => ((Entry)item).Subject is PartySelf);
        stored.Content!.Cast<Entry>().Select(e => ((PartySelf)e.Subject!).ExternalRef!.Id!.Value).ShouldAllBe(id => id == Patient);
        FeederAudit feeder = stored.FeederAudit.ShouldNotBeNull();
        feeder.OriginatingSystemAudit.ShouldNotBeNull().SystemId.ShouldBe(SourceBaseUrl);
        DvIdentifier identifier = feeder.OriginatingSystemItemIds.ShouldNotBeNull().ShouldHaveSingleItem();
        (identifier.Issuer, identifier.Id, identifier.Type).ShouldBe((SourceBaseUrl, "Observation/bp/_history/2", "fhir-resource"));

        SourceReceipt receipt = (await _harness.Store.GetReceiptAsync(Tenant, Receipt("2"), CancellationToken.None)).ShouldNotBeNull();
        (receipt.State, receipt.ContributionUid).ShouldBe((ReceiptState.Committed, contribution.Uid));
        (await _harness.Store.GetAssociationAsync(Tenant, ResourceKey, CancellationToken.None))
            .ShouldBe(new SourceAssociation(ResourceKey, view.EhrId, Guid.Parse(view.VersionUid.ObjectIdPart)));
    }

    [Fact]
    public async Task GivenACommittedSourceVersion_WhenCommittedAgain_ThenReplayedWithTheSameVersionAndNothingIsWritten()
    {
        Returns(Summary());
        CommitFhirView first = (await HandleAsync()).Value;

        CommitFhirView again = (await HandleAsync()).Value;

        again.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(CommitFhirOutcome.Replayed),
            v => v.EhrId.ShouldBe(first.EhrId),
            v => v.VersionUid.Value.ShouldBe(first.VersionUid.Value),
            v => OpenEhrJson.Serialize(v.Composition).ShouldBe(OpenEhrJson.Serialize(first.Composition)),
            v => v.ReceiptRecorded.ShouldBeTrue(),
            v => v.Warnings.ShouldBeEmpty());
        _unitOfWork.Commits.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenACommittedSourceVersion_WhenTheSameVersionIsCommittedForAnotherPatient_ThenUnprocessableAndNothingOfTheFirstPatientIsReturnedOrWritten(bool otherPatientHasAnEhr)
    {
        Returns(Summary());
        await HandleAsync();
        Guid? otherEhr = otherPatientHasAnEhr ? (await CreatePatientEhrAsync(isModifiable: true, patient: "p2")).EhrId : null;
        Returns(Summary(patient: "p2"));

        OpenEhrResult<CommitFhirView> result = await HandleAsync();

        Errors(result).ShouldBe(["The FHIR resource version was committed for another Patient."]);
        _unitOfWork.Commits.Count.ShouldBe(1);
        (await _harness.Store.FindEhrIdAsync(Tenant, new SubjectKey(SourceBaseUrl, "p2"), CancellationToken.None)).ShouldBe(otherEhr);
    }

    [Fact]
    public async Task GivenACommittedSourceVersionWhoseResourceAssociationMovedToAnotherEhr_WhenCommittedAgain_ThenReplayedFromTheOriginalContribution()
    {
        Returns(Summary());
        CommitFhirView first = (await HandleAsync()).Value;
        Guid elsewhere = await MoveAssociationToAnotherEhrAsync();

        CommitFhirView again = (await HandleAsync()).Value;

        (await _harness.Store.GetAssociationAsync(Tenant, ResourceKey, CancellationToken.None))!.EhrId.ShouldBe(elsewhere);
        again.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(CommitFhirOutcome.Replayed),
            v => v.EhrId.ShouldBe(first.EhrId),
            v => v.VersionUid.Value.ShouldBe(first.VersionUid.Value));
        _unitOfWork.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenALaterVersionOfACommittedResource_WhenCommitting_ThenUpdatedAsTheNextVersionOfTheAssociatedComposition()
    {
        Returns(Summary(versionId: "2"));
        CommitFhirView first = (await HandleAsync()).Value;
        Returns(Summary(versionId: "3"));

        CommitFhirView second = (await HandleAsync()).Value;

        second.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(CommitFhirOutcome.Updated),
            v => v.EhrId.ShouldBe(first.EhrId),
            v => v.VersionUid.ObjectIdPart.ShouldBe(first.VersionUid.ObjectIdPart),
            v => v.VersionUid.TrunkVersion.ShouldBe(2),
            v => v.Composition.Uid.ShouldNotBeNull().Value.ShouldBe(v.VersionUid.Value));
        VersionRecord latest = (await _harness.Store.GetLatestVersionAsync(Tenant, first.EhrId, ObjectUid(first), CancellationToken.None)).ShouldNotBeNull();
        latest.Uid.Value.ShouldBe(second.VersionUid.Value);
        latest.PrecedingVersionUid.ShouldNotBeNull().Value.ShouldBe(first.VersionUid.Value);
        latest.CommitAudit.ChangeType!.DefiningCode!.CodeString.ShouldBe(OpenEhrTerms.Modification);
        ((Composition)latest.Data!).FeederAudit!.OriginatingSystemItemIds![0].Id.ShouldBe("Observation/bp/_history/3");
        (await _harness.Store.GetAssociationAsync(Tenant, ResourceKey, CancellationToken.None))
            .ShouldBe(new SourceAssociation(ResourceKey, first.EhrId, ObjectUid(first)));
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("3"), CancellationToken.None))!.State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenASourceRootWithoutAVersionId_WhenCommittedTwice_ThenTwoCompositionsAreCreatedWithoutReceiptsAndWithTheWarning()
    {
        Returns(Summary(versionId: null));

        CommitFhirView first = (await HandleAsync()).Value;
        CommitFhirView second = (await HandleAsync()).Value;

        foreach (CommitFhirView view in (CommitFhirView[])[first, second])
        {
            view.ShouldSatisfyAllConditions(
                v => v.Outcome.ShouldBe(CommitFhirOutcome.Created),
                v => v.ReceiptRecorded.ShouldBeFalse(),
                v => v.Warnings.ShouldBe([NotIdempotent]));
        }

        second.EhrId.ShouldBe(first.EhrId);
        second.VersionUid.ObjectIdPart.ShouldNotBe(first.VersionUid.ObjectIdPart);
        (await _harness.Store.GetAssociationAsync(Tenant, ResourceKey, CancellationToken.None)).ShouldBeNull();
        (await StoredAsync(first)).FeederAudit!.OriginatingSystemItemIds![0].Id.ShouldBe("Observation/bp");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenASourceRootWithoutALogicalId_WhenCommitting_ThenCreatedWithoutReceiptOrFeederAudit(bool rootKnown)
    {
        Returns(Summary() with { Root = rootKnown ? new FhirSourceRoot("Observation", null, "2") : null });

        CommitFhirView view = (await HandleAsync()).Value;

        (view.Outcome, view.ReceiptRecorded, view.Warnings.Count).ShouldBe((CommitFhirOutcome.Created, false, 1));
        (await StoredAsync(view)).FeederAudit.ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnExistingEhrForThePatient_WhenCommitting_ThenTheCompositionIsCommittedToItWithoutANewEhr()
    {
        EhrView existing = await CreatePatientEhrAsync(isModifiable: true);
        Returns(Summary());

        CommitFhirView view = (await HandleAsync()).Value;

        view.EhrId.ShouldBe(existing.EhrId);
        view.Outcome.ShouldBe(CommitFhirOutcome.Created);
        _unitOfWork.Commits.ShouldHaveSingleItem().NewEhr.ShouldBeNull();
    }

    [Fact]
    public async Task GivenThePatientsEhrIsNotModifiable_WhenCommitting_ThenNotModifiableAndNothingIsStored()
    {
        EhrView existing = await CreatePatientEhrAsync(isModifiable: false);
        Returns(Summary());

        OpenEhrResult<CommitFhirView> result = await HandleAsync();

        result.Problem.ShouldBe(new OpenEhrProblem.NotModifiable(existing.EhrId));
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("2"), CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAResourceAssociatedWithAnotherPatientsEhr_WhenCommittingItForAnotherPatient_ThenUnprocessableAndNothingIsStored()
    {
        Returns(Summary(versionId: "2"));
        await HandleAsync();
        Returns(Summary(versionId: "3", patient: "p2"));

        OpenEhrResult<CommitFhirView> result = await HandleAsync();

        Errors(result).ShouldBe(["The FHIR resource is already associated with another EHR."]);
        _unitOfWork.Commits.Count.ShouldBe(1);
        (await _harness.Store.FindEhrIdAsync(Tenant, new SubjectKey(SourceBaseUrl, "p2"), CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenACompositionThatViolatesTheTemplate_WhenCommitting_ThenUnprocessableByTheTemplateGateAndNothingIsStored()
    {
        Returns(Summary(), mutate: c => c.Category = new DvCodedText
        {
            Value = "persistent",
            DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "openehr" }, CodeString = "431" },
        });

        OpenEhrResult<CommitFhirView> result = await HandleAsync();

        Errors(result).ShouldNotBeEmpty();
        Errors(result).ShouldAllBe(error => error.StartsWith("/category", StringComparison.Ordinal));
        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenAConcurrentCommitOfAnotherVersionAfterTheAssociationRead_WhenCommitting_ThenItRetriesAsAnUpdateOfTheSameComposition()
    {
        CommitFhirView? concurrent = null;
        Returns(Summary(versionId: "2"));
        _ingestion.AfterNextAssociationRead(async () =>
        {
            Returns(Summary(versionId: "3"));
            concurrent = (await HandleAsync()).Value;
            Returns(Summary(versionId: "2"));
        });

        CommitFhirView view = (await HandleAsync()).Value;

        concurrent.ShouldNotBeNull().Outcome.ShouldBe(CommitFhirOutcome.Created);
        view.Outcome.ShouldBe(CommitFhirOutcome.Updated);
        view.VersionUid.ObjectIdPart.ShouldBe(concurrent.VersionUid.ObjectIdPart);
        view.VersionUid.TrunkVersion.ShouldBe(2);
        _unitOfWork.Commits.Count.ShouldBe(3);
        (await _harness.Store.GetVersionsAsync(Tenant, view.EhrId, ObjectUid(view), CancellationToken.None)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task GivenAConcurrentFirstCommitAfterTheSubjectLookup_WhenCommitting_ThenTheNewEhrIsRefusedAndItRetriesIntoTheLinkedEhr()
    {
        CommitFhirView? concurrent = null;
        Returns(Summary(versionId: "2"));
        _subjectLinks.AfterNextFind(async () =>
        {
            Returns(Summary(versionId: "3"));
            concurrent = (await HandleAsync()).Value;
            Returns(Summary(versionId: "2"));
        });

        CommitFhirView view = (await HandleAsync()).Value;

        view.EhrId.ShouldBe(concurrent.ShouldNotBeNull().EhrId);
        view.Outcome.ShouldBe(CommitFhirOutcome.Updated);

        // The concurrent first commit, this command's new EHR refused for the linked subject, and its retry into that EHR.
        _unitOfWork.Commits.Select(c => c.NewEhr is not null).ShouldBe([true, true, false]);
    }

    [Fact]
    public async Task GivenThePatientsEhrRelinkedToAnotherPatientAfterTheSubjectLookup_WhenCommitting_ThenItIsRefusedAndRetriedIntoANewEhrForThePatient()
    {
        EhrView existing = await CreatePatientEhrAsync(isModifiable: true);
        Returns(Summary());
        _subjectLinks.AfterNextFind(async () => await RelinkAsync(existing, "p2"));

        CommitFhirView view = (await HandleAsync()).Value;

        view.EhrId.ShouldNotBe(existing.EhrId);
        view.Outcome.ShouldBe(CommitFhirOutcome.Created);
        (await _harness.Store.FindEhrIdAsync(Tenant, Subject, CancellationToken.None)).ShouldBe(view.EhrId);
        (await _harness.Store.GetVersionedObjectAsync(Tenant, existing.EhrId, ObjectUid(view), CancellationToken.None)).ShouldBeNull();
        (await _harness.Store.GetAssociationAsync(Tenant, ResourceKey, CancellationToken.None))
            .ShouldBe(new SourceAssociation(ResourceKey, view.EhrId, ObjectUid(view)));

        // The commit into the relinked EHR, refused, then its retry with a new EHR for the Patient.
        _unitOfWork.Commits.Select(c => c.NewEhr is not null).ShouldBe([false, true]);
    }

    [Fact]
    public async Task GivenTheSameSourceVersionCommittedAfterTheReceiptRead_WhenCommitting_ThenReplayedWithTheConcurrentCommitsVersion()
    {
        CommitFhirView? concurrent = null;
        Returns(Summary());
        _ingestion.AfterNextReceiptRead(async () => concurrent = (await HandleAsync()).Value);

        CommitFhirView view = (await HandleAsync()).Value;

        view.Outcome.ShouldBe(CommitFhirOutcome.Replayed);
        view.VersionUid.Value.ShouldBe(concurrent.ShouldNotBeNull().VersionUid.Value);
    }

    [Fact]
    public async Task GivenConcurrentWritersInvalidatingEveryAttempt_WhenCommitting_ThenAfterThreeAttemptsAConflictAndNothingOfItIsStored()
    {
        int next = 10;
        var attempts = new RecordingUnitOfWork(_harness.Store);
        CommitFhirHandler handler = Handler(_transformer, new InterleavingUnitOfWork(attempts, async () =>
        {
            Returns(Summary(versionId: (next++).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            (await HandleAsync()).IsSuccess.ShouldBeTrue();
            Returns(Summary(versionId: "2"));
        }));
        Returns(Summary(versionId: "2"));

        OpenEhrResult<CommitFhirView> result = await handler.HandleAsync(
            new CommitFhirCommand(Tenant, Body, FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(
            "Concurrent commits of the same FHIR resource or Patient kept conflicting with this one; retry the request."));
        attempts.Commits.Count.ShouldBe(CommitFhirHandler.MaxAttempts);
        _unitOfWork.Commits.Count.ShouldBe(CommitFhirHandler.MaxAttempts);
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("2"), CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAConcurrentUpdateAfterTheLatestVersionRead_WhenCommitting_ThenTheCommitterFindsItStaleAndItRetriesOntoTheNewLatest()
    {
        Returns(Summary(versionId: "2"));
        CommitFhirView first = (await HandleAsync()).Value;
        var versionedObjects = new InterleavingVersionedObjectStore(_harness.Store);
        CommitFhirHandler handler = Handler(_transformer, versionedObjects: versionedObjects);
        versionedObjects.AfterNextLatestRead(ObjectUid(first), async () =>
        {
            Returns(Summary(versionId: "3"));
            (await HandleAsync()).Value.Outcome.ShouldBe(CommitFhirOutcome.Updated);
            Returns(Summary(versionId: "4"));
        });
        Returns(Summary(versionId: "4"));

        CommitFhirView view = (await handler.HandleAsync(
            new CommitFhirCommand(Tenant, Body, FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None)).Value;

        view.Outcome.ShouldBe(CommitFhirOutcome.Updated);
        view.VersionUid.TrunkVersion.ShouldBe(3);
        _unitOfWork.Commits.Count.ShouldBe(3);
    }

    [Fact]
    public async Task GivenTwoVersionsOfOneResourceCommittedInParallel_WhenBothComplete_ThenOneCreatesAndTheOtherUpdatesOneComposition()
    {
        var transformer = Substitute.For<IFhirToOpenEhrTransformer>();
        transformer
            .TransformAsync(Arg.Any<TenantId>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<FhirVersion?>(), Arg.Any<string>(), Arg.Any<ConstructionContext>(), Arg.Any<CancellationToken>())
            .Returns(call => Transformed(Summary(versionId: call.ArgAt<ReadOnlyMemory<byte>>(1).Span[0] == (byte)'2' ? "2" : "3")));
        // The store itself commits: the recording unit of work is not thread-safe.
        CommitFhirHandler handler = Handler(transformer, _harness.Store);

        CommitFhirView[] views = await Task.WhenAll(
            Task.Run(async () => (await handler.HandleAsync(new CommitFhirCommand(Tenant, "2"u8.ToArray(), FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None)).Value),
            Task.Run(async () => (await handler.HandleAsync(new CommitFhirCommand(Tenant, "3"u8.ToArray(), FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None)).Value));

        views.Select(v => v.Outcome).Order().ShouldBe([CommitFhirOutcome.Created, CommitFhirOutcome.Updated]);
        views.Select(v => v.EhrId).Distinct().ShouldHaveSingleItem();
        views.Select(v => v.VersionUid.ObjectIdPart).Distinct().ShouldHaveSingleItem();
        (await _harness.Store.GetVersionsAsync(Tenant, views[0].EhrId, ObjectUid(views[0]), CancellationToken.None)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task GivenACanceledToken_WhenCommitting_ThenCanceledAndNothingIsConvertedOrStored()
    {
        Returns(Summary());

        await Should.ThrowAsync<OperationCanceledException>(() => _handler.HandleAsync(
            new CommitFhirCommand(Tenant, Body, FhirVersion.R4, BloodPressureTemplateId), new CancellationToken(canceled: true)));

        _transformer.ReceivedCalls().ShouldBeEmpty();
        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenATokenCanceledDuringTheCommit_WhenCommitting_ThenCanceledAndNothingIsStored()
    {
        using var source = new CancellationTokenSource();
        Returns(Summary());
        _ingestion.AfterNextReceiptRead(() => source.CancelAsync());

        await Should.ThrowAsync<OperationCanceledException>(() => _handler.HandleAsync(
            new CommitFhirCommand(Tenant, Body, FhirVersion.R4, BloodPressureTemplateId), source.Token));

        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenATenantTheIntegrationDoesNotServe_WhenCommitting_ThenNotSupportedAsForToOpenEhr()
    {
        OpenEhrResult<CommitFhirView> result = await _handler.HandleAsync(
            new CommitFhirCommand(Unconfigured, Body, FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("FHIR Connect is not configured for this tenant."));
        _transformer.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATemplateTheTenantsEngineDoesNotMapTo_WhenCommitting_ThenInvalidAsForToOpenEhr()
    {
        _transformer
            .TransformAsync(Arg.Any<TenantId>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<FhirVersion?>(), Arg.Any<string>(), Arg.Any<ConstructionContext>(), Arg.Any<CancellationToken>())
            .Returns(new FhirToOpenEhrOutcome.UnknownTemplate());

        OpenEhrResult<CommitFhirView> result = await HandleAsync();

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The templateId is not a template this tenant's FHIR Connect mappings convert to."]);
    }

    private static FhirSourceSummary Summary(
        string? versionId = "2", string patient = Patient, string? absoluteBase = null) =>
        new(true, new FhirSourceRoot("Observation", LogicalId, versionId), new FhirSourceSubject(patient, absoluteBase));

    private static SourceVersionKey Receipt(string versionId) => new(ResourceKey, versionId);

    private static Guid ObjectUid(CommitFhirView view) => Guid.Parse(view.VersionUid.ObjectIdPart);

    private static IReadOnlyList<string> Errors(OpenEhrResult<CommitFhirView> result) =>
        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;

    private static FhirConnectIssue Issue(
        FhirConnectIssueSeverity severity, string code, FhirConnectIssueCategory category = FhirConnectIssueCategory.SourceData) =>
        new(severity, code, "a fixed message " + Marker, Marker, 3, 4, "/mappings/" + Marker, FhirPath: "Observation.where(id='" + Marker + "')")
        {
            Category = category,
        };

    // The fidelity the engine's invariant requires unless a test chooses one: unmapped without a composition, lossy with
    // issues, else lossless.
    private FhirToOpenEhrOutcome Transformed(
        FhirSourceSummary? summary,
        bool composition = true,
        IReadOnlyList<FhirConnectIssue>? issues = null,
        Fidelity? fidelity = null,
        Action<Composition>? mutate = null)
    {
        Composition? value = composition ? OpenEhrJson.Deserialize<Composition>(_bloodPressure) : null;
        if (value is not null)
        {
            mutate?.Invoke(value);
        }

        issues ??= [];
        Fidelity chosen = fidelity ?? (value is null ? Fidelity.Unmapped : issues.Count > 0 ? Fidelity.Lossy : Fidelity.Lossless);
        return new FhirToOpenEhrOutcome.Transformed(new FhirConnectResult<Composition>(value, chosen, issues), summary);
    }

    // A fresh COMPOSITION per call, as the engine returns, since the handler completes the one it is given.
    private void Returns(
        FhirSourceSummary? summary,
        bool composition = true,
        IReadOnlyList<FhirConnectIssue>? issues = null,
        Fidelity? fidelity = null,
        Action<Composition>? mutate = null) =>
        _transformer
            .TransformAsync(Arg.Any<TenantId>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<FhirVersion?>(), Arg.Any<string>(), Arg.Any<ConstructionContext>(), Arg.Any<CancellationToken>())
            .Returns(_ => Transformed(summary, composition, issues, fidelity, mutate));

    private CommitFhirHandler Handler(
        IFhirToOpenEhrTransformer transformer, IOpenEhrUnitOfWork? unitOfWork = null, IVersionedObjectStore? versionedObjects = null)
    {
        var options = new OpenEhrApplicationOptions();
        return new CommitFhirHandler(
            _harness.Settings,
            transformer,
            _harness.Time,
            _subjectLinks,
            _ingestion,
            _harness.Store,
            _harness.Store,
            versionedObjects ?? _harness.Store,
            unitOfWork ?? _unitOfWork,
            new ConfiguredSystemIdProvider(options),
            options,
            new TemplateCatalog(_harness.Store, options),
            new TenantCodeMembershipRegistry());
    }

    private GetEhrBySubjectHandler GetEhrBySubject() => new(_harness.Store, _harness.Store, _harness.Store);

    private Task<OpenEhrResult<CommitFhirView>> HandleAsync() =>
        _handler.HandleAsync(new CommitFhirCommand(Tenant, Body, FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None);

    private async Task<Composition> StoredAsync(CommitFhirView view)
    {
        VersionRecord version = (await _harness.Store.GetVersionAsync(Tenant, view.EhrId, view.VersionUid, CancellationToken.None)).ShouldNotBeNull();
        return version.Data.ShouldBeOfType<Composition>();
    }

    private async Task<EhrView> CreatePatientEhrAsync(bool isModifiable, string patient = Patient)
    {
        var options = new OpenEhrApplicationOptions();
        var create = new CreateEhrHandler(_harness.Store, _harness.Store, _harness.Store, new ConfiguredSystemIdProvider(options), options, _harness.Time);
        var status = new EhrStatus
        {
            ArchetypeNodeId = "openEHR-EHR-EHR_STATUS.generic.v1",
            Name = new DvText { Value = "EHR Status" },
            Subject = FhirSubjectReference.ForPatient(SourceBaseUrl, patient),
            IsQueryable = true,
            IsModifiable = isModifiable,
        };
        return (await create.HandleAsync(new CreateEhrCommand(Tenant, status, AuditInput.Empty), CancellationToken.None)).Value;
    }

    // Another writer (not $commit, which refuses to move an association) commits a later version of the resource into a
    // new EHR of another Patient, directly through the store, so the resource's association now names that EHR.
    private async Task<Guid> MoveAssociationToAnotherEhrAsync()
    {
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await _harness.Store.CommitAsync(
            Tenant, OpenEhrTestWrites.NewEhr(ehrId, Guid.NewGuid(), new SubjectKey(SourceBaseUrl, "p9"), OpenEhrTestRm.At(0)), null, CancellationToken.None);
        CommitResult moved = await _harness.Store.CommitAsync(
            Tenant,
            OpenEhrTestWrites.CreateComposition(ehrId, compositionUid, OpenEhrTestRm.At(1)),
            new IngestionWrite(Receipt("9"), new SourceAssociation(ResourceKey, ehrId, compositionUid), checkpoint: null),
            CancellationToken.None);
        moved.ShouldBeOfType<CommitResult.Committed>();
        return ehrId;
    }

    // A direct EHR_STATUS update (not through the recorded unit of work) that links the EHR to another Patient.
    private async Task RelinkAsync(EhrView ehr, string patient)
    {
        var options = new OpenEhrApplicationOptions();
        var update = new UpdateEhrStatusHandler(_harness.Store, _harness.Store, _harness.Store, new ConfiguredSystemIdProvider(options), options, _harness.Time);
        var status = (EhrStatus)ehr.EhrStatus.Data!;
        status.Subject = FhirSubjectReference.ForPatient(SourceBaseUrl, patient);
        (await update.HandleAsync(
            new UpdateEhrStatusCommand(Tenant, ehr.EhrId, ehr.EhrStatus.Uid, status, AuditInput.Empty), CancellationToken.None)).IsSuccess.ShouldBeTrue();
    }

    private async Task ShouldHaveStoredNothingAsync()
    {
        _unitOfWork.Commits.ShouldBeEmpty();
        (await _harness.Store.FindEhrIdAsync(Tenant, Subject, CancellationToken.None)).ShouldBeNull();
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("2"), CancellationToken.None)).ShouldBeNull();
        (await _harness.Store.GetAssociationAsync(Tenant, ResourceKey, CancellationToken.None)).ShouldBeNull();
    }
}
