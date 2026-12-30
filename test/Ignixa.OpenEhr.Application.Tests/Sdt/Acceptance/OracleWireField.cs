// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Application.Sdt;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// One field of a posted FLAT or STRUCTURED fixture: its key as the equivalent FLAT key with every occurrence index
/// removed (so FLAT <c>a/b:0/c|code</c> and STRUCTURED <c>{"a":{"b":[{"c":[{"|code":…}]}]}}</c> are both
/// <c>a/b/c|code</c>), and its string value, if it has one. The divergence predicates use fields to check what the wire
/// carried. Restated from <c>CompositionWireField</c> in Ignixa.OpenEhr.Sdt.Tests.
/// </summary>
public sealed partial record OracleWireField(string Key, string? Text)
{
    /// <summary>Lists the fields of a FLAT or STRUCTURED document in document order.</summary>
    public static IReadOnlyList<OracleWireField> Of(JsonNode wire, SdtShape shape)
    {
        var fields = new List<OracleWireField>();
        if (shape == SdtShape.Flat)
        {
            fields.AddRange(wire.AsObject().Select(property => new OracleWireField(Unindexed(property.Key), TextOf(property.Value))));
        }
        else
        {
            Collect(wire, null, fields);
        }

        return fields;
    }

    private static void Collect(JsonNode? node, string? key, List<OracleWireField> fields)
    {
        switch (node)
        {
            case JsonObject obj when key is null || !key.EndsWith("|raw", StringComparison.Ordinal):
                foreach ((string name, JsonNode? value) in obj)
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
                fields.Add(new OracleWireField(key ?? string.Empty, TextOf(node)));
                break;
        }
    }

    private static string? TextOf(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static string Unindexed(string key) => Index().Replace(key, string.Empty);

    [GeneratedRegex(":[0-9]+")]
    private static partial Regex Index();
}
