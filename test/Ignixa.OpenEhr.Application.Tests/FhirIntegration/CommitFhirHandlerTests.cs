// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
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
/// writer invalidated, a bounded number of times. The conversion is the real engine over the blood pressure slice, the
/// source's identity and Patient chosen by the submitted Observation, since only the engine reports an admitted source;
/// a fake transformer stands in only for results the engine did not admit. The store is the in-memory one with the
/// blood pressure OPT provisioned, so the template gate runs.
/// </summary>
public sealed class CommitFhirHandlerTests : IAsyncLifetime, IDisposable
{
    private const string Marker = "Zq7Secret";
    private const string Patient = "p1";
    private const string LogicalId = "bp";
    private const string NotAdmitted = "The FHIR source was not admitted.";
    private const string NotIdempotent = "The source has no logical id and version id, so this commit is not idempotent and no receipt was recorded.";
    private const string OtherPatient = "The FHIR resource version was committed for another Patient.";
    private const string NotPatientLink = "The EHR subject is not a FHIR Patient link.";
    private const string NotReplayable = "The committed FHIR resource version cannot be replayed.";

    private static readonly SubjectKey Subject = new(SourceBaseUrl, Patient);
    private static readonly SourceResourceKey ResourceKey = new(SourceBaseUrl, "Observation", LogicalId);

    private readonly FhirIntegrationHarness _harness = new();
    private readonly IFhirToOpenEhrTransformer _fake = Substitute.For<IFhirToOpenEhrTransformer>();
    private readonly RecordingUnitOfWork _unitOfWork;
    private readonly InterleavingIngestionStore _ingestion;
    private readonly InterleavingSubjectLinkStore _subjectLinks;
    private readonly CommitFhirHandler _handler;

    public CommitFhirHandlerTests()
    {
        _unitOfWork = new RecordingUnitOfWork(_harness.Store);
        _ingestion = new InterleavingIngestionStore(_harness.Store);
        _subjectLinks = new InterleavingSubjectLinkStore(_harness.Store);
        _handler = Handler(_harness.Transformer);
    }

    public async Task InitializeAsync()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenAResultTheEngineDidNotAdmitWithACompositionAndNoError_WhenCommitting_ThenUnprocessableAndNothingIsStored()
    {
        // A refused source can still yield a composition without any error issue: admission is never inferred from it.
        ReturnsNotAdmitted(composition: true, issues: []);

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body(), Handler(_fake));

        Errors(result).ShouldBe([NotAdmitted]);
        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenEveryAdmissionFailure_WhenCommitting_ThenEachIsListedBySeverityCategoryAndCodeWithoutTheIssuesPathPointerOrMessage()
    {
        ReturnsNotAdmitted(
            composition: false,
            issues:
            [
                Issue(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.UnmappedSource),
                Issue(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.TemplateConstraint, FhirConnectIssueCategory.Configuration),
                Issue(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.InputLimit, FhirConnectIssueCategory.Limit),
                Issue(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.UnmappedSource, FhirConnectIssueCategory.SourceData),
                Issue(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.AmbiguousTemplate, FhirConnectIssueCategory.Unclassified),
            ]);

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body(), Handler(_fake));

        Errors(result).ShouldBe([
            NotAdmitted,
            "The conversion reported a fatal configuration issue (template-constraint).",
            "The conversion reported an error limit issue (input-limit).",
            "The conversion reported an error source-data issue (unmapped-source).",
            "The conversion reported an error unclassified issue (ambiguous-template).",
        ]);
        string.Concat(Errors(result)).ShouldNotContain(Marker);
        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenRefusalIssuesWithCodesOutsideTheEnginesVocabulary_WhenCommitting_ThenEachIsListedBySeverityAndCategoryWithoutItsCode()
    {
        ReturnsNotAdmitted(
            composition: false,
            issues:
            [
                Issue(FhirConnectIssueSeverity.Fatal, "mapping-" + Marker, FhirConnectIssueCategory.Configuration),
                Issue(FhirConnectIssueSeverity.Error, Marker, FhirConnectIssueCategory.Limit),
                Issue(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.InputLimit.ToUpperInvariant(), FhirConnectIssueCategory.SourceData),
            ]);

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body(), Handler(_fake));

