// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// The <c>ctx/</c> families this library accepts (design section 5); every other context field is refused with
/// <c>unknown-context</c>. The indexed families require <c>:i</c> and the others refuse it; the indices of each index
/// group must be dense. Which suffixes each takes and
/// what it defaults are decided by context resolution, after every field has bound.
/// </summary>
internal static class SdtContextFamilies
{
    private const string Participation = "participation";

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

    /// <summary>The indexed families and the index group each counts in: the <c>participation_*</c> families describe one participation per index.</summary>
    private static readonly FrozenDictionary<string, string> Indexed = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["participation_name"] = Participation,
        ["participation_function"] = Participation,
        ["participation_mode"] = Participation,
        ["participation_id"] = Participation,
        ["participation_identifiers"] = Participation,
        ["link"] = "link",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Returns whether <paramref name="name"/> is accepted, and whether it is indexed.</summary>
    public static bool TryGet(string name, out bool isIndexed)
    {
        isIndexed = Indexed.ContainsKey(name);
        return isIndexed || Single.Contains(name);
    }

    /// <summary>
    /// Returns the group whose indices an indexed family counts in: indices are dense per group (0 to the highest), so
    /// <c>participation_name:0</c> and <c>participation_function:1</c> together are two participations.
    /// </summary>
    public static string IndexGroupOf(string indexedFamily) => Indexed[indexedFamily];
}
