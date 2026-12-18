// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Sdt.Tests.Compositions;
using Ignixa.OpenEhr.Sdt.Tests.Oracle;
using Xunit.Abstractions;
using static Ignixa.OpenEhr.Sdt.Tests.Limits.LimitHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// Every <see cref="SdtFormatOptions"/> limit of a read, through the public formats on whole EHRbase readbacks, with every
/// other limit at its loose default (design section 7): the read succeeds at the measured need and is refused with the
/// limit's code one below it. Where the quantity is a property of the document it is measured independently
/// (<see cref="CompositionWriteLimitTests.Measure"/>) and must equal the smallest accepted limit; the ledger counters
/// (nodes, text, work) and the diagnostic need are pinned.
/// </summary>
public class SdtReadLimitTests(ITestOutputHelper output)
{
    /// <summary>Each limit, shape and pinned need of its subject document.</summary>
    public static TheoryData<string, bool, int> Pins => new()
    {
        { "input", false, 1241 }, { "input", true, 868 },
        { "keys", false, 28 }, { "keys", true, 39 },
        { "key-length", false, 49 }, { "key-length", true, 51 },
        { "segments", false, 3 }, { "segments", true, 3 },
        { "suffixes", false, 2 }, { "suffixes", true, 2 },
        { "index", false, 1 }, { "index", true, 1 },
        { "array", false, 2 }, { "array", true, 2 },
        { "value", false, 45 }, { "value", true, 45 },
        { "depth", false, 7 }, { "depth", true, 7 },
        { "nodes", false, 35 }, { "nodes", true, 35 },
        { "text", false, 1624 }, { "text", true, 1166 },
        { "work", false, 1967 }, { "work", true, 1756 },
        { "issues", false, 3 }, { "issues", true, 3 },
    };

    [Theory]
    [MemberData(nameof(Pins))]
    public void GivenALimitAtItsMeasuredNeed_WhenAReadbackIsRead_ThenItIsAcceptedAndOneBelowIsRefusedWithItsCode(string limit, bool structured, int pinned)
    {
        (CompositionOracleCase oracleCase, string json) = Subject(limit, structured);
        (string code, Func<SdtFormatOptions, int, SdtFormatOptions> set, int ceiling) = Limit(limit);
        SdtReadResult ReadAt(int value) => Read(oracleCase, structured, json, set(Options(), value));
        var measures = CompositionWriteLimitTests.Measure(json, structured);

        int need = SmallestAccepted(ReadAt, 1, ceiling, code);
        output.WriteLine($"{limit} {(structured ? "STRUCTURED" : "FLAT")}: need {need}");

        int? independent = limit switch
        {
            "input" => Encoding.UTF8.GetByteCount(json),
            "keys" => Math.Max(measures.Properties, measures.Leaves),
            "key-length" => measures.MaxKeyLength,
            "segments" => measures.MaxSegments,
            "suffixes" => measures.MaxSuffixes,
            "index" => measures.MaxIndex,
            "array" => measures.MaxArrayLength,
            "value" => measures.MaxValueBytes,
            _ => null,
        };
        if (independent is { } measured)
        {
            need.ShouldBe(measured, "the smallest accepted limit is the document's own measure");
        }

        if (limit == "depth")
        {
            need.ShouldBeGreaterThanOrEqualTo(measures.MaxDepth, "JSON depth is one of the three depths");
        }

        need.ShouldBe(pinned);
        ReadAt(need).IsSuccess.ShouldBeTrue();
        ReadAt(need - 1).Issues.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            issue => issue.Code.ShouldBe(code),
            issue => issue.Message.ShouldBe("Format limit exceeded."),
            issue => issue.Path.ShouldBe("/"),
            issue => issue.Kind.ShouldBe(SdtIssueKind.Limit));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenOnlyIndexZero_WhenReadWithMaxIndexZero_ThenAcceptedAndAnIndexOneIsRefused(bool structured)
    {
        var observation = Case(Observation);
        var nested = Case(Nested);

        Read(observation, structured, Wire(observation, structured), Options(o => o with { MaxIndex = 0 })).IsSuccess.ShouldBeTrue();
        Read(nested, structured, Wire(nested, structured), Options(o => o with { MaxIndex = 0 })).Issues.ShouldHaveSingleItem().Code.ShouldBe("index-limit");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenANodeWithAFiniteTemplateMaximum_WhenReadAtTheMaximumAndOneAbove_ThenOnlyTheOccurrenceBeyondItIsRefused(bool structured)
    {
        // validation_section_test_5 has max 5 in its web template: indices 0 to 4.
        WebTemplate template = CompositionHarness.Template(OptFixtures.CardinalityOfSection);
        template.Tree.Children.Single(child => child.Id == "validation_section_test_5").Max.ShouldBe(5);

        Read(template, structured, Sections(template, 5, structured), Options()).IsSuccess.ShouldBeTrue();
        SdtIssue refusal = Read(template, structured, Sections(template, 6, structured), Options()).Issues.ShouldHaveSingleItem();
        (refusal.Code, refusal.Message).ShouldBe(("cardinality", "Invalid occurrence count."));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 30)]
    public void GivenAFlatThumbnailChain_WhenRead_ThenEachNestedValueCountsAgainstMaxDepth(bool structured, int links)
    {
        // Each thumbnail is one more RM object below the multimedia value, as the writer's graph walk counts it. FLAT keeps the\n        // JSON depth constant, so the RM depth is the need (a STRUCTURED chain also nests two JSON containers per thumbnail).
        var action = Case(MultimediaCase);
        string plain = Wire(action, structured);
        string chained = Wire(action, structured, wire => AddThumbnails(wire, structured, links));
        int Need(string json) => SmallestAccepted(depth => Read(action, structured, json, Options(o => o with { MaxDepth = depth })), 1, 128, "depth-limit");

        Need(chained).ShouldBe(Need(plain) + links);
    }

