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
    bool SkipsCompositionSlots)
{
    private const int MaxRenderedSteps = 16;

    /// <summary>Returns the path from the start to this step and then <paramref name="next"/>, joined by arrows; long paths keep their last steps.</summary>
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
