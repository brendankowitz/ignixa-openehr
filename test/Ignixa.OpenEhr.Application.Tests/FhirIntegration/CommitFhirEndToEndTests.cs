// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Application.Tests.FhirIntegration.FhirIntegrationHarness;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// <c>$commit</c> and <c>$toopenehr</c> end to end with no test double: a tenant bootstrapped from the vendored blood
/// pressure OPT and ported mappings in a temporary folder, the real engine with the tenant's carried security labels, and
/// the in-memory store behind every port. The source's admission, root and Patient are whatever the engine reports for
/// the submitted JSON.
/// </summary>
public sealed class CommitFhirEndToEndTests : IAsyncLifetime, IDisposable
{
    private const string CarriedLabel = "urn:example:labels|carried";
    private const string WithheldLabel = "urn:example:labels|withheld";
    private const string NotAdmitted = "The FHIR source was not admitted.";
    private const string NotIdempotent = "The source has no logical id and version id, so this commit is not idempotent and no receipt was recorded.";

    private static readonly SubjectKey PatientOne = new(SourceBaseUrl, "p1");
    private static readonly SourceResourceKey Bp = new(SourceBaseUrl, "Observation", "bp");

    private readonly FhirIntegrationHarness _harness = new(carriedSecurityLabels: [CarriedLabel]);
    private readonly CommitFhirHandler _commit;
    private readonly ToOpenEhrHandler _toOpenEhr;

    public CommitFhirEndToEndTests()
    {
        var options = new OpenEhrApplicationOptions();
        InMemoryOpenEhrStore store = _harness.Store;
        _commit = new CommitFhirHandler(
            _harness.Settings,
            _harness.Transformer,
            _harness.Time,
            store,
            store,
            store,
            store,
            store,
            store,
            new ConfiguredSystemIdProvider(options),
            options,
            new TemplateCatalog(store, options),
            new TenantCodeMembershipRegistry());
        _toOpenEhr = new ToOpenEhrHandler(_harness.Settings, _harness.Transformer, _harness.Time);
    }

