// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// Diffs two canonical JSON compositions as typed canonical JSON: each is read as an RM COMPOSITION and serialized by
/// <see cref="OpenEhrJson"/> (EHRbase's normalized placeholder uids stay strings), then compared member by member. List
/// items are aligned by archetype node id and name with an occurrence ordinal among equal keys, other items by position,
/// so a missing or extra item is its own difference; aligned items in another order give an
/// <see cref="CanonicalChange.Order"/> difference on the list. Restated from the Sdt oracle tests' comparer
/// (<c>CompositionOracleComparer.Diff</c> in Ignixa.OpenEhr.Sdt.Tests), which this project cannot reference.
/// </summary>
public static class CanonicalComparer
{
    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = 512 };

    /// <summary>Reads canonical JSON text as an RM COMPOSITION and returns it serialized back as a JSON object.</summary>
    public static JsonObject Typed(string canonicalJson) =>
        JsonNode.Parse(OpenEhrJson.Serialize(OpenEhrJson.Deserialize(canonicalJson, "COMPOSITION")), documentOptions: DocumentOptions)!.AsObject();

    /// <summary>Returns a copy of <paramref name="composition"/> without its root <c>uid</c>.</summary>
    public static JsonObject WithoutRootUid(JsonObject composition)
    {
        var copy = composition.DeepClone().AsObject();
        copy.Remove("uid");
        return copy;
    }

    public static IReadOnlyList<CanonicalDifference> Diff(JsonObject ours, JsonObject oracle)
    {
        var differences = new List<CanonicalDifference>();
        Objects(ours, oracle, [], differences);
        return differences;
    }

    private static void Objects(JsonObject? ours, JsonObject? oracle, ImmutableArray<CanonicalStep> path, List<CanonicalDifference> differences)
    {
        string ownerType = (ours ?? oracle)!["_type"]?.GetValue<string>() ?? "?";
        IEnumerable<string> members = (ours ?? []).Select(member => member.Key)
            .Union((oracle ?? []).Select(member => member.Key), StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
        foreach (string member in members)
        {
            Values(ours?[member], oracle?[member], path.Add(new CanonicalStep(member, null, ownerType, ours, oracle)), differences);
        }
    }

    private static void Values(JsonNode? ours, JsonNode? oracle, ImmutableArray<CanonicalStep> path, List<CanonicalDifference> differences)
    {
        switch (ours, oracle)
        {
            case (null, null):
                return;
            case (null, _):
                differences.Add(new CanonicalDifference(path, CanonicalChange.OracleOnly, null, oracle));
                return;
            case (_, null):
                differences.Add(new CanonicalDifference(path, CanonicalChange.OursOnly, ours, null));
                return;
            case (JsonObject left, JsonObject right):
                Objects(left, right, path, differences);
                return;
            case (JsonArray left, JsonArray right):
                Lists(left, right, path, differences);
                return;
            default:
                if (!JsonNode.DeepEquals(ours, oracle))
                {
                    differences.Add(new CanonicalDifference(path, CanonicalChange.Differs, ours, oracle));
                }

                return;
        }
    }

    private static void Lists(JsonArray ours, JsonArray oracle, ImmutableArray<CanonicalStep> path, List<CanonicalDifference> differences)
    {
        var oracleByKey = Keys(oracle).Select((key, index) => (key, index)).ToDictionary(entry => entry.key, entry => entry.index);
        var matchedOracle = new HashSet<int>();
        var pairs = new List<(int Ours, int Oracle)>();
        CanonicalStep list = path[^1];
        foreach ((string key, int index) in Keys(ours).Select((key, index) => (key, index)))
        {
            ImmutableArray<CanonicalStep> item = path.SetItem(path.Length - 1, list with { Ordinal = index });
            if (oracleByKey.TryGetValue(key, out int other))
            {
                matchedOracle.Add(other);
                pairs.Add((index, other));
                Values(ours[index], oracle[other], item, differences);
            }
            else
            {
                differences.Add(new CanonicalDifference(item, CanonicalChange.OursOnly, ours[index], null));
            }
        }

        for (int index = 0; index < oracle.Count; index++)
        {
            if (!matchedOracle.Contains(index))
            {
                differences.Add(new CanonicalDifference(path.SetItem(path.Length - 1, list with { Ordinal = index }), CanonicalChange.OracleOnly, null, oracle[index]));
            }
        }

        if (pairs.Zip(pairs.Skip(1)).Any(pair => pair.First.Oracle > pair.Second.Oracle))
        {
            differences.Add(new CanonicalDifference(path, CanonicalChange.Order, null, null));
        }
    }

    // The alignment key of each item: archetype node id and name value for a locatable, nothing for any other item, each
    // followed by its occurrence ordinal among the items with the same key.
    private static string[] Keys(JsonArray items)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        return
        [
            .. items.Select(item =>
            {
                string key = item is JsonObject obj && obj["archetype_node_id"] is JsonValue nodeId
                    ? nodeId.GetValue<string>() + "\u0000" + (obj["name"]?["value"]?.GetValue<string>() ?? string.Empty)
                    : string.Empty;
                int ordinal = seen.GetValueOrDefault(key);
                seen[key] = ordinal + 1;
                return key + "\u0000" + ordinal.ToString(CultureInfo.InvariantCulture);
            }),
        ];
    }
}
