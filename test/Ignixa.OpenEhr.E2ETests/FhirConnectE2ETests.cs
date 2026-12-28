// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The FHIR Connect routes of the stack (tenant 1 is configured with the blood pressure fixture, tenant 2 is not). Every
/// <c>$commit</c> names a Patient and an Observation unique to the test, so a repeated run on the same stack starts afresh.
/// <c>$commit</c> needs no FHIR server: it trusts the caller to speak for the source at its <c>SourceBaseUrl</c>.
/// </summary>
[Trait("Category", "E2E")]
public sealed class FhirConnectE2ETests
{
    private const string NotConfigured = "FHIR Connect is not configured for this tenant.";

    [E2EFact]
    public async Task GivenConfiguredTenant_WhenReload_ThenEngineIsRegisteredWithTheProvisionedTemplateAndNoStore()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        using HttpResponseMessage response = await ReloadUntilNotBusyAsync("tenant/1/admin/fhir-connect/$reload", timeout.Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        JsonNode counts = await E2EFhir.ReadJsonAsync(response, timeout.Token);
        counts["engineRegistered"].ShouldNotBeNull("the reload counts have no engineRegistered").GetValue<bool>().ShouldBeTrue();
        counts["mappableTemplates"].ShouldNotBeNull("the reload counts have no mappableTemplates").GetValue<int>().ShouldBe(1);

        // The template was provisioned at startup, so a reload finds it unchanged.
        counts["templatesProvisioned"].ShouldNotBeNull("the reload counts have no templatesProvisioned").GetValue<int>().ShouldBe(0);
    }

    [E2EFact]
    public async Task GivenTenantWithoutFhirConnect_WhenReload_ThenNotImplemented()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        using HttpResponseMessage response = await E2EStack.PostRawAsync("tenant/2/admin/fhir-connect/$reload", null, timeout.Token);

