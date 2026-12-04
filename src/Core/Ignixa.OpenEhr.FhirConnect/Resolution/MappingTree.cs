// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// Finds and replaces mappings in an immutable mapping tree. A mapping's children are its <c>followedBy</c>
/// mappings, then its <c>reference</c> mappings. A position is the path of indexes from the top level.
/// </summary>
internal static class MappingTree
{
    /// <summary>
    /// Finds the targets of an <c>appendTo</c> or <c>overwrite</c> name. The name is first matched exactly against mapping
    /// names (names may contain dots): a single top-level match wins; otherwise every match anywhere in the tree counts.
    /// When nothing matches and the name has a dot, it is read as a path of names from a top-level mapping down through
    /// children, each step matching a whole mapping name.
    /// </summary>
    /// <returns>Every candidate; the caller requires exactly one.</returns>
    public static IReadOnlyList<ImmutableArray<TreeStep>> FindTargets(IReadOnlyList<Mapping> mappings, string name)
    {
        var exact = new List<ImmutableArray<TreeStep>>();
        CollectByName(mappings, name, [], inReference: false, exact);
        var topLevel = exact.Where(path => path.Length == 1).ToList();
        if (topLevel.Count == 1)
        {
            return topLevel;
        }

        if (exact.Count > 0 || !name.Contains('.', StringComparison.Ordinal))
        {
            return exact;
        }

        var byPath = new List<ImmutableArray<TreeStep>>();
        CollectByPath(mappings, name, [], inReference: false, byPath);
        return byPath;
    }

    /// <summary>Returns the names along <paramref name="path"/> joined by dots, for messages.</summary>
    public static string DottedName(IReadOnlyList<Mapping> mappings, ImmutableArray<TreeStep> path)
    {
        var names = new List<string>(path.Length);
        var level = mappings;
        Mapping? parent = null;
        foreach (var step in path)
        {
            if (parent is not null)
            {
                level = step.InReference ? parent.Reference!.Mappings : parent.FollowedBy;
            }

            parent = level[step.Index];
            names.Add(parent.Name);
        }

        return string.Join('.', names);
    }

    /// <summary>
    /// Returns a copy of the tree with the mapping at <paramref name="path"/> replaced by <paramref name="update"/>'s
    /// result. Every ancestor on the path is copied too, and recorded in <paramref name="origins"/> as derived from the
    /// original; the caller records the origin of the replacement itself.
    /// </summary>
    public static IReadOnlyList<Mapping> Replace(IReadOnlyList<Mapping> mappings, ImmutableArray<TreeStep> path, Func<Mapping, Mapping> update, MappingOrigins origins) =>
        Replace(mappings, path, 0, update, origins);

    /// <summary>Enumerates every mapping of the tree, parents before children.</summary>
    public static IEnumerable<Mapping> All(IReadOnlyList<Mapping> mappings)
    {
        var pending = new Stack<Mapping>(mappings.Reverse());
        while (pending.TryPop(out var mapping))
        {
            yield return mapping;
            foreach (var child in ChildrenOf(mapping).Reverse())
            {
                pending.Push(child);
            }
        }
    }

    /// <summary>Returns the number of mappings in the subtree rooted at <paramref name="mapping"/>, itself included.</summary>
    public static int Size(Mapping mapping) => All([mapping]).Count();

    /// <summary>Returns the number of mapping levels in the subtree rooted at <paramref name="mapping"/> (1 without children).</summary>
    public static int Depth(Mapping mapping)
    {
        var deepest = 0;
        var pending = new Stack<(Mapping Mapping, int Level)>([(mapping, 1)]);
        while (pending.TryPop(out var item))
        {
            deepest = Math.Max(deepest, item.Level);
            foreach (var child in ChildrenOf(item.Mapping))
            {
                pending.Push((child, item.Level + 1));
            }
        }

        return deepest;
    }

    /// <summary>Returns the mapping at <paramref name="path"/>.</summary>
    public static Mapping At(IReadOnlyList<Mapping> mappings, ImmutableArray<TreeStep> path)
    {
        var mapping = mappings[path[0].Index];
        foreach (var step in path.AsSpan()[1..])
        {
            mapping = (step.InReference ? mapping.Reference!.Mappings : mapping.FollowedBy)[step.Index];
        }

        return mapping;
    }

    private static IReadOnlyList<Mapping> Replace(IReadOnlyList<Mapping> mappings, ImmutableArray<TreeStep> path, int depth, Func<Mapping, Mapping> update, MappingOrigins origins)
    {
        var current = mappings[path[depth].Index];
        Mapping replacement;
        if (depth == path.Length - 1)
        {
            replacement = update(current);
        }
        else
        {
            replacement = path[depth + 1].InReference
                ? current with { Reference = current.Reference! with { Mappings = Replace(current.Reference.Mappings, path, depth + 1, update, origins) } }
                : current with { FollowedBy = Replace(current.FollowedBy, path, depth + 1, update, origins) };
            origins.Derive(current, replacement);
        }

        return ImmutableArray.CreateRange(mappings).SetItem(path[depth].Index, replacement);
    }

    private static void CollectByName(IReadOnlyList<Mapping> mappings, string name, ImmutableArray<TreeStep> prefix, bool inReference, List<ImmutableArray<TreeStep>> matches)
    {
        for (var i = 0; i < mappings.Count; i++)
        {
            var mapping = mappings[i];
            var path = prefix.Add(new TreeStep(i, inReference));
            if (mapping.Name == name)
            {
                matches.Add(path);
            }

            CollectByName(mapping.FollowedBy, name, path, inReference: false, matches);
            if (mapping.Reference is { } reference)
            {
                CollectByName(reference.Mappings, name, path, inReference: true, matches);
            }
        }
    }

    private static void CollectByPath(IReadOnlyList<Mapping> mappings, string dotted, ImmutableArray<TreeStep> prefix, bool inReference, List<ImmutableArray<TreeStep>> matches)
    {
        for (var i = 0; i < mappings.Count; i++)
        {
            var mapping = mappings[i];
            var path = prefix.Add(new TreeStep(i, inReference));
            if (mapping.Name == dotted)
            {
                matches.Add(path);
            }
            else if (dotted.StartsWith(mapping.Name + ".", StringComparison.Ordinal))
            {
                var rest = dotted[(mapping.Name.Length + 1)..];
                CollectByPath(mapping.FollowedBy, rest, path, inReference: false, matches);
                if (mapping.Reference is { } reference)
                {
                    CollectByPath(reference.Mappings, rest, path, inReference: true, matches);
                }
            }
        }
    }

    private static IEnumerable<Mapping> ChildrenOf(Mapping mapping) =>
        mapping.Reference is { } reference ? mapping.FollowedBy.Concat(reference.Mappings) : mapping.FollowedBy;
}
