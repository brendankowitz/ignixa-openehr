// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>One match of a FHIRPath read, with the trail of the branch that reached it.</summary>
/// <param name="Element">The selected element.</param>
/// <param name="Trail">
/// The resources the branch is inside, ending in the one that owns <paramref name="Element"/>: pass it to a later
/// <see cref="FhirSource.Resolve"/> or read from the match, so a reference back along the branch is a cycle.
/// </param>
internal sealed record SourceMatch(SourceElement Element, ReferenceTrail Trail);
