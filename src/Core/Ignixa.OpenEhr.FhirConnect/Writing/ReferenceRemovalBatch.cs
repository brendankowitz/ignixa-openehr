// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>One wave of omissions. Keep original positions until every affected parent and ancestor has been identified.</summary>
internal sealed class ReferenceRemovalBatch(BundleReferenceIntegrity? graph, ICollection<FhirConnectIssue> issues, WriteFailure reason)
{
    private const int IndividualIssueLimit = 32;
    private readonly List<Drop> _drops = [];

    public bool Any => _drops.Count != 0;

    public bool TryAdd(JsonObject reference, JsonObject root, FhirWriteOrigin origin, string path)
    {
        if (graph?.TryChargeReference(origin, path) == false)
        {
            return false;
        }

        JsonArray? nearest = null;
        var depth = 0;
        for (var parent = reference.Parent; parent != root; parent = parent!.Parent)
        {
            nearest ??= parent as JsonArray;
            depth++;
        }

        _drops.Add(new(reference, root, depth, nearest, origin, path));
        return true;
    }

    public bool Apply()
    {
        foreach (var group in _drops.GroupBy(d => d.Root))
        {
            if (!Remove(group))
            {
                return false;
            }
        }

        foreach (var group in _drops.GroupBy(d => (JsonNode?)d.Array ?? d.Reference))
        {
            if (group.Count() > IndividualIssueLimit)
            {
                var first = group.First();
                issues.Add((reason with { Message = $"{reason.Message} ({group.Count()} References omitted)" })
                    .ToIssue(FhirConnectIssueSeverity.Warning, first.Origin, first.Path));
            }
            else
            {
                foreach (var drop in group)
                {
                    issues.Add(reason.ToIssue(FhirConnectIssueSeverity.Warning, drop.Origin, drop.Path));
                }
            }
        }

        return true;
    }

    // Work deepest first: an emptied Extension or metadata object joins its siblings' pending removals
    // before their parent is visited. Node identity is a stable slot key; looking up each node's numeric
    // index in a list-backed JsonArray would itself be quadratic, even if compaction were deferred.
    private bool Remove(IGrouping<JsonObject, Drop> group)
    {
        List<Dictionary<JsonNode, HashSet<JsonNode>>> levels = [];
        foreach (var drop in group)
        {
            Schedule(drop.Reference, drop.ParentDepth);
        }

        var first = group.First();
        for (var depth = levels.Count - 1; depth >= 0; depth--)
        {
            foreach (var (parent, children) in levels[depth])
            {
                if (parent is JsonArray array)
                {
                    if (graph?.FitsReferenceBudget(first.Origin, first.Path, array.Count) == false)
                    {
                        return false;
                    }

                    if (!EmptyAfterCompaction(array, children))
                    {
                        continue;
                    }
                }
                else
                {
                    var obj = (JsonObject)parent;
                    foreach (var child in children)
                    {
                        obj.Remove(child.GetPropertyName());
                    }

                    var emptyExtension = obj.Parent is JsonArray { Parent: JsonObject } siblings
                        && siblings.GetPropertyName() is "extension" or "modifierExtension" && !LocalReferenceIntegrity.HasExtensionContent(obj);
                    if (obj.Count != 0 && !emptyExtension && !(obj.Parent == group.Key["contained"] && obj.All(p => p.Key is "id" or "resourceType")))
                    {
                        continue;
                    }
                }

                if (depth != 0)
                {
                    Schedule(parent, depth - 1);
                }
            }
        }

        return true;

        void Schedule(JsonNode node, int depth)
        {
            while (levels.Count <= depth)
            {
                levels.Add([]);
            }

            var parent = node.Parent!;
            if (!levels[depth].TryGetValue(parent, out var children))
            {
                levels[depth][parent] = children = [];
            }

            children.Add(node);
        }
    }

    private bool EmptyAfterCompaction(JsonArray array, HashSet<JsonNode> children)
    {
        if (array.Parent is JsonObject && array.GetPropertyName().StartsWith('_', StringComparison.Ordinal))
        {
            // Metadata slots correspond to positions in the primitive value array, including null placeholders.
            var empty = true;
            for (var i = 0; i < array.Count; i++)
            {
                var item = array[i];
                if (Omitted(item))
                {
                    array[i] = null;
                }
                else if (item is not null)
                {
                    empty = false;
                }
            }

            return empty;
        }

        array.RemoveAll(Omitted);
        return array.Count == 0;

        bool Omitted(JsonNode? item)
        {
            graph?.VisitArraySlot();
            return item is not null && children.Contains(item);
        }
    }

    private readonly record struct Drop(JsonObject Reference, JsonObject Root, int ParentDepth, JsonArray? Array, FhirWriteOrigin Origin, string Path);
}