        await E2EFhir.ReadErrorAsync(response, HttpStatusCode.NotImplemented, NotConfigured, timeout.Token);
    }

    [E2EFact]
    public async Task GivenTenantWithoutFhirConnect_WhenCommit_ThenNotImplemented()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        string patientId = E2EFhirData.NewId();

        using HttpResponseMessage response = await E2EFhir.CommitAsync(E2EStack.TenantTwo, Observation(patientId), timeout.Token);

        await E2EFhir.ReadErrorAsync(response, HttpStatusCode.NotImplemented, NotConfigured, timeout.Token);
    }

    [E2EFact]
    public async Task GivenObservationOfNewPatient_WhenCommit_ThenCreatedWithLocationAndParameters()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        string patientId = E2EFhirData.NewId();

        using HttpResponseMessage response = await E2EFhir.CommitAsync(E2EStack.TenantOne, Observation(patientId), timeout.Token);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        JsonNode parameters = await E2EFhir.ReadJsonAsync(response, timeout.Token);
        string ehrId = E2EFhir.ParameterValue(parameters, "ehr_id");
        string versionUid = E2EFhir.ParameterValue(parameters, "composition_uid");
        E2EFhir.ParameterValue(parameters, "status", "valueCode").ShouldBe("created");
        ObjectVersionId.Parse(versionUid).TrunkVersion.ShouldBe(1);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldEndWith($"/tenant/1/openehr/v1/ehr/{ehrId}/composition/{versionUid}");
    }

    [E2EFact]
    public async Task GivenCommittedObservation_WhenReadTheCompositionThroughTheOpenEhrRoute_ThenFeederAuditNamesTheSourceVersionAndNoInstant()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        string patientId = E2EFhirData.NewId();
        string observationId = E2EFhirData.NewId();
        (string ehrId, string versionUid) = await CommitCreatedAsync(Observation(patientId, observationId), timeout.Token);

        OpenEhrResponse<Composition?> read = await E2EStack.Client(E2EStack.TenantOne).GetCompositionAsync(ehrId, versionUid, cancellationToken: timeout.Token);

        Composition composition = read.Value.ShouldNotBeNull();
        composition.Uid.ShouldNotBeNull().Value.ShouldBe(versionUid);
        DvDateTime? time = E2EFhir.AssertFeederAudit(composition, patientId, E2EFhirData.ObservationVersion(observationId, "1"));
        time.ShouldBeNull();
    }

    [E2EFact]
    public async Task GivenCommittedObservation_WhenCommitTheIdenticalBodyAgain_ThenReplayedWithTheSameCompositionAndNoNewVersion()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        string body = Observation(E2EFhirData.NewId());
        (string ehrId, string versionUid) = await CommitCreatedAsync(body, timeout.Token);

        using HttpResponseMessage again = await E2EFhir.CommitAsync(E2EStack.TenantOne, body, timeout.Token);

        again.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonNode parameters = await E2EFhir.ReadJsonAsync(again, timeout.Token);
        E2EFhir.ParameterValue(parameters, "status", "valueCode").ShouldBe("replayed");
        E2EFhir.ParameterValue(parameters, "ehr_id").ShouldBe(ehrId);
        E2EFhir.ParameterValue(parameters, "composition_uid").ShouldBe(versionUid);
        RevisionHistory history = (await E2EStack.Client(E2EStack.TenantOne)
            .GetCompositionRevisionHistoryAsync(ehrId, ObjectVersionId.Parse(versionUid).ObjectIdPart, timeout.Token)).Value;
        history.Items.ShouldNotBeNull().Select(item => item.VersionId.ShouldNotBeNull().Value).ShouldBe([versionUid]);
    }

    [E2EFact]
    public async Task GivenCommittedObservation_WhenGetEhrBySubject_ThenTheEhrIsLinkedToTheFhirPatientInTenantOneOnly()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        string patientId = E2EFhirData.NewId();
        (string ehrId, _) = await CommitCreatedAsync(Observation(patientId), timeout.Token);

        string linked = await E2EFhir.AssertPatientEhrAsync(patientId, timeout.Token);

        linked.ShouldBe(ehrId);
    }

    // The host-facing port is the same FHIR server, but openEHR knows its source only as SourceBaseUrl, so an absolute
    // reference through any other base is another server's Patient.
    [E2EFhirFact]
    public async Task GivenSubjectReferencedAbsolutelyThroughTheHostFacingPort_WhenCommit_ThenUnprocessableAsAnotherServersPatient()
    {
        using CancellationTokenSource timeout = E2EStack.StartScenarioTimeout();
        string hostFacingBase = E2EEnvironment.RequireHealthyFhirBaseUri().AbsoluteUri.TrimEnd('/');
        hostFacingBase.ShouldNotBe(E2EFhir.SourceBase, "the FHIR server's host-facing base must differ from the base openEHR sees for this test");
        string body = E2EFhirData.BloodPressureObservation(E2EFhirData.NewId(), $"{hostFacingBase}/Patient/{E2EFhirData.NewId()}", versionId: "1");

        using HttpResponseMessage response = await E2EFhir.CommitAsync(E2EStack.TenantOne, body, timeout.Token);

        IReadOnlyList<string> errors = await E2EFhir.ReadErrorAsync(response, HttpStatusCode.UnprocessableEntity, message: null, timeout.Token);
        errors.ShouldContain("The FHIR source's Patient belongs to another FHIR server.");
    }

    // A logical id and a version id make the commit idempotent (the receipt key), as the README's replay requires.
    private static string Observation(string patientId, string? observationId = null)
        => E2EFhirData.BloodPressureObservation(observationId ?? E2EFhirData.NewId(), $"Patient/{patientId}", versionId: "1");

    private static async Task<(string EhrId, string VersionUid)> CommitCreatedAsync(string body, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await E2EFhir.CommitAsync(E2EStack.TenantOne, body, cancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(cancellationToken));
        JsonNode parameters = await E2EFhir.ReadJsonAsync(response, cancellationToken);
        return (E2EFhir.ParameterValue(parameters, "ehr_id"), E2EFhir.ParameterValue(parameters, "composition_uid"));
    }

    /// <summary>
    /// Posts a reload, retrying the documented 503 (<c>Retry-After</c>) the server answers while a tenant writer (here the
    /// stack's 5-second FHIR sync job) holds the tenant write lock, which a reload takes without waiting. The caller's
    /// timeout bounds the retries.
    /// </summary>
    private static async Task<HttpResponseMessage> ReloadUntilNotBusyAsync(string pathAfterRoot, CancellationToken cancellationToken)
    {
        while (true)
        {
            HttpResponseMessage response = await E2EStack.PostRawAsync(pathAfterRoot, null, cancellationToken);
            if (response.StatusCode != HttpStatusCode.ServiceUnavailable)
            {
                return response;
            }

            TimeSpan retryAfter = response.Headers.RetryAfter.ShouldNotBeNull("a busy reload names no Retry-After").Delta
                .ShouldNotBeNull("a busy reload's Retry-After is not a delay");
            response.Dispose();
            await Task.Delay(retryAfter, cancellationToken);
        }
    }
}
