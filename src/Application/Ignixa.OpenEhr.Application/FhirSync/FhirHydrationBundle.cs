// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Buffers;
using System.Runtime.InteropServices;
using System.Text.Json;
using Ignixa.OpenEhr.Application.FhirIntegration;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// Builds the collection Bundle the FHIR sync job converts for a history entry whose subject is a Patient of the
/// tenant's source: <c>{"resourceType":"Bundle","type":"collection","entry":[{"fullUrl":…,"resource":&lt;the entry's
/// resource&gt;},{"fullUrl":…,"resource":&lt;the Patient&gt;}]}</c>, each <c>fullUrl</c> the resource's URL on the source
/// (so the engine resolves the subject reference to the Patient entry, on the tenant's source). Thread-safe.
/// </summary>
/// <remarks>
/// The resources are copied as raw UTF-8 JSON, never re-serialised, so the engine reads them as the source wrote them
/// and measures the Bundle through its own raw ingress bounds. The entry's resource is a JSON value the walker already
/// parsed. The Patient read is parsed here (depth 64, its size already bounded by the client) only to check its identity:
/// a single JSON object whose <c>resourceType</c> is <c>Patient</c> and whose <c>id</c> is the one requested (and whose
/// <c>meta.versionId</c> is the one requested, for a versioned read), so a source cannot hand the engine some other
/// resource or version as the Patient, nor splice anything into the Bundle around it.
/// </remarks>
internal static class FhirHydrationBundle
{
    private const string PatientType = "Patient";
    private const string History = "/_history/";

    private static readonly JsonDocumentOptions PatientJsonOptions = new() { MaxDepth = 64 };

    /// <summary>
    /// Returns the version of the Patient <paramref name="patientId"/> that <paramref name="entry"/>'s resource names as
    /// its subject, or null to read the Patient's current version. The engine names the subject without a version
    /// (<c>FhirSubjectIdentity</c>), but it resolves a versioned reference only to that version, so the job reads the
    /// version the reference names. The references read are those of the resource's subject positions as the engine reads
    /// them (its top-level <c>subject</c> and <c>patient</c> members, each one Reference or an array of them), and a
    /// reference names a version only when it is written exactly <c>Patient/{patientId}/_history/{vid}</c> or
    /// <c>{sourceBaseUrl}/Patient/{patientId}/_history/{vid}</c> (ordinal, as the walker compares a <c>fullUrl</c>) with
    /// <c>vid</c> a FHIR id. When those references name exactly one version, it is the one read (a reference to the Patient
    /// without a version resolves to any version); when they name none, or two different versions no single read can
    /// satisfy, null (the current version, as for an unversioned reference: the engine then reports the references it
    /// cannot resolve).
    /// </summary>
    public static string? SubjectVersion(string sourceBaseUrl, FhirHistoryEntry entry, string patientId)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(entry.Resource, PatientJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            string relative = $"{PatientType}/{patientId}{History}";
            string absolute = $"{sourceBaseUrl}/{relative}";
            string? named = null;
            foreach (string member in (string[])["subject", "patient"])
            {
                if (!document.RootElement.TryGetProperty(member, out JsonElement value))
                {
                    continue;
                }

                IEnumerable<JsonElement> references = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [value];
                foreach (JsonElement reference in references)
                {
                    if (reference.ValueKind != JsonValueKind.Object || VersionNamed(String(reference, "reference"), relative, absolute) is not { } version)
                    {
                        continue;
                    }

                    if (named is not null && named != version)
                    {
                        return null;
                    }

                    named = version;
                }
            }

            return named;
        }
    }

    /// <summary>
    /// Returns the Bundle of <paramref name="entry"/>'s resource and the Patient <paramref name="patientId"/> read as
    /// <paramref name="patientBody"/>, or null when the body is not that Patient (not JSON within the bounds, not an
    /// object, another resource type or id, or, when <paramref name="patientVersion"/> is given, another
    /// <c>meta.versionId</c> or none).
    /// </summary>
    public static byte[]? Create(
        string sourceBaseUrl, FhirHistoryEntry entry, string patientId, string? patientVersion, ReadOnlyMemory<byte> patientBody)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(patientBody, PatientJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }

        using (document)
        {
            JsonElement patient = document.RootElement;
            if (patient.ValueKind != JsonValueKind.Object || String(patient, "resourceType") != PatientType || String(patient, "id") != patientId
                || (patientVersion is not null && VersionId(patient) != patientVersion))
            {
                return null;
            }

            var buffer = new ArrayBufferWriter<byte>(entry.Resource.Length + patientBody.Length + 512);
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("resourceType", "Bundle");
                writer.WriteString("type", "collection");
                writer.WriteStartArray("entry");
                WriteEntry(writer, $"{sourceBaseUrl}/{entry.ResourceType}/{entry.LogicalId}", entry.Resource.Span);
                WriteEntry(writer, $"{sourceBaseUrl}/{PatientType}/{patientId}", JsonMarshal.GetRawUtf8Value(patient));
                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            return buffer.WrittenSpan.ToArray();
        }
    }

    private static void WriteEntry(Utf8JsonWriter writer, string fullUrl, ReadOnlySpan<byte> resource)
    {
        writer.WriteStartObject();
        writer.WriteString("fullUrl", fullUrl);
        writer.WritePropertyName("resource");
        writer.WriteRawValue(resource);
        writer.WriteEndObject();
    }

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? Decode(value) : null;

    private static string? VersionId(JsonElement resource) =>
        resource.TryGetProperty("meta", out JsonElement meta) && meta.ValueKind == JsonValueKind.Object ? String(meta, "versionId") : null;

    // The version a reference as written names of the Patient (relative and absolute: its two spellings, up to and with
    // "/_history/"), when it is a FHIR id other than a dot segment ("." or "..", which System.Uri would resolve away from
    // the version's path); else null.
    private static string? VersionNamed(string? reference, string relative, string absolute)
    {
        string? version = reference switch
        {
            null => null,
            _ when reference.StartsWith(relative, StringComparison.Ordinal) => reference[relative.Length..],
            _ when reference.StartsWith(absolute, StringComparison.Ordinal) => reference[absolute.Length..],
            _ => null,
        };
        return version is not (null or "." or "..") && FhirSourceVersion.IsId(version) ? version : null;
    }

    // A JSON string, or null when it cannot be decoded: JSON's grammar allows an escaped unpaired surrogate ("\ud800"),
    // which a .NET string cannot hold, and GetString throws for it (its only failure on a string). Such a read is not the
    // Patient (null), like any other; the exception's text is not kept.
    private static string? Decode(JsonElement value)
    {
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
