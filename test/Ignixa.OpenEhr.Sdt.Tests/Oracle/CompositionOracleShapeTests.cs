// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Sdt.Tests.Compositions;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// The wire shapes of the EHRbase composition readbacks that bind without a canonical difference, measured per stack and
/// format and pinned under the README divergence ids that describe them (design section 8: successful shape and coverage
/// assertions, kept apart from the rules for unequal canonical values). Each measure counts what the wire carries and
/// checks what the read made of it; <see cref="CompositionOracleTests"/> shows that nothing of it was lost.
/// </summary>
public class CompositionOracleShapeTests(ITestOutputHelper output)
{
    private static readonly Lazy<(CompositionComparison Comparison, CompositionComparison? Flat)[]> Comparisons = new(() =>
    {
        var comparisons = new List<(CompositionComparison, CompositionComparison?)>();
        foreach (var oracleCase in CompositionOracleCases.LoadAll())
        {
            var flat = CompositionOracleComparer.Compare(oracleCase, CompositionOracleFormat.Flat);
            comparisons.Add((flat, null));
            comparisons.Add((CompositionOracleComparer.Compare(oracleCase, CompositionOracleFormat.Structured), flat));
        }

        return [.. comparisons];
    });

    /// <summary>The pinned measures: README id, measure, then the counts for A/flat, A/structured, C/flat, C/structured.</summary>
    public static TheoryData<string, string, int, int, int, int> Pins => new()
    {
        { "sdt-root", "alternate-root", 46, 46, 12, 12 },
        { "sdt-context", "root-start-time-and-setting", 43, 43, 12, 12 },
        { "sdt-context", "root-participations", 37, 37, 11, 11 },
        { "sdt-second-id", "second-sibling-alias", 3, 3, 0, 0 },
        { "sdt-structured-value", "value-carrier", 0, 16, 0, 7 },
        { "sdt-structured-value", "position-indexed-items", 0, 4, 0, 0 },
        { "sdt-party-ref", "composer-reference", 46, 46, 12, 12 },
        { "sdt-related", "related-performer", 37, 37, 11, 11 },
        { "sdt-mode", "mode-text", 37, 37, 11, 11 },
        { "sdt-ordinal-term", "ordinal-without-terminology", 7, 7, 4, 4 },
        { "sdt-ordinal-term", "ordinal-assumed-local", 2, 2, 0, 0 },
        { "sdt-media-term", "media-without-terminology", 2, 2, 0, 0 },
        { "sdt-implied-identity", "name-override", 11, 11, 5, 5 },
        { "sdt-implied-identity", "uid", 46, 46, 12, 12 },
        { "sdt-implied-identity", "names-not-on-wire", 253, 253, 43, 43 },
        { "sdt-implied-identity", "node-ids-not-on-wire", 264, 264, 48, 48 },
    };

