// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// A COMPOSITION model a context can reach from its start when entered nested, and the path of slots to it. The path is
/// kept as linked steps (shared with the reaches of entered contexts) plus its last few labels; it is only rendered,
/// within caps, by <see cref="PathText"/> when an issue names it.
/// </summary>
/// <param name="Path">The first step of the path, from the context's start.</param>
/// <param name="Tail">The last steps of the path (at most <see cref="TailSteps"/>), ending at the composition.</param>
internal sealed record CompositionReach(PathWitness Path, IReadOnlyList<string> Tail)
{
    /// <summary>The most trailing steps kept for rendering.</summary>
    public const int TailSteps = 4;

    /// <summary>Gets the name of the COMPOSITION model reached.</summary>
    public string Composition => Tail[^1];
}
