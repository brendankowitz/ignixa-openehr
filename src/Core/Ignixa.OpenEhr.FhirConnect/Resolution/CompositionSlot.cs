// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

internal static class CompositionSlot
{
    // sub-contexts.adoc: a root context entered by slotContext omits its start model's composition slot
    // and its entire mapping subtree. Load-time reachability and runtime execution must agree.
    public static bool ShouldSkip(bool nestedRootStart, Mapping mapping, IReadOnlyDictionary<string, EffectiveModel> models) =>
        nestedRootStart && mapping.SlotArchetype is { } name && models.TryGetValue(name, out var model)
        && IsCompositionArchetype(model.Spec.OpenEhrArchetype);

    public static bool IsCompositionArchetype(string? archetypeId)
    {
        // openEHR-EHR-COMPOSITION.report.v1: the RM type is the last '-' part before the first '.'.
        var head = archetypeId?.Split('.')[0];
        return head is not null && head[(head.LastIndexOf('-', StringComparison.Ordinal) + 1)..] == "COMPOSITION";
    }
}
