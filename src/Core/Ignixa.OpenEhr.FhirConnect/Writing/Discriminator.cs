// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>The <c>path='literal'</c> of a <c>where()</c> step: written into the occurrence it created once that occurrence gets content.</summary>
/// <param name="Path">The non-choice elements from the occurrence down to a primitive.</param>
/// <param name="PathText">The dotted path as written, which identifies the discriminator.</param>
/// <param name="Value">The literal converted to the primitive's JSON form.</param>
internal sealed record Discriminator(IReadOnlyList<FhirElement> Path, string PathText, JsonValue Value)
{
    /// <summary>
    /// Two selectors of the same collection are disjoint if they require unequal values on the same singleton path.
    /// If any step repeats, different occurrences along the path can satisfy both literals.
    /// </summary>
    public static bool AreProvablyDisjoint(IReadOnlyList<Discriminator> left, IReadOnlyList<Discriminator> right) =>
        left.Any(a => a.Path.All(step => !step.IsCollection) &&
            right.Any(b => a.PathText == b.PathText && !JsonNode.DeepEquals(a.Value, b.Value)));
}
