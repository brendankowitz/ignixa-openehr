// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The hosted FHIR sync job of the stack: it reads tenant 1 of the FHIR server every few seconds and commits what it
/// finds to tenant 1 of openEHR. Each test seeds its own Patient and Observations (run-unique ids) and waits, bounded,
/// for what the job does; no test asserts a run's counts, which depend on everything else in the source.
/// </summary>
[Trait("Category", "E2E")]
public sealed class FhirSyncE2ETests
{
    private const string CompositionsOfEhr = "SELECT c/uid/value, c/feeder_audit FROM EHR e CONTAINS COMPOSITION c WHERE e/ehr_id/value = $ehr";

    private static OpenEhrClient Client => E2EStack.Client(E2EStack.TenantOne);

    [E2EFhirFact]
    public async Task GivenPatientAndObservationInTheFhirSource_WhenTheJobRuns_ThenThePatientsEhrHoldsTheCompositionOfThatSourceVersion()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        string patientId = E2EFhirData.NewId();
        string observationId = E2EFhirData.NewId();
        await E2EFhir.PutPatientAsync(patientId, timeout.Token);
        (await E2EFhir.PutObservationAsync(observationId, $"Patient/{patientId}", timeout.Token)).ShouldBe("1");
        string sourceVersion = E2EFhirData.ObservationVersion(observationId, "1");

        string ehrId = await WaitForEhrAsync(patientId, timeout.Token);
        string versionUid = await WaitForCompositionAsync(ehrId, sourceVersion, timeout.Token);

        (await E2EFhir.AssertPatientEhrAsync(patientId, timeout.Token)).ShouldBe(ehrId);
        Composition composition = (await Client.GetCompositionAsync(ehrId, versionUid, cancellationToken: timeout.Token)).Value.ShouldNotBeNull();
        composition.ArchetypeDetails.ShouldNotBeNull().TemplateId.ShouldNotBeNull().Value.ShouldBe(E2EFhirData.TemplateId);

