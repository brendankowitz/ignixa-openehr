// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// Writes a <see cref="ToFhirView"/> as the FHIR R4 <c>Bundle</c> the <c>$tofhir</c> operation returns: the engine's
/// collection Bundle as the engine made it, with one more entry, last, when the conversion has issues:
/// <c>{"resource": OperationOutcome}</c> (the IG: an OperationOutcome MAY be included as an entry), without a
/// <c>fullUrl</c>. When the engine produced no Bundle (an engine-level fatal issue) it writes
/// <c>{"resourceType":"Bundle","type":"collection","entry":[{"resource": OperationOutcome}]}</c>. String escaping
/// follows the writer's options.
/// </summary>
/// <remarks>
/// The OperationOutcome holds the conversion's fidelity as the extension <see cref="FidelityExtensionUrl"/>
/// (<c>valueCode</c> <c>lossy</c> or <c>unmapped</c>), since an R4 Bundle is a Resource without extensions, and each
/// engine issue as <see cref="FhirConnectParametersJson"/> renders it for <c>$toopenehr</c>. The engine reports a
/// conversion lossless exactly when it has no issues, so a Bundle without an OperationOutcome entry is lossless.
/// </remarks>
public static class FhirConnectBundleJson
{
    /// <summary>The URL of the OperationOutcome extension that carries the conversion's fidelity.</summary>
    public const string FidelityExtensionUrl = "http://ignixa.org/fhir/StructureDefinition/fhir-connect-fidelity";

    /// <summary>Writes <paramref name="view"/> as one <c>Bundle</c> JSON object; the view's Bundle is not changed.</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The view holds a fidelity, severity or category the engine does not define. The writer then holds a partial
    /// document, which the caller must discard.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The view's Bundle has an <c>entry</c> that is not an array, which the engine never writes. The writer then holds a
    /// partial document, which the caller must discard.
    /// </exception>
    public static void Write(Utf8JsonWriter writer, ToFhirView view)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(view);
        JsonObject bundle = view.Bundle ?? new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection" };
        bool withOutcome = view.Issues.Count > 0;
        bool entryWritten = false;
        writer.WriteStartObject();
        foreach ((string name, JsonNode? value) in bundle)
        {
            if (name != "entry")
            {
                writer.WritePropertyName(name);
                WriteNode(writer, value);
                continue;
            }

            JsonArray entries = value as JsonArray
                ?? throw new InvalidOperationException("The engine's Bundle has an entry that is not an array.");
            writer.WriteStartArray(name);
            foreach (JsonNode? entry in entries)
            {
                WriteNode(writer, entry);
            }

            if (withOutcome)
            {
                WriteOutcomeEntry(writer, view);
            }

            writer.WriteEndArray();
            entryWritten = true;
        }

        if (withOutcome && !entryWritten)
        {
            writer.WriteStartArray("entry");
            WriteOutcomeEntry(writer, view);
            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }

    private static void WriteNode(Utf8JsonWriter writer, JsonNode? node)
    {
        if (node is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            node.WriteTo(writer);
        }
    }

    private static void WriteOutcomeEntry(Utf8JsonWriter writer, ToFhirView view)
    {
        writer.WriteStartObject();
        writer.WritePropertyName("resource");
        writer.WriteStartObject();
        writer.WriteString("resourceType", "OperationOutcome");
        writer.WriteStartArray("extension");
        writer.WriteStartObject();
        writer.WriteString("url", FidelityExtensionUrl);
        writer.WriteString("valueCode", FhirConnectParametersJson.FidelityCode(view.Fidelity));
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteStartArray("issue");
        foreach (FhirConnectIssue issue in view.Issues)
        {
            FhirConnectParametersJson.WriteIssue(writer, issue);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteEndObject();
    }
}
