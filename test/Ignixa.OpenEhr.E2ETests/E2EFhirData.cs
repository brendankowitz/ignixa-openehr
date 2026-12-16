// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The FHIR resources the FHIR scenarios write. The blood pressure Observation is the one the stack's mounted FHIR Connect
/// fixture (template <c>Blood Pressure</c>) converts: the body of the Application tests' harness, with the id, version
/// and subject given here.
/// </summary>
internal static class E2EFhirData
{
    /// <summary>The template the stack's tenant 1 converts blood pressure Observations to.</summary>
    public const string TemplateId = "Blood Pressure";

    /// <summary>The fixture's systolic pressure in mm[Hg].</summary>
    public const int FixtureSystolic = 125;

    private const string BloodPressureObservationTemplate = """
        {"resourceType":"Observation","status":"final",
         "code":{"coding":[{"system":"http://loinc.org","code":"85354-9","display":"Blood pressure panel with all children optional"}],"text":"Blood pressure"},
         "subject":{"reference":""},
         "effectiveDateTime":"2024-05-01T09:30:00+02:00",
         "component":[
          {"code":{"coding":[{"system":"http://loinc.org","code":"8480-6"}]},"valueQuantity":{"value":125,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}},
          {"code":{"coding":[{"system":"http://loinc.org","code":"8462-4"}]},"valueQuantity":{"value":85,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}]}
        """;

    /// <summary>A new FHIR logical id, unique to this call: 32 lower-case hex digits, within <c>[A-Za-z0-9\-.]{1,64}</c>.</summary>
    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>A minimal Patient with the logical id <paramref name="id"/>.</summary>
    public static string Patient(string id) => new JsonObject { ["resourceType"] = "Patient", ["id"] = id }.ToJsonString();

    /// <summary>The blood pressure Observation with the given id and subject reference.</summary>
    /// <param name="id">The logical id.</param>
    /// <param name="subjectReference">The literal <c>subject.reference</c>, for instance <c>Patient/{id}</c>.</param>
    /// <param name="versionId">The <c>meta.versionId</c>, or null for none (a FHIR server assigns it on write).</param>
    /// <param name="systolic">The systolic pressure in mm[Hg], to make a later version differ.</param>
    public static string BloodPressureObservation(string id, string subjectReference, string? versionId = null, int systolic = FixtureSystolic)
    {
        JsonObject observation = JsonNode.Parse(BloodPressureObservationTemplate)!.AsObject();
        observation.Insert(1, "id", id);
        if (versionId is not null)
        {
            observation.Insert(2, "meta", new JsonObject { ["versionId"] = versionId });
        }

        observation["subject"]!["reference"] = subjectReference;
        observation["component"]![0]!["valueQuantity"]!["value"] = systolic;
        return observation.ToJsonString();
    }

    /// <summary>The source identifier a FEEDER_AUDIT records for a version of an Observation: <c>Observation/{id}/_history/{versionId}</c>.</summary>
    public static string ObservationVersion(string id, string versionId) => $"Observation/{id}/_history/{versionId}";
}
