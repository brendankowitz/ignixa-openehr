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
    /// Returns the attributes of <paramref name="type"/> that get a synthetic node, each with the template's constraint on
    /// it when the template names the attribute without giving it an object: mandatory, forced or required by that
    /// constraint (existence at least 1), not given an object (or prohibited) by <paramref name="constraint"/>, not
    /// locatable-valued (see <see cref="Unrepresented"/>) and not one the generator handles otherwise (<c>name</c>,
    /// <c>archetype_node_id</c>, <c>HISTORY.origin</c>, <c>ELEMENT.value</c>, <c>ACTION.ism_transition</c>).
    /// </summary>
    public static IEnumerable<(RmAttributeInfo Attribute, CAttribute? Constraint)> Missing(RmTypeInfo type, CObject? constraint)
    {
        var missing = type.Attributes
            .Where(attribute => IsSynthesizable(type, attribute) && !WebTemplateRmTypes.IsLocatable(attribute.RmTypeName))
            .Select(attribute => (Attribute: attribute, Constraints: constraint?.FindAttributes(attribute.Name) ?? []))
            .Where(candidate => !candidate.Constraints.Any(IsGivenOrProhibited)
                && (IsMandatoryOrForced(type, candidate.Attribute) || candidate.Constraints.Any(IsRequired)))
            .Select(candidate => (candidate.Attribute, candidate.Constraints is [var first, ..] ? first : null));
        return type.Conforms("COMPOSITION") ? missing.OrderBy(candidate => CompositionPosition(candidate.Attribute.Name)) : missing;
    }

    /// <summary>
    /// Returns the locatable-valued attributes of <paramref name="type"/> that <paramref name="constraint"/> requires
    /// (existence at least 1) without giving them an object. No node represents them: a locatable's structure comes from
    /// its archetype, so none is synthesized.
    /// </summary>
    public static IEnumerable<string> Unrepresented(RmTypeInfo type, CObject? constraint) =>
        constraint is null
            ? []
            : type.Attributes
                .Where(attribute => IsSynthesizable(type, attribute) && WebTemplateRmTypes.IsLocatable(attribute.RmTypeName))
                .Where(attribute => constraint.FindAttributes(attribute.Name) is var constraints
                    && constraints.Any(IsRequired) && !constraints.Any(IsGivenOrProhibited))
                .Select(attribute => attribute.Name);

    /// <summary>Whether a direct child through <paramref name="attribute"/> of a <paramref name="parentRmType"/> node is context.</summary>
    public static bool IsInContext(string parentRmType, string attribute) =>
        WebTemplateRmTypes.Find(parentRmType) is { } parent
        && ContextAttributes.Any(entry => entry.Attributes.Contains(attribute, StringComparer.Ordinal) && parent.Conforms(entry.Owner));

    /// <summary>Whether <paramref name="attribute"/> is one the generator does not handle otherwise.</summary>
    private static bool IsSynthesizable(RmTypeInfo owner, RmAttributeInfo attribute) =>
        attribute.Name is not ("name" or "archetype_node_id")
        && !(attribute.Name == "origin" && owner.Conforms("HISTORY"))
        && !(attribute.Name == "value" && owner.Conforms("ELEMENT"))
        && !(attribute.Name == "ism_transition" && owner.Conforms("ACTION"));

    private static bool IsMandatoryOrForced(RmTypeInfo owner, RmAttributeInfo attribute) =>
        attribute.IsMandatory || Forced.Any(forced => forced.Attribute == attribute.Name && owner.Conforms(forced.Owner));

    private static bool IsRequired(CAttribute constrained) => WebTemplateBounds.Of(constrained.Existence).Min >= 1;

    private static bool IsGivenOrProhibited(CAttribute constrained) => constrained.Children.Count > 0 || WebTemplateBounds.Of(constrained.Existence).Max == 0;

    private static int CompositionPosition(string attribute) => Array.IndexOf(CompositionOrder, attribute) is var position and >= 0 ? position : int.MaxValue;
}
