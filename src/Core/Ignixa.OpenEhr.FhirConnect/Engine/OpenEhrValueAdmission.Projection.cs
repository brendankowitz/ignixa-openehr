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