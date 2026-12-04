// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Loading;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// Renders the path of a <see cref="SlotFinding"/> for an issue, reading only a bounded number of steps: at most
/// <see cref="MaxSteps"/> steps are shown (the middle elided with "..." before the last <see cref="CompositionReach.TailSteps"/>),
/// each label is excerpted and the text is capped at <see cref="MaxChars"/> characters. The head comes from the step's
/// shared head labels and the tail from a short walk back, so rendering never touches the whole path.
/// </summary>
internal static class PathText
{
    /// <summary>The most steps shown.</summary>
    public const int MaxSteps = 32;

    private const int MaxChars = 2048;

    public static string Render(SlotFinding finding)
    {
        List<string> labels;
        if (finding.Length <= MaxSteps)
        {
            labels = [.. Head(finding, MaxSteps)];
        }
        else
        {
            var tail = finding.Tail();
            labels = [.. Head(finding, MaxSteps - tail.Count - 1), "...", .. tail];
        }

        var text = string.Join(" -> ", labels.Select(MessageText.Excerpt));
        return text.Length <= MaxChars ? text : string.Concat(text.AsSpan(0, MaxChars), "...");
    }

    /// <summary>The first <paramref name="count"/> labels of the whole path; <paramref name="count"/> is at most <see cref="MaxSteps"/>.</summary>
    private static IEnumerable<string> Head(SlotFinding finding, int count)
    {
        var step = finding.Step;
        if (step.Depth >= count)
        {
            return step.HeadLabels.Take(count);
        }

        return step.LastLabels(step.Depth).Concat(finding.EndLabels).Concat(Labels(finding.Nested?.Path)).Take(count);
    }

    private static IEnumerable<string> Labels(PathWitness? path)
    {
        for (var current = path; current is not null; current = current.Next)
        {
            yield return current.Label;
        }
    }
}
