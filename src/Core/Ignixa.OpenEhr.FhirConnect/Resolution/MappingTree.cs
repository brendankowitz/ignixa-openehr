// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>Walks and measures an immutable mapping tree. A mapping's children are its <c>followedBy</c> mappings, then its <c>reference</c> mappings.</summary>
internal static class MappingTree
{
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

    private static IEnumerable<Mapping> ChildrenOf(Mapping mapping) =>
        mapping.Reference is { } reference ? mapping.FollowedBy.Concat(reference.Mappings) : mapping.FollowedBy;
}
