// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// One step of a path of slots, linked to the rest of the path. A context's cached path links to the cached path of the
/// context it enters, so a chain of contexts shares its suffixes instead of copying them.
/// </summary>
/// <param name="Label">How this step reads: a model name, or <c>context 'name'</c> for a context entered.</param>
/// <param name="Next">The rest of the path; null at the COMPOSITION model that ends it.</param>
internal sealed record PathWitness(string Label, PathWitness? Next)
{
    /// <summary>Gets the number of steps from this one to the end of the path.</summary>
    public int Length { get; } = 1 + (Next?.Length ?? 0);
}
