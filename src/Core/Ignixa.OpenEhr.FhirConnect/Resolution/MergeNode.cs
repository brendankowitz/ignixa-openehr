// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// One mapping in a <see cref="MergeTree"/>: the record it stands for, its place in the tree and its children as
/// growable lists. A node's slot never changes: lists only grow at the end, and a replacement takes the same slot.
/// </summary>
internal sealed class MergeNode
{
    public MergeNode(Mapping mapping, MergeNode? parent, bool inReference, int level, int slot)
    {
        Mapping = mapping;
        Parent = parent;
        InReference = inReference;
        Level = level;
        Slot = slot;
        FollowedBy = new List<MergeNode>(mapping.FollowedBy.Count);
        for (var i = 0; i < mapping.FollowedBy.Count; i++)
        {
            FollowedBy.Add(new MergeNode(mapping.FollowedBy[i], this, inReference: false, level + 1, i));
        }

        if (mapping.Reference is { } reference)
        {
            Reference = new List<MergeNode>(reference.Mappings.Count);
            for (var i = 0; i < reference.Mappings.Count; i++)
            {
                Reference.Add(new MergeNode(reference.Mappings[i], this, inReference: true, level + 1, i));
            }
        }
    }

    /// <summary>Gets the record this node stands for; its own child lists are stale once <see cref="Changed"/> is set.</summary>
    public Mapping Mapping { get; }

    public string Name => Mapping.Name;

    /// <summary>Gets the parent, or null for a top-level mapping.</summary>
    public MergeNode? Parent { get; }

    /// <summary>Gets a value indicating whether the node sits in its parent's <c>reference</c> mappings rather than <c>followedBy</c>.</summary>
    public bool InReference { get; }

    /// <summary>Gets the nesting level; top-level mappings are level 1.</summary>
    public int Level { get; }

    /// <summary>Gets the index of the node in the list that holds it.</summary>
    public int Slot { get; }

    public List<MergeNode> FollowedBy { get; }

    public List<MergeNode>? Reference { get; }

    /// <summary>Gets a value indicating whether something below this node changed, so it must be rebuilt when frozen.</summary>
    public bool Changed { get; private set; }

    /// <summary>Marks this node and its ancestors changed; stops at the first one already marked, whose ancestors are.</summary>
    public void MarkChanged()
    {
        for (var node = this; node is not null && !node.Changed; node = node.Parent)
        {
            node.Changed = true;
        }
    }

    /// <summary>Enumerates this node and every node below it.</summary>
    public IEnumerable<MergeNode> Subtree()
    {
        var pending = new Stack<MergeNode>([this]);
        while (pending.TryPop(out var node))
        {
            yield return node;
            foreach (var child in node.FollowedBy)
            {
                pending.Push(child);
            }

            foreach (var child in node.Reference ?? [])
            {
                pending.Push(child);
            }
        }
    }
}