        // Unlike $commit, the job records the source version's instant, which it orders later versions by.
        E2EFhir.AssertFeederAudit(composition, patientId, sourceVersion).ShouldNotBeNull().Value.ShouldNotBeNullOrEmpty();
    }

    // Deterministic, with no fixed sleep: the marker is written after the first composition exists, so only a later run
    // can commit it, and every run re-reads the 5-minute overlap before its checkpoint, so by the time the marker is
    // committed the first Observation has been read again at least once. The overlap is pinned in deploy/compose.yaml,
    // and DeployFhirServiceTests.GivenCompose_WhenReadSyncTimings_ThenOverlapIsSetAndLongerThanIntervalPlusSkew guards it.
    [E2EFhirFact]
    public async Task GivenCommittedObservation_WhenLaterRunsReadItAgain_ThenItsCompositionKeepsOneVersion()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        string patientId = E2EFhirData.NewId();
        string firstId = E2EFhirData.NewId();
        await E2EFhir.PutPatientAsync(patientId, timeout.Token);
        (await E2EFhir.PutObservationAsync(firstId, $"Patient/{patientId}", timeout.Token)).ShouldBe("1");
        string ehrId = await WaitForEhrAsync(patientId, timeout.Token);
        string firstUid = await WaitForCompositionAsync(ehrId, E2EFhirData.ObservationVersion(firstId, "1"), timeout.Token);

        string markerId = E2EFhirData.NewId();
        (await E2EFhir.PutObservationAsync(markerId, $"Patient/{patientId}", timeout.Token)).ShouldBe("1");
        await WaitForCompositionAsync(ehrId, E2EFhirData.ObservationVersion(markerId, "1"), timeout.Token);

        RevisionHistory history = (await Client.GetCompositionRevisionHistoryAsync(ehrId, ObjectVersionId.Parse(firstUid).ObjectIdPart, timeout.Token)).Value;
        history.Items.ShouldNotBeNull().Select(item => item.VersionId.ShouldNotBeNull().Value).ShouldBe([firstUid]);
        (await CompositionsAsync(ehrId, timeout.Token)).Select(composition => composition.SourceVersion).ShouldBe(
            [E2EFhirData.ObservationVersion(firstId, "1"), E2EFhirData.ObservationVersion(markerId, "1")],
            ignoreOrder: true);
    }

    [E2EFhirFact]
    public async Task GivenCommittedObservation_WhenTheSourceUpdatesItToVersionTwo_ThenItsCompositionGetsVersionTwoNamingThatVersion()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        string patientId = E2EFhirData.NewId();
        string observationId = E2EFhirData.NewId();
        await E2EFhir.PutPatientAsync(patientId, timeout.Token);
        (await E2EFhir.PutObservationAsync(observationId, $"Patient/{patientId}", timeout.Token)).ShouldBe("1");
        string ehrId = await WaitForEhrAsync(patientId, timeout.Token);
        string firstUid = await WaitForCompositionAsync(ehrId, E2EFhirData.ObservationVersion(observationId, "1"), timeout.Token);

        (await E2EFhir.PutObservationAsync(observationId, $"Patient/{patientId}", systolic: 130, timeout.Token)).ShouldBe("2");
        string secondUid = await WaitForCompositionAsync(ehrId, E2EFhirData.ObservationVersion(observationId, "2"), timeout.Token);

        ObjectVersionId second = ObjectVersionId.Parse(secondUid);
        second.ObjectIdPart.ShouldBe(ObjectVersionId.Parse(firstUid).ObjectIdPart);
        second.TrunkVersion.ShouldBe(2);
        Composition composition = (await Client.GetCompositionAsync(ehrId, secondUid, cancellationToken: timeout.Token)).Value.ShouldNotBeNull();
        E2EFhir.AssertFeederAudit(composition, patientId, E2EFhirData.ObservationVersion(observationId, "2"));
        RevisionHistory history = (await Client.GetCompositionRevisionHistoryAsync(ehrId, second.ObjectIdPart, timeout.Token)).Value;
        history.Items.ShouldNotBeNull().Select(item => item.VersionId.ShouldNotBeNull().Value).ShouldBe([firstUid, secondUid]);
    }

    private static Task<string> WaitForEhrAsync(string patientId, CancellationToken cancellationToken)
        => E2EPoll.UntilAsync(
            $"the sync job to create the EHR of FHIR Patient {patientId}",
            async token =>
            {
                try
                {
                    // A 200 is the EHR, so it must carry its id; a missing one fails here rather than polling to the bound.
                    return (await Client.GetEhrBySubjectAsync(patientId, E2EFhir.SourceBase, token)).Value.EhrId
                        .ShouldNotBeNull($"the EHR of FHIR Patient {patientId} has no ehr_id").Value;
                }
                catch (OpenEhrApiException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }
            },
            cancellationToken);

    // The composition is found by AQL, by the source version its FEEDER_AUDIT names; the answer is its latest version uid.
    private static Task<string> WaitForCompositionAsync(string ehrId, string sourceVersion, CancellationToken cancellationToken)
        => E2EPoll.UntilAsync(
            $"the sync job to commit {sourceVersion} to EHR {ehrId}",
            async token => (await CompositionsAsync(ehrId, token)).Where(composition => composition.SourceVersion == sourceVersion).Select(composition => composition.VersionUid).FirstOrDefault(),
            cancellationToken);

    private static async Task<IReadOnlyList<(string VersionUid, string? SourceVersion)>> CompositionsAsync(string ehrId, CancellationToken cancellationToken)
    {
        var query = new OpenEhrAqlQuery(CompositionsOfEhr) { Parameters = new Dictionary<string, object> { ["ehr"] = ehrId } };
        OpenEhrResultSet result = (await Client.ExecuteAqlAsync(query, cancellationToken)).Value;
        return [.. result.Rows.Select(row => (row[0].GetString().ShouldNotBeNull(), E2EFhir.SourceVersionOf(row[1])))];
    }
}
