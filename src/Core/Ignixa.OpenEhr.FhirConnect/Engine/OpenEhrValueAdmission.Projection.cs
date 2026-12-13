// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// Projection (DECISION p11-value-projection): with a drop list, <see cref="Check"/> drops each populated, optional RM
/// member whose constraint declares no attribute for it and that the builder does not write undeclared (a
/// <c>C_DV_QUANTITY</c> list row covers its scalar members), instead of refusing the value. Everything else is the
/// check itself, in the same walk: a member is only reached, and a list item only visited, where the check would visit
/// it (after its count fits), so the projection costs no work the check would not spend and drops nothing it accepts.
/// A declared member and a mandatory one are never dropped, and nothing is added; whatever the check refuses for another
/// reason (another type, alternatives, a declared but prohibited member, a cycle, nesting, a count) is refused as before.
/// </summary>
internal sealed partial class OpenEhrValueAdmission
{
    // An undeclared member that Attribute refuses: no attribute of the constraint names it and the builder does not
    // write it undeclared. Only an optional one is dropped (DECISION p11-value-projection).
    private static bool IsUndeclaredOptional(RmTypeInfo owner, RmAttributeInfo attribute, CObject? constraint, List<CAttribute> declarations) =>
        declarations.Count == 0 && !attribute.IsMandatory && !AllowsTerminalWithoutChild(owner, attribute, constraint, declarations);

    /// <summary>
    /// Whether dropping a supplied member would change what the value asserts rather than only make it less specific
    /// (coordinator rulings on review findings C1 and round-2 finding 1): a qualifier of an ordered or quantified value
    /// (a comparator, a normal status or range, other reference ranges, an accuracy), a bound of an interval, the content,
    /// location, character set or integrity check of multimedia, or a text's language. A text's language overrides the
    /// language of its enclosing ENTRY or COMPOSITION, and that effective language is not known while staging (the
    /// caller's construction context arrives only at the build, and a mapped <c>/language</c> may still replace it), so an
    /// undeclared one always refuses the value, even one that would turn out to match (fail closed). Such a value is
    /// refused, not projected. Every other undeclared optional member (for example a precision, an identifier's issuer,
    /// type or assigner, a unit system or display, a preferred term, a text's formatting, or a member of a term mapping)
    /// is dropped: the template's author chose not to store it.
    /// </summary>
    private static bool ChangesAssertion(RmTypeInfo owner, string name) =>
        (owner.Conforms("DV_ORDERED") && name is "normal_status" or "normal_range" or "other_reference_ranges")
        || (owner.Conforms("DV_QUANTIFIED") && name is "magnitude_status" or "accuracy" or "accuracy_is_percent")
        || (owner.Conforms("DV_INTERVAL") && name is "lower" or "upper")
        || (owner.Conforms("DV_MULTIMEDIA") && name is "data" or "uri" or "charset" or "integrity_check" or "integrity_check_algorithm")
        || (owner.Conforms("DV_TEXT") && name is "language");

    // A shallow copy of the value with its changed members replaced (a dropped member by null).
    private static object Copy(RmTypeInfo type, object value, Dictionary<RmAttributeInfo, object?> changed)
    {
        var copy = type.Create();
        foreach (var attribute in type.Attributes)
        {
            attribute.Set(copy, changed.TryGetValue(attribute, out var replacement) ? replacement : attribute.Get(value));
        }

        return copy;
    }

    // Each member path is distinct: a list item's path carries its 1-based position (as Paths writes it), and a cycle is
    // refused. Past the issue list's own capacity a further path could never be listed (the list is full and carries its
    // "more issues" summary by then), so it is not kept, which bounds the memory; the member is still dropped. Called
    // only while projecting.
    private void Drop(string path)
    {
        var dropped = _dropped!;
        if (dropped.Count < SourceLimits.MaxIssues)
        {
            dropped.Add(path);
        }
    }
}