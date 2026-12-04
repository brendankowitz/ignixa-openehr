// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// One model reached while walking the slots of a sub-context: the context it is resolved in (its models and
/// sub-contexts), and the step that led here, so the path can be named in an issue.
/// </summary>
/// <param name="Context">The name of the context the model belongs to.</param>
/// <param name="Model">The effective model reached.</param>
/// <param name="Models">The effective models of <paramref name="Context"/>, for its slotArchetype names.</param>
/// <param name="SubContexts">The sub-contexts of <paramref name="Context"/>, for its slotContext names.</param>
/// <param name="Previous">The step before this one; null for the sub-context's start.</param>
/// <param name="Label">How this step reads in a path: the model name, preceded by the context entered if any.</param>
/// <param name="SkipsCompositionSlots">True for the start model of a root context entered via slotContext: its composition slot is skipped there (sub-contexts.adoc).</param>
internal sealed record SlotWalkStep(
    string Context,
    EffectiveModel Model,
    IReadOnlyDictionary<string, EffectiveModel> Models,
    IReadOnlyDictionary<string, ResolvedContext> SubContexts,
    SlotWalkStep? Previous,
    string Label,
    bool SkipsCompositionSlots = false)
{
    private const int MaxRenderedSteps = 16;

    /// <summary>Returns the path from the start to this step, joined by arrows; long paths keep their last steps.</summary>
    public string Path(string next)
    {
        var labels = new List<string> { next };
        var step = this;
        for (; step is not null && labels.Count < MaxRenderedSteps; step = step.Previous)
        {
            labels.Add(step.Label);
        }

        if (step is not null)
        {
            labels.Add("...");
        }

        labels.Reverse();
        return string.Join(" -> ", labels);
    }
}
