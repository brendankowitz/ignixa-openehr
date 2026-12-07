// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>What identifies one top-level resource a conversion produces, for <see cref="ToFhirContext.ResourceIdProvider"/>.</summary>
/// <param name="CompositionUid">The composition's <c>uid</c> value (a versioned-object uid on a stored composition); null when it has none.</param>
/// <param name="MappingName">
/// What created the resource: the start model's name (<c>metadata.name</c>) for a resource per hierarchy occurrence or
/// archetype, or the name of the <c>reference</c> mapping that added a Bundle entry.
/// </param>
/// <param name="OccurrenceKey">The absolute archetype path of the openEHR occurrence the resource was created for, with positions (for example <c>/content[openEHR-EHR-OBSERVATION.blood_pressure.v2][1]/data/events[at0006][2]</c>).</param>
public sealed record ResourceIdRequest(string? CompositionUid, string MappingName, string OccurrenceKey);
