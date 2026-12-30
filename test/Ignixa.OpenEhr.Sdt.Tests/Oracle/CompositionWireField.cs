// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// One field of a captured wire document: its key as the equivalent FLAT key with every occurrence index removed (so
/// FLAT <c>a/b:0/c|code</c> and STRUCTURED <c>{"a":{"b":[{"c":[{"|code":…}]}]}}</c> are both <c>a/b/c|code</c>), and
/// its scalar (or <c>|raw</c> object) value. The predicates use fields to check what the wire actually carried.
/// </summary>
internal sealed partial record CompositionWireField(string Key, JsonNode? Value)
{
    /// <summary>Gets the scalar value as a string when it is a JSON string, otherwise <see langword="null"/>.</summary>
    public string? Text => Value is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    /// <summary>Lists the fields of a FLAT or STRUCTURED document in document order.</summary>
    public static IReadOnlyList<CompositionWireField> Of(JsonNode wire, CompositionOracleFormat format)
    {
        var fields = new List<CompositionWireField>();
        if (format == CompositionOracleFormat.Flat)
        {
            fields.AddRange(wire.AsObject().Select(property => new CompositionWireField(Unindexed(property.Key), property.Value)));
        }
        else
        {
            Collect(wire, null, fields);
        }

        return fields;
    }

    private static void Collect(JsonNode? node, string? key, List<CompositionWireField> fields)
    {
        switch (node)
        {
            case JsonObject obj when key is null || !key.EndsWith("|raw", StringComparison.Ordinal):
                foreach (var (name, value) in obj)
                {
                    string child = key is null ? name : name.StartsWith('|', StringComparison.Ordinal) ? key + name : key + "/" + name;
                    Collect(value, Unindexed(child), fields);
                }

                break;
            case JsonArray array:
                foreach (JsonNode? item in array)
                {
                    Collect(item, key, fields);
                }

                break;
            default:
                fields.Add(new CompositionWireField(key ?? string.Empty, node));
                break;
        }
    }

    private static string Unindexed(string key) => Index().Replace(key, string.Empty);

    [GeneratedRegex(":[0-9]+")]
    private static partial Regex Index();
}
