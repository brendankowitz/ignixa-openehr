// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Emits populated occurrences as FHIR JSON in schema element order: <c>resourceType</c> first, then the elements as
/// the R4 definition orders them (<c>id</c> and <c>meta</c> lead every resource definition), a choice at its element's
/// position and <c>_name</c> right after <c>name</c>. Occurrences that end up without content are left out.
/// </summary>
internal static class ResourceEmitter
{
    /// <summary>Emits a resource root.</summary>
    public static JsonObject EmitResource(WriteNode root)
    {
        var json = new JsonObject { ["resourceType"] = root.Type };
        EmitElements(json, root);
        return json;
    }

    /// <summary>Emits the content of element <paramref name="element"/> of <paramref name="owner"/> into <paramref name="json"/>.</summary>
    public static void EmitElement(JsonObject json, WriteNode owner, FhirElement element)
    {
        var occurrences = owner.ChildrenOf(element.Name).Where(child => child.Populated).ToList();
        if (occurrences.Count == 0)
        {
            return;
        }

        var key = element.JsonKey(occurrences[0].Type!);
        if (R4Schema.IsPrimitive(occurrences[0].Type!))
        {
            EmitPrimitive(json, key, element.IsCollection, occurrences);
            return;
        }

        var items = occurrences.Select(EmitComplex).OfType<JsonObject>().ToList();
        if (items.Count > 0)
        {
            json[key] = element.IsCollection ? new JsonArray([.. items]) : items[0];
        }
    }

    private static JsonObject? EmitComplex(WriteNode node)
    {
        var json = new JsonObject();
        EmitElements(json, node);
        return json.Count > 0 ? json : null;
    }

    private static void EmitElements(JsonObject json, WriteNode node)
    {
        foreach (var element in R4Schema.Elements(node.DefinitionPath!))
        {
            EmitElement(json, node, element);
        }
    }

    private static void EmitPrimitive(JsonObject json, string key, bool isCollection, List<WriteNode> occurrences)
    {
        var items = occurrences
            .Select(occurrence => (Value: occurrence.Value?.DeepClone(), Element: occurrence.PrimitiveElement?.DeepClone()))
            .Where(item => item.Value is not null || item.Element is not null)
            .ToList();
        if (items.Count == 0)
        {
            return;
        }

        if (!isCollection)
        {
            AddIfPresent(json, key, items[0].Value);
            AddIfPresent(json, "_" + key, items[0].Element);
            return;
        }

        if (items.Exists(item => item.Value is not null))
        {
            json[key] = new JsonArray([.. items.Select(item => item.Value)]);
        }

        if (items.Exists(item => item.Element is not null))
        {
            json["_" + key] = new JsonArray([.. items.Select(item => item.Element)]);
        }
    }

    private static void AddIfPresent(JsonObject json, string key, JsonNode? value)
    {
        if (value is not null)
        {
            json[key] = value;
        }
    }
}
