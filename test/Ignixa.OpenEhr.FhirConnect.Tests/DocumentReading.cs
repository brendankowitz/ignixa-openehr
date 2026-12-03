// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Loading;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>Reads inline FHIR Connect YAML through the per-document pipeline.</summary>
internal static class DocumentReading
{
    public const string File = "maps/doc.yml";

    public const string ModelHeader = """
        grammar: FHIRConnect/v1.0.0
        type: model
        metadata:
          name: OBSERVATION.test.v1
          version: 1.0.0
        spec:
          system: FHIR
          version: R4
        """;

    public static DocumentReadResult Read(string yaml, FhirConnectLoadOptions? options = null) =>
        FhirConnectDocumentReader.Read(new FhirConnectSource(File, yaml), options ?? new FhirConnectLoadOptions());

    /// <summary>A model document whose mappings section is <paramref name="mappingsYaml"/> (starting at line 10).</summary>
    public static DocumentReadResult ReadModel(string mappingsYaml) => Read(ModelHeader + "\nmappings:\n" + mappingsYaml);

    public static FhirConnectIssue SingleIssue(this DocumentReadResult result)
    {
        result.Document.ShouldBeNull();
        return result.Issues.ShouldHaveSingleItem();
    }
}