        Errors(result).ShouldBe([
            NotAdmitted,
            "The conversion reported a fatal configuration issue.",
            "The conversion reported an error limit issue.",
            "The conversion reported an error source-data issue.",
        ]);
        string.Concat(Errors(result)).ShouldNotContain(Marker);
        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenASourceWithALabelTheTenantDoesNotCarry_WhenCommitting_ThenUnprocessableAsNotAdmittedAndNothingIsStored()
    {
        OpenEhrResult<CommitFhirView> result = await HandleAsync(Utf8(BloodPressureObservationWith(securityLabels: "urn:labels|" + Marker)));

        Errors(result).ShouldBe([NotAdmitted, "The conversion reported an error source-data issue (resource-withheld)."]);
        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenAnAdmittedSourceWhoseCompositionTheTemplateRefuses_WhenCommitting_ThenUnprocessableWithTheFatalIssueAndNothingIsStored()
    {
        // The systolic pressure is outside the template's range: the engine admits the source but builds no composition.
        byte[] body = Utf8(BloodPressureObservationWith().Replace("\"value\":125", "\"value\":5000", StringComparison.Ordinal));

        OpenEhrResult<CommitFhirView> result = await HandleAsync(body);

        Errors(result).ShouldBe(["The conversion reported a fatal source-data issue (template-constraint)."]);
        await ShouldHaveStoredNothingAsync();
    }

    [Theory]
    [InlineData("Group/g")]
    [InlineData(null)]
    public async Task GivenASourceWithoutAPatientSubject_WhenCommitting_ThenUnprocessableAndNothingIsStored(string? subjectReference)
    {
        OpenEhrResult<CommitFhirView> result = await HandleAsync(Utf8(BloodPressureObservationWith(subjectReference: subjectReference)));

        Errors(result).ShouldBe(["The FHIR source names no Patient subject."]);
        await ShouldHaveStoredNothingAsync();
    }

    [Theory]
    [InlineData("https://other.example.org/fhir/Patient/p1")]
    [InlineData("https://fhir.example.org/r4b/Patient/p1")]
    [InlineData("http://fhir.example.org/r4/Patient/p1")]
    public async Task GivenAPatientOfAnotherFhirServer_WhenCommitting_ThenUnprocessableAndNothingIsStored(string subjectReference)
    {
        OpenEhrResult<CommitFhirView> result = await HandleAsync(Utf8(BloodPressureObservationWith(subjectReference: subjectReference)));

        Errors(result).ShouldBe(["The FHIR source's Patient belongs to another FHIR server."]);
        await ShouldHaveStoredNothingAsync();
    }

    [Theory]
    [InlineData("https://fhir.example.org/r4/Patient/p1")]
    [InlineData("https://fhir.example.org:443/r4/Patient/p1")]
    public async Task GivenAnAbsolutePatientReferenceToTheSourceServer_WhenCommitting_ThenCreatedForThePatientInTheConfiguredNamespace(string subjectReference)
    {
        CommitFhirView view = (await HandleAsync(Utf8(BloodPressureObservationWith(subjectReference: subjectReference)))).Value;

        view.Outcome.ShouldBe(CommitFhirOutcome.Created);
        (await _harness.Store.FindEhrIdAsync(Tenant, Subject, CancellationToken.None)).ShouldBe(view.EhrId);
    }

    [Fact]
    public async Task GivenAFirstCommit_WhenCommitting_ThenTheEhrIsCreatedWithTheSubjectAndTheCompositionReceiptAndAssociationInOneContribution()
    {
        CommitFhirView view = (await HandleAsync(Body())).Value;

        view.ShouldSatisfyAllConditions(
            v => v.Outcome.ShouldBe(CommitFhirOutcome.Created),
            v => v.ReceiptRecorded.ShouldBeTrue(),
            v => v.Issues.ShouldNotBeEmpty(),
            v => v.Issues.ShouldAllBe(issue => issue.Severity == FhirConnectIssueSeverity.Warning),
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
        FeederAuditDetails originating = feeder.OriginatingSystemAudit.ShouldNotBeNull();
        originating.SystemId.ShouldBe(SourceBaseUrl);
        PartyRef feederSubject = originating.Subject.ShouldBeOfType<PartySelf>().ExternalRef.ShouldNotBeNull();
        (feederSubject.Namespace, feederSubject.Type, feederSubject.Id.ShouldBeOfType<GenericId>().Scheme, feederSubject.Id!.Value)
            .ShouldBe((SourceBaseUrl, "PERSON", "fhir", Patient));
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
        CommitFhirView first = (await HandleAsync(Body())).Value;

        CommitFhirView again = (await HandleAsync(Body())).Value;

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
        await HandleAsync(Body());
        Guid? otherEhr = otherPatientHasAnEhr ? (await CreatePatientEhrAsync(isModifiable: true, patient: "p2")).EhrId : null;

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body(patient: "p2"));

        Errors(result).ShouldBe(["The FHIR resource version was committed for another Patient."]);
        _unitOfWork.Commits.Count.ShouldBe(1);
        (await _harness.Store.FindEhrIdAsync(Tenant, new SubjectKey(SourceBaseUrl, "p2"), CancellationToken.None)).ShouldBe(otherEhr);
    }

    [Fact]
    public async Task GivenACommittedSourceVersionWhoseEhrWasRelinkedToAnotherPatient_WhenEitherPatientCommitsItAgain_ThenUnprocessableAndNothingOfItIsReturnedOrWritten()
    {
        CommitFhirView first = (await HandleAsync(Body())).Value;
        EhrView ehr = (await GetEhrBySubject().HandleAsync(new GetEhrBySubjectQuery(Tenant, Subject), CancellationToken.None)).Value;
        await RelinkAsync(ehr, "p2");

        // The receipt's contribution is in the EHR now linked to p2, but its composition was committed for p1.
        OpenEhrResult<CommitFhirView> asNewSubject = await HandleAsync(Body(patient: "p2"));

        // p1 has no EHR any more, so the contribution is in no EHR of theirs.
        OpenEhrResult<CommitFhirView> asOriginalSubject = await HandleAsync(Body());

        Errors(asNewSubject).ShouldBe([OtherPatient]);
        Errors(asOriginalSubject).ShouldBe([OtherPatient]);
        _unitOfWork.Commits.Count.ShouldBe(1);
        (await _harness.Store.FindEhrIdAsync(Tenant, new SubjectKey(SourceBaseUrl, "p2"), CancellationToken.None)).ShouldBe(first.EhrId);
        (await _harness.Store.FindEhrIdAsync(Tenant, Subject, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAReceiptCommittedInThePatientsEhrWithACompositionThatNamesNoFeederSubject_WhenCommittedAgain_ThenUnprocessableAndNothingOfItIsReturnedOrWritten()
    {
        // Another writer recorded the receipt with a composition that does not name the Patient it was committed for.
        Guid ehrId = (await CreatePatientEhrAsync(isModifiable: true)).EhrId;
        var compositionUid = Guid.NewGuid();
        (await _harness.Store.CommitAsync(
            Tenant,
            OpenEhrTestWrites.CreateComposition(ehrId, compositionUid, _harness.Time.GetUtcNow().AddMinutes(1)),
            new IngestionWrite(Receipt("2"), new SourceAssociation(ResourceKey, ehrId, compositionUid), checkpoint: null),
            CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body());

        Errors(result).ShouldBe([OtherPatient]);
        _unitOfWork.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAReceiptWhoseContributionHasTwoCompositionVersions_WhenCommittedAgain_ThenAlreadyExistsAndNothingOfItIsReturnedOrWritten()
    {
        // Another writer recorded the receipt with a contribution $commit would never make.
        Guid ehrId = (await CreatePatientEhrAsync(isModifiable: true)).EhrId;
        DateTimeOffset time = _harness.Time.GetUtcNow().AddMinutes(1);
        var first = Guid.NewGuid();
        (await _harness.Store.CommitAsync(
            Tenant,
            OpenEhrTestWrites.Contribution(
                ehrId, time, [OpenEhrTestWrites.CreateCompositionVersion(first, time), OpenEhrTestWrites.CreateCompositionVersion(Guid.NewGuid(), time)]),
            new IngestionWrite(Receipt("2"), new SourceAssociation(ResourceKey, ehrId, first), checkpoint: null),
            CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body());

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(NotReplayable));
        _unitOfWork.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAReceiptWhoseContributionOnlyDeletesAComposition_WhenCommittedAgain_ThenAlreadyExistsAndNothingOfItIsReturnedOrWritten()
    {
        Guid ehrId = (await CreatePatientEhrAsync(isModifiable: true)).EhrId;
        var compositionUid = Guid.NewGuid();
        await _harness.Store.CommitAsync(
            Tenant, OpenEhrTestWrites.CreateComposition(ehrId, compositionUid, _harness.Time.GetUtcNow().AddMinutes(1)), null, CancellationToken.None);
        (await _harness.Store.CommitAsync(
            Tenant,
            OpenEhrTestWrites.DeleteComposition(ehrId, compositionUid, 2, _harness.Time.GetUtcNow().AddMinutes(2)),
            new IngestionWrite(Receipt("2"), new SourceAssociation(ResourceKey, ehrId, compositionUid), checkpoint: null),
            CancellationToken.None)).ShouldBeOfType<CommitResult.Committed>();

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body());

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(NotReplayable));
        _unitOfWork.Commits.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenACommittedSourceVersionWhoseResourceAssociationMovedToAnotherEhr_WhenCommittedAgain_ThenReplayedFromTheOriginalContribution()
    {
        CommitFhirView first = (await HandleAsync(Body())).Value;
        Guid elsewhere = await MoveAssociationToAnotherEhrAsync();

        CommitFhirView again = (await HandleAsync(Body())).Value;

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
        CommitFhirView first = (await HandleAsync(Body(versionId: "2"))).Value;

        CommitFhirView second = (await HandleAsync(Body(versionId: "3"))).Value;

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
        CommitFhirView first = (await HandleAsync(Body(versionId: null))).Value;
        CommitFhirView second = (await HandleAsync(Body(versionId: null))).Value;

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

    [Fact]
    public async Task GivenASourceRootWithoutALogicalId_WhenCommitting_ThenCreatedWithoutReceiptOrFeederAudit()
    {
        CommitFhirView view = (await HandleAsync(Utf8(BloodPressureObservationWith(id: null, versionId: "2")))).Value;

        (view.Outcome, view.ReceiptRecorded).ShouldBe((CommitFhirOutcome.Created, false));
        view.Warnings.ShouldBe([NotIdempotent]);
        (await StoredAsync(view)).FeederAudit.ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnExistingEhrForThePatient_WhenCommitting_ThenTheCompositionIsCommittedToItWithoutANewEhr()
    {
        EhrView existing = await CreatePatientEhrAsync(isModifiable: true);

        CommitFhirView view = (await HandleAsync(Body())).Value;

        view.EhrId.ShouldBe(existing.EhrId);
        view.Outcome.ShouldBe(CommitFhirOutcome.Created);
        _unitOfWork.Commits.ShouldHaveSingleItem().NewEhr.ShouldBeNull();
    }

    [Theory]
    [InlineData("mrn", "PERSON")]
    [InlineData("fhir", "ORGANISATION")]
    public async Task GivenAnEhrWhoseSubjectHasThePatientsKeyButIsNotAFhirPatientLink_WhenCommitting_ThenUnprocessableAndNothingIsStoredAndTheEhrIsUntouched(
        string scheme, string type)
    {
        // Created through the normal EHR route: the subject key (namespace and id value) is the Patient's, so the subject
        // link finds it, but the id is not a FHIR logical id (another scheme) or the party is not a person.
        EhrView existing = await CreatePatientEhrAsync(isModifiable: true, subject: OtherSubject(scheme, type));

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body());

        Errors(result).ShouldBe([NotPatientLink]);
        _unitOfWork.Commits.ShouldBeEmpty();
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("2"), CancellationToken.None)).ShouldBeNull();
        (await _harness.Store.GetAssociationAsync(Tenant, ResourceKey, CancellationToken.None)).ShouldBeNull();
        (await _harness.Store.FindEhrIdAsync(Tenant, Subject, CancellationToken.None)).ShouldBe(existing.EhrId);
        VersionRecord status = (await _harness.Store.GetLatestVersionAsync(
            Tenant, existing.EhrId, Guid.Parse(existing.EhrStatus.Uid.ObjectIdPart), CancellationToken.None)).ShouldNotBeNull();
        status.Uid.Value.ShouldBe(existing.EhrStatus.Uid.Value);
    }

    [Fact]
    public async Task GivenACommittedSourceVersionWhoseEhrSubjectWasChangedToAnotherSchemeWithTheSameKey_WhenCommittedAgain_ThenUnprocessableAndNothingOfItIsReturnedOrWritten()
    {
        await HandleAsync(Body());
        EhrView ehr = (await GetEhrBySubject().HandleAsync(new GetEhrBySubjectQuery(Tenant, Subject), CancellationToken.None)).Value;
        await RelinkAsync(ehr, OtherSubject("mrn", "PERSON"));

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body());

        Errors(result).ShouldBe([NotPatientLink]);
        _unitOfWork.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenThePatientsEhrIsNotModifiable_WhenCommitting_ThenNotModifiableAndNothingIsStored()
    {
        EhrView existing = await CreatePatientEhrAsync(isModifiable: false);

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body());

        result.Problem.ShouldBe(new OpenEhrProblem.NotModifiable(existing.EhrId));
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("2"), CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAResourceAssociatedWithAnotherPatientsEhr_WhenCommittingItForAnotherPatient_ThenUnprocessableAndNothingIsStored()
    {
        await HandleAsync(Body(versionId: "2"));

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body(versionId: "3", patient: "p2"));

        Errors(result).ShouldBe(["The FHIR resource is already associated with another EHR."]);
        _unitOfWork.Commits.Count.ShouldBe(1);
        (await _harness.Store.FindEhrIdAsync(Tenant, new SubjectKey(SourceBaseUrl, "p2"), CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenACompositionThatViolatesTheTemplate_WhenCommitting_ThenUnprocessableByTheTemplateGateAndNothingIsStored()
    {
        // The engine's composition conforms to the template, so the gate is reached only by changing it after the
        // conversion; the result keeps the source summary the engine reported.
        IFhirToOpenEhrTransformer real = _harness.Transformer;
        IFhirToOpenEhrTransformer mutating = Substitute.For<IFhirToOpenEhrTransformer>();
        mutating
            .TransformAsync(Arg.Any<TenantId>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<FhirVersion?>(), Arg.Any<string>(), Arg.Any<ConstructionContext>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                FhirToOpenEhrOutcome outcome = await real.TransformAsync(
                    call.ArgAt<TenantId>(0), call.ArgAt<ReadOnlyMemory<byte>>(1), call.ArgAt<FhirVersion?>(2), call.ArgAt<string>(3), call.ArgAt<ConstructionContext>(4), call.ArgAt<CancellationToken>(5));
                FhirConnectResult<Composition> result = outcome.ShouldBeOfType<FhirToOpenEhrOutcome.Transformed>().Result;
                result.SourceAdmitted.ShouldBeTrue();
                result.Value.ShouldNotBeNull().Category = new DvCodedText
                {
                    Value = "persistent",
                    DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "openehr" }, CodeString = "431" },
                };
                return outcome;
            });

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body(), Handler(mutating));

        Errors(result).ShouldNotBeEmpty();
        Errors(result).ShouldAllBe(error => error.StartsWith("/category", StringComparison.Ordinal));
        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenAConcurrentCommitOfAnotherVersionAfterTheAssociationRead_WhenCommitting_ThenItRetriesAsAnUpdateOfTheSameComposition()
    {
        CommitFhirView? concurrent = null;
        _ingestion.AfterNextAssociationRead(async () => concurrent = (await HandleAsync(Body(versionId: "3"))).Value);

        CommitFhirView view = (await HandleAsync(Body(versionId: "2"))).Value;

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
        _subjectLinks.AfterNextFind(async () => concurrent = (await HandleAsync(Body(versionId: "3"))).Value);

        CommitFhirView view = (await HandleAsync(Body(versionId: "2"))).Value;

        view.EhrId.ShouldBe(concurrent.ShouldNotBeNull().EhrId);
        view.Outcome.ShouldBe(CommitFhirOutcome.Updated);

        // The concurrent first commit, this command's new EHR refused for the linked subject, and its retry into that EHR.
        _unitOfWork.Commits.Select(c => c.NewEhr is not null).ShouldBe([true, true, false]);
    }

    [Fact]
    public async Task GivenThePatientsEhrRelinkedToAnotherPatientAfterTheSubjectLookup_WhenCommitting_ThenItIsRefusedAndRetriedIntoANewEhrForThePatient()
    {
        EhrView existing = await CreatePatientEhrAsync(isModifiable: true);
        _subjectLinks.AfterNextFind(async () => await RelinkAsync(existing, "p2"));

        CommitFhirView view = (await HandleAsync(Body())).Value;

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
        _ingestion.AfterNextReceiptRead(async () => concurrent = (await HandleAsync(Body())).Value);

        CommitFhirView view = (await HandleAsync(Body())).Value;

        view.Outcome.ShouldBe(CommitFhirOutcome.Replayed);
        view.VersionUid.Value.ShouldBe(concurrent.ShouldNotBeNull().VersionUid.Value);
    }

    [Fact]
    public async Task GivenConcurrentWritersInvalidatingEveryAttempt_WhenCommitting_ThenAfterThreeAttemptsAConflictAndNothingOfItIsStored()
    {
        int next = 10;
        var attempts = new RecordingUnitOfWork(_harness.Store);
        CommitFhirHandler handler = Handler(_harness.Transformer, new InterleavingUnitOfWork(attempts, async () =>
            (await HandleAsync(Body(versionId: (next++).ToString(CultureInfo.InvariantCulture)))).IsSuccess.ShouldBeTrue()));

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body(versionId: "2"), handler);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(
            "Concurrent commits of the same FHIR resource or Patient kept conflicting with this one; retry the request."));
        attempts.Commits.Count.ShouldBe(CommitFhirHandler.MaxAttempts);
        _unitOfWork.Commits.Count.ShouldBe(CommitFhirHandler.MaxAttempts);
        (await _harness.Store.GetReceiptAsync(Tenant, Receipt("2"), CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAConcurrentUpdateAfterTheLatestVersionRead_WhenCommitting_ThenTheCommitterFindsItStaleAndItRetriesOntoTheNewLatest()
    {
        CommitFhirView first = (await HandleAsync(Body(versionId: "2"))).Value;
        var versionedObjects = new InterleavingVersionedObjectStore(_harness.Store);
        CommitFhirHandler handler = Handler(_harness.Transformer, versionedObjects: versionedObjects);
        versionedObjects.AfterNextLatestRead(ObjectUid(first), async () =>
            (await HandleAsync(Body(versionId: "3"))).Value.Outcome.ShouldBe(CommitFhirOutcome.Updated));

        CommitFhirView view = (await HandleAsync(Body(versionId: "4"), handler)).Value;

        view.Outcome.ShouldBe(CommitFhirOutcome.Updated);
        view.VersionUid.TrunkVersion.ShouldBe(3);
        _unitOfWork.Commits.Count.ShouldBe(3);
    }

    [Fact]
    public async Task GivenTwoVersionsOfOneResourceCommittedInParallel_WhenBothComplete_ThenOneCreatesAndTheOtherUpdatesOneComposition()
    {
        // The store itself commits: the recording unit of work is not thread-safe. The engine is shareable across requests.
        CommitFhirHandler handler = Handler(_harness.Transformer, _harness.Store);

        CommitFhirView[] views = await Task.WhenAll(
            Task.Run(async () => (await HandleAsync(Body(versionId: "2"), handler)).Value),
            Task.Run(async () => (await HandleAsync(Body(versionId: "3"), handler)).Value));

        views.Select(v => v.Outcome).Order().ShouldBe([CommitFhirOutcome.Created, CommitFhirOutcome.Updated]);
        views.Select(v => v.EhrId).Distinct().ShouldHaveSingleItem();
        views.Select(v => v.VersionUid.ObjectIdPart).Distinct().ShouldHaveSingleItem();
        (await _harness.Store.GetVersionsAsync(Tenant, views[0].EhrId, ObjectUid(views[0]), CancellationToken.None)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task GivenACanceledToken_WhenCommitting_ThenCanceledAndNothingIsConvertedOrStored()
    {
        await Should.ThrowAsync<OperationCanceledException>(() => Handler(_fake).HandleAsync(
            new CommitFhirCommand(Tenant, Body(), FhirVersion.R4, BloodPressureTemplateId), new CancellationToken(canceled: true)));

        _fake.ReceivedCalls().ShouldBeEmpty();
        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenATokenCanceledDuringTheCommit_WhenCommitting_ThenCanceledAndNothingIsStored()
    {
        using var source = new CancellationTokenSource();
        _ingestion.AfterNextReceiptRead(() => source.CancelAsync());

        await Should.ThrowAsync<OperationCanceledException>(() => _handler.HandleAsync(
            new CommitFhirCommand(Tenant, Body(), FhirVersion.R4, BloodPressureTemplateId), source.Token));

        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenATenantTheIntegrationDoesNotServe_WhenCommitting_ThenNotSupportedAsForToOpenEhr()
    {
        OpenEhrResult<CommitFhirView> result = await Handler(_fake).HandleAsync(
            new CommitFhirCommand(Unconfigured, Body(), FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("FHIR Connect is not configured for this tenant."));
        _fake.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAUnitOfWorkThatDoesNotDeclareItEnforcesCommitPreconditions_WhenCommitting_ThenNotSupportedBeforeTheConversionAndNothingIsStored()
    {
        // A store that ignored the subject and association preconditions would file the composition under whichever
        // Patient a concurrent relink left the EHR with, and let two first writers both commit.
        ReturnsNotAdmitted(composition: true, issues: []);
        IOpenEhrUnitOfWork unenforced = Substitute.For<IOpenEhrUnitOfWork>();

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Body(), Handler(_fake, unenforced));

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("This server's storage cannot commit FHIR sources safely."));
        _fake.ReceivedCalls().ShouldBeEmpty();
        unenforced.ReceivedCalls().ShouldBeEmpty();
        await ShouldHaveStoredNothingAsync();
    }

    [Fact]
    public async Task GivenATemplateTheTenantsEngineDoesNotMapTo_WhenCommitting_ThenInvalidAsForToOpenEhr()
    {
        OpenEhrResult<CommitFhirView> result = await _handler.HandleAsync(
            new CommitFhirCommand(Tenant, Body(), FhirVersion.R4, "blood pressure"), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The templateId is not a template this tenant's FHIR Connect mappings convert to."]);
        await ShouldHaveStoredNothingAsync();
    }

    /// <summary>The blood pressure Observation <c>bp</c> at <paramref name="versionId"/> about <c>Patient/</c><paramref name="patient"/>.</summary>
    private static byte[] Body(string? versionId = "2", string patient = Patient) =>
        Utf8(BloodPressureObservationWith(LogicalId, versionId, "Patient/" + patient));

    // A caller-created result: the engine alone sets a source summary, so the source is not admitted. The fidelity is the
    // one the result's invariant requires: unmapped without a composition, lossy with issues, else lossless.
    private void ReturnsNotAdmitted(bool composition, IReadOnlyList<FhirConnectIssue> issues) =>
        _fake
            .TransformAsync(Arg.Any<TenantId>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<FhirVersion?>(), Arg.Any<string>(), Arg.Any<ConstructionContext>(), Arg.Any<CancellationToken>())
            .Returns(_ => new FhirToOpenEhrOutcome.Transformed(new FhirConnectResult<Composition>(
                composition ? new Composition() : null,
                !composition ? Fidelity.Unmapped : issues.Count > 0 ? Fidelity.Lossy : Fidelity.Lossless,
                issues)));

    private static SourceVersionKey Receipt(string versionId) => new(ResourceKey, versionId);

    /// <summary>A subject with the Patient's key (the source base URL and <c>p1</c>) in the given id scheme and party type.</summary>
    private static PartySelf OtherSubject(string scheme, string type) =>
        new()
        {
            ExternalRef = new PartyRef { Namespace = SourceBaseUrl, Type = type, Id = new GenericId { Value = Patient, Scheme = scheme } },
        };

    private static Guid ObjectUid(CommitFhirView view) => Guid.Parse(view.VersionUid.ObjectIdPart);

    private static IReadOnlyList<string> Errors(OpenEhrResult<CommitFhirView> result) =>
        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors;

    private static FhirConnectIssue Issue(
        FhirConnectIssueSeverity severity, string code, FhirConnectIssueCategory category = FhirConnectIssueCategory.SourceData) =>
        new(severity, code, "a fixed message " + Marker, Marker, 3, 4, "/mappings/" + Marker, FhirPath: "Observation.where(id='" + Marker + "')")
        {
            Category = category,
        };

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

    private Task<OpenEhrResult<CommitFhirView>> HandleAsync(byte[] body, CommitFhirHandler? handler = null) =>
        (handler ?? _handler).HandleAsync(new CommitFhirCommand(Tenant, body, FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None);

    private async Task<Composition> StoredAsync(CommitFhirView view)
    {
        VersionRecord version = (await _harness.Store.GetVersionAsync(Tenant, view.EhrId, view.VersionUid, CancellationToken.None)).ShouldNotBeNull();
        return version.Data.ShouldBeOfType<Composition>();
    }

    private async Task<EhrView> CreatePatientEhrAsync(bool isModifiable, string patient = Patient, PartySelf? subject = null)
    {
        var options = new OpenEhrApplicationOptions();
        var create = new CreateEhrHandler(_harness.Store, _harness.Store, _harness.Store, new ConfiguredSystemIdProvider(options), options, _harness.Time);
        var status = new EhrStatus
        {
            ArchetypeNodeId = "openEHR-EHR-EHR_STATUS.generic.v1",
            Name = new DvText { Value = "EHR Status" },
            Subject = subject ?? FhirSubjectReference.ForPatient(SourceBaseUrl, patient),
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
    private Task RelinkAsync(EhrView ehr, string patient) => RelinkAsync(ehr, FhirSubjectReference.ForPatient(SourceBaseUrl, patient));

    // A direct EHR_STATUS update (not through the recorded unit of work) that gives the EHR the subject.
    private async Task RelinkAsync(EhrView ehr, PartySelf subject)
    {
        var options = new OpenEhrApplicationOptions();
        var update = new UpdateEhrStatusHandler(_harness.Store, _harness.Store, _harness.Store, new ConfiguredSystemIdProvider(options), options, _harness.Time);
        var status = (EhrStatus)ehr.EhrStatus.Data!;
        status.Subject = subject;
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
