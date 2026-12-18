// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// The <c>ctx/</c> families this library accepts (design section 5); every other context field is refused with
/// <c>unknown-context</c>. The indexed families require <c>:i</c> and the others refuse it. Which suffixes each takes and
/// what it defaults are decided by context resolution, after every field has bound.
/// </summary>
internal static class SdtContextFamilies
{
    private static readonly FrozenSet<string> Single = FrozenSet.Create(
        StringComparer.Ordinal,
        "language",
        "territory",
        "composer_name",
        "composer_id",
        "composer_self",
        "id_namespace",
        "id_scheme",
        "work_flow_id",
        "health_care_facility",
        "time",
        "history_origin",
        "action_time",
        "end_time",
        "location",
        "setting",
        "activity_timing",
        "provider_name",
        "provider_id",
        "action_ism_transition_current_state",
        "instruction_narrative");

    private static readonly FrozenSet<string> Indexed = FrozenSet.Create(
        StringComparer.Ordinal,
        "participation_name",
        "participation_function",
        "participation_mode",
        "participation_id",
        "participation_identifiers",
        "link");

    /// <summary>Returns whether <paramref name="name"/> is accepted, and whether it is indexed.</summary>
    public static bool TryGet(string name, out bool isIndexed)
    {
        isIndexed = Indexed.Contains(name);
        return isIndexed || Single.Contains(name);
    }
}
