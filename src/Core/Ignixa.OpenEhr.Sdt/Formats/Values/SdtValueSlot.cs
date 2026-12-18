// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// What one value slot holds (design section 4): the logical RM type, which selects the descriptor and the type a
/// fragment must conform to; the registered closure that stores it (wider than the logical type for a generic attribute,
/// <c>DV_INTERVAL&lt;DV_ORDERED&gt;</c> for <c>DV_QUANTITY.normal_range</c>); and the template evidence a descriptor may
/// derive an omitted part from. The type is fixed by the template or the registered attribute, never by the input's
/// token shape.
/// </summary>
internal sealed record SdtValueSlot
{
    private const string StringType = "STRING";
    private const string ElementType = "ELEMENT";
    private const string TextType = "DV_TEXT";

    private SdtValueSlot(string logicalType, RmValueTypeResolution? resolution)
    {
        LogicalType = logicalType;
        Logical = resolution?.Logical;
        Storage = resolution?.Storage;
    }

    /// <summary>Gets the logical RM type name, such as <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c>, or <c>STRING</c> for a primitive string.</summary>
    public string LogicalType { get; }

    /// <summary>Gets the registered logical type, or <see langword="null"/> for a primitive string, which takes no fragment.</summary>
    public RmTypeInfo? Logical { get; }

    /// <summary>Gets the registered closure that is created and stored, or <see langword="null"/> for a primitive string.</summary>
    public RmTypeInfo? Storage { get; }

    /// <summary>
    /// Gets the web template node whose inputs list the codes and labels of a coded value or ordinal, if any; for an
    /// interval or reference range, the node its bounds use when they have none of their own (an ordered value's ranges
    /// carry the value's).
    /// </summary>
    public WebTemplateNode? Node { get; init; }

    /// <summary>
    /// Gets the effective template constraint of the value (the rows of a <c>C_DV_ORDINAL</c>), if any; for an interval or
    /// reference range, the constraint its bounds use when they have none of their own, as for <see cref="Node"/>.
    /// </summary>
    public CObject? Constraint { get; init; }

    /// <summary>Gets a value indicating whether this is the text alternative of a merged coded leaf, carried by <c>|other</c>.</summary>
    public bool IsMergedText { get; init; }

    /// <summary>
    /// Gets a value indicating whether a text slot also takes a coded text, read when coded suffixes are present: the
    /// registered text attributes (<c>name</c>, a reference range's <c>meaning</c>), not a template value typed <c>DV_TEXT</c>.
    /// </summary>
    public bool AcceptsCodedText { get; init; }

    /// <summary>Gets the registered RM attribute the slot is a value of, such as <c>composer</c>; <see langword="null"/> when unknown.</summary>
    public string? AttributeName { get; init; }

    /// <summary>
    /// Gets a value indicating whether context declares the party in this slot a <c>PARTY_SELF</c> (<c>ctx/composer_self</c>),
    /// as an explicit <c>|_type</c> would: its fields are read as a self party's reference, and a self party is written without <c>|_type</c>.
    /// </summary>
    public bool IsPartySelf { get; init; }

    /// <summary>
    /// Gets the type a canonical fragment must conform to: the logical type, or for a merged coded leaf the text type
    /// both alternatives conform to, since a fragment selects the alternative by its own <c>_type</c>.
    /// </summary>
    public RmTypeInfo? FragmentType => Node is { ValueBranches.Count: 2 } && Logical is not null ? RmTypeRegistry.Get(TextType) : Logical;

    /// <summary>Gets the generic name that selects the descriptor: <c>DV_INTERVAL</c> for every interval, <c>STRING</c> for a primitive string.</summary>
    public string Descriptor => Logical?.RmGenericName ?? StringType;

    /// <summary>
    /// Returns the slot of one value of <paramref name="attribute"/> whose logical type is <paramref name="logicalType"/>,
    /// or <see langword="null"/> when that type is not registered or does not conform to the attribute. A string-typed
    /// attribute gives the primitive string slot.
    /// </summary>
    public static SdtValueSlot? Of(RmAttributeInfo attribute, string logicalType)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        if (logicalType is StringType or "String")
        {
            return attribute.ClrType == typeof(string) ? new SdtValueSlot(StringType, null) { AttributeName = attribute.Name } : null;
        }

        return attribute.TryResolveValueType(logicalType, out RmValueTypeResolution? resolution)
            ? new SdtValueSlot(resolution.Logical.RmName, resolution) { AttributeName = attribute.Name }
            : null;
    }

    /// <summary>
    /// Returns the slot of an element-value or value-choice node's value of RM type <paramref name="rmType"/>: the
    /// alternative of <see cref="WebTemplateNode.ValueBranches"/> with that type (else the node's own route), its effective
    /// constraint, and for the text alternative of a merged coded leaf the <c>|other</c> carrier. <see langword="null"/>
    /// when the type cannot be an element's value.
    /// </summary>
    public static SdtValueSlot? ForValueNode(WebTemplateNode node, string rmType)
    {
        ArgumentNullException.ThrowIfNull(node);
        WebTemplateRouteStep branch = node.ValueBranches.FirstOrDefault(candidate => candidate.RmType == rmType) ?? node.Route[^1];
        return Of(RmTypeRegistry.Get(ElementType).FindAttribute("value")!, branch.RmType ?? node.RmType) is { } slot
            ? slot with { Node = node, Constraint = branch.Effective, IsMergedText = node.ValueBranches.Count == 2 && branch.RmType == TextType }
            : null;
    }

    /// <summary>Returns the slot of attribute <paramref name="attributeName"/> of a value whose slot is this one, at logical type <paramref name="logicalType"/>.</summary>
    internal SdtValueSlot Member(string attributeName, string logicalType)
    {
        RmAttributeInfo attribute = Storage!.FindAttribute(attributeName)!;
        return Of(attribute, logicalType)!;
    }
}
