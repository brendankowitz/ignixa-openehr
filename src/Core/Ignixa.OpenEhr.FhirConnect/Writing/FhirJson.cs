// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.Serialization;
using Ignixa.Serialization.SourceNodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>FHIR R4 JSON text of a built resource, serialized by Ignixa (<see cref="ResourceJsonNode"/> and <see cref="JsonSourceNodeFactory"/>).</summary>
public static class FhirJson
{
    // Supplied JSON can contain empty objects and arrays which a write-tree import would not attach.
    internal static bool HasContent(JsonNode? node) => node switch
    {
        JsonObject obj => obj.Any(property => HasContent(property.Value)),
        JsonArray array => array.Any(HasContent),
        JsonValue scalar => !scalar.TryGetValue<string>(out var text) || !string.IsNullOrEmpty(text),
        _ => false,
    };

    /// <summary>Serializes <paramref name="resource"/> (a resource or Bundle with <c>resourceType</c>) without changing it; key order is kept.</summary>
    public static string ToJson(JsonObject resource, bool pretty = false)
    {
        ArgumentNullException.ThrowIfNull(resource);
        return JsonSourceNodeFactory.SerializeToString(new ResourceJsonNode(resource, FhirVersion.R4), pretty);
    }
}
