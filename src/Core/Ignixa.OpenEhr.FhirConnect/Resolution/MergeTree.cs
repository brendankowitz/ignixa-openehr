// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// A merge-local, mutable copy of a model's mapping tree. Changes grow child lists in place and names are indexed, so
/// each add, append or overwrite costs in proportion to the mappings it touches, not to the tree. <see cref="Freeze"/>
/// turns it back into immutable records, reusing every unchanged subtree of the model as it is.
/// </summary>
internal sealed class MergeTree
{
    private readonly List<MergeNode> _top = [];
    private readonly Dictionary<string, HashSet<MergeNode>> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<MergeNode>> _topByName = new(StringComparer.Ordinal);

    public MergeTree(IReadOnlyList<Mapping> mappings)
    {
        foreach (var mapping in mappings)
        {
            Add(mapping);
        }
    }

    /// <summary>Gets the number of mappings in the tree.</summary>
    public int Count { get; private set; }

    /// <summary>Returns the names from the top level down to <paramref name="node"/>, joined by dots.</summary>
    public static string DottedName(MergeNode node)
    {
        var names = new Stack<string>();
        for (var current = node; current is not null; current = current.Parent)
        {
            names.Push(current.Name);
        }

        return string.Join('.', names);
    }

    /// <summary>Returns the number of mappings in the subtree of <paramref name="node"/>.</summary>
    public static int SizeOf(MergeNode node) => node.Subtree().Count();

    /// <summary>
    /// Finds the targets of an <c>appendTo</c> or <c>overwrite</c> name. The name is first matched exactly against mapping
    /// names (names may contain dots): a single top-level match wins; otherwise every match anywhere in the tree counts.
    /// When nothing matches and the name has a dot, it is read as a path of names from a top-level mapping down through
    /// children, each step matching a whole mapping name.
    /// </summary>
    /// <returns>Every candidate in tree order; the caller requires exactly one.</returns>
    public IReadOnlyList<MergeNode> FindTargets(string name)
    {
        if (_topByName.TryGetValue(name, out var top) && top.Count == 1)
        {
            return [.. top];
        }

        if (_byName.TryGetValue(name, out var all) && all.Count > 0)
        {
            return InTreeOrder(all);
        }

        var byPath = new List<MergeNode>();
        var byNameSpan = _byName.GetAlternateLookup<ReadOnlySpan<char>>();
        for (var dot = name.IndexOf('.', StringComparison.Ordinal); dot >= 0; dot = name.IndexOf('.', dot + 1))
        {
            // Look the suffix up as a span: materializing every suffix would allocate quadratically in the selector length.
            if (byNameSpan.TryGetValue(name.AsSpan(dot + 1), out var candidates))
            {
                byPath.AddRange(candidates.Where(candidate => IsAtPath(candidate, name)));
            }
        }

        return InTreeOrder(byPath);
    }

    /// <summary>Appends a top-level mapping.</summary>
    public void Add(Mapping mapping)
    {
        var node = new MergeNode(mapping, parent: null, inReference: false, level: 1, _top.Count);
        _top.Add(node);
        Count += Index(node);
    }

    /// <summary>Appends <paramref name="mappings"/> to the <c>followedBy</c> of <paramref name="target"/>.</summary>
    public void Append(MergeNode target, IReadOnlyList<Mapping> mappings)
    {
        foreach (var mapping in mappings)
        {
            var node = new MergeNode(mapping, target, inReference: false, target.Level + 1, target.FollowedBy.Count);
            target.FollowedBy.Add(node);
            Count += Index(node);
        }

        target.MarkChanged();
    }

    /// <summary>Puts <paramref name="replacement"/> in the slot of <paramref name="target"/>.</summary>
    public void Replace(MergeNode target, Mapping replacement)
    {
        var node = new MergeNode(replacement, target.Parent, target.InReference, target.Level, target.Slot);
        var list = target.Parent is null ? _top : target.InReference ? target.Parent.Reference! : target.Parent.FollowedBy;
        list[target.Slot] = node;
        Count += Index(node) - Unindex(target);
        target.Parent?.MarkChanged();
    }

