// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.Serialization.SourceNodes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

/// <summary>Reads FHIR JSON text through the public source contract (an R4-tagged <see cref="ResourceJsonNode"/>).</summary>
internal static class SourceFixture
{
    public static readonly SourceReadOrigin Origin = new("test-mapping", new SourceLocation("test.yml", 3, 5), "/content[openEHR-EHR-OBSERVATION.test.v1]");

    public static FhirSource Read(string json, FhirVersion? version = FhirVersion.R4) => Read(Parse(json), version);

    /// <summary>Parses test JSON deeper than System.Text.Json's default of 64, so the reader's own depth limit is what is tested.</summary>
    public static JsonObject Parse(string json) => JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 1_000 })!.AsObject();

    public static FhirSource Read(JsonObject json, FhirVersion? version = FhirVersion.R4) =>
        FhirSourceReader.Read(new ResourceJsonNode(json, version), CancellationToken.None);

    /// <summary>Compiles and evaluates <paramref name="expression"/> with both <c>$resource</c> and <c>$fhirRoot</c> bound to the focus.</summary>
    public static IReadOnlyList<SourceElement> Select(this FhirSource source, string expression, SourceElement? focus = null) =>
        source.TrySelect(expression, focus ?? source.Root).ShouldNotBeNull();

    public static IReadOnlyList<SourceElement>? TrySelect(this FhirSource source, string expression, SourceElement focus, ReferenceTrail? trail = null) =>
        source.TrySelectMatches(expression, focus, trail)?.Select(match => match.Element).ToList();

    public static IReadOnlyList<SourceMatch>? TrySelectMatches(this FhirSource source, string expression, SourceElement focus, ReferenceTrail? trail = null)
    {
        var query = source.Compile(expression, Origin).ShouldNotBeNull();
        return source.Evaluate(query, focus, new SourceScope(focus, focus), trail ?? ReferenceTrail.Empty, Origin);
    }

    /// <summary>The values of primitive results, in order.</summary>
    public static string?[] Values(this IEnumerable<SourceElement> elements) => [.. elements.Select(element => element.Element.Value?.ToString())];

    /// <summary>The values of primitive matches, in order.</summary>
    public static string?[] Values(this IEnumerable<SourceMatch> matches) => matches.Select(match => match.Element).Values();

    public static (string Code, string? FhirPath)[] Codes(this FhirSource source) => [.. source.Issues.Select(issue => (issue.Code, issue.FhirPath))];
}
