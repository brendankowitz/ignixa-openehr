// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// One RM value selected by <see cref="PathReader"/>, linked to the selection it was reached from so that
/// <c>..</c> and relative paths can continue from it.
/// </summary>
public sealed class RmSelection
{
    internal RmSelection(object node, string rmTypeName, RmSelection? parent, ArchetypePath path)
    {
        Node = node;
        RmTypeName = rmTypeName;
        Parent = parent;
        Path = path;
    }

    /// <summary>
    /// The selected value: an RM object or string by reference (never a copy), or a value-type primitive
    /// boxed when it was read (so two selections of the same <c>Real</c> are equal but not identical).
    /// </summary>
    public object Node { get; }

    /// <summary>
    /// The registered RM name of the runtime type of <see cref="Node"/> (such as <c>POINT_EVENT&lt;ITEM_STRUCTURE&gt;</c>).
    /// When that type is not registered (primitives such as <c>String</c> or <c>Real</c>, or a subclass defined
    /// outside the RM library) it is the type the RM declares for the attribute holding the value.
    /// </summary>
    public string RmTypeName { get; }

    /// <summary>The selection this one was reached from; <see langword="null"/> for the root.</summary>
    public RmSelection? Parent { get; }

    /// <summary>
    /// The absolute path of this occurrence from the root. Each step carries the node's <c>archetype_node_id</c>
    /// when it is a valid node id, and every element of a container carries its one-based position among the
    /// non-null siblings with the same node id (among all non-null siblings when it has none), so selecting
    /// this path from the root returns exactly this node. It is not limited to <see cref="ArchetypePath.MaxLength"/>.
    /// </summary>
    public ArchetypePath Path { get; }

    public override string ToString() => $"{Path}: {RmTypeName}";
}