    /// <summary>Returns the merged top-level mappings; every rebuilt record gets the origin of the record it replaces.</summary>
    public IReadOnlyList<Mapping> Freeze(MappingOrigins origins) => [.. _top.Select(node => Freeze(node, origins))];

    private static Mapping Freeze(MergeNode node, MappingOrigins origins)
    {
        if (!node.Changed)
        {
            return node.Mapping;
        }

        var followedBy = node.FollowedBy.Select(child => Freeze(child, origins)).ToImmutableArray();
        var reference = node.Reference is null
            ? node.Mapping.Reference
            : node.Mapping.Reference! with { Mappings = node.Reference.Select(child => Freeze(child, origins)).ToImmutableArray() };
        var frozen = node.Mapping with { FollowedBy = followedBy, Reference = reference };
        origins.Derive(node.Mapping, frozen);
        return frozen;
    }

    /// <summary>True when the names from the top level down to <paramref name="node"/>, joined by dots, are <paramref name="dotted"/>.</summary>
    private static bool IsAtPath(MergeNode node, string dotted)
    {
        var rest = dotted.AsSpan();
        for (var current = node; current.Parent is { } parent; current = parent)
        {
            var name = current.Name.AsSpan();
            if (rest.Length <= name.Length || !rest.EndsWith(name, StringComparison.Ordinal) || rest[^(name.Length + 1)] != '.')
            {
                return false;
            }

            rest = rest[..^(name.Length + 1)];
            if (parent.Parent is null)
            {
                return rest.Equals(parent.Name.AsSpan(), StringComparison.Ordinal);
            }
        }

        return false;
    }

    /// <summary>Orders candidates as a pre-order walk would meet them (only used to list or return a few nodes).</summary>
    private static IReadOnlyList<MergeNode> InTreeOrder(IEnumerable<MergeNode> nodes) =>
        [.. nodes.Select(node => (Node: node, Key: TreeKey(node))).OrderBy(item => item.Key, TreeKeyComparer.Instance).Select(item => item.Node)];

    /// <summary>(list, slot) pairs from the top level down; within a parent, followedBy (0) comes before reference mappings (1).</summary>
    private static List<int> TreeKey(MergeNode node)
    {
        var key = new List<int>();
        for (var current = node; current is not null; current = current.Parent)
        {
            key.InsertRange(0, [current.InReference ? 1 : 0, current.Slot]);
        }

        return key;
    }

    private int Index(MergeNode node)
    {
        var count = 0;
        foreach (var added in node.Subtree())
        {
            Names(_byName, added.Name).Add(added);
            count++;
        }

        if (node.Parent is null)
        {
            Names(_topByName, node.Name).Add(node);
        }

        return count;
    }

    private int Unindex(MergeNode node)
    {
        var count = 0;
        foreach (var removed in node.Subtree())
        {
            _byName[removed.Name].Remove(removed);
            count++;
        }

        if (node.Parent is null)
        {
            _topByName[node.Name].Remove(node);
        }

        return count;
    }

    private static HashSet<MergeNode> Names(Dictionary<string, HashSet<MergeNode>> index, string name)
    {
        if (!index.TryGetValue(name, out var nodes))
        {
            nodes = [];
            index.Add(name, nodes);
        }

        return nodes;
    }

    private sealed class TreeKeyComparer : IComparer<List<int>>
    {
        public static TreeKeyComparer Instance { get; } = new();

        public int Compare(List<int>? x, List<int>? y)
        {
            for (var i = 0; i < Math.Min(x!.Count, y!.Count); i++)
            {
                if (x[i] != y[i])
                {
                    return x[i].CompareTo(y[i]);
                }
            }

            return x.Count.CompareTo(y.Count);
        }
    }
}
