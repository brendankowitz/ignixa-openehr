// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Types mappings recursively (<c>followedBy</c> and <c>reference</c> subtrees) and their manual items.
/// Mapping keys themselves are constrained by the schema; manual items, <c>with.type</c>, directions
/// and extension markers are validated here because the pinned schema leaves them open.
/// </summary>
internal sealed class MappingMapper(IssueCollector issues, JsonFieldReader fields, ConditionMapper conditions)
{
    private static readonly HashSet<string> ManualKeys = new(StringComparer.Ordinal)
    {
        "name", "fhir", "openehr", "fhirCondition", "openehrCondition", "value", "unidirectional",
    };

    private static readonly HashSet<string> ManualEntryKeys = new(StringComparer.Ordinal) { "path", "value" };

    /// <summary>Types a mappings list whose items all sit at <paramref name="placement"/>.</summary>
    public IReadOnlyList<Mapping> MapList(JsonArray? array, string pointer, MappingPlacement placement)
    {
        if (array is null)
        {
            return [];
        }

        var mappings = new List<Mapping>(array.Count);
        for (var i = 0; i < array.Count; i++)
        {
            var itemPointer = JsonPointerText.Append(pointer, i);
            if (array[i] is not JsonObject obj)
            {
                issues.Fatal(FhirConnectIssueCodes.InvalidValue, itemPointer, "a mapping must be a YAML mapping");
            }
            else if (Map(obj, itemPointer, placement) is { } mapping)
            {
                mappings.Add(mapping);
            }
        }

        return mappings;
    }

    public WithClause MapWith(JsonObject? with, string pointer) =>
        with is null
            ? new WithClause(null, null, null)
            : new WithClause(fields.String(with, pointer, "fhir"), fields.String(with, pointer, "openehr"), fields.String(with, pointer, "value"));

    public MappingDirection? Direction(JsonObject obj, string pointer, string key)
    {
        var text = fields.String(obj, pointer, key);
        if (text is null)
        {
            return null;
        }

        if (ModelTerms.TryDirection(text, out var direction))
        {
            return direction;
        }

        issues.Fatal(
            FhirConnectIssueCodes.InvalidValue,
            JsonPointerText.Append(pointer, key),
            $"unknown direction '{MessageText.Excerpt(text)}'; expected fhir->openehr or openehr->fhir");
        return null;
    }

    private Mapping? Map(JsonObject obj, string pointer, MappingPlacement placement)
    {
        var name = fields.String(obj, pointer, "name", required: true);
        var withPointer = JsonPointerText.Append(pointer, "with");
        var with = fields.Object(obj, pointer, "with");
        var type = MapType(obj, pointer, with, withPointer);
        var extension = MapExtension(obj, pointer, placement);
        var appendTo = MapAppendTo(obj, pointer, placement);
        var unidirectional = Direction(obj, pointer, "unidirectional");
        var manual = MapManualItems(fields.Array(obj, pointer, "manual"), JsonPointerText.Append(pointer, "manual"));
        var fhirCondition = conditions.Map(obj, pointer, "fhirCondition");
        var openEhrCondition = conditions.Map(obj, pointer, "openehrCondition");
        var followedBy = MapNested(obj, pointer, "followedBy");
        var reference = MapReference(obj, pointer);
        var slotArchetype = fields.String(obj, pointer, "slotArchetype");
        var slotContext = fields.String(obj, pointer, "slotContext");

        return name is null
            ? null
            : new Mapping(
                name,
                type,
                extension,
                appendTo,
                MapWith(with, withPointer),
                unidirectional,
                manual,
                fhirCondition,
                openEhrCondition,
                followedBy,
                reference,
                slotArchetype,
                slotContext,
                issues.Locate(pointer));
    }

