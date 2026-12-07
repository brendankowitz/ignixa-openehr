// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>Builds small inline FHIR Connect files for repository tests. Each file's path is <c>maps/&lt;name&gt;.yml</c>.</summary>
internal static class MappingFiles
{
    /// <summary>A model; <paramref name="mappings"/> is a YAML block list starting at column 0 (an empty list when empty).</summary>
    public static FhirConnectSource ModelFile(string name, string mappings, string? archetype = null) => new(
        PathOf(name),
        $"grammar: FHIRConnect/v1.0.0\ntype: model\nmetadata:\n  name: {name}\n  version: 1.0.0\n"
        + $"spec:\n  system: FHIR\n  version: R4\n  openEhrConfig:\n    archetype: {archetype ?? "openEHR-EHR-" + name}\n"
        + MappingsSection(mappings));

    /// <summary>An extension of <paramref name="extends"/>; <paramref name="mappings"/> as for <see cref="ModelFile"/>.</summary>
    public static FhirConnectSource ExtensionFile(string name, string extends, string mappings) => new(
        PathOf(name),
        $"grammar: FHIRConnect/v1.0.0\ntype: extension\nmetadata:\n  name: {name}\n  version: 1.0.0\n"
        + $"spec:\n  system: FHIR\n  version: R4\n  extends: {extends}\n"
        + MappingsSection(mappings));

    /// <summary>A context; the template id defaults to the context name.</summary>
    public static FhirConnectSource ContextFile(
        string name,
        string start,
        string[] archetypes,
        string[]? extensions = null,
        string[]? contexts = null,
        bool sub = false,
        string? templateId = null) => new(
        PathOf(name),
        $"grammar: FHIRConnect/v1.0.0\ntype: context\nmetadata:\n  name: {name}\n  version: 1.0.0\n"
        + "spec:\n  system: FHIR\n  version: R4\n"
        + "context:\n"
        + (sub ? "  scope: sub\n" : string.Empty)
        + $"  profile:\n    url: http://example.org/{name}\n  template:\n    id: {templateId ?? name}\n"
        + List("archetypes", archetypes)
        + List("extensions", extensions)
        + List("contexts", contexts)
        + $"  start: {start}\n");

    public static string PathOf(string name) => $"maps/{name}.yml";

    public static FhirConnectLoadResult Load(params FhirConnectSource[] sources) => FhirConnectRepository.Load(sources);

    /// <summary>The fatal issues of a result, as (code, file, pointer) for compact assertions.</summary>
    public static IReadOnlyList<(string Code, string File, string Pointer)> Fatals(this FhirConnectLoadResult result) =>
        [.. result.Issues.Where(i => i.Severity == FhirConnectIssueSeverity.Fatal).Select(i => (i.Code, i.File, i.Pointer))];

    private static string MappingsSection(string mappings) =>
        mappings.Length == 0 ? "mappings: []\n" : "mappings:\n" + mappings + "\n";

    private static string List(string key, string[]? items) =>
        items is null ? string.Empty : $"  {key}:\n" + string.Concat(items.Select(item => $"    - {item}\n"));
}
