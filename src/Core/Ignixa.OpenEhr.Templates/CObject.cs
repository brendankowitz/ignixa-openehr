// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// A constraint on one RM object (AOM <c>C_OBJECT</c>). Nodes are immutable and compared by reference:
/// two structurally identical alternatives are still distinct nodes.
/// </summary>
public abstract class CObject
{
    private protected CObject(string rmTypeName, string? nodeId, Interval<int> occurrences, IReadOnlyList<CAttribute> children)
    {
        RmTypeName = rmTypeName;
        NodeId = nodeId;
        Occurrences = occurrences;
        Children = children;
    }

    /// <summary>Gets the constrained RM type name, such as <c>ELEMENT</c> or <c>DV_QUANTITY</c>.</summary>
    public string RmTypeName { get; }

    /// <summary>
    /// Gets the at-code, or <see langword="null"/> when the template gives none (an empty <c>node_id</c>,
    /// usual for data values). An archetype root keeps its own node id (typically <c>at0000</c>).
    /// </summary>
    public string? NodeId { get; }

    /// <summary>Gets how many times the object may occur within its attribute.</summary>
    public Interval<int> Occurrences { get; }

    /// <summary>
    /// Gets the constrained RM attributes of this object (AOM <c>C_COMPLEX_OBJECT.attributes</c>), in
    /// document order. Empty for every constraint other than <see cref="CComplexObject"/>.
    /// </summary>
    public IReadOnlyList<CAttribute> Children { get; }
}