    /// <summary>The mapping type comes from <c>type</c> or <c>with.type</c>; when both are given they must name the same type.</summary>
    private MappingType? MapType(JsonObject obj, string pointer, JsonObject? with, string withPointer)
    {
        var fromMapping = ParseType(obj, pointer);
        var fromWith = with is null ? null : ParseType(with, withPointer);
        if (fromMapping is not null && fromWith is not null && fromMapping != fromWith)
        {
            issues.Fatal(
                FhirConnectIssueCodes.InvalidValue,
                JsonPointerText.Append(withPointer, "type"),
                $"with.type {fromWith.Value.ToString().ToUpperInvariant()} disagrees with the mapping type {fromMapping.Value.ToString().ToUpperInvariant()}");
        }

        return fromMapping ?? fromWith;
    }

    private MappingType? ParseType(JsonObject obj, string pointer)
    {
        // The parse is case-insensitive for with.type, which the pinned schema leaves free. The mapping-level
        // 'type' is schema-authoritative: the schema's uppercase enum has already rejected any other spelling.
        var text = fields.String(obj, pointer, "type");
        if (text is null)
        {
            return null;
        }

        if (ModelTerms.TryMappingType(text, out var type))
        {
            return type;
        }

        issues.Fatal(FhirConnectIssueCodes.InvalidValue, JsonPointerText.Append(pointer, "type"), $"unknown mapping type '{MessageText.Excerpt(text)}'");
        return null;
    }

    /// <summary>
    /// Extension methods act on top-level mappings of an extension file. Elsewhere an <c>add</c> marker is a tolerated
    /// legacy of mapping-lib models: kept on a model's top-level mapping (where it has no effect) and dropped with a
    /// warning when nested. <c>append</c>/<c>overwrite</c> cannot act there and are rejected.
    /// </summary>
    private ExtensionMethod? MapExtension(JsonObject obj, string pointer, MappingPlacement placement)
    {
        var text = fields.String(obj, pointer, "extension");
        if (text is null)
        {
            return null;
        }

        var extensionPointer = JsonPointerText.Append(pointer, "extension");
        if (!ModelTerms.TryExtensionMethod(text, out var method))
        {
            issues.Fatal(FhirConnectIssueCodes.InvalidValue, extensionPointer, $"unknown extension method '{MessageText.Excerpt(text)}'; expected add, append or overwrite");
            return null;
        }

        if (placement == MappingPlacement.ExtensionTopLevel || (placement == MappingPlacement.ModelTopLevel && method == ExtensionMethod.Add))
        {
            return method;
        }

        if (method == ExtensionMethod.Add)
        {
            issues.Warning(FhirConnectIssueCodes.InvalidValue, extensionPointer, "the 'extension: add' marker on a nested mapping is ignored");
        }
        else
        {
            var where = placement == MappingPlacement.Nested ? "a top-level mapping" : "a mapping of an extension file";
            issues.Fatal(FhirConnectIssueCodes.InvalidValue, extensionPointer, $"the '{text}' extension method is only valid on {where}");
        }

        return null;
    }

    /// <summary>
    /// <c>appendTo</c> acts only on a top-level mapping of an extension file (whose method the extension rules check);
    /// anywhere else no append can run, so it is rejected rather than kept and ignored.
    /// </summary>
    private string? MapAppendTo(JsonObject obj, string pointer, MappingPlacement placement)
    {
        var appendTo = fields.String(obj, pointer, "appendTo");
        if (appendTo is not null && placement != MappingPlacement.ExtensionTopLevel)
        {
            issues.Fatal(FhirConnectIssueCodes.InvalidValue, JsonPointerText.Append(pointer, "appendTo"), "'appendTo' is only valid on a top-level mapping of an extension file");
            return null;
        }

        return appendTo;
    }

    private IReadOnlyList<Mapping> MapNested(JsonObject obj, string pointer, string key)
    {
        var container = fields.Object(obj, pointer, key);
        if (container is null)
        {
            return [];
        }

        var containerPointer = JsonPointerText.Append(pointer, key);
        return MapList(fields.Array(container, containerPointer, "mappings", required: true), JsonPointerText.Append(containerPointer, "mappings"), MappingPlacement.Nested);
    }

    private ReferenceMapping? MapReference(JsonObject obj, string pointer)
    {
        var reference = fields.Object(obj, pointer, "reference");
        if (reference is null)
        {
            return null;
        }

        var referencePointer = JsonPointerText.Append(pointer, "reference");
        var resourceType = fields.String(reference, referencePointer, "resourceType", required: true);
        var mappings = MapNested(obj, pointer, "reference");
        return resourceType is null ? null : new ReferenceMapping(resourceType, mappings);
    }

