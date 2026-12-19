// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// The named conditions of <c>composition-differences.json</c>. Each one checks the exact shape its divergence describes
/// on both sides of the difference and on the wire: what EHRbase's canonical holds, what we derived, and that the wire
/// document did not carry the value (so a capture that starts carrying it is no longer classified).
/// </summary>
internal static partial class CompositionOraclePredicates
{
    private const string ArchetypeDetailsField = "_archetype_details";

    private static readonly Dictionary<string, Func<CompositionDifference, bool>> Conditions = new(StringComparer.Ordinal)
    {
        ["rm-version-derived"] = RmVersionDerived,
        ["child-template-id-not-derived"] = ChildTemplateIdNotDerived,
        ["composition-archetype-on-entry"] = CompositionArchetypeOnEntry,
        ["origin-from-earliest-event"] = OriginFromEarliestEvent,
        ["ordinal-terminology-assumed-local"] = OrdinalTerminologyAssumedLocal,
    };

    public static IReadOnlyCollection<string> Names => Conditions.Keys;

    public static bool Evaluate(string name, CompositionDifference difference) => Conditions[name](difference);

    /// <summary>
    /// <c>sdt-rm-version</c>: our <c>ARCHETYPED.rm_version</c> is the derived <see cref="RmRelease.Version"/>, EHRbase's is
    /// another release number, and the wire carries neither archetype details nor that number.
    /// </summary>
    private static bool RmVersionDerived(CompositionDifference difference) =>
        difference.Change == CompositionChange.Differs
        && Text(difference.Ours) == RmRelease.Version
        && Text(difference.Oracle) is { } source && Release().IsMatch(source) && source != RmRelease.Version
        && difference.Comparison.WireLacksKeyPart(ArchetypeDetailsField)
        && difference.Comparison.WireLacksText(source);

    /// <summary>
    /// <c>sdt-child-template</c>: below the root, EHRbase's archetype details name the case's own template id, ours name
    /// none (a nested template id is derived only from the OPT), both roots name the case's template id, and the wire
    /// carries no archetype details.
    /// </summary>
    private static bool ChildTemplateIdNotDerived(CompositionDifference difference)
    {
        string templateId = difference.Comparison.Case.TemplateId;
        return difference.Change == CompositionChange.OracleOnly
            && difference.Steps.Length > 2
            && difference.Steps[^1].OursOwner is not null
            && Text(difference.Oracle?["value"]) == templateId
            && Text(difference.Comparison.Ours["archetype_details"]?["template_id"]?["value"]) == templateId
            && Text(difference.Comparison.Oracle["archetype_details"]?["template_id"]?["value"]) == templateId
            && difference.Comparison.WireLacksKeyPart(ArchetypeDetailsField);
    }

    /// <summary>
    /// <c>sdt-source-archetype</c>: on an entry (not the composition), EHRbase's archetype details name the composition's
    /// archetype, ours name the entry's own archetype node id, which both sides share unchanged, and the wire carries no
    /// archetype details.
    /// </summary>
    private static bool CompositionArchetypeOnEntry(CompositionDifference difference)
    {
        if (difference.Change != CompositionChange.Differs || difference.Steps.Length < 4)
        {
            return false;
        }

        JsonObject? ours = difference.Steps[^3].OursOwner;
        JsonObject? oracle = difference.Steps[^3].OracleOwner;
        string? nodeId = Text(ours?["archetype_node_id"]);
        string? composition = Text(difference.Comparison.Oracle["archetype_node_id"]);
        return ours is not null && oracle is not null
            && Text(ours["_type"]) is { } type && type != "COMPOSITION"
            && composition is not null && composition.StartsWith("openEHR-EHR-COMPOSITION.", StringComparison.Ordinal)
            && Text(difference.Oracle) == composition
            && Text(difference.Ours) == nodeId && nodeId != composition
            && Text(oracle["archetype_node_id"]) == nodeId
            && difference.Comparison.WireLacksKeyPart(ArchetypeDetailsField);
    }

    /// <summary>
    /// <c>sdt-history-origin</c>: the wire has no <c>history_origin</c> and does not carry EHRbase's origin anywhere; ours
    /// is the earliest event time of that history, copied unchanged, and the read warned <c>defaulted-time</c> there.
    /// </summary>
    private static bool OriginFromEarliestEvent(CompositionDifference difference)
    {
        if (difference.Change != CompositionChange.Differs || Text(difference.Ours) is not { } ours || Text(difference.Oracle) is not { } oracle)
        {
            return false;
        }

        string?[] times = [.. (difference.Steps[^2].OursOwner?["events"]?.AsArray() ?? []).Select(item => Text(item?["time"]?["value"]))];
        return times.Length > 0 && times.All(time => time is not null)
            && times.Contains(ours)
            && times.All(time => Instant(time!) is { } instant && Instant(ours) is { } earliest && earliest <= instant)
            && difference.Comparison.WireLacksKeyPart("history_origin")
            && difference.Comparison.WireLacksText(oracle)
            && difference.Comparison.Warnings.Contains("defaulted-time " + difference.OwnerPath(1));
    }

    /// <summary>
    /// <c>sdt-ordinal-term</c>: the wire carries no symbol terminology for an ordinal (EHRbase's terminology is nowhere on
    /// it), ours is <c>local</c> and the read warned <c>assumed-terminology</c> at that ordinal.
    /// </summary>
    private static bool OrdinalTerminologyAssumedLocal(CompositionDifference difference) =>
        difference.Change == CompositionChange.Differs
        && Text(difference.Ours) == "local"
        && Text(difference.Oracle) is { } source && source != "local"
        && difference.Comparison.WireLacksText(source)
        && difference.Comparison.Warnings.Contains("assumed-terminology " + difference.OwnerPath(4));

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static DateTimeOffset? Instant(string text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset instant) ? instant : null;

    [GeneratedRegex(@"^[0-9]+\.[0-9]+\.[0-9]+$")]
    private static partial Regex Release();
}
