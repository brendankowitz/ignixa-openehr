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
/// <param name="Resource"><c>$resource</c>: the root of the resource being written (a referenced resource inside <c>reference.mappings</c>), or the Bundle.</param>
/// <param name="FhirRoot"><c>$fhirRoot</c>: the preceding FHIR occurrence (the parent mapping's target, or the slot or resource root at a model's top level).</param>
/// <param name="Bindings">The occurrences kept bound below the iterations above.</param>
internal sealed record MappingScope(
    ResolvedContext Context,
    RmSelection Archetype,
    RmSelection OpenEhrRoot,
    FhirPosition Resource,
    FhirPosition FhirRoot,
    OccurrenceBindings Bindings);
