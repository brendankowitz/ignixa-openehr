// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The FHIR side of the stack as the FHIR scenarios see it: writes to the FHIR server, the FHIR Connect routes of the
/// openEHR server, and the checks of what openEHR files for a FHIR Patient (its EHR's subject and a composition's
/// <c>FEEDER_AUDIT</c>), which <c>$commit</c> and the sync job share.
/// </summary>
internal static class E2EFhir
{
    private const string FhirJson = "application/fhir+json";

    /// <summary>The FHIR source base as openEHR sees it: the subject namespace and the FEEDER_AUDIT system id.</summary>
    public static string SourceBase => E2EEnvironment.RequireFhirSourceBase();

    /// <summary>Creates or updates the Patient <paramref name="id"/> on the FHIR server (tenant 1).</summary>
    public static async Task PutPatientAsync(string id, CancellationToken cancellationToken)
        => await PutAsync($"Patient/{id}", E2EFhirData.Patient(id), cancellationToken);

    /// <summary>
    /// Creates or updates the blood pressure Observation <paramref name="id"/> (the fixture's values) on the FHIR server
    /// (tenant 1) and returns the version id the server assigned.
    /// </summary>
    public static Task<string> PutObservationAsync(string id, string subjectReference, CancellationToken cancellationToken)
        => PutObservationAsync(id, subjectReference, E2EFhirData.FixtureSystolic, cancellationToken);

    /// <summary>
    /// Creates or updates the blood pressure Observation <paramref name="id"/> with the given systolic pressure on the FHIR
    /// server (tenant 1) and returns the version id the server assigned.
    /// </summary>
    public static async Task<string> PutObservationAsync(string id, string subjectReference, int systolic, CancellationToken cancellationToken)
    {
        JsonNode written = await PutAsync($"Observation/{id}", E2EFhirData.BloodPressureObservation(id, subjectReference, systolic: systolic), cancellationToken);
        return VersionId(written, $"the FHIR server's answer to PUT Observation/{id}");
    }

    /// <summary>The <c>meta.versionId</c> of a FHIR resource; fails naming <paramref name="answer"/> and what is missing (<c>meta</c> or <c>meta.versionId</c>).</summary>
    public static string VersionId(JsonNode resource, string answer)
    {
        JsonNode meta = resource["meta"].ShouldNotBeNull($"{answer} has no meta");
        return meta["versionId"].ShouldNotBeNull($"{answer} has no meta.versionId").GetValue<string>();
    }

    /// <summary>POSTs <paramref name="fhirJson"/> to <c>/tenant/{tenantId}/fhir-connect/$commit?templateId=Blood%20Pressure</c>.</summary>
    public static async Task<HttpResponseMessage> CommitAsync(int tenantId, string fhirJson, CancellationToken cancellationToken)
    {
        using var content = new StringContent(fhirJson, Encoding.UTF8, FhirJson);
        return await E2EStack.PostRawAsync(
            $"tenant/{tenantId}/fhir-connect/$commit?templateId={Uri.EscapeDataString(E2EFhirData.TemplateId)}", content, cancellationToken);
    }

