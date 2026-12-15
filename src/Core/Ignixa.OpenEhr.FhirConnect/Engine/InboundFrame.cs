// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Paths;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// The variables of one FHIR → openEHR mapping frame. Immutable and passed down by value, so a nested mapping, a
/// reference or a slot binds its own frame and its caller's frame is unchanged when it returns: there is no mutable
/// "current" occurrence.
/// </summary>
/// <param name="Context">The context whose models and sub-contexts the frame resolves slots in.</param>
/// <param name="Model">The model whose mappings run.</param>
/// <param name="Archetype"><c>$archetype</c>: the absolute path of the current model's archetype root (the start site, or the slot node).</param>
/// <param name="OpenEhrRoot"><c>$openehrRoot</c> and <c>$reference</c>: the absolute openEHR path of the preceding mapping, or <paramref name="Archetype"/>.</param>
/// <param name="Resource"><c>$resource</c>: the resource generating the start or slot.</param>
/// <param name="FhirRoot"><c>$fhirRoot</c>: the preceding FHIR match (the referenced resource inside <c>reference.mappings</c>).</param>
/// <param name="Trail">The resources the traversal is inside; a reference back to one of them is a cycle.</param>
/// <param name="Scope">The FHIR source occurrences that drive the openEHR occurrences written here.</param>
/// <param name="NestedRootStart">Whether a root-scope context was entered through <c>slotContext</c>, so its composition slot is skipped.</param>
internal sealed record InboundFrame(
    ResolvedContext Context,
    EffectiveModel Model,
    ArchetypePath Archetype,
    ArchetypePath OpenEhrRoot,
    SourceElement Resource,
    SourceElement FhirRoot,
    ReferenceTrail Trail,
    OpenEhrScope Scope,
    bool NestedRootStart);