    public async Task InitializeAsync()
    {
        _harness.CopyBloodPressure(Tenant);
        (await _harness.BootstrapAsync(Tenant)).Value.EngineRegistered.ShouldBeTrue();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task GivenAnIdentifiedObservationOfAPatient_WhenCommittedThenRepeatedThenRevised_ThenCreatedReplayedAndUpdatedInThePatientsEhr()
    {
        // (a) First commit: the EHR is created for the Patient, with the composition, its receipt and the association.
        CommitFhirView created = (await CommitAsync(BloodPressureObservationWith("bp", "1", "Patient/p1"))).Value;

        created.Outcome.ShouldBe(CommitFhirOutcome.Created);
        created.ReceiptRecorded.ShouldBeTrue();
        created.Warnings.ShouldBeEmpty();
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBe(created.EhrId);
        Composition stored = await StoredAsync(created.EhrId, created.VersionUid);
        DvIdentifier item = stored.FeederAudit.ShouldNotBeNull().OriginatingSystemItemIds.ShouldNotBeNull().ShouldHaveSingleItem();
        (item.Issuer, item.Id, item.Type).ShouldBe((SourceBaseUrl, "Observation/bp/_history/1", "fhir-resource"));
        stored.FeederAudit.OriginatingSystemAudit!.SystemId.ShouldBe(SourceBaseUrl);
        LinkedPatients(stored).ShouldBe(["p1"]);
        SourceReceipt receipt = (await _harness.Store.GetReceiptAsync(Tenant, new SourceVersionKey(Bp, "1"), CancellationToken.None)).ShouldNotBeNull();
        receipt.State.ShouldBe(ReceiptState.Committed);
        (await _harness.Store.GetAssociationAsync(Tenant, Bp, CancellationToken.None))
            .ShouldBe(new SourceAssociation(Bp, created.EhrId, Guid.Parse(created.VersionUid.ObjectIdPart)));

        // (b) The same body again is a replay of that version: nothing is written.
        CommitFhirView replayed = (await CommitAsync(BloodPressureObservationWith("bp", "1", "Patient/p1"))).Value;

        replayed.Outcome.ShouldBe(CommitFhirOutcome.Replayed);
        replayed.VersionUid.Value.ShouldBe(created.VersionUid.Value);
        (await _harness.Store.GetVersionsAsync(Tenant, created.EhrId, ObjectUid(created), CancellationToken.None)).Count.ShouldBe(1);

        // (c) The next version of the resource updates the same composition to its version 2.
        CommitFhirView updated = (await CommitAsync(BloodPressureObservationWith("bp", "2", "Patient/p1"))).Value;

        updated.Outcome.ShouldBe(CommitFhirOutcome.Updated);
        updated.EhrId.ShouldBe(created.EhrId);
        updated.VersionUid.ObjectIdPart.ShouldBe(created.VersionUid.ObjectIdPart);
        updated.VersionUid.TrunkVersion.ShouldBe(2);
        (await StoredAsync(updated.EhrId, updated.VersionUid)).FeederAudit!.OriginatingSystemItemIds![0].Id.ShouldBe("Observation/bp/_history/2");
        (await _harness.Store.GetReceiptAsync(Tenant, new SourceVersionKey(Bp, "2"), CancellationToken.None))!.State.ShouldBe(ReceiptState.Committed);
    }

    [Fact]
    public async Task GivenObservationsOfTwoPatients_WhenCommitted_ThenEachPatientHasItsOwnEhr()
    {
        // (d)
        CommitFhirView first = (await CommitAsync(BloodPressureObservationWith("bp", "1", "Patient/p1"))).Value;
        CommitFhirView second = (await CommitAsync(BloodPressureObservationWith("bp-of-p2", "1", "Patient/p2"))).Value;

        second.Outcome.ShouldBe(CommitFhirOutcome.Created);
        second.EhrId.ShouldNotBe(first.EhrId);
        (await _harness.Store.FindEhrIdAsync(Tenant, new SubjectKey(SourceBaseUrl, "p2"), CancellationToken.None)).ShouldBe(second.EhrId);
        LinkedPatients(await StoredAsync(second.EhrId, second.VersionUid)).ShouldBe(["p2"]);
    }

    [Fact]
    public async Task GivenAnAbsolutePatientReferenceToAnotherServer_WhenCommittedOrConverted_ThenCommitIsUnprocessableAndTheConversionIsUnlinkedWithAWarning()
    {
        // (e) The engine reports the reference's REST base, which is not the tenant's source.
        string json = BloodPressureObservationWith("bp", "1", "https://other.example.org/fhir/Patient/p1");

        OpenEhrResult<CommitFhirView> committed = await CommitAsync(json);
        ToOpenEhrView converted = (await ConvertAsync(json)).Value;

        committed.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe(["The FHIR source's Patient belongs to another FHIR server."]);
        await ShouldHaveStoredNothingAsync();
        converted.SourceAdmitted.ShouldBeTrue();
        LinkedPatients(converted.Composition.ShouldNotBeNull()).ShouldBe([null]);
        converted.Warnings.ShouldBe(["The source's Patient belongs to another FHIR server, so the entries are not linked to it."]);
    }

    [Fact]
    public async Task GivenAnAbsolutePatientReferenceToTheSourceWithItsDefaultPort_WhenCommitted_ThenItIsThePatientOfTheConfiguredBase()
    {
        // (e) The configured base has no final slash and no port; the engine's base has both normalized away or added.
        CommitFhirView view = (await CommitAsync(BloodPressureObservationWith("bp", "1", "https://fhir.example.org:443/r4/Patient/p1"))).Value;

        view.Outcome.ShouldBe(CommitFhirOutcome.Created);
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBe(view.EhrId);
    }

    [Fact]
    public async Task GivenAnObservationWithALabelTheTenantDoesNotCarry_WhenCommittedOrConverted_ThenNotAdmittedAndNothingIsStored()
    {
        // (f) The engine withholds the whole source: no summary, an error issue and a composition without content.
        string json = BloodPressureObservationWith("bp", "1", "Patient/p1", WithheldLabel);

        OpenEhrResult<CommitFhirView> committed = await CommitAsync(json);
        ToOpenEhrView converted = (await ConvertAsync(json)).Value;

        committed.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors
            .ShouldBe([NotAdmitted, "The conversion reported an error source-data issue (resource-withheld)."]);
        await ShouldHaveStoredNothingAsync();
        converted.SourceAdmitted.ShouldBeFalse();
        (converted.Composition.ShouldNotBeNull().Content ?? []).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenABundleWithAnAdmittedEntryCarryingALabelTheTenantDoesNotCarry_WhenCommitted_ThenNotAdmittedEvenThoughAContentfulCompositionHasNoError()
    {
        // (f) The labelled entry is admitted and protected, so the engine publishes no summary; the observation is still
        // converted and no issue is an error. Only SourceAdmitted keeps it out of the store.
        string json = Bundle(BloodPressureObservationWith("bp", null, "Patient/p1"), """{"resourceType":"Organization","meta":{"security":[{"system":"urn:example:labels","code":"withheld"}]}}""");

        OpenEhrResult<CommitFhirView> committed = await CommitAsync(json);
        ToOpenEhrView converted = (await ConvertAsync(json)).Value;

        converted.SourceAdmitted.ShouldBeFalse();
        converted.Composition.ShouldNotBeNull().Content.ShouldNotBeEmpty();
        converted.Issues.ShouldNotContain(issue => issue.Severity != FhirConnectIssueSeverity.Warning);
        converted.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld);
        committed.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([NotAdmitted]);
        await ShouldHaveStoredNothingAsync(new SourceResourceKey(SourceBaseUrl, "Bundle", "b"), "1");
    }

    [Fact]
    public async Task GivenABundleWhoseLabelledEntryAdmissionDrops_WhenCommitted_ThenCreatedWithTheDropReportedAsAWarning()
    {
        // (f) An entry with malformed metadata is dropped before its label is examined: the source is admitted, the drop
        // is a warning returned with the commit, and the receipt is the Bundle's.
        string json = Bundle(
            BloodPressureObservationWith("bp", null, "Patient/p1"),
            """{"resourceType":"Organization","id":"org","meta":{"versionId":7,"security":[{"system":"urn:example:labels","code":"withheld"}]}}""");

        CommitFhirView view = (await CommitAsync(json)).Value;

        view.Outcome.ShouldBe(CommitFhirOutcome.Created);
        view.Issues.ShouldContain(issue => issue.Severity == FhirConnectIssueSeverity.Warning
            && issue.Code == FhirConnectIssueCodes.InvalidValue && issue.FhirPath == "Bundle.entry[1].resource.meta.versionId");
        view.Issues.ShouldNotContain(issue => issue.Severity != FhirConnectIssueSeverity.Warning);
        var bundle = new SourceResourceKey(SourceBaseUrl, "Bundle", "b");
        (await _harness.Store.GetReceiptAsync(Tenant, new SourceVersionKey(bundle, "1"), CancellationToken.None))!.State.ShouldBe(ReceiptState.Committed);
        LinkedPatients(await StoredAsync(view.EhrId, view.VersionUid)).ShouldBe(["p1"]);
    }

    [Fact]
    public async Task GivenAnObservationWithALabelTheTenantCarries_WhenCommitted_ThenCreated()
    {
        // (f) The contrast: a carried label withholds nothing.
        CommitFhirView view = (await CommitAsync(BloodPressureObservationWith("bp", "1", "Patient/p1", CarriedLabel))).Value;

        view.Outcome.ShouldBe(CommitFhirOutcome.Created);
        view.ReceiptRecorded.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenAnObservationWithoutIdOrVersion_WhenCommitted_ThenCreatedWithoutAReceiptAndWithTheWarning()
    {
        // (g)
        CommitFhirView view = (await CommitAsync(BloodPressureObservationWith(id: null, versionId: null, "Patient/p1"))).Value;

        view.Outcome.ShouldBe(CommitFhirOutcome.Created);
        view.ReceiptRecorded.ShouldBeFalse();
        view.Warnings.ShouldBe([NotIdempotent]);
        (await StoredAsync(view.EhrId, view.VersionUid)).FeederAudit.ShouldBeNull();
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBe(view.EhrId);
    }

    private static string Bundle(params string[] resources) =>
        """{"resourceType":"Bundle","id":"b","meta":{"versionId":"1"},"type":"collection","entry":["""
        + string.Join(',', resources.Select(resource => """{"resource":""" + resource + "}"))
        + "]}";

    private static Guid ObjectUid(CommitFhirView view) => Guid.Parse(view.VersionUid.ObjectIdPart);

    // The Patient id each entry's subject names, null for an entry without a reference.
    private static string?[] LinkedPatients(Composition composition) =>
        [.. composition.Content.ShouldNotBeNull().Cast<Entry>().Select(entry => entry.Subject.ShouldBeOfType<PartySelf>().ExternalRef?.Id?.Value)];

    private Task<OpenEhrResult<CommitFhirView>> CommitAsync(string json) =>
        _commit.HandleAsync(new CommitFhirCommand(Tenant, Utf8(json), FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None);

    private Task<OpenEhrResult<ToOpenEhrView>> ConvertAsync(string json) =>
        _toOpenEhr.HandleAsync(new ToOpenEhrCommand(Tenant, Utf8(json), FhirVersion.R4, BloodPressureTemplateId), CancellationToken.None);

    private async Task<Composition> StoredAsync(Guid ehrId, ObjectVersionId version)
    {
        VersionRecord record = (await _harness.Store.GetVersionAsync(Tenant, ehrId, version, CancellationToken.None)).ShouldNotBeNull();
        return record.Data.ShouldBeOfType<Composition>();
    }

    private async Task ShouldHaveStoredNothingAsync(SourceResourceKey? resource = null, string versionId = "1")
    {
        resource ??= Bp;
        (await _harness.Store.FindEhrIdAsync(Tenant, PatientOne, CancellationToken.None)).ShouldBeNull();
        (await _harness.Store.GetReceiptAsync(Tenant, new SourceVersionKey(resource, versionId), CancellationToken.None)).ShouldBeNull();
        (await _harness.Store.GetAssociationAsync(Tenant, resource, CancellationToken.None)).ShouldBeNull();
    }
}