    private IReadOnlyList<ManualMapping> MapManualItems(JsonArray? array, string pointer)
    {
        if (array is null)
        {
            return [];
        }

        var items = new List<ManualMapping>(array.Count);
        for (var i = 0; i < array.Count; i++)
        {
            var itemPointer = JsonPointerText.Append(pointer, i);
            if (array[i] is not JsonObject obj)
            {
                issues.Fatal(FhirConnectIssueCodes.InvalidValue, itemPointer, "a manual item must be a YAML mapping");
            }
            else if (MapManual(obj, itemPointer) is { } item)
            {
                items.Add(item);
            }
        }

        return items;
    }

    private ManualMapping? MapManual(JsonObject obj, string pointer)
    {
        // 'link' is a rejected feature, reported by the feature check rather than as an unknown key.
        fields.RejectUnknownKeys(obj, pointer, ManualKeys, tolerated: FhirConnectFeatures.Link);
        var name = fields.String(obj, pointer, "name", required: true);
        var fhir = MapEntries(obj, pointer, "fhir");
        var openEhr = MapEntries(obj, pointer, "openehr");
        var fhirCondition = conditions.Map(obj, pointer, "fhirCondition");
        var openEhrCondition = conditions.Map(obj, pointer, "openehrCondition");
        var value = fields.ScalarText(obj, pointer, "value");
        var unidirectional = Direction(obj, pointer, "unidirectional");

        return name is null
            ? null
            : new ManualMapping(name, fhir, openEhr, fhirCondition, openEhrCondition, value, unidirectional, issues.Locate(pointer));
    }

    /// <summary>Reads manual <c>fhir</c>/<c>openehr</c> entries: a list of path/value pairs, or one pair written as a mapping.</summary>
    private IReadOnlyList<ManualEntry> MapEntries(JsonObject obj, string pointer, string key)
    {
        var entriesPointer = JsonPointerText.Append(pointer, key);
        switch (obj[key])
        {
            case null:
                return [];
            case JsonObject single:
                return MapEntry(single, entriesPointer) is { } entry ? [entry] : [];
            case JsonArray array:
                var entries = new List<ManualEntry>(array.Count);
                for (var i = 0; i < array.Count; i++)
                {
                    var entryPointer = JsonPointerText.Append(entriesPointer, i);
                    if (array[i] is not JsonObject item)
                    {
                        issues.Fatal(FhirConnectIssueCodes.InvalidValue, entryPointer, "a manual entry must be a mapping with 'path' and 'value'");
                    }
                    else if (MapEntry(item, entryPointer) is { } listed)
                    {
                        entries.Add(listed);
                    }
                }

                return entries;
            default:
                issues.Fatal(FhirConnectIssueCodes.InvalidValue, entriesPointer, $"'{key}' must be a list of entries with 'path' and 'value'");
                return [];
        }
    }

    private ManualEntry? MapEntry(JsonObject obj, string pointer)
    {
        fields.RejectUnknownKeys(obj, pointer, ManualEntryKeys);

        // Manual entries are not covered by the pinned schema; any JSON scalar is accepted and kept as its text.
        // An explicit null is not the same as an absent key: a null value is kept as null, a null path is invalid.
        string? path = null;
        if (obj.TryGetPropertyValue("path", out var pathNode) && pathNode is null)
        {
            issues.Fatal(FhirConnectIssueCodes.InvalidValue, JsonPointerText.Append(pointer, "path"), "path must not be null");
        }
        else
        {
            path = fields.ScalarText(obj, pointer, "path", required: true);
        }

        var hasValue = obj.ContainsKey("value");
        if (!hasValue)
        {
            issues.Fatal(FhirConnectIssueCodes.MissingKey, pointer, "missing required key 'value'");
        }

        var value = fields.ScalarText(obj, pointer, "value");
        return path is null || !hasValue ? null : new ManualEntry(path, value);
    }
}
