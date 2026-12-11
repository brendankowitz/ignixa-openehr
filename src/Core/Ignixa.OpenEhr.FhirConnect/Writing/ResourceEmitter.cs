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
/// <param name="linkText">
/// Returns the <c>reference</c> text of a link to a contained resource, or null to leave the link out (the contained
/// resource is empty). Called in output order, which the contained numbering relies on.
/// </param>
/// <param name="omitReservations">Exclude distinct source occurrences when comparing content with a whole-value import.</param>
/// <param name="integrity">Collects local References and their origins only during final numbered emission.</param>
/// <param name="onCoding">Tracks lifted Codings for the owner's final liveness check.</param>
/// <param name="pruneReferences">False for reading committed content rather than producing disclosure-filtered output.</param>
internal sealed class ResourceEmitter(Func<ContainedRef, string?> linkText, bool omitReservations = false, LocalReferenceIntegrity? integrity = null, Action<WriteNode, JsonObject>? onCoding = null, bool pruneReferences = true)
{
    /// <summary>An emitter for comparing content before ids exist: each link is identified by its creation index.</summary>
    public static readonly ResourceEmitter Provisional = new(contained => "#contained-" + contained.Index, omitReservations: true, pruneReferences: false);

    /// <summary>Emits a resource root, with <paramref name="id"/> in place of any written id and <paramref name="contained"/> at the <c>contained</c> position.</summary>
    public JsonObject EmitResource(WriteNode root, string? id, JsonArray? contained)
    {
        var json = new JsonObject { ["resourceType"] = root.Type };
        foreach (var element in R4Schema.Elements(root.DefinitionPath!))
        {
            if (element.Name == "id" && id is not null)
            {
                // A generated id replaces the written value but keeps the written metadata (_id).
                json["id"] = id;
                AddIfPresent(json, "_id", root.ChildrenOf("id").FirstOrDefault(child => child.Populated) is { } written ? CopyElement(written) : null);
            }
            else if (element.HoldsResources)
            {
                AddIfPresent(json, element.Name, contained);
            }
            else
            {
                EmitElement(json, root, element);
            }
        }

        return json;
    }

    /// <summary>Emits the content of element <paramref name="element"/> of <paramref name="owner"/> into <paramref name="json"/>.</summary>
    public void EmitElement(JsonObject json, WriteNode owner, FhirElement element)
    {
        var occurrences = owner.ChildrenOf(element.Name).Where(child => child.Populated && !(omitReservations && child.IsReserved)).ToList();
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

    /// <summary>Emits the content of a complex occurrence; an empty object when it has none.</summary>
    public JsonObject EmitContent(WriteNode node) => EmitComplex(node) ?? [];

    private static void AddIfPresent(JsonObject json, string key, JsonNode? value)
    {
        if (value is not null)
        {
            json[key] = value;
        }
    }

    private JsonObject? EmitComplex(WriteNode node)
    {
        // A withheld target differs from an empty target: not even the referring display or identifier may escape.
        // Import comparison still operates on the attached content, not the final disclosure decision.
        if (pruneReferences && node.Type == "Reference" && node.ChildrenOf("reference").Any(slot => slot.Link?.Node.IsWithheld == true))
        {
            return null;
        }

        var json = new JsonObject();
        foreach (var element in R4Schema.Elements(node.DefinitionPath!))
        {
            EmitElement(json, node, element);
        }

        // An Extension written with both a value and child extensions is omitted whole (R4 ext-1), not repaired by its
        // pruned descendants; one emptied by pruning, or never given a body, has nothing left to emit.
        if (pruneReferences && node.Type == "Extension"
            && (node.ExtensionBodyProblem == WriteFailure.BothExtensionBodies || !LocalReferenceIntegrity.HasExtensionContent(json)))
        {
            return null;
        }

        if (integrity is not null && node.Type == "Reference" && node.ChildrenOf("reference").FirstOrDefault(child => child.Populated) is { } slot)
        {
            integrity.Record(json, slot.ValueOrigin ?? slot.PopulationOrigin!, slot.Link is not null);
        }

        if (node.Type == "Coding")
        {
            onCoding?.Invoke(node, json);
        }

        return json.Count > 0 ? json : null;
    }

    private void EmitPrimitive(JsonObject json, string key, bool isCollection, List<WriteNode> occurrences)
    {
        var items = occurrences
            .Select(occurrence => (Value: PrimitiveValue(occurrence), Element: CopyElement(occurrence)))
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

    private JsonNode? CopyElement(WriteNode node)
    {
        if (node.PrimitiveElement is not { } metadata)
        {
            return null;
        }

        var copy = (JsonObject)metadata.Content.DeepClone();
        integrity?.Collect(copy, "Element", metadata.Origin);
        return copy;
    }

    private JsonNode? PrimitiveValue(WriteNode occurrence) => occurrence.Link is { } link
        ? linkText(link) is { } text ? JsonValue.Create(text) : null
        : occurrence.Value?.DeepClone();
}
