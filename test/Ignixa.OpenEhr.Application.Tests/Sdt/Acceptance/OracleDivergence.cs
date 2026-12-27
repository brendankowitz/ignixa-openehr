// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// A narrow classifier for a canonical difference between our readback of an accepted EHRbase fixture and EHRbase's
/// canonical readback of the same case: the change, the member <see cref="RelativeMember"/> (attributes joined by
/// <c>/</c>) of an object of RM type <see cref="OwnerType"/>, and a predicate that must hold on both sides and on the
/// posted wire. <see cref="ExpectedHits"/> pins how many differences the rule classifies per <c>stack/format</c>.
/// </summary>
/// <remarks>
/// The five <c>sdt-*</c> rules are the Sdt README's documented divergences, restated from the Sdt oracle tests
/// (<c>test/Ignixa.OpenEhr.Sdt.Tests/Oracle/composition-differences.json</c> and <c>CompositionOraclePredicates.cs</c>),
/// which this project cannot reference, with the same scopes: committing through the server must add no difference to
/// what the format read gives. The pinned counts are not the Core ones: they cover the server-admitted subset of the
/// oracle cases, so they differ from the Core Sdt oracle counts (<c>sdt-rm-version</c> is 98 and 10 for stacks A and C
/// here, against 103 and 24 in Core). One narrowing is forced by the Application boundary: a create reports its
/// warnings counted by code, without paths, so where the source predicate requires a warning at the differing node
/// (<c>defaulted-time</c>, <c>assumed-terminology</c>) this one requires that code among the create's warnings.
/// <c>server-uid</c> is the server's: the root uid is the version uid the create assigned, where EHRbase's capture holds
/// its normalized placeholder. No server time field is waived: a composition carries none.
/// </remarks>
public sealed partial record OracleDivergence(
    string Id,
    string OwnerType,
    string RelativeMember,
    CanonicalChange Change,
    Func<OracleRoundTrip, CanonicalDifference, bool> Predicate,
    IReadOnlyDictionary<string, int> ExpectedHits)
{
    /// <summary>The root uid EHRbase's captures hold in place of the version uid it assigned.</summary>
    public const string PlaceholderUid = "{{COMPOSITION:canonical}}::{{SYSTEM_ID}}::1";

    private const string ArchetypeDetails = "_archetype_details";

    public static IReadOnlyList<OracleDivergence> All { get; } =
    [
        new("server-uid", "COMPOSITION", "uid/value", CanonicalChange.Differs, ServerUid, Hits(a: 44, c: 5)),
        new("sdt-rm-version", "ARCHETYPED", "rm_version", CanonicalChange.Differs, RmVersionDerived, Hits(a: 98, c: 10)),
        new("sdt-child-template", "ARCHETYPED", "template_id", CanonicalChange.OracleOnly, ChildTemplateIdNotDerived, Hits(a: 54, c: 5)),
        new("sdt-source-archetype", "ARCHETYPED", "archetype_id/value", CanonicalChange.Differs, CompositionArchetypeOnEntry, Hits(a: 4)),
        new("sdt-history-origin", "HISTORY", "origin/value", CanonicalChange.Differs, OriginFromEarliestEvent, Hits(a: 17)),
        new("sdt-ordinal-term", "DV_ORDINAL", "symbol/defining_code/terminology_id/value", CanonicalChange.Differs, OrdinalTerminologyAssumedLocal, Hits(a: 2)),
    ];

    /// <summary>Returns the rules that classify <paramref name="difference"/>; exactly one is expected.</summary>
    public static OracleDivergence[] Classify(OracleRoundTrip roundTrip, CanonicalDifference difference) =>
        [.. All.Where(rule => rule.Covers(difference) && rule.Predicate(roundTrip, difference))];

    /// <summary>Returns <see langword="true"/> when the change and member of <paramref name="difference"/> match.</summary>
    public bool Covers(CanonicalDifference difference)
    {
        string[] member = RelativeMember.Split('/');
        var steps = difference.Steps;
        return difference.Change == Change
            && steps.Length >= member.Length
            && steps[^member.Length].OwnerType == OwnerType
            && member.Select((attribute, index) => steps[steps.Length - member.Length + index].Attribute == attribute).All(equal => equal);
    }

    public override string ToString() => Id;

    private static Dictionary<string, int> Hits(int a, int c = 0)
    {
        var hits = new Dictionary<string, int>(StringComparer.Ordinal) { ["A/flat"] = a, ["A/structured"] = a };
        if (c > 0)
        {
            hits["C/flat"] = c;
            hits["C/structured"] = c;
        }

        return hits;
    }

    private static bool ServerUid(OracleRoundTrip roundTrip, CanonicalDifference difference) =>
        difference.Steps.Length == 2
        && Text(difference.Ours) == roundTrip.VersionUid
        && Text(difference.Oracle) == PlaceholderUid;

    private static bool RmVersionDerived(OracleRoundTrip roundTrip, CanonicalDifference difference) =>
        Text(difference.Ours) == RmRelease.Version
        && Text(difference.Oracle) is { } source && Release().IsMatch(source) && source != RmRelease.Version
        && roundTrip.WireLacksKeyPart(ArchetypeDetails)
        && roundTrip.WireLacksText(source);

    private static bool ChildTemplateIdNotDerived(OracleRoundTrip roundTrip, CanonicalDifference difference)
    {
        string templateId = roundTrip.Case.TemplateId;
        return difference.Steps.Length > 2
            && difference.Steps[^1].OursOwner is not null
            && Text(difference.Oracle?["value"]) == templateId
            && Text(roundTrip.Ours["archetype_details"]?["template_id"]?["value"]) == templateId
            && Text(roundTrip.Oracle["archetype_details"]?["template_id"]?["value"]) == templateId
            && roundTrip.WireLacksKeyPart(ArchetypeDetails);
    }

    private static bool CompositionArchetypeOnEntry(OracleRoundTrip roundTrip, CanonicalDifference difference)
    {
        if (difference.Steps.Length < 4)
        {
            return false;
        }

        JsonObject? ours = difference.Steps[^3].OursOwner;
        JsonObject? oracle = difference.Steps[^3].OracleOwner;
        string? nodeId = Text(ours?["archetype_node_id"]);
        string? composition = Text(roundTrip.Oracle["archetype_node_id"]);
        return ours is not null && oracle is not null
            && Text(ours["_type"]) is { } type && type != "COMPOSITION"
            && composition is not null && composition.StartsWith("openEHR-EHR-COMPOSITION.", StringComparison.Ordinal)
            && Text(difference.Oracle) == composition
            && Text(difference.Ours) == nodeId && nodeId != composition
            && Text(oracle["archetype_node_id"]) == nodeId
            && roundTrip.WireLacksKeyPart(ArchetypeDetails);
    }

    private static bool OriginFromEarliestEvent(OracleRoundTrip roundTrip, CanonicalDifference difference)
    {
        if (Text(difference.Ours) is not { } ours || Text(difference.Oracle) is not { } oracle)
        {
            return false;
        }

        string?[] times = [.. (difference.Steps[^2].OursOwner?["events"]?.AsArray() ?? []).Select(item => Text(item?["time"]?["value"]))];
        return times.Length > 0 && times.All(time => time is not null)
            && times.Contains(ours)
            && times.All(time => Instant(time!) is { } instant && Instant(ours) is { } earliest && earliest <= instant)
            && roundTrip.WireLacksKeyPart("history_origin")
            && roundTrip.WireLacksText(oracle)
            && roundTrip.CreateWarned("defaulted-time");
    }

    private static bool OrdinalTerminologyAssumedLocal(OracleRoundTrip roundTrip, CanonicalDifference difference) =>
        Text(difference.Ours) == "local"
        && Text(difference.Oracle) is { } source && source != "local"
        && roundTrip.WireLacksText(source)
        && roundTrip.CreateWarned("assumed-terminology");

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static DateTimeOffset? Instant(string text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset instant) ? instant : null;

    [GeneratedRegex(@"^[0-9]+\.[0-9]+\.[0-9]+$")]
    private static partial Regex Release();
}
