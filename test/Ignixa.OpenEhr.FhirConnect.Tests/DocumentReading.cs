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

    /// <summary>
    /// The header of a (non-operational) model, eight lines long. <c>spec</c> is a flow mapping spread over lines 6-8 so the
    /// required <c>openEhrConfig</c> fits without moving <c>system</c> (line 7), <c>version</c> (line 8) or any later line.
    /// To add a <c>spec</c> key, replace <see cref="SpecEnd"/>.
    /// </summary>
    public const string ModelHeader = """
        grammar: FHIRConnect/v1.0.0
        type: model
        metadata:
          name: OBSERVATION.test.v1
          version: 1.0.0
        spec: {openEhrConfig: {archetype: openEHR-EHR-OBSERVATION.test.v1},
          system: FHIR,
          version: R4}
        """;

    /// <summary>The end of the <c>spec</c> flow mapping in <see cref="ModelHeader"/>.</summary>
    public const string SpecEnd = "version: R4}";

    /// <summary>Returns <see cref="ModelHeader"/> with <paramref name="specLines"/> (each <c>  key: value</c>) added to <c>spec</c> from line 9.</summary>
    public static string ModelHeaderWithSpec(params string[] specLines) =>
        ModelHeader.Replace(SpecEnd, "version: R4" + string.Concat(specLines.Select(line => ",\n" + line)) + "}", StringComparison.Ordinal);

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
