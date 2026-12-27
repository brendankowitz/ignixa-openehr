// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// The invariants of a VERSIONED_COMPOSITION (RM 1.1.0) that relate a new version to the others:
/// <c>Archetype_node_id_valid</c> (every version has the first's <c>archetype_node_id</c>) and <c>Persistent_validity</c>
/// (every version is persistent exactly when the first is, COMPOSITION.is_persistent: its category is
/// <c>431|persistent|</c> of the openEHR terminology). A new version is compared with the version it follows, the
/// reference, rather than with the first: for data written under the rule the two agree by induction, and an object
/// whose versions already drifted (stored before the rule) is not locked: an update keeping its latest archetype is
/// accepted. Only the root archetype node id and the persistence are compared, so a version may change its template.
/// Messages are fixed texts that name the rule, never a value.
/// </summary>
internal static class VersionedCompositionRules
{
    /// <summary>The content error of a version whose archetype is not the reference's.</summary>
    public const string ArchetypeChanged =
        "The composition's archetype is not its versioned object's: every version of a composition keeps the archetype of the first.";

    /// <summary>The content error of a version whose persistence is not the reference's.</summary>
    public const string PersistenceChanged =
        "The composition's category changes its persistence: every version of a composition keeps the persistent or event category of the first.";

    private const string PersistentCategory = "431";

    /// <summary>
    /// Returns the rules <paramref name="next"/> breaks as the version after <paramref name="reference"/>, in a fixed order
    /// (archetype, then persistence); empty when it keeps both. The archetype node ids are compared ordinally, as stored and
    /// parsed (no case folding or other normalisation). A category that is missing or not the openEHR code 431 is not
    /// persistent, as COMPOSITION.is_persistent defines it, so this never throws on stored data the validation of the day
    /// let through.
    /// </summary>
    public static IReadOnlyList<string> Check(Composition next, Composition reference)
    {
        List<string> errors = [];
        if (!string.Equals(next.ArchetypeNodeId, reference.ArchetypeNodeId, StringComparison.Ordinal))
        {
            errors.Add(ArchetypeChanged);
        }

        if (IsPersistent(next) != IsPersistent(reference))
        {
            errors.Add(PersistenceChanged);
        }

        return errors;
    }

    private static bool IsPersistent(Composition composition) =>
        composition.Category?.DefiningCode is { TerminologyId.Value: OpenEhrTerms.TerminologyId, CodeString: PersistentCategory };
}