    [Theory]
    [MemberData(nameof(Pins))]
    public void GivenEveryTriple_WhenAShapeIsMeasured_ThenItsCountPerStackAndFormatIsPinnedAndTheReadKeptIt(string divergence, string measure, int aFlat, int aStructured, int cFlat, int cStructured)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal) { ["A/flat"] = 0, ["A/structured"] = 0, ["C/flat"] = 0, ["C/structured"] = 0 };
        foreach (var (comparison, flat) in Comparisons.Value)
        {
            counts[CompositionOracleRule.Scope(comparison.Case.Stack, comparison.Format)] += Measure(measure, comparison, flat);
        }

        output.WriteLine($"{divergence} {measure}: {string.Join(", ", counts.Select(entry => $"{entry.Key} {entry.Value}"))}");
        counts.ShouldBe(new Dictionary<string, int>(StringComparer.Ordinal) { ["A/flat"] = aFlat, ["A/structured"] = aStructured, ["C/flat"] = cFlat, ["C/structured"] = cStructured });
    }

    private static int Measure(string measure, CompositionComparison comparison, CompositionComparison? flat)
    {
        WebTemplate template = CompositionHarness.Template(comparison.Case.OptFile);
        string root = Root(comparison);
        var fields = comparison.WireFields;
        switch (measure)
        {
            case "alternate-root":
                return root == template.Tree.Id ? 0 : 1;
            case "root-start-time-and-setting":
                bool rooted = fields.Any(field => field.Key == root + "/start_time") && fields.Any(field => field.Key.StartsWith(root + "/setting|", StringComparison.Ordinal));
                if (rooted)
                {
                    comparison.Ours["context"]!["start_time"]!["value"]!.GetValue<string>().ShouldBe(fields.Single(field => field.Key == root + "/start_time").Text);
                }

                return rooted ? 1 : 0;
            case "root-participations":
                int groups = ParticipationGroups(comparison, root);
                (comparison.Ours["context"]?["participations"]?.AsArray().Count ?? 0).ShouldBe(groups, comparison.ToString());
                Objects(comparison.Ours).Where(obj => obj.ContainsKey("other_participations")).ShouldBeEmpty("root participations are context participations only");
                return groups;
            case "second-sibling-alias":
                return fields.Any(field => field.Key.Split('/', '|').Contains("minimal2")) ? 1 : 0;
            case "value-carrier":
                // STRUCTURED carries a bare value beside its sibling parts as "|value" where FLAT spells the bare key.
                return flat is null ? 0 : fields.Count(field => field.Key.EndsWith("|value", StringComparison.Ordinal)
                    && flat.WireFields.Any(other => other.Key == field.Key[..^"|value".Length])
                    && !flat.WireFields.Any(other => other.Key == field.Key));
            case "position-indexed-items":
                return comparison.Format == CompositionOracleFormat.Structured ? ArraysWithSeveralItems(comparison.Wire) : 0;
            case "composer-reference":
                string? id = fields.SingleOrDefault(field => field.Key == root + "/composer|id")?.Text;
                if (id is null)
                {
                    return 0;
                }

                fields.ShouldNotContain(field => field.Key.StartsWith(root + "/composer|id_scheme", StringComparison.Ordinal));
                JsonNode reference = comparison.Ours["composer"]!["external_ref"]!;
                reference["id"]!["_type"]!.GetValue<string>().ShouldBe("HIER_OBJECT_ID");
                reference["id"]!["value"]!.GetValue<string>().ShouldBe(id);
                reference["id"]!.AsObject().ContainsKey("scheme").ShouldBeFalse();
                reference["namespace"]!.GetValue<string>().ShouldBe(fields.Single(field => field.Key == root + "/composer|id_namespace").Text);
                reference["type"]!.GetValue<string>().ShouldBe("PERSON");
                comparison.Warnings.ShouldContain("assumed-reference /composer");
                return 1;
            case "related-performer":
                int related = fields.Count(field => field.Key == root + "/_participation/relationship|code");
                (comparison.Ours["context"]?["participations"]?.AsArray().Count(p => p!["performer"]!["_type"]!.GetValue<string>() == "PARTY_RELATED") ?? 0).ShouldBe(related);
                return related;
            case "mode-text":
                int modes = fields.Count(field => field.Key == root + "/_participation|mode");
                fields.Where(field => field.Key == root + "/_participation|mode").ShouldAllBe(field => field.Text == CompositionOracleComparer.ModeNotSpecified.Display);
                (comparison.Ours["context"]?["participations"]?.AsArray().Count(p => p!["mode"]!["defining_code"]!["code_string"]!.GetValue<string>() == "193"
                    && p["mode"]!["defining_code"]!["terminology_id"]!["value"]!.GetValue<string>() == "openehr") ?? 0).ShouldBe(modes);
                return modes;
            case "ordinal-without-terminology":
                string[] ordinals = [.. fields.Where(field => field.Key.EndsWith("|ordinal", StringComparison.Ordinal)).Select(field => field.Key[..^"|ordinal".Length])];
                ordinals.ShouldAllBe(key => !fields.Any(field => field.Key == key + "|terminology"));
                Objects(comparison.Ours).Count(obj => obj["_type"]?.GetValue<string>() == "DV_ORDINAL"
                    && obj["symbol"]!["defining_code"]!["terminology_id"]!["value"]!.GetValue<string>() == "local").ShouldBe(ordinals.Length);
                return ordinals.Length;
            case "ordinal-assumed-local":
                // Only an ordinal whose template lists no symbol terminology is assumed local, with a warning.
                return comparison.Warnings.Count(warning => warning.StartsWith("assumed-terminology ", StringComparison.Ordinal));
            case "media-without-terminology":
                int media = fields.Count(field => field.Key.EndsWith("|mediatype", StringComparison.Ordinal));
                Objects(comparison.Ours).Count(obj => obj["_type"]?.GetValue<string>() == "DV_MULTIMEDIA"
                    && obj["media_type"]!["terminology_id"]!["value"]!.GetValue<string>() == "IANA_media-types").ShouldBe(media);
                return media;
            case "name-override":
                return fields.Count(field => field.Key.EndsWith("/_name", StringComparison.Ordinal));
            case "uid":
                var uid = fields.SingleOrDefault(field => field.Key == root + "/_uid");
                if (uid is not null)
                {
                    comparison.Ours["uid"]!["value"]!.GetValue<string>().ShouldBe(uid.Text);
                }

                return uid is null ? 0 : 1;
            case "names-not-on-wire":
                // Locatable names the wire does not carry are derived from the template; a mismatch would be a difference.
                return Objects(comparison.Oracle).Count(obj => obj.ContainsKey("archetype_node_id")
                    && obj["name"]?["value"]?.GetValue<string>() is { } name && comparison.WireLacksText(name));
            case "node-ids-not-on-wire":
                return Objects(comparison.Oracle).Count(obj => obj["archetype_node_id"]?.GetValue<string>() is { } nodeId && comparison.WireLacksText(nodeId));
            default:
                throw new ArgumentOutOfRangeException(nameof(measure), measure, "Unknown measure.");
        }
    }

    private static string Root(CompositionComparison comparison) =>
        comparison.WireFields.Select(field => field.Key.Split('/', '|')[0]).First(segment => segment != "ctx");

    private static int ParticipationGroups(CompositionComparison comparison, string root) => comparison.Format == CompositionOracleFormat.Flat
        ? comparison.Wire.AsObject().Select(property => property.Key).Where(key => key.StartsWith(root + "/_participation:", StringComparison.Ordinal))
            .Select(key => key.Split('/', '|')[1]).Distinct().Count()
        : comparison.Wire[root]?["_participation"]?.AsArray().Count ?? 0;

    private static int ArraysWithSeveralItems(JsonNode? node) => node switch
    {
        JsonObject obj => obj.Sum(property => ArraysWithSeveralItems(property.Value)),
        JsonArray array => (array.Count > 1 ? 1 : 0) + array.Sum(ArraysWithSeveralItems),
        _ => 0,
    };

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject obj => obj.Select(property => property.Value).SelectMany(Objects).Prepend(obj),
        JsonArray array => array.SelectMany(Objects),
        _ => [],
    };
}
