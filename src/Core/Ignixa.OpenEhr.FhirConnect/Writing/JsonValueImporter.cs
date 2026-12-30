// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Reads a complex value's FHIR JSON into occurrences below a detached node, validating every key against the R4
/// schema. The import is all-or-nothing: the first problem is returned and the caller discards the detached tree.
/// </summary>
internal static class JsonValueImporter
{
    /// <summary>Imports <paramref name="json"/> as the content of <paramref name="into"/>; returns null on success or the problem found.</summary>
    public static string? Import(JsonObject json, WriteNode into, FhirWriteOrigin origin)
    {
        var definitionPath = into.DefinitionPath!;
        HashSet<string> elements = new(StringComparer.Ordinal);
        List<KeyValuePair<string, JsonNode?>> properties;
        try
        {
            properties = [.. json];
        }
        catch (ArgumentException)
        {
            // A parsed JsonObject builds its member dictionary lazily and throws on a duplicate member name.
            return "the object has duplicate members";
        }

        foreach (var (key, value) in properties)
        {
            var isElementKey = key.StartsWith('_', StringComparison.Ordinal);
            var name = isElementKey ? key[1..] : key;
            if (isElementKey && json.ContainsKey(name))
            {
                continue;
            }

            if (key == "resourceType")
            {
                return "a nested resource is not supported in a value";
            }

            // Unknown keys are not echoed: a key of the incoming JSON is data, not schema.
            if (R4Schema.ElementForJsonKey(definitionPath, name) is not { } match)
            {
                return $"a key is not an element of {definitionPath}";
            }

            var (element, type) = match;
            if (R4Schema.ProfileExcludes(into.Profile, element.Name))
            {
                return $"'{element.Name}' is not allowed by the profile of '{into.Element!.Name}'";
            }

            if (value is null)
            {
                return $"'{element.Name}' is null";
            }

            // Two keys of one element (valueString and valueBoolean) would put two branches of a singleton choice in
            // one occurrence; refuse them before anything is attached.
            if (!elements.Add(element.Name))
            {
                return $"'{element.Name}' has more than one key; a choice element takes a single type";
            }


            var error = element.HoldsResources ? $"'{name}' holds resources, which a value cannot carry"
                : type == "xhtml" ? WriteFailure.NarrativeUnsupportedMessage
                : R4Schema.IsPrimitive(type) ? ImportPrimitive(into, element, type, name, isElementKey ? null : value, json["_" + name], origin)
                : isElementKey || json.ContainsKey("_" + name) ? $"'_{name}' is only allowed for primitive elements"
                : ImportComplex(into, element, type, name, value, origin);
            if (error is not null)
            {
                return error;
            }
        }

        // Check the whole submitted Extension, before merging with earlier writes. An entirely empty
        // object still imports nothing; a surviving url or id cannot stand in for the missing body,
        // and a value beside child extensions is refused, not repaired (R4 ext-1).
        return into.ChildNames.Any() ? into.ExtensionBodyProblem : null;
    }

    /// <summary>
    /// Validates a primitive's <c>_name</c> object against the R4 <c>Element</c> definition (<c>id</c> and
    /// <c>extension</c>, extensions validated in full) and returns it in schema order; null when it has no content.
    /// Returns null on success or the problem found.
    /// </summary>
    public static string? ImportPrimitiveElement(JsonObject json, WriteNode anchor, FhirWriteOrigin origin, out JsonObject? canonical)
    {
        canonical = null;
        var element = anchor.CreateDetachedRoot("Element");
        if (Import(json, element, origin) is { } error)
        {
            return error;
        }

        var content = ResourceEmitter.Provisional.EmitContent(element);
        canonical = content.Count > 0 ? content : null;
        return null;
    }

    private static string? ImportComplex(WriteNode into, FhirElement element, string type, string name, JsonNode? value, FhirWriteOrigin origin)
    {
        if (ItemsOf(element, name, value, out var items) is { } shapeError)
        {
            return shapeError;
        }

        foreach (var item in items)
        {
            if (item is not JsonObject itemObject)
            {
                return $"'{name}' expects a {type} object";
            }

            var child = into.CreateDetachedChild(element, type);
            if (Import(itemObject, child, origin) is { } error)
            {
                return error;
            }

            if (child.ChildNames.Any())
            {
                child.PopulationOrigin = origin;
                into.Attach(child);
            }
        }

        return null;
    }

    private static string? ImportPrimitive(WriteNode into, FhirElement element, string type, string name, JsonNode? value, JsonNode? metadata, FhirWriteOrigin origin)
    {
        IReadOnlyList<JsonNode?> elements = [];
        var shapeError = ItemsOf(element, name, value, out var values) ?? ItemsOf(element, "_" + name, metadata, out elements);
        if (shapeError is not null)
        {
            return shapeError;
        }

        if (values.Count > 0 && elements.Count > 0 && values.Count != elements.Count)
        {
            return $"'{name}' and '_{name}' have different lengths";
        }

        for (var i = 0; i < Math.Max(values.Count, elements.Count); i++)
        {
            var item = i < values.Count ? values[i] : null;
            var itemElement = i < elements.Count ? elements[i] : null;
            if (item is null && itemElement is null)
            {
                return $"'{name}' has an item with neither a value nor '_{name}'";
            }

            if (item is not null && (!PrimitiveText.HasJsonKind(type, item) || !PrimitiveText.IsLexicallyValid(type, (JsonValue)item)))
            {
                return $"'{name}' expects a valid JSON {type} value";
            }

            JsonObject? canonical = null;
            if (itemElement is not null)
            {
                if (itemElement is not JsonObject elementObject)
                {
                    return $"'_{name}' expects an object";
                }

                if (ImportPrimitiveElement(elementObject, into, origin, out canonical) is { } elementError)
                {
                    return $"'_{name}' does not fit the Element schema: {elementError}";
                }
            }

            // Metadata without id or extension canonicalizes to nothing: with no scalar either, the item has no content
            // and is not attached, as the emitter would drop it (an empty import is then a value without content).
            if (item is null && canonical is null)
            {
                continue;
            }

            var child = into.CreateDetachedChild(element, type);
            if (item is JsonValue scalar)
            {
                child.SetValue((JsonValue)scalar.DeepClone(), origin);
            }

            if (canonical is not null)
            {
                child.PrimitiveElement = (canonical, origin);
            }
            child.PopulationOrigin = origin;
            into.Attach(child);
        }

        return null;
    }

    /// <summary>Lists the items of a key: the array items of a repeating element, otherwise the single value (none when the key is absent).</summary>
    private static string? ItemsOf(FhirElement element, string key, JsonNode? value, out IReadOnlyList<JsonNode?> items)
    {
        items = [];
        if (value is null)
        {
            return null;
        }

        if (element.IsCollection != value is JsonArray)
        {
            return element.IsCollection ? $"'{key}' repeats, so it expects an array" : $"'{key}' does not repeat, so it expects a single value";
        }

        items = value is JsonArray array ? [.. array] : [value];
        return null;
    }
}