    [Fact]
    public void GivenTheNestingCeiling_WhenOptionsAreSet_ThenDepthAndSegmentsAcceptAtMost256()
    {
        new SdtFormatOptions { MaxDepth = SdtFormatOptions.MaxNestingCeiling, MaxSegments = SdtFormatOptions.MaxNestingCeiling }.MaxDepth.ShouldBe(256);
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxDepth = 257 });
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxSegments = 257 });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAFragmentNestedBeyondTheCeiling_WhenReadAtTheCeiling_ThenDepthLimitBeforeTheSerializerSeesIt(bool structured)
    {
        var observation = Case(Observation);
        string json = Wire(observation, structured, wire => AddRawComposer(wire, structured, "deep", Nest(300)));

        SdtIssue refusal = Read(observation, structured, json, Options(o => o with { MaxDepth = SdtFormatOptions.MaxNestingCeiling })).Issues.ShouldHaveSingleItem();

        refusal.Code.ShouldBe("depth-limit");
    }

    /// <summary>The subject document of a limit: the observation readback, or one that reaches the limit.</summary>
    private static (CompositionOracleCase Case, string Json) Subject(string limit, bool structured)
    {
        switch (limit)
        {
            case "suffixes":
                // A coded link meaning is the only two-suffix field (Simplified Formats 4.2.5).
                var observation = Case(Observation);
                return (observation, Wire(observation, structured, wire => AddLink(wire, structured)));
            case "index":
                var nested = Case(Nested);
                return (nested, Wire(nested, structured));
            case "array" when structured:
                // The two links are one position-indexed array.
                var links = Case(Nested);
                return (links, Wire(links, structured));
            case "array":
                // FLAT has no arrays of its own: a fragment's array counts.
                var composer = Case(Observation);
                return (composer, Wire(composer, structured, wire => AddRawComposer(wire, structured, "identifiers", Identifiers())));
            default:
                var subject = Case(Observation);
                return (subject, Wire(subject, structured));
        }
    }

    private static (string Code, Func<SdtFormatOptions, int, SdtFormatOptions> Set, int Ceiling) Limit(string limit) => limit switch
    {
        "input" => ("input-limit", (o, n) => o with { MaxInputBytes = n }, 1 << 20),
        "keys" => ("key-limit", (o, n) => o with { MaxKeys = n }, 100_000),
        "key-length" => ("key-length-limit", (o, n) => o with { MaxKeyLength = n }, 4096),
        "segments" => ("segment-limit", (o, n) => o with { MaxSegments = n }, 128),
        "suffixes" => ("suffix-limit", (o, n) => o with { MaxSuffixes = n }, 2),
        "index" => ("index-limit", (o, n) => o with { MaxIndex = n }, 99_999),
        "array" => ("array-limit", (o, n) => o with { MaxArrayLength = n }, 100_000),
        "value" => ("value-limit", (o, n) => o with { MaxValueBytes = n }, 1 << 20),
        "depth" => ("depth-limit", (o, n) => o with { MaxDepth = n }, 128),
        "nodes" => ("node-limit", (o, n) => o with { MaxNodes = n }, 200_000),
        "text" => ("text-limit", (o, n) => o with { MaxTextCharacters = n }, 1 << 20),
        "work" => ("work-limit", (o, n) => o with { MaxWorkUnits = n }, 4_000_000),
        "issues" => ("diagnostic-limit", (o, n) => o with { MaxIssues = n }, 1024),
        _ => throw new ArgumentOutOfRangeException(nameof(limit), limit, "Unknown limit."),
    };

    private static void AddLink(JsonObject wire, bool structured)
    {
        if (structured)
        {
            wire["minimal"]!["_link"] = new JsonArray(new JsonObject
            {
                ["|type"] = "t",
                ["|target"] = "ehr://target",
                ["|meaning|code"] = "c",
                ["|meaning|value"] = "m",
                ["|meaning|terminology"] = "local",
            });
        }
        else
        {
            wire["minimal/_link:0|type"] = "t";
            wire["minimal/_link:0|target"] = "ehr://target";
            wire["minimal/_link:0|meaning|code"] = "c";
            wire["minimal/_link:0|meaning|value"] = "m";
            wire["minimal/_link:0|meaning|terminology"] = "local";
        }
    }

    /// <summary>The readback whose action carries a multimedia value.</summary>
    internal const string MultimediaCase = "minimal_action.composition.extdatetimes.-97ee92ae";

    /// <summary>Nests <paramref name="links"/> thumbnails below the action's multimedia value, each with its required parts.</summary>
    internal static void AddThumbnails(JsonObject wire, bool structured, int links)
    {
        if (structured)
        {
            JsonObject current = wire["minimal"]!["minimal"]![0]!["multimedia"]![0]!.AsObject();
            for (int level = 0; level < links; level++)
            {
                var thumbnail = new JsonObject { ["|mediatype"] = "image/png", ["|size"] = 1 };
                current["_thumbnail"] = new JsonArray(thumbnail);
                current = thumbnail;
            }

            return;
        }

        for (int level = 1; level <= links; level++)
        {
            string key = "minimal/minimal:0/multimedia" + string.Concat(Enumerable.Repeat("/_thumbnail", level));
            wire[key + "|mediatype"] = "image/png";
            wire[key + "|size"] = 1;
        }
    }

    /// <summary>Replaces the composer by a named party fragment with one more member.</summary>
    internal static void AddRawComposer(JsonObject wire, bool structured, string member, JsonNode value)
    {
        var raw = new JsonObject { ["_type"] = "PARTY_IDENTIFIED", ["name"] = "N", [member] = value };
        if (structured)
        {
            wire["minimal"]!["composer"] = new JsonArray(new JsonObject { ["|raw"] = raw });
        }
        else
        {
            foreach (string key in wire.Select(property => property.Key).Where(key => key.StartsWith("minimal/composer|", StringComparison.Ordinal)).ToArray())
            {
                wire.Remove(key);
            }

            wire["minimal/composer|raw"] = raw;
        }
    }

    /// <summary>Two identifiers of a party, as a fragment member.</summary>
    private static JsonNode Identifiers() => new JsonArray(
        new JsonObject { ["_type"] = "DV_IDENTIFIER", ["id"] = "1" },
        new JsonObject { ["_type"] = "DV_IDENTIFIER", ["id"] = "2" });

    /// <summary><paramref name="levels"/> nested arrays.</summary>
    internal static JsonNode Nest(int levels)
    {
        JsonNode node = new JsonArray();
        for (int level = 1; level < levels; level++)
        {
            node = new JsonArray(node);
        }

        return node;
    }

    /// <summary>A document with <paramref name="count"/> occurrences of the five-at-most section, each with only its name.</summary>
    private static string Sections(WebTemplate template, int count, bool structured)
    {
        string root = template.Tree.Id;
        var wire = new JsonObject
        {
            [$"{root}/language|code"] = "en",
            [$"{root}/language|terminology"] = "ISO_639-1",
            [$"{root}/territory|code"] = "UY",
            [$"{root}/territory|terminology"] = "ISO_3166-1",
            [$"{root}/composer|name"] = "C",
            [$"{root}/category|code"] = "431",
            [$"{root}/category|value"] = "persistent",
            [$"{root}/category|terminology"] = "openehr",
        };
        for (int index = 0; index < count; index++)
        {
            wire[$"{root}/validation_section_test_5:{index}/_name"] = "Validation section test #5";
        }

        return structured ? ToStructured(wire) : wire.ToJsonString();
    }

    /// <summary>The STRUCTURED form of a FLAT document whose keys have at most one suffix (indices as array positions).</summary>
    private static string ToStructured(JsonObject flat)
    {
        var root = new JsonObject();
        foreach (var (key, value) in flat)
        {
            string[] parts = key.Split('|');
            string[] segments = parts[0].Split('/');
            JsonObject current = root;
            for (int index = 0; index < segments.Length; index++)
            {
                string[] named = segments[index].Split(':');
                bool last = index == segments.Length - 1;
                if (index == 0)
                {
                    current = (JsonObject)(current[named[0]] ??= new JsonObject());
                    continue;
                }

                var items = (JsonArray)(current[named[0]] ??= new JsonArray());
                int position = named.Length > 1 ? int.Parse(named[1], System.Globalization.CultureInfo.InvariantCulture) : 0;
                while (items.Count <= position)
                {
                    items.Add(new JsonObject());
                }

                if (last && parts.Length == 1)
                {
                    items[position] = value!.DeepClone();
                }
                else
                {
                    current = (JsonObject)items[position]!;
                    if (last)
                    {
                        current["|" + parts[1]] = value!.DeepClone();
                    }
                }
            }
        }

        return root.ToJsonString();
    }
}
