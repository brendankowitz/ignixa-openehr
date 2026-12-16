// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Buffers;
using System.Runtime.InteropServices;
using System.Text.Json;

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
/// a single JSON object whose <c>resourceType</c> is <c>Patient</c> and whose <c>id</c> is the one requested, so a source
/// cannot hand the engine some other resource as the Patient, nor splice anything into the Bundle around it.
/// </remarks>
internal static class FhirHydrationBundle
{
    private const string PatientType = "Patient";

    private static readonly JsonDocumentOptions PatientJsonOptions = new() { MaxDepth = 64 };

    /// <summary>
    /// Returns the Bundle of <paramref name="entry"/>'s resource and the Patient <paramref name="patientId"/> read as
    /// <paramref name="patientBody"/>, or null when the body is not that Patient (not JSON within the bounds, not an
    /// object, another resource type or id).
    /// </summary>
    public static byte[]? Create(string sourceBaseUrl, FhirHistoryEntry entry, string patientId, ReadOnlyMemory<byte> patientBody)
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
            if (patient.ValueKind != JsonValueKind.Object || String(patient, "resourceType") != PatientType || String(patient, "id") != patientId)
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
