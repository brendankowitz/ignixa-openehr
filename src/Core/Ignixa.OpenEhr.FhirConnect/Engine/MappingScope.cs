// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Paths;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>What the FHIR Connect variables mean where a mapping runs. Immutable; each level derives its own with <c>with</c>.</summary>
/// <param name="Context">The context whose models and sub-contexts slots resolve against.</param>
/// <param name="Archetype"><c>$archetype</c>: the root node of the current model's archetype.</param>
/// <param name="OpenEhrRoot"><c>$openehrRoot</c>: the preceding openEHR occurrence (the parent mapping's match, or <paramref name="Archetype"/> at a model's top level).</param>
/// <param name="Resource">
/// <c>$resource</c>: the resource being written (or the Bundle), also inside <c>reference.mappings</c>; inside a slotted
/// model, the slot mapping's target, as openFHIR resolves <c>$resource</c> of a model entered through a slot.
/// </param>
/// <param name="FhirRoot"><c>$fhirRoot</c>: the preceding FHIR occurrence (the parent mapping's target, or the slot or resource root at a model's top level).</param>
/// <param name="Bindings">The occurrences kept bound below the iterations above.</param>
/// <param name="IdentityPath">Qualified path within the current effective model, or null when no ids are requested.</param>
/// <param name="NestedRootStart">Whether these mappings belong to the start model of a root context entered by slotContext.</param>
internal sealed record MappingScope(
    ResolvedContext Context,
    RmSelection Archetype,
    RmSelection OpenEhrRoot,
    FhirPosition Resource,
    FhirPosition FhirRoot,
    OccurrenceBindings Bindings,
    string? IdentityPath,
    bool NestedRootStart = false);
