// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// One model reached while walking the slots of a context for a COMPOSITION model, with the step that led here, so the
/// path can be named in an issue.
/// </summary>
/// <param name="Model">The effective model reached.</param>
/// <param name="Models">The effective models of the context walked, for slotArchetype names.</param>
/// <param name="Previous">The step before this one; null for the start.</param>
/// <param name="Label">How this step reads in a path: the model name.</param>
/// <param name="SkipsCompositionSlots">True for the start model of a root context entered via slotContext: its composition slot is skipped there (sub-contexts.adoc).</param>
internal sealed record SlotWalkStep(
    EffectiveModel Model,
    IReadOnlyDictionary<string, EffectiveModel> Models,
    SlotWalkStep? Previous,
    string Label,
    bool SkipsCompositionSlots);
