// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>A COMPOSITION reached during a walk: the step whose mapping reached it, and what follows that step.</summary>
/// <param name="Step">The walked step whose mapping has the slot.</param>
/// <param name="EndLabels">The labels after <paramref name="Step"/>: the COMPOSITION model, or the context entered.</param>
/// <param name="Nested">For a context entered, its cached reach (the rest of the path); null otherwise.</param>
internal sealed record SlotFinding(SlotWalkStep Step, IReadOnlyList<string> EndLabels, CompositionReach? Nested)
{
    /// <summary>Gets the name of the COMPOSITION model reached.</summary>
    public string Composition => Nested?.Composition ?? EndLabels[^1];

    /// <summary>Gets the number of steps in the whole path.</summary>
    public int Length => Step.Depth + EndLabels.Count + (Nested?.Path.Length ?? 0);

    /// <summary>The last labels of the whole path (at most <see cref="CompositionReach.TailSteps"/>), reading a bounded number of steps.</summary>
    public List<string> Tail()
    {
        if (Nested is not null && Nested.Path.Length > Nested.Tail.Count)
        {
            return [.. Nested.Tail];
        }

        // The path after the step is fully known here, so the tail may also need the last local steps.
        List<string> end = [.. EndLabels, .. Nested?.Tail ?? []];
        var local = Step.LastLabels(Math.Max(0, CompositionReach.TailSteps - end.Count));
        return [.. local.Concat(end).TakeLast(CompositionReach.TailSteps)];
    }

    /// <summary>
    /// Builds the reach to cache for this finding: the context-local steps are linked in front of the entered context's
    /// cached path, which is shared, never copied, so a chain of contexts retains each step once. Built once per context.
    /// </summary>
    public CompositionReach ToReach()
    {
        var path = Nested?.Path;
        for (var i = EndLabels.Count - 1; i >= 0; i--)
        {
            path = new PathWitness(EndLabels[i], path);
        }

        for (var current = Step; current is not null; current = current.Previous)
        {
            path = new PathWitness(current.Label, path);
        }

        return new CompositionReach(path!, Tail());
    }
}
