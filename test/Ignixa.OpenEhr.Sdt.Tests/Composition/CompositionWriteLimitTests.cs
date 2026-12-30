// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// A written document is one the reader accepts with the same options (design section 7): for each read-side field
/// limit, the quantity is measured from the written document by an independent walk (the need); writing and reading
/// back succeed at the need and writing is refused with the limit's code one below it.
/// </summary>
public partial class CompositionWriteLimitTests
{
    private static WebTemplate Observation => Template(OptFixtures.MinimalObservation);

    public static TheoryData<string, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            foreach (string limit in new[] { "value", "escaped value", "fragment value", "keys", "key length", "segments", "index", "array", "fragment depth" })
            {
                cases.Add(limit, false);
                cases.Add(limit, true);
            }

            // FLAT has one object level: its depth need is the RM graph's, checked before planning.
            cases.Add("depth", true);
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void GivenALimitAtTheWrittenDocumentsNeed_WhenWrittenAndRead_ThenBothSucceedAndOneBelowTheWriteIsRefused(string limit, bool structured)
    {
        (WebTemplate template, Rm.Composition composition) = Subject(limit);
        Measures measures = Measure(Write(template, composition, structured, null), structured);
        (int need, string code, Func<int, SdtFormatOptions> options) = limit switch
        {
            "value" or "escaped value" or "fragment value" => (measures.MaxValueBytes, "value-limit", (Func<int, SdtFormatOptions>)(n => new SdtFormatOptions { MaxValueBytes = n })),
            "keys" => (measures.Properties, "key-limit", n => new SdtFormatOptions { MaxKeys = n }),
            "key length" => (measures.MaxKeyLength, "key-length-limit", n => new SdtFormatOptions { MaxKeyLength = n }),
            "segments" => (measures.MaxSegments, "segment-limit", n => new SdtFormatOptions { MaxSegments = n }),
            "index" => (measures.MaxIndex, "index-limit", n => new SdtFormatOptions { MaxIndex = n }),
            "array" => (measures.MaxArrayLength, "array-limit", n => new SdtFormatOptions { MaxArrayLength = n }),
            _ => (measures.MaxDepth, "depth-limit", n => new SdtFormatOptions { MaxDepth = n }),
        };

        string written = Write(template, composition, structured, options(need));
        SdtReadResult read = structured ? ReadStructured(template, written, options(need)) : ReadFlat(template, written, options(need));
        Canonical(read.Accepted()).ShouldBe(Canonical(composition));
        WriteRefusal(template, composition, structured, options(need - 1))
            .ShouldBe(new SdtIssue("/", code, "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit));
    }

    [Fact]
    public void GivenTheSubjects_ThenEachNeedIsTheIntendedPart()
    {
        Measure(WriteFlat(Observation, Subject("value").Composition), false).MaxValueBytes.ShouldBe(1002);
        Measure(WriteFlat(Observation, Subject("escaped value").Composition), false).MaxValueBytes.ShouldBe(6 * 500 + 2, "each é is written as \\u00E9");
        Measure(WriteStructured(NestedClusters.Template(8), Subject("depth").Composition), true).MaxDepth.ShouldBe(21);
        Measure(WriteFlat(NestedClusters.Template(8), Subject("depth").Composition), false).MaxDepth.ShouldBe(1);
        Measure(WriteFlat(NestedClusters.Template(1), Subject("array").Composition), false).MaxArrayLength.ShouldBe(5);
        Measure(WriteFlat(NestedClusters.Template(1), Subject("index").Composition), false).MaxIndex.ShouldBe(2);
    }

    [Fact]
    public void GivenATextOverTheDefaultValueLimit_WhenWritten_ThenValueLimitBeforeTheTextIsWritten()
    {
        Rm.Composition composition = Parse(CompositionReadTests.ObservationCanonical);
        Text(composition).Value = new string('x', 9_000_000);
        WriteRefusal(Observation, composition);

        long before = GC.GetAllocatedBytesForCurrentThread();
        SdtIssue refusal = WriteRefusal(Observation, composition);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        refusal.ShouldBe(new SdtIssue("/", "value-limit", "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit));
        allocated.ShouldBeLessThan(1024 * 1024, "the 9M-character text is refused by its length before it is encoded");
    }

    [Fact]
    public void GivenADepthOnlyStructuredExceeds_WhenWrittenAsFlat_ThenWritten()
    {
        (WebTemplate template, Rm.Composition composition) = Subject("depth");

        string flat = WriteFlat(template, composition, new SdtFormatOptions { MaxDepth = 20 });

        Canonical(ReadFlat(template, flat, new SdtFormatOptions { MaxDepth = 20 }).Accepted()).ShouldBe(Canonical(composition));
    }

    /// <summary>The template and composition whose written document needs most of the limit under test.</summary>
    private static (WebTemplate Template, Rm.Composition Composition) Subject(string limit)
    {
        Rm.Composition observation = Parse(CompositionReadTests.ObservationCanonical);
        switch (limit)
        {
            case "value":
                Text(observation).Value = new string('x', 1000);
                return (Observation, observation);
            case "escaped value":
                Text(observation).Value = new string('é', 500);
                return (Observation, observation);
            case "fragment value" or "fragment depth":
                // A non-derived name on the hidden item tree: the observation is one fragment, the largest and deepest value.
                ((Observation)observation.Content![0]).Data!.Events![0].Data!.Name = new DvText { Value = "Tree" };
                return (Observation, observation);
            case "index":
                return (NestedClusters.Template(1), NestedClusters.Composition(NestedClusters.Template(1), leaves: 3));
            case "array":
                // Five leaves in a fragment: a non-derived name on the admin entry's hidden item tree.
                Rm.Composition entry = NestedClusters.Composition(NestedClusters.Template(1), leaves: 5);
                ((AdminEntry)entry.Content![0]).Data!.Name = new DvText { Value = "Other tree" };
                return (NestedClusters.Template(1), entry);
            case "depth":
                return (NestedClusters.Template(8), NestedClusters.Composition(NestedClusters.Template(8), leaves: 1));
            default:
                return (Observation, observation);
        }
    }

    private static string Write(WebTemplate template, Rm.Composition composition, bool structured, SdtFormatOptions? options) =>
        structured ? WriteStructured(template, composition, options) : WriteFlat(template, composition, options);

    private static DvText Text(Rm.Composition composition) =>
        (DvText)((Element)((ItemTree)((Observation)composition.Content![0]).Data!.Events![0].Data!).Items![0]).Value!;

    /// <summary>
    /// Measures a written document as the reader meets it: property visits outside fragments, leaf fields (primitives and
    /// whole fragments), each primitive's and each fragment's encoded bytes, each leaf's full key (STRUCTURED: the
    /// equivalent FLAT key) with its segments, suffixes and indices, and the depth and array lengths of every container,
    /// fragments included (the document object is 1). Also the independent measure of the read limit tests (Limits/).
    /// </summary>
    internal static Measures Measure(string json, bool structured)
    {
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 512 });
        var measures = new Measures();
        Walk(document.RootElement, 1, null, measures, structured, inFragment: false);
        return measures;
    }

    private static void Walk(JsonElement element, int depth, string? key, Measures measures, bool structured, bool inFragment)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                measures.MaxDepth = Math.Max(measures.MaxDepth, depth);
                bool fragment = !inFragment && key is not null && key.EndsWith("|raw", StringComparison.Ordinal);
                if (fragment)
                {
                    measures.Leaves++;
                    Leaf(element, key!, measures);
                }

                foreach (JsonProperty property in element.EnumerateObject())
                {
                    measures.Properties += inFragment || fragment ? 0 : 1;
                    string? child = inFragment || fragment ? null : key is null || !structured ? property.Name : property.Name.StartsWith('|', StringComparison.Ordinal) ? key + property.Name : key + "/" + property.Name;
                    Walk(property.Value, depth + 1, child, measures, structured, inFragment || fragment);
                }

                break;
            case JsonValueKind.Array:
                measures.MaxDepth = Math.Max(measures.MaxDepth, depth);
                measures.MaxArrayLength = Math.Max(measures.MaxArrayLength, element.GetArrayLength());
                int position = 0;
                foreach (JsonElement item in element.EnumerateArray())
                {
                    // A STRUCTURED segment without an explicit index takes its item's position, part of the equivalent key.
                    bool implied = structured && !inFragment && key is not null && !key.AsSpan(key.LastIndexOf('/', StringComparison.Ordinal) + 1).Contains(':');
                    Walk(item, depth + 1, implied ? $"{key}:{position}" : key, measures, structured, inFragment);
                    position++;
                }

                break;
            default:
                if (!inFragment)
                {
                    measures.Leaves++;
                    Leaf(element, key!, measures);
                }

                break;
        }
    }

    private static void Leaf(JsonElement value, string key, Measures measures)
    {
        measures.MaxValueBytes = Math.Max(measures.MaxValueBytes, Encoding.UTF8.GetByteCount(value.GetRawText()));
        measures.MaxKeyLength = Math.Max(measures.MaxKeyLength, key.Length);
        measures.MaxSegments = Math.Max(measures.MaxSegments, key.Split('|')[0].Count(character => character == '/') + 1);
        measures.MaxSuffixes = Math.Max(measures.MaxSuffixes, key.Count(character => character == '|'));
        foreach (Match index in Index().Matches(key))
        {
            measures.MaxIndex = Math.Max(measures.MaxIndex, int.Parse(index.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    [GeneratedRegex(":([0-9]+)")]
    private static partial Regex Index();

    internal sealed class Measures
    {
        public int Properties { get; set; }

        public int Leaves { get; set; }

        public int MaxValueBytes { get; set; }

        public int MaxKeyLength { get; set; }

        public int MaxSegments { get; set; }

        public int MaxSuffixes { get; set; }

        public int MaxIndex { get; set; }

        public int MaxArrayLength { get; set; }

        public int MaxDepth { get; set; }
    }
}
