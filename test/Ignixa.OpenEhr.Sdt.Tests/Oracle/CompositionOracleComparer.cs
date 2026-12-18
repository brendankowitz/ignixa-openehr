// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Sdt.Tests.Compositions;
using Ignixa.OpenEhr.Sdt.Tests.Objects;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// Reads a captured wire document through the public <see cref="FlatFormat"/> or <see cref="StructuredFormat"/> with the
/// case's web template, and diffs the result against EHRbase's canonical readback of the case as typed canonical JSON:
/// both sides are RM compositions serialized by <see cref="OpenEhrJson"/> (EHRbase's normalized placeholder UIDs stay
/// strings). Objects are compared member by member, every leaf included; list items are aligned by archetype node id and
/// name (the name discriminator) with an occurrence ordinal among equal keys, other list items by position, so a missing
/// or extra item is its own difference and a runtime type change shows as a differing <c>_type</c>. Aligned items whose
/// order differs give an <see cref="CompositionChange.Order"/> difference on the list.
/// </summary>
internal static class CompositionOracleComparer
{
    /// <summary>
    /// The caller terminology row for participation mode 193 "not specified" (openEHR terminology, group
    /// <c>participation mode</c>), the only mode the captures use. The vendor README ("Emitter omissions") measures that
    /// FLAT and STRUCTURED carry only the mode text, and EHRbase's parser re-derives the code from its bundled
    /// terminology; this package bundles none, so the comparison supplies the row as caller data.
    /// </summary>
    public static readonly SdtTerminologyRow ModeNotSpecified = ObjectHarness.NotSpecified;

    /// <summary>The options of every oracle read: the fixed test clock and <see cref="ModeNotSpecified"/>.</summary>
    public static SdtFormatOptions Options { get; } = new() { TerminologyRows = [ModeNotSpecified] };

    /// <summary>
    /// Reads the case's captured <paramref name="format"/> document (or <paramref name="wire"/> in its place) and compares
    /// the result with the case's canonical readback. A refused read fails: read failures are never waived.
    /// </summary>
    public static CompositionComparison Compare(CompositionOracleCase oracleCase, CompositionOracleFormat format, JsonNode? wire = null, SdtFormatOptions? options = null)
    {
        JsonNode document = wire ?? JsonNode.Parse(OptFixtures.Text(oracleCase.File(format)))!;
        SdtReadResult read = Read(oracleCase, format, document, options ?? Options);
        if (!read.IsSuccess)
        {
            SdtIssue refusal = read.Issues[0];
            throw new ShouldAssertException($"{oracleCase} {format}: the read was refused {refusal.Code} at '{refusal.Path}' (field {refusal.FieldOrdinal}).");
        }

        return new CompositionComparison(
            oracleCase,
            format,
            document,
            Typed(CompositionHarness.Canonical(read.Composition)),
            Typed(CompositionHarness.Canonical(OpenEhrJson.Deserialize(OptFixtures.Text(oracleCase.CanonicalFile), "COMPOSITION"))),
            [.. read.Issues.Select(issue => issue.Code + " " + issue.Path)]);
    }

    /// <summary>Reads <paramref name="document"/> in <paramref name="format"/> with the case's web template.</summary>
    public static SdtReadResult Read(CompositionOracleCase oracleCase, CompositionOracleFormat format, JsonNode document, SdtFormatOptions options)
    {
        WebTemplate template = CompositionHarness.Template(oracleCase.OptFile);
        string json = document.ToJsonString();
        return format == CompositionOracleFormat.Flat
            ? CompositionHarness.ReadFlat(template, json, options)
            : CompositionHarness.ReadStructured(template, json, options);
    }

    /// <summary>Diffs <see cref="CompositionComparison.Ours"/> against <see cref="CompositionComparison.Oracle"/>.</summary>
    public static IReadOnlyList<CompositionDifference> Diff(CompositionComparison comparison)
    {
        var differences = new List<CompositionDifference>();
        Objects(comparison, comparison.Ours, comparison.Oracle, [], differences);
        return differences;
    }

