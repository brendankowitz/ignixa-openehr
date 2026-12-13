// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>Inline mapping sets and small canonical compositions for focused engine tests.</summary>
internal static class EngineHarness
{
    public const string ObservationArchetype = "openEHR-EHR-OBSERVATION.test.v1";
    public const string CompositionArchetype = "openEHR-EHR-COMPOSITION.test.v1";
    public const string ClusterArchetype = "openEHR-EHR-CLUSTER.test.v1";
    public const string CompositionUid = "8849182c-82ad-4088-a07f-48ead4180515::test.example::1";

    /// <summary>A model file; <paramref name="mappings"/> is a YAML block list at column 0, <paramref name="preprocessor"/> a block at column 0.</summary>
    public static FhirConnectSource MapModel(string name, string archetype, string? resource, string mappings, string? preprocessor = null) => new(
        $"maps/{name}.yml",
        $"grammar: FHIRConnect/v1.0.0\ntype: model\nmetadata:\n  name: {name}\n  version: 1.0.0\n"
        + $"spec:\n  system: FHIR\n  version: R4\n  openEhrConfig:\n    archetype: {archetype}\n"
        + (resource is null ? string.Empty : $"  fhirConfig:\n    structureDefinition: http://hl7.org/fhir/StructureDefinition/{resource}\n")
        + (preprocessor is null ? string.Empty : preprocessor + "\n")
        + (mappings.Length == 0 ? "mappings: []\n" : "mappings:\n" + mappings + "\n"));

    /// <summary>The <c>T</c> context starting at <paramref name="start"/>; template id <c>T</c>.</summary>
    public static FhirConnectSource Context(string start, string[] archetypes, string[]? contexts = null, string name = "T", bool sub = false, string? templateId = null) =>
        MappingFiles.ContextFile(name, start, archetypes, contexts: contexts, sub: sub, templateId: templateId ?? name);

    public static FhirConnectRepository Load(params FhirConnectSource[] sources)
    {
        var result = FhirConnectRepository.Load(sources);
        result.HasFatal.ShouldBeFalse(string.Join("\n", result.Issues));
        return result.Repository;
    }

    public static FhirConnectResult<JsonObject> Run(FhirConnectRepository repository, Composition composition, ToFhirContext? context = null, IDataTypeConverter? converter = null) =>
        new FhirConnectEngine(repository, converter).ToFhir(composition, "T", context ?? new ToFhirContext());

    /// <summary>The single resource of the result's Bundle.</summary>
    public static JsonObject SingleResource(FhirConnectResult<JsonObject> result) =>
        EngineFixtures.Resources(result.Value.ShouldNotBeNull(string.Join("\n", result.Issues))).ShouldHaveSingleItem();

    public static Composition TestComposition(params string[] content) => OpenEhrJson.Deserialize<Composition>(
        $$$"""
        {"_type":"COMPOSITION","archetype_node_id":"{{{CompositionArchetype}}}","name":{"_type":"DV_TEXT","value":"test"},
         "uid":{"_type":"OBJECT_VERSION_ID","value":"{{{CompositionUid}}}"},
         "language":{"terminology_id":{"value":"ISO_639-1"},"code_string":"en"},
         "territory":{"terminology_id":{"value":"ISO_3166-1"},"code_string":"DE"},
         "category":{"_type":"DV_CODED_TEXT","value":"event","defining_code":{"terminology_id":{"value":"openehr"},"code_string":"433"}},
         "composer":{"_type":"PARTY_SELF"},
         "context":{"start_time":{"_type":"DV_DATE_TIME","value":"2024-02-15T12:00:00+01:00"},
                    "setting":{"_type":"DV_CODED_TEXT","value":"other care","defining_code":{"terminology_id":{"value":"openehr"},"code_string":"238"} } },
         "content":[{{{string.Join(",", content)}}}]}
        """);

    public static string Observation(params string[] events) => ObservationOf(ObservationArchetype, events);

    public static string ObservationOf(string archetype, params string[] events) =>
        $$$"""
        {"_type":"OBSERVATION","archetype_node_id":"{{{archetype}}}","name":{"_type":"DV_TEXT","value":"observation"},
         "language":{"terminology_id":{"value":"ISO_639-1"},"code_string":"en"},
         "encoding":{"terminology_id":{"value":"IANA_character-sets"},"code_string":"UTF-8"},
         "subject":{"_type":"PARTY_SELF"},
         "data":{"_type":"HISTORY","archetype_node_id":"at0001","name":{"_type":"DV_TEXT","value":"history"},
                 "origin":{"_type":"DV_DATE_TIME","value":"2024-02-15T12:00:00+01:00"},
                 "events":[{{{string.Join(",", events)}}}]}}
        """;

    public static string Event(string time, params string[] items) =>
        $$$"""
        {"_type":"POINT_EVENT","archetype_node_id":"at0002","name":{"_type":"DV_TEXT","value":"event"},
         "time":{"_type":"DV_DATE_TIME","value":"{{{time}}}"},
         "data":{"_type":"ITEM_TREE","archetype_node_id":"at0003","name":{"_type":"DV_TEXT","value":"tree"},"items":[{{{string.Join(",", items)}}}]}}
        """;

    public static string Cluster(string archetype, params string[] items) =>
        $$$"""{"_type":"CLUSTER","archetype_node_id":"{{{archetype}}}","name":{"_type":"DV_TEXT","value":"cluster"},"archetype_details":{"archetype_id":{"value":"{{{archetype}}}"},"rm_version":"1.0.4"},"items":[{{{string.Join(",", items)}}}]}""";

    public static string Element(string nodeId, string value) =>
        $$$"""{"_type":"ELEMENT","archetype_node_id":"{{{nodeId}}}","name":{"_type":"DV_TEXT","value":"{{{nodeId}}}"},"value":{{{value}}} }""";

    public static string NullFlavourElement(string nodeId) =>
        $$$"""{"_type":"ELEMENT","archetype_node_id":"{{{nodeId}}}","name":{"_type":"DV_TEXT","value":"{{{nodeId}}}"},"null_flavour":{"_type":"DV_CODED_TEXT","value":"unknown","defining_code":{"terminology_id":{"value":"openehr"},"code_string":"253"} } }""";

    public static string DvText(string value) => $$$"""{"_type":"DV_TEXT","value":"{{{value}}}"}""";

    public static string DvCoded(string value, string terminology, string code) =>
        $$$"""{"_type":"DV_CODED_TEXT","value":"{{{value}}}","defining_code":{"terminology_id":{"value":"{{{terminology}}}"},"code_string":"{{{code}}}"}}""";

    public static string DvQuantity(double magnitude, string units) =>
        $$$"""{"_type":"DV_QUANTITY","magnitude":{{{magnitude.ToString(System.Globalization.CultureInfo.InvariantCulture)}}},"units":"{{{units}}}"}""";

    public static string DvDateTime(string value) => $$$"""{"_type":"DV_DATE_TIME","value":"{{{value}}}"}""";

    public static string DvIdentifier(string issuer, string id) => $$$"""{"_type":"DV_IDENTIFIER","issuer":"{{{issuer}}}","id":"{{{id}}}"}""";

    public static string DvOrdinal(int value, string text, string code) =>
        $$$"""{"_type":"DV_ORDINAL","value":{{{value}}},"symbol":{{{DvCoded(text, "local", code)}}} }""";
}
