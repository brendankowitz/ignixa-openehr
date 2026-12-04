// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// One model reached while walking the slots of a context for a COMPOSITION model. Steps link back to the start, so the
/// walk's own parent chain is the shared prefix of every path it reports; nothing is copied per diagnostic.
/// </summary>
/// <param name="Model">The effective model reached.</param>
/// <param name="HeadLabels">The labels of the first steps of the path, up to <see cref="PathText.MaxSteps"/>; shared once the path is that long.</param>
/// <param name="Models">The effective models of the context walked, for slotArchetype names.</param>
/// <param name="Previous">The step before this one; null for the start.</param>
/// <param name="Label">How this step reads in a path: the model name.</param>
/// <param name="SkipsCompositionSlots">True for the start model of a root context entered via slotContext: its composition slot is skipped there (sub-contexts.adoc).</param>
internal sealed record SlotWalkStep(
    EffectiveModel Model,
    IReadOnlyList<string> HeadLabels,
    IReadOnlyDictionary<string, EffectiveModel> Models,
    SlotWalkStep? Previous,
    string Label,
    bool SkipsCompositionSlots)
{
    /// <summary>Gets the number of steps from the start to this one (the start is 1).</summary>
    public int Depth { get; } = (Previous?.Depth ?? 0) + 1;

    /// <summary>Creates the next step. Its head labels are copied only while the path is shorter than <see cref="PathText.MaxSteps"/>, then shared.</summary>
    public SlotWalkStep Next(EffectiveModel model, string label) =>
        new(model, Depth < PathText.MaxSteps ? [.. HeadLabels, label] : HeadLabels, Models, this, label, SkipsCompositionSlots: false);

    /// <summary>The labels of the last <paramref name="count"/> steps up to this one, in path order.</summary>
    public List<string> LastLabels(int count)
    {
        var labels = new List<string>(count);
        for (var current = this; current is not null && labels.Count < count; current = current.Previous)
        {
            labels.Add(current.Label);
        }

        labels.Reverse();
        return labels;
    }

    /// <summary>Creates the first step of a walk.</summary>
    public static SlotWalkStep Start(EffectiveModel model, IReadOnlyDictionary<string, EffectiveModel> models, bool skipsCompositionSlots) =>
        new(model, [model.Name], models, null, model.Name, skipsCompositionSlots);
}