    private static JsonObject Typed(string canonical) => JsonNode.Parse(canonical)!.AsObject();

    private static void Objects(CompositionComparison comparison, JsonObject? ours, JsonObject? oracle, ImmutableArray<CompositionStep> path, List<CompositionDifference> differences)
    {
        string ownerType = (ours ?? oracle)!["_type"]?.GetValue<string>() ?? "?";
        IEnumerable<string> members = (ours ?? []).Select(member => member.Key).Union((oracle ?? []).Select(member => member.Key), StringComparer.Ordinal).Order(StringComparer.Ordinal);
        foreach (string member in members)
        {
            JsonNode? left = ours?[member];
            JsonNode? right = oracle?[member];
            Values(comparison, left, right, path.Add(new CompositionStep(member, null, ownerType, ours, oracle)), differences);
        }
    }

    private static void Values(CompositionComparison comparison, JsonNode? ours, JsonNode? oracle, ImmutableArray<CompositionStep> path, List<CompositionDifference> differences)
    {
        switch (ours, oracle)
        {
            case (null, null):
                return;
            case (null, _):
                differences.Add(new CompositionDifference(comparison, path, CompositionChange.OracleOnly, null, oracle));
                return;
            case (_, null):
                differences.Add(new CompositionDifference(comparison, path, CompositionChange.OursOnly, ours, null));
                return;
            case (JsonObject left, JsonObject right):
                Objects(comparison, left, right, path, differences);
                return;
            case (JsonArray left, JsonArray right):
                Lists(comparison, left, right, path, differences);
                return;
            default:
                if (!JsonNode.DeepEquals(ours, oracle))
                {
                    differences.Add(new CompositionDifference(comparison, path, CompositionChange.Differs, ours, oracle));
                }

                return;
        }
    }

    private static void Lists(CompositionComparison comparison, JsonArray ours, JsonArray oracle, ImmutableArray<CompositionStep> path, List<CompositionDifference> differences)
    {
        var oracleByKey = Keys(oracle).Select((key, index) => (key, index)).ToDictionary(entry => entry.key, entry => entry.index);
        var matchedOracle = new HashSet<int>();
        var pairs = new List<(int Ours, int Oracle)>();
        CompositionStep list = path[^1];
        foreach (var (key, index) in Keys(ours).Select((key, index) => (key, index)))
        {
            ImmutableArray<CompositionStep> item = path.SetItem(path.Length - 1, list with { Ordinal = index });
            if (oracleByKey.TryGetValue(key, out int other))
            {
                matchedOracle.Add(other);
                pairs.Add((index, other));
                Values(comparison, ours[index], oracle[other], item, differences);
            }
            else
            {
                differences.Add(new CompositionDifference(comparison, item, CompositionChange.OursOnly, ours[index], null));
            }
        }

        for (int index = 0; index < oracle.Count; index++)
        {
            if (!matchedOracle.Contains(index))
            {
                differences.Add(new CompositionDifference(comparison, path.SetItem(path.Length - 1, list with { Ordinal = index }), CompositionChange.OracleOnly, null, oracle[index]));
            }
        }

        if (pairs.Zip(pairs.Skip(1)).Any(pair => pair.First.Oracle > pair.Second.Oracle))
        {
            differences.Add(new CompositionDifference(comparison, path, CompositionChange.Order, null, null));
        }
    }

    /// <summary>
    /// The alignment key of each item: archetype node id and name value for a locatable, nothing for any other item, each
    /// followed by its occurrence ordinal among the items with the same key.
    /// </summary>
    private static string[] Keys(JsonArray items)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        return
        [
            .. items.Select(item =>
            {
                string key = item is JsonObject obj && obj["archetype_node_id"] is JsonValue nodeId
                    ? nodeId.GetValue<string>() + "\u0000" + (obj["name"]?["value"]?.GetValue<string>() ?? string.Empty)
                    : string.Empty;
                int ordinal = seen.GetValueOrDefault(key);
                seen[key] = ordinal + 1;
                return key + "\u0000" + ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }),
        ];
    }
}
