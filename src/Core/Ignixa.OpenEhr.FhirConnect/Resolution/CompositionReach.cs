// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Loading;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// A COMPOSITION model a context can reach from its start when entered nested, and the path of slots to it. The path is
/// kept as linked steps (shared with the reaches of entered contexts) plus its last few labels, and is only rendered
/// as text when an issue names it.
/// </summary>
/// <param name="Path">The first step of the path, from the context's start.</param>
/// <param name="Tail">The last steps of the path (at most <see cref="TailSteps"/>), ending at the composition.</param>
internal sealed record CompositionReach(PathWitness Path, IReadOnlyList<string> Tail)
{
    /// <summary>The most trailing steps kept for rendering.</summary>
    public const int TailSteps = 4;

    private const int MaxRenderedSteps = 32;
    private const int MaxRenderedChars = 2048;

    /// <summary>Gets the name of the COMPOSITION model reached.</summary>
    public string Composition => Tail[^1];

    /// <summary>
    /// Renders the path joined by arrows. Over <see cref="MaxRenderedSteps"/> steps the middle is elided with "...";
    /// each label is excerpted and the whole text is capped at <see cref="MaxRenderedChars"/> characters. The cost is
    /// bounded by the caps, not by the path length.
    /// </summary>
    public string Render()
    {
        var labels = new List<string>();
        var head = Path.Length <= MaxRenderedSteps ? Path.Length : MaxRenderedSteps - Tail.Count - 1;
        for (var step = Path; step is not null && labels.Count < head; step = step.Next)
        {
            labels.Add(MessageText.Excerpt(step.Label));
        }

        if (Path.Length > MaxRenderedSteps)
        {
            labels.Add("...");
            labels.AddRange(Tail.Select(MessageText.Excerpt));
        }

        var text = string.Join(" -> ", labels);
        return text.Length <= MaxRenderedChars ? text : string.Concat(text.AsSpan(0, MaxRenderedChars), "...");
    }
}
