// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;
using NSubstitute;
using static Ignixa.OpenEhr.Application.Tests.FhirIntegration.FhirIntegrationHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// F163 (C-DOMAIN@2): <c>$commit</c> states the whole FHIR Patient link it found the EHR by (namespace, id, scheme and
/// party type) as the commit's subject precondition, and commits only through a unit of work that declares it checks all
/// of it (<see cref="IEnforcesSubjectLinkIdentity"/>), so an EHR_STATUS change of the link's scheme or party type under
/// the same key between the subject checks and the write cannot file the composition under a subject that is not the
/// Patient's FHIR Patient link. The conversion is the real engine over the blood pressure slice and the store the
/// in-memory one.
/// </summary>
public sealed class CommitFhirSubjectLinkIdentityTests : IAsyncLifetime, IDisposable
{
    private const string Patient = "p1";
    private const string NotPatientLink = "The EHR subject is not a FHIR Patient link.";

    private static readonly SubjectKey Subject = new(SourceBaseUrl, Patient);
    private static readonly SourceResourceKey ResourceKey = new(SourceBaseUrl, "Observation", "bp");

    private readonly FhirIntegrationHarness _harness = new();

    public async Task InitializeAsync()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenACommitThatCreatesTheEhrAndOneThatUpdates_WhenCommitting_ThenEachStatesThePatientsWholeFhirPatientLink()
    {
        var recording = new RecordingUnitOfWork(_harness.Store);
        CommitFhirHandler handler = Handler(recording);

        (await HandleAsync(handler, "1")).Value.Outcome.ShouldBe(CommitFhirOutcome.Created);
        (await HandleAsync(handler, "2")).Value.Outcome.ShouldBe(CommitFhirOutcome.Updated);

        recording.Commits.Count.ShouldBe(2);
        recording.Commits[0].NewEhr.ShouldNotBeNull();
        recording.Commits.ShouldAllBe(c => c.ExpectedSubject == Subject);
        recording.Commits.ShouldAllBe(c => c.ExpectedSubjectLink == new SubjectLinkIdentity(Subject, "fhir", "PERSON"));
    }

    [Fact]
    public async Task GivenTheEhrSubjectsSchemeChangedWithTheSameKeyBetweenTheSubjectChecksAndTheWrite_WhenCommitting_ThenTheStoreRefusesItAndTheRetryAnswersUnprocessable()
    {
        CommitFhirView first = (await HandleAsync(Handler(_harness.Store), "1")).Value;
        first.Outcome.ShouldBe(CommitFhirOutcome.Created);
        int writes = 0;
        var rescheming = new InterleavingUnitOfWork(_harness.Store, async () =>
        {
            // Once, before the first attempt's write: the EHR keeps the Patient's key but its id is now a medical record
            // number, which names someone else (FhirSubjectReference.IsPatientLink).
            if (writes++ == 0)
            {
                await ChangeSubjectSchemeAsync("mrn");
            }
        });

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Handler(rescheming), "2");

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([NotPatientLink]);
        writes.ShouldBe(1);
        (await _harness.Store.GetVersionsAsync(Tenant, first.EhrId, Guid.Parse(first.VersionUid.ObjectIdPart), CancellationToken.None))
            .ShouldHaveSingleItem();
        (await _harness.Store.GetReceiptAsync(Tenant, new SourceVersionKey(ResourceKey, "2"), CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAUnitOfWorkThatEnforcesTheCommitPreconditionsButNotTheWholeSubjectLink_WhenCommitting_ThenNotSupportedAndNothingIsCommitted()
    {
        // A store that compares only the subject key would let that scheme change pass, so it cannot commit FHIR sources.
        IEnforcesCommitPreconditions keyOnly = Substitute.For<IEnforcesCommitPreconditions>();

        OpenEhrResult<CommitFhirView> result = await HandleAsync(Handler(keyOnly), "1");

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported("This server's storage cannot commit FHIR sources safely."));
        keyOnly.ReceivedCalls().ShouldBeEmpty();
        (await _harness.Store.FindEhrIdAsync(Tenant, Subject, CancellationToken.None)).ShouldBeNull();
    }

    private static Task<OpenEhrResult<CommitFhirView>> HandleAsync(CommitFhirHandler handler, string versionId) =>
        handler.HandleAsync(
            new CommitFhirCommand(Tenant, Utf8(BloodPressureObservationWith("bp", versionId, "Patient/" + Patient)), FhirVersion.R4, BloodPressureTemplateId),
            CancellationToken.None);

    // An EHR_STATUS update straight to the store (as another writer would), keeping the subject's key and party type.
    private async Task ChangeSubjectSchemeAsync(string scheme)
    {
        Guid ehrId = (await _harness.Store.FindEhrIdAsync(Tenant, Subject, CancellationToken.None)).ShouldNotBeNull();
        EhrRecord ehr = (await _harness.Store.GetAsync(Tenant, ehrId, CancellationToken.None)).ShouldNotBeNull();
        VersionRecord status = (await _harness.Store.GetLatestVersionAsync(Tenant, ehrId, ehr.EhrStatusUid, CancellationToken.None)).ShouldNotBeNull();
        var data = (EhrStatus)status.Data!;
        data.Subject = new PartySelf
        {
            ExternalRef = new PartyRef
            {
                Namespace = SourceBaseUrl,
                Type = FhirSubjectReference.PartyType,
                Id = new GenericId { Value = Patient, Scheme = scheme },
            },
        };
        var options = new OpenEhrApplicationOptions();
        var update = new UpdateEhrStatusHandler(_harness.Store, _harness.Store, _harness.Store, new ConfiguredSystemIdProvider(options), options, _harness.Time);
        (await update.HandleAsync(new UpdateEhrStatusCommand(Tenant, ehrId, status.Uid, data, AuditInput.Empty), CancellationToken.None))
            .IsSuccess.ShouldBeTrue();
    }

    private CommitFhirHandler Handler(IOpenEhrUnitOfWork unitOfWork)
    {
        var options = new OpenEhrApplicationOptions();
        return new CommitFhirHandler(
            _harness.Settings,
            _harness.Transformer,
            _harness.Time,
            _harness.Store,
            _harness.Store,
            _harness.Store,
            _harness.Store,
            _harness.Store,
            unitOfWork,
            new ConfiguredSystemIdProvider(options),
            options,
            new TemplateCatalog(_harness.Store, options),
            new TenantCodeMembershipRegistry());
    }
}
