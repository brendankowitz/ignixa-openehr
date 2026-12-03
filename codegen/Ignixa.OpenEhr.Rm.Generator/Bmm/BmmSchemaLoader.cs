// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;

namespace Ignixa.OpenEhr.Rm.Generator.Bmm;

/// <summary>
/// Reads BMM 2.x persisted JSON (<c>&lt;schema id&gt;.bmm.json</c>) from a folder, resolving
/// <c>includes</c> by schema id from the same folder. Included schemas load first, so the including
/// schema's <c>primitive_types</c> and <c>class_definitions</c> replace same-named entries.
/// </summary>
/// <remarks>
/// Unknown property or type kinds fail the load: silently skipping one would drop RM attributes.
/// BMM <c>documentation</c> prose is deliberately not read: it is upstream Apache-2.0 text, and the
/// generated files carry only the repository's MIT header, so they record facts only.
/// </remarks>
internal static class BmmSchemaLoader
{
    public static BmmSchema Load(string directory, string rootSchemaId)
    {
        var classes = new Dictionary<string, BmmClass>(StringComparer.Ordinal);
        LoadInto(directory, rootSchemaId, classes, new HashSet<string>(StringComparer.Ordinal));
        return new BmmSchema(rootSchemaId, classes);
    }

    private static void LoadInto(string directory, string schemaId, Dictionary<string, BmmClass> classes, HashSet<string> loading)
    {
        if (!loading.Add(schemaId))
        {
            throw new InvalidDataException($"BMM include cycle through schema '{schemaId}'.");
        }

        var path = Path.Combine(directory, schemaId + ".bmm.json");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"BMM schema '{schemaId}' was not found; expected {path}.", path);
        }

        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        if (root.TryGetProperty("includes", out var includes))
        {
            foreach (var include in includes.EnumerateObject())
            {
                LoadInto(directory, RequiredString(include.Value, "id", schemaId), classes, loading);
            }
        }

        var packages = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("packages", out var rootPackages))
        {
            MapPackages(rootPackages, parent: null, packages);
        }

        AddClasses(root, "primitive_types", schemaId, isPrimitive: true, packages, classes);
        AddClasses(root, "class_definitions", schemaId, isPrimitive: false, packages, classes);
        loading.Remove(schemaId);
    }

    private static void AddClasses(
        JsonElement root,
        string section,
        string schemaId,
        bool isPrimitive,
        Dictionary<string, string> packages,
        Dictionary<string, BmmClass> classes)
    {
        if (!root.TryGetProperty(section, out var definitions))
        {
            return;
        }

        foreach (var definition in definitions.EnumerateObject())
        {
            classes[definition.Name] = ParseClass(definition.Name, definition.Value, schemaId, isPrimitive, packages.GetValueOrDefault(definition.Name));
        }
    }

    private static void MapPackages(JsonElement packages, string? parent, Dictionary<string, string> classToPackage)
    {
        foreach (var package in packages.EnumerateObject())
        {
            var name = RequiredString(package.Value, "name", package.Name);
            var qualified = parent is null ? name : parent + "." + name;
            if (package.Value.TryGetProperty("classes", out var packageClasses))
            {
                foreach (var className in packageClasses.EnumerateArray())
                {
                    classToPackage[className.GetString()!] = qualified;
                }
            }

            if (package.Value.TryGetProperty("packages", out var children))
            {
                MapPackages(children, qualified, classToPackage);
            }
        }
    }

    private static BmmClass ParseClass(string name, JsonElement json, string schemaId, bool isPrimitive, string? package)
    {
        var ancestors = json.TryGetProperty("ancestors", out var ancestorsJson)
            ? ancestorsJson.EnumerateArray().Select(a => a.GetString()!).ToList()
            : [];

        var genericParameters = json.TryGetProperty("generic_parameter_defs", out var parametersJson)
            ? parametersJson.EnumerateObject().Select(p => ParseGenericParameter(p.Value)).ToList()
            : [];

        var properties = json.TryGetProperty("properties", out var propertiesJson)
            ? propertiesJson.EnumerateObject().Select(p => ParseProperty(name, p.Value)).ToList()
            : [];

        var functionTypeNames = new SortedSet<string>(StringComparer.Ordinal);
        if (json.TryGetProperty("functions", out var functions))
        {
            CollectTypeNames(functions, functionTypeNames);
        }

        return new BmmClass(
            name,
            schemaId,
            package,
            json.TryGetProperty("is_abstract", out var isAbstract) && isAbstract.GetBoolean(),
            isPrimitive,
            ancestors,
            genericParameters,
            properties,
            [.. functionTypeNames],
            ParseEnumeration(name, json));
    }

    private static BmmEnumeration? ParseEnumeration(string className, JsonElement json)
    {
        var kind = OptionalString(json, "_type");
        var isInteger = kind == "P_BMM_ENUMERATION_INTEGER";
        if (!isInteger && kind != "P_BMM_ENUMERATION_STRING")
        {
            return null;
        }

        var names = json.GetProperty("item_names").EnumerateArray().Select(n => n.GetString()!).ToList();
        List<string> values = json.TryGetProperty("item_values", out var itemValues)
            ? [.. itemValues.EnumerateArray().Select(v => isInteger ? v.GetInt32().ToString(CultureInfo.InvariantCulture) : v.GetString()!)]
            : [.. names.Select((name, index) => isInteger ? index.ToString(CultureInfo.InvariantCulture) : name)];
        return values.Count == names.Count
            ? new BmmEnumeration(isInteger, [.. names.Zip(values, (name, value) => new BmmEnumerationItem(name, value))])
            : throw new InvalidDataException($"Enumeration {className} has {names.Count} item_names but {values.Count} item_values.");
    }

    private static BmmGenericParameter ParseGenericParameter(JsonElement json)
    {
        var conformsTo = OptionalString(json, "conforms_to_type");
        return new BmmGenericParameter(RequiredString(json, "name", "generic parameter"), conformsTo is "Any" ? null : conformsTo);
    }

    private static BmmProperty ParseProperty(string className, JsonElement json)
    {
        var name = RequiredString(json, "name", className);
        var location = $"{className}.{name}";
        var kind = RequiredString(json, "_type", location);
        BmmType type = kind switch
        {
            "P_BMM_SINGLE_PROPERTY" or "P_BMM_SINGLE_PROPERTY_OPEN" => BmmNamedType.Simple(RequiredString(json, "type", location)),
            "P_BMM_GENERIC_PROPERTY" => ParseGenericType(json.GetProperty("type_def"), location),
            "P_BMM_CONTAINER_PROPERTY" => ParseContainerType(json.GetProperty("type_def"), location),
            _ => throw new InvalidDataException($"Unsupported BMM property kind '{kind}' at {location}."),
        };

        return new BmmProperty(
            name,
            type,
            json.TryGetProperty("is_mandatory", out var mandatory) && mandatory.GetBoolean(),
            json.TryGetProperty("cardinality", out var cardinality) ? ParseCardinality(cardinality) : null);
    }

    private static BmmCardinality ParseCardinality(JsonElement json)
    {
        var lower = json.TryGetProperty("lower", out var lowerJson) ? lowerJson.GetInt32() : 0;
        var unbounded = json.TryGetProperty("upper_unbounded", out var unboundedJson) && unboundedJson.GetBoolean();
        int? upper = !unbounded && json.TryGetProperty("upper", out var upperJson) ? upperJson.GetInt32() : null;
        return new BmmCardinality(lower, upper);
    }

    private static BmmType ParseTypeDefinition(JsonElement json, string location)
    {
        var kind = RequiredString(json, "_type", location);
        return kind switch
        {
            "P_BMM_SIMPLE_TYPE" or "P_BMM_SIMPLE_TYPE_OPEN" or "P_BMM_OPEN_TYPE" => BmmNamedType.Simple(RequiredString(json, "type", location)),
            "P_BMM_GENERIC_TYPE" => ParseGenericType(json, location),
            "P_BMM_CONTAINER_TYPE" => ParseContainerType(json, location),
            _ => throw new InvalidDataException($"Unsupported BMM type kind '{kind}' at {location}."),
        };
    }

    private static BmmType ParseGenericType(JsonElement json, string location)
    {
        var root = RequiredString(json, "root_type", location);
        List<BmmType> arguments;
        if (json.TryGetProperty("generic_parameters", out var parameters))
        {
            arguments = [.. parameters.EnumerateArray().Select(p => BmmNamedType.Simple(p.GetString()!))];
        }
        else if (json.TryGetProperty("generic_parameter_defs", out var parameterDefinitions))
        {
            arguments = [.. parameterDefinitions.EnumerateObject().Select(p => ParseTypeDefinition(p.Value, location))];
        }
        else
        {
            throw new InvalidDataException($"Generic type '{root}' at {location} has no generic parameters.");
        }

        return root switch
        {
            BmmContainerType.Hash when arguments.Count == 2 => new BmmContainerType(root, arguments[0], arguments[1]),
            _ when BmmContainerType.IsContainerName(root) && root != BmmContainerType.Hash && arguments.Count == 1 =>
                new BmmContainerType(root, null, arguments[0]),
            _ when BmmContainerType.IsContainerName(root) =>
                throw new InvalidDataException($"Container '{root}' at {location} has {arguments.Count} generic arguments."),
            _ => new BmmNamedType(root, arguments),
        };
    }

    private static BmmContainerType ParseContainerType(JsonElement json, string location)
    {
        var container = RequiredString(json, "container_type", location);
        if (container == BmmContainerType.Hash || !BmmContainerType.IsContainerName(container))
        {
            throw new InvalidDataException($"Unsupported container type '{container}' at {location}.");
        }

        BmmType element = json.TryGetProperty("type", out var simple)
            ? BmmNamedType.Simple(simple.GetString()!)
            : ParseTypeDefinition(json.GetProperty("type_def"), location);
        return new BmmContainerType(container, null, element);
    }

    /// <summary>Collects every type name in a function signature subtree (parameters and results).</summary>
    private static void CollectTypeNames(JsonElement json, SortedSet<string> names)
    {
        switch (json.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in json.EnumerateObject())
                {
                    if (property.Name is "type" or "root_type" or "container_type" or "conforms_to_type"
                        && property.Value.ValueKind == JsonValueKind.String)
                    {
                        names.Add(property.Value.GetString()!);
                    }
                    else if (property.Name == "generic_parameters" && property.Value.ValueKind == JsonValueKind.Array)
                    {
                        names.UnionWith(property.Value.EnumerateArray().Select(p => p.GetString()!));
                    }
                    else
                    {
                        CollectTypeNames(property.Value, names);
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in json.EnumerateArray())
                {
                    CollectTypeNames(item, names);
                }

                break;
        }
    }

    private static string RequiredString(JsonElement json, string property, string location) =>
        json.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new InvalidDataException($"BMM element at {location} has no string '{property}'.");

    private static string? OptionalString(JsonElement json, string property) =>
        json.TryGetProperty(property, out var value) ? value.GetString() : null;
}
