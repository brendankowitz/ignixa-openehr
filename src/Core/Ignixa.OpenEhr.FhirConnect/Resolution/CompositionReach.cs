// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>A COMPOSITION model a context can reach from its start when entered nested, and the path of slots to it.</summary>
/// <param name="Path">The models and contexts from the context's start to the composition, joined by arrows.</param>
/// <param name="Composition">The name of the COMPOSITION model reached.</param>
internal sealed record CompositionReach(string Path, string Composition);
