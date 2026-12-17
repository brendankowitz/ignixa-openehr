// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// One step of a node's canonical route from its nearest retained ancestor, including the steps through levels
/// the web template collapses (history, item structures, a collapsed event or element). A node that merges
/// alternatives (coded text with text, an <c>ism_transition</c> part over several transitions) has one route but
/// several branches: its last route step is the first alternative, and <see cref="WebTemplateNode.ValueBranches"/>
/// is authoritative for the constraints it represents.
/// </summary>
/// <param name="Attribute">The RM attribute name.</param>
/// <param name="Constraint">The template's constraint on the attribute, or <see langword="null"/> when the template does not name it.</param>
/// <param name="UseSite">The constraint object where the template uses the node, or <see langword="null"/> for a synthetic attribute.</param>
/// <param name="Effective">The constraint object after internal references are resolved, or <see langword="null"/> for a synthetic attribute.</param>
/// <param name="OwningRoot">The archetype root whose terms and bindings apply, or <see langword="null"/> when none does.</param>
/// <param name="Predicate">The node id or archetype id written in the path predicate, or <see langword="null"/> for none.</param>
internal sealed record WebTemplateRouteStep(
    string Attribute,
    CAttribute? Constraint,
    CObject? UseSite,
    CObject? Effective,
    CArchetypeRoot? OwningRoot,
    string? Predicate)
{
    /// <summary>Gets the RM type of the object the step reaches, or <see langword="null"/> for a synthetic attribute.</summary>
    internal string? RmType => (Effective ?? UseSite)?.RmTypeName;
}