    /// <summary>Reads a response body as JSON.</summary>
    public static async Task<JsonNode> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string text = await response.Content.ReadAsStringAsync(cancellationToken);
        return JsonNode.Parse(text).ShouldNotBeNull($"the body of a {(int)response.StatusCode} answer is JSON null");
    }

    /// <summary>The value (<c>value{x}</c> named by <paramref name="valueKey"/>) of the only parameter named <paramref name="name"/> of a FHIR Parameters resource.</summary>
    public static string ParameterValue(JsonNode parameters, string name, string valueKey = "valueString")
    {
        parameters["resourceType"].ShouldNotBeNull().GetValue<string>().ShouldBe("Parameters");
        JsonNode parameter = parameters["parameter"].ShouldNotBeNull().AsArray().Where(p => p?["name"]?.GetValue<string>() == name).ShouldHaveSingleItem().ShouldNotBeNull();
        return parameter[valueKey].ShouldNotBeNull($"parameter {name} has no {valueKey}").GetValue<string>();
    }

    /// <summary>Asserts an openEHR error body: its <c>message</c> and <c>code</c>, and returns the texts of its <c>errors</c>.</summary>
    public static async Task<IReadOnlyList<string>> ReadErrorAsync(HttpResponseMessage response, HttpStatusCode status, string? message, CancellationToken cancellationToken)
    {
        response.StatusCode.ShouldBe(status);
        JsonNode error = await ReadJsonAsync(response, cancellationToken);
        if (message is not null)
        {
            error["message"].ShouldNotBeNull().GetValue<string>().ShouldBe(message);
        }

        error["code"].ShouldNotBeNull().GetValue<int>().ShouldBe((int)status);
        return [.. error["errors"].ShouldNotBeNull().AsArray().Select((entry, i) =>
            entry.ShouldNotBeNull($"errors[{i}] of the {(int)status} answer is null")["value"].ShouldNotBeNull($"errors[{i}] of the {(int)status} answer has no value").GetValue<string>())];
    }

    /// <summary>
    /// Asserts that tenant 1 has the EHR of FHIR Patient <paramref name="patientId"/>, linked as the Application README
    /// specifies (PARTY_SELF, namespace the source base, type PERSON, GENERIC_ID in scheme <c>fhir</c>), and that tenant
    /// 2 does not; returns the EHR id.
    /// </summary>
    public static async Task<string> AssertPatientEhrAsync(string patientId, CancellationToken cancellationToken)
    {
        OpenEhrClient tenantOne = E2EStack.Client(E2EStack.TenantOne);
        OpenEhrResponse<Ehr> ehr = await tenantOne.GetEhrBySubjectAsync(patientId, SourceBase, cancellationToken);
        ehr.StatusCode.ShouldBe(HttpStatusCode.OK);
        string ehrId = ehr.Value.EhrId.ShouldNotBeNull().Value.ShouldNotBeNull();

        EhrStatus status = (await tenantOne.GetEhrStatusAsync(ehrId, cancellationToken: cancellationToken)).Value;
        AssertPatientLink(status.Subject.ShouldNotBeNull(), patientId);

        OpenEhrApiException elsewhere = await Should.ThrowAsync<OpenEhrApiException>(
            () => E2EStack.Client(E2EStack.TenantTwo).GetEhrBySubjectAsync(patientId, SourceBase, cancellationToken));
        elsewhere.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        return ehrId;
    }

    /// <summary>
    /// Asserts the FEEDER_AUDIT the Application README specifies for a composition committed from a FHIR source version:
    /// system id the source base, subject the Patient's link, and one item id <paramref name="sourceVersion"/>
    /// (<c>Observation/{id}/_history/{versionId}</c>) issued by the source base, type <c>fhir-resource</c>.
    /// </summary>
    /// <returns>The <c>originating_system_audit.time</c>: the sync job records the version's instant, <c>$commit</c> none.</returns>
    public static DvDateTime? AssertFeederAudit(Composition composition, string patientId, string sourceVersion)
    {
        FeederAudit audit = composition.FeederAudit.ShouldNotBeNull();
        FeederAuditDetails origin = audit.OriginatingSystemAudit.ShouldNotBeNull();
        origin.SystemId.ShouldBe(SourceBase);
        AssertPatientLink(origin.Subject.ShouldBeOfType<PartySelf>(), patientId);
        DvIdentifier item = audit.OriginatingSystemItemIds.ShouldNotBeNull().ShouldHaveSingleItem();
        item.Id.ShouldBe(sourceVersion);
        item.Issuer.ShouldBe(SourceBase);
        item.Type.ShouldBe("fhir-resource");
        return origin.Time;
    }

    /// <summary>The source version (<c>Observation/{id}/_history/{versionId}</c>) a FEEDER_AUDIT cell of an AQL row names, or null.</summary>
    public static string? SourceVersionOf(JsonElement feederAudit)
        => feederAudit.ValueKind == JsonValueKind.Object
            && feederAudit.TryGetProperty("originating_system_item_ids", out JsonElement ids)
            && ids.ValueKind == JsonValueKind.Array
            && ids.GetArrayLength() == 1
            && ids[0].TryGetProperty("id", out JsonElement id)
                ? id.GetString()
                : null;

    private static void AssertPatientLink(PartySelf subject, string patientId)
    {
        PartyRef link = subject.ExternalRef.ShouldNotBeNull();
        link.Namespace.ShouldBe(SourceBase);
        link.Type.ShouldBe("PERSON");
        GenericId id = link.Id.ShouldBeOfType<GenericId>();
        id.Value.ShouldBe(patientId);
        id.Scheme.ShouldBe("fhir");
    }

    private static async Task<JsonNode> PutAsync(string pathAfterBase, string body, CancellationToken cancellationToken)
    {
        var uri = new Uri(E2EEnvironment.RequireHealthyFhirBaseUri().AbsoluteUri.TrimEnd('/') + "/" + pathAfterBase);
        using var content = new StringContent(body, Encoding.UTF8, FhirJson);
        using HttpResponseMessage response = await E2EStack.Http.PutAsync(uri, content, cancellationToken);
        ((int)response.StatusCode).ShouldBeInRange(200, 201, $"PUT {pathAfterBase} on the FHIR server");
        return await ReadJsonAsync(response, cancellationToken);
    }
}
