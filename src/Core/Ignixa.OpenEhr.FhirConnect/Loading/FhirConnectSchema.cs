// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Json.Schema;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// One of the pinned FHIR Connect JSON Schemas (draft-07), embedded from <c>vendor/fhirconnect-spec/schemas</c>.
/// Each is parsed once per process and shared; <see cref="SchemaValidator"/> serializes every use of it.
/// </summary>
internal sealed class FhirConnectSchema
{
    private static readonly Lazy<FhirConnectSchema> ModelSchema = new(() => Load("model-mapping.schema.json"));
    private static readonly Lazy<FhirConnectSchema> ContextSchema = new(() => Load("contextual-mapping.schema.json"));

    private FhirConnectSchema(JsonSchema schema, JsonNode document)
    {
        Schema = schema;
        Document = document;
    }

    /// <summary>Gets the schema for <c>model</c> and <c>extension</c> files.</summary>
    public static FhirConnectSchema Model => ModelSchema.Value;

    /// <summary>Gets the schema for <c>context</c> files.</summary>
    public static FhirConnectSchema Context => ContextSchema.Value;

    public JsonSchema Schema { get; }

    /// <summary>Gets the raw schema JSON, used to explain errors (for example which keys a <c>required</c> lists).</summary>
    public JsonNode Document { get; }

    /// <summary>Returns the schema node an evaluation result points at (the fragment of its schema location).</summary>
    public JsonNode? Fragment(Uri schemaLocation) =>
        JsonPointerText.Resolve(Document, Uri.UnescapeDataString(schemaLocation.Fragment.TrimStart('#')));

    private static FhirConnectSchema Load(string fileName)
    {
        var resource = $"Ignixa.OpenEhr.FhirConnect.Schemas.{fileName}";
        using var stream = typeof(FhirConnectSchema).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The embedded FHIR Connect schema '{resource}' is missing; the build must link vendor/fhirconnect-spec/schemas.");
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        return new FhirConnectSchema(JsonSchema.FromText(text), JsonNode.Parse(text)!);
    }
}
