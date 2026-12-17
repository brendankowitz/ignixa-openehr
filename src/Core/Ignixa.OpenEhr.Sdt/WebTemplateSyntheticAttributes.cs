// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Which RM attributes the template leaves unconstrained get a synthetic node (design C.7), in which order, and which
/// direct children are context a client fills from its session (<c>inContext</c>).
/// </summary>
internal static class WebTemplateSyntheticAttributes
{
    /// <summary>The Simplified Formats 4.1 example writes the composition's RM attributes in this order.</summary>
    private static readonly string[] CompositionOrder = ["category", "language", "territory", "composer", "context"];

    /// <summary>Optional attributes that are generated anyway.</summary>
    private static readonly (string Owner, string Attribute)[] Forced =
    [
        ("ACTIVITY", "timing"), ("INSTRUCTION", "expiry_time"), ("ISM_TRANSITION", "transition"), ("COMPOSITION", "context"),
    ];

    /// <summary>The direct children marked <c>inContext</c>, by the RM type their parent conforms to.</summary>
    private static readonly (string Owner, string[] Attributes)[] ContextAttributes =
    [
        ("COMPOSITION", ["language", "territory", "composer", "category"]),
        ("ENTRY", ["language", "encoding", "subject", "provider", "other_participations"]),
        ("EVENT", ["time"]),
        ("ACTION", ["time"]),
        ("INSTRUCTION", ["narrative"]),
        ("ACTIVITY", ["timing", "action_archetype_id"]),
        ("EVENT_CONTEXT", ["start_time", "end_time", "location", "setting", "health_care_facility", "participations"]),
        ("ISM_TRANSITION", ["current_state", "careflow_step", "transition"]),
        ("HISTORY", ["origin"]),
    ];

    /// <summary>
    /// Returns the attributes of <paramref name="type"/> that get a synthetic node: mandatory or forced, not given an
    /// object (or prohibited) by <paramref name="constraint"/>, not locatable-valued and not one the generator handles
    /// otherwise (<c>name</c>, <c>archetype_node_id</c>, <c>HISTORY.origin</c>, <c>ELEMENT.value</c>, <c>ACTION.ism_transition</c>).
    /// </summary>
    public static IEnumerable<RmAttributeInfo> Missing(RmTypeInfo type, CObject? constraint)
    {
        var missing = type.Attributes.Where(attribute => IsCandidate(type, attribute) && !IsConstrained(constraint, attribute.Name));
        return type.Conforms("COMPOSITION") ? missing.OrderBy(attribute => CompositionPosition(attribute.Name)) : missing;
    }

    /// <summary>Whether a direct child through <paramref name="attribute"/> of a <paramref name="parentRmType"/> node is context.</summary>
    public static bool IsInContext(string parentRmType, string attribute) =>
        WebTemplateRmTypes.Find(parentRmType) is { } parent
        && ContextAttributes.Any(entry => entry.Attributes.Contains(attribute, StringComparer.Ordinal) && parent.Conforms(entry.Owner));

    private static bool IsCandidate(RmTypeInfo owner, RmAttributeInfo attribute) =>
        attribute.Name is not ("name" or "archetype_node_id")
        && !(attribute.Name == "origin" && owner.Conforms("HISTORY"))
        && !(attribute.Name == "value" && owner.Conforms("ELEMENT"))
        && !(attribute.Name == "ism_transition" && owner.Conforms("ACTION"))
        && !WebTemplateRmTypes.IsLocatable(attribute.RmTypeName)
        && (attribute.IsMandatory || Forced.Any(forced => forced.Attribute == attribute.Name && owner.Conforms(forced.Owner)));

    private static bool IsConstrained(CObject? constraint, string attribute) =>
        constraint?.FindAttributes(attribute).Any(constrained => constrained.Children.Count > 0 || constrained.Existence.Upper == 0) == true;

    private static int CompositionPosition(string attribute) => Array.IndexOf(CompositionOrder, attribute) is var position and >= 0 ? position : int.MaxValue;
}
