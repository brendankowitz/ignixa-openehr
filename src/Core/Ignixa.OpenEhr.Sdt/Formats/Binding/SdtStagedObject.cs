// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// One RM object a document assigns, with the fields addressed to it and the objects below it. Every field that
/// reaches the same object, through the same parent occurrence, attribute and use site, shares it: two values of one
/// event share its history, event and item structure. Children are ordered by the web template (the position of the
/// node that reaches them), then by occurrence index; fields by <see cref="SdtFieldAddress.Key"/>. Neither order
/// depends on the order of the input's properties.
/// </summary>
internal sealed class SdtStagedObject
{
    public SdtStagedObject(
        SdtStagedObjectRole role,
        WebTemplateRouteStep? step,
        WebTemplateNode? node,
        int? index,
        string rmType,
        ImmutableArray<SdtStagedObject> children,
        ImmutableArray<SdtStagedField> fields)
    {
        Role = role;
        Step = step;
        Node = node;
        Index = index;
        RmType = rmType;
        Children = children;
        Fields = fields;
    }

    /// <summary>Gets what RM object this is.</summary>
    public SdtStagedObjectRole Role { get; }

    /// <summary>
    /// Gets how the parent reaches this object: its attribute, constraint and use site; for a merged value, the selected
    /// alternative of <see cref="WebTemplateNode.ValueBranches"/>. <see langword="null"/> for the root.
    /// </summary>
    public WebTemplateRouteStep? Step { get; }

    /// <summary>Gets the web template node: the root's tree, an occurrence's node, or the element-value node of a value; <see langword="null"/> for a level.</summary>
    public WebTemplateNode? Node { get; }

    /// <summary>Gets the occurrence index of a repeatable node's occurrence, counted from zero per parent occurrence and node.</summary>
    public int? Index { get; }

    /// <summary>Gets the RM type the template gives this object (the node's or step's type; for a value, the selected alternative's).</summary>
    public string RmType { get; }

    /// <summary>Gets the objects below this one.</summary>
    public ImmutableArray<SdtStagedObject> Children { get; }

    /// <summary>Gets the fields assigned to this object.</summary>
    public ImmutableArray<SdtStagedField> Fields { get; }
}
