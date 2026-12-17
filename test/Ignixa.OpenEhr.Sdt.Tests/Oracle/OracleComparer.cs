// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// Compares this generator's web template with the EHRbase capture of the same OPT as JSON structure and lists every
/// difference. Nothing is skipped: member order inside an object is not significant, everything else is.
/// </summary>
/// <remarks>
/// <para>
/// Nodes are aligned by RM type and <c>aqlPath</c>, never by id. Both name predicate forms are read
/// (<see cref="OraclePath"/>). A first pass pairs nodes whose paths are equal in canonical form; a second pass pairs a
/// remaining node of ours with an EHRbase node whose path adds name predicates where ours has none (EHRbase writes one
/// for every node whose name the template fixes). Collapsed and choice nodes need no special case: both sides write the
/// value node of a collapsed element at the element path plus <c>/value</c> with the value's RM type, and each choice
/// child with its own RM type, so the key tells them apart. Nodes with an equal key pair in document order.
/// </para>
/// <para>
/// For an aligned pair: every member except <c>children</c> is compared; <c>inputs</c> are matched by suffix and
/// <c>list</c> items by value (a difference in their relative order is <c>#order</c>); the entries of the maps
/// (<c>localizedNames</c>, <c>termBindings</c>...) are keys; other arrays compare whole. The
/// parents must be aligned with each other (<c>#parent</c>), and the aligned children must be in the same relative
/// order (<c>#children-order</c>, values are our ids). A node without a partner is <c>#node</c>.
/// </para>
/// </remarks>
internal static class OracleComparer
{
    private static readonly OracleMember NodeMember = OracleMember.Root.Property("#node");
    private static readonly OracleMember ParentMember = OracleMember.Root.Property("#parent");
    private static readonly OracleMember ChildrenOrderMember = OracleMember.Root.Property("#children-order");

    // Objects keyed by language, terminology or annotation key: their entries are member keys, such as localizedNames[en].
    private static readonly HashSet<string> Maps = new(StringComparer.Ordinal) { "localizedNames", "localizedDescriptions", "localizedLabels", "termBindings", "annotations" };

    public static IReadOnlyList<OracleDifference> Compare(OracleCase oracleCase)
    {
        var differences = new List<OracleDifference>();
        CompareObjects(new Context(oracleCase, null, null, differences), OracleMember.Root, WithoutMember(oracleCase.Ours, "tree"), WithoutMember(oracleCase.Oracle, "tree"));

        var ours = OracleTreeNode.Flatten(oracleCase.Ours["tree"]!.AsObject());
        var oracle = OracleTreeNode.Flatten(oracleCase.Oracle["tree"]!.AsObject());
        Align(ours, oracle);
        foreach (var node in ours)
        {
            if (node.Partner is not { } partner)
            {
                differences.Add(new OracleDifference(oracleCase, node, null, NodeMember, OracleChange.OursOnly, node.Id, null));
                continue;
            }

            var context = new Context(oracleCase, node, partner, differences);
            if (node.Parent?.Partner != partner.Parent)
            {
                context.Add(ParentMember, OracleChange.Differs, node.Parent?.AqlPath, partner.Parent?.AqlPath);
            }

            CompareObjects(context, OracleMember.Root, WithoutMember(node.Json, "children"), WithoutMember(partner.Json, "children"));
            CompareChildOrder(context, node, partner);
        }

        differences.AddRange(oracle
            .Where(node => node.Partner is null)
            .Select(node => new OracleDifference(oracleCase, null, node, NodeMember, OracleChange.OracleOnly, null, node.Id)));
        return differences;
    }

    private static void Align(IReadOnlyList<OracleTreeNode> ours, IReadOnlyList<OracleTreeNode> oracle)
    {
        var candidates = oracle.ToLookup(node => (node.RmType, node.Path.WithoutNames));
        Pair(ours, candidates, (our, their) => our.Path.Canonical == their.Path.Canonical);
        Pair(ours, candidates, (our, their) => our.Path.IsNarrowedBy(their.Path));
    }

    private static void Pair(IReadOnlyList<OracleTreeNode> ours, ILookup<(string, string), OracleTreeNode> candidates, Func<OracleTreeNode, OracleTreeNode, bool> matches)
    {
        foreach (var node in ours.Where(node => node.Partner is null))
        {
            var partner = candidates[(node.RmType, node.Path.WithoutNames)].FirstOrDefault(candidate => candidate.Partner is null && matches(node, candidate));
            if (partner is not null)
            {
                node.Partner = partner;
                partner.Partner = node;
            }
        }
    }

    private static void CompareChildOrder(Context context, OracleTreeNode node, OracleTreeNode partner)
    {
        var ourOrder = node.Children.Where(child => child.Partner?.Parent == partner).ToArray();
        var oracleOrder = partner.Children.Where(child => child.Partner?.Parent == node).Select(child => child.Partner!).ToArray();
        if (!ourOrder.SequenceEqual(oracleOrder))
        {
            context.Add(ChildrenOrderMember, OracleChange.Differs, Ids(ourOrder), Ids(oracleOrder));
        }

        static JsonArray Ids(IEnumerable<OracleTreeNode> nodes) => [.. nodes.Select(child => JsonValue.Create(child.Id))];
    }

    private static void CompareObjects(Context context, OracleMember member, JsonObject ours, JsonObject oracle, bool isMap = false)
    {
        foreach (var (name, value) in ours)
        {
            var entry = isMap ? member.Key(name) : member.Property(name);
            if (oracle.TryGetPropertyValue(name, out var other))
            {
                CompareValues(context, entry, name, value, other);
            }
            else
            {
                context.Add(entry, OracleChange.OursOnly, value, null);
            }
        }

        foreach (var (name, value) in oracle.Where(property => !ours.ContainsKey(property.Key)))
        {
            context.Add(isMap ? member.Key(name) : member.Property(name), OracleChange.OracleOnly, null, value);
        }
    }

    private static void CompareValues(Context context, OracleMember member, string name, JsonNode? ours, JsonNode? oracle)
    {
        switch (ours, oracle)
        {
            case (JsonObject ourObject, JsonObject oracleObject):
                CompareObjects(context, member, ourObject, oracleObject, Maps.Contains(name));
                break;
            case (JsonArray ourArray, JsonArray oracleArray) when ArrayKey(name) is { } key
                && TryKey(ourArray, key, out var ourItems) && TryKey(oracleArray, key, out var oracleItems):
                CompareKeyed(context, member, ourItems, oracleItems);
                break;
            default:
                if (!JsonNode.DeepEquals(ours, oracle))
                {
                    context.Add(member, OracleChange.Differs, ours, oracle);
                }

                break;
        }
    }

    private static void CompareKeyed(Context context, OracleMember member, List<(string Key, JsonObject Item)> ours, List<(string Key, JsonObject Item)> oracle)
    {
        var oracleByKey = oracle.ToDictionary(entry => entry.Key, entry => entry.Item, StringComparer.Ordinal);
        var ourKeys = ours.Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var (key, item) in ours)
        {
            if (oracleByKey.TryGetValue(key, out var other))
            {
                CompareObjects(context, member.Key(key), item, other);
            }
            else
            {
                context.Add(member.Key(key), OracleChange.OursOnly, item, null);
            }
        }

        foreach (var (key, item) in oracle.Where(entry => !ourKeys.Contains(entry.Key)))
        {
            context.Add(member.Key(key), OracleChange.OracleOnly, null, item);
        }

        var ourOrder = ours.Select(entry => entry.Key).Where(oracleByKey.ContainsKey).ToArray();
        var oracleOrder = oracle.Select(entry => entry.Key).Where(ourKeys.Contains).ToArray();
        if (!ourOrder.SequenceEqual(oracleOrder, StringComparer.Ordinal))
        {
            context.Add(member.Property("#order"), OracleChange.Differs, Keys(ourOrder), Keys(oracleOrder));
        }

        static JsonArray Keys(IEnumerable<string> keys) => [.. keys.Select(key => JsonValue.Create(key))];
    }

    private static string? ArrayKey(string name) => name switch
    {
        "inputs" => "suffix",
        "list" => "value",
        _ => null,
    };

    // Keys the items of an array of objects by a member ("" when absent); false when an item is not an object or a key repeats.
    private static bool TryKey(JsonArray array, string keyMember, out List<(string Key, JsonObject Item)> items)
    {
        items = [];
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in array)
        {
            if (element is not JsonObject item)
            {
                return false;
            }

            var key = item[keyMember] switch
            {
                null => string.Empty,
                JsonValue value when value.TryGetValue<string>(out var text) => text,
                var other => other.ToJsonString(),
            };
            if (!keys.Add(key))
            {
                return false;
            }

            items.Add((key, item));
        }

        return true;
    }

    private static JsonObject WithoutMember(JsonObject json, string excluded) =>
        new(json.Where(property => property.Key != excluded).Select(property => KeyValuePair.Create(property.Key, property.Value?.DeepClone())));

    private sealed record Context(OracleCase Case, OracleTreeNode? OurNode, OracleTreeNode? OracleNode, List<OracleDifference> Differences)
    {
        public void Add(OracleMember member, OracleChange change, JsonNode? ours, JsonNode? oracle) =>
            Differences.Add(new OracleDifference(Case, OurNode, OracleNode, member, change, ours?.DeepClone(), oracle?.DeepClone()));
    }
}
