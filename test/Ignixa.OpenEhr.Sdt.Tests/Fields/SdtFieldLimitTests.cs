// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Tests.Binding;
using Ignixa.OpenEhr.Sdt.Tests.Parsing;
using static Ignixa.OpenEhr.Sdt.Tests.Binding.Staged;

namespace Ignixa.OpenEhr.Sdt.Tests.Fields;

/// <summary>Every limit of the field readers and staging at its measured need and one below.</summary>
public class SdtFieldLimitTests
{
    private const string BoxFlat = """{"sdt_inline.v1/box/three:0":"a","sdt_inline.v1/box/three:1":"b","sdt_inline.v1/box/one":"c"}""";
    private const string BoxStructured = """{"sdt_inline.v1":{"box":[{"three":["a","b","c"]}]}}""";

    private static WebTemplate Box => SdtStagingIndexTests.Box;

    [Fact]
    public void GivenFlatPropertiesAtAndAboveMaxKeys_WhenStaged_ThenRefusedBeforeReadingAny()
    {
        Flat(Box, BoxFlat, new SdtFormatOptions { MaxKeys = 3 }).Accepted();
        FlatRefusal(Box, BoxFlat, new SdtFormatOptions { MaxKeys = 2 }).ShouldBe(Limit("key-limit"));
    }

    [Fact]
    public void GivenStructuredLeavesAtAndAboveMaxKeys_WhenStaged_ThenTheLeafPastTheLimitIsRefused()
    {
        const string json = """{"sdt_inline.v1":{"box":[{"three":["a","b","c"],"many":["a","b","c","d"]}]}}""";

        Structured(Box, json, new SdtFormatOptions { MaxKeys = 7 }).Accepted();
        StructuredRefusal(Box, json, new SdtFormatOptions { MaxKeys = 6 }).ShouldBe(Limit("key-limit", ordinal: 3));
    }

    [Fact]
    public void GivenStructuredPropertyVisitsAtAndAboveMaxKeys_WhenStaged_ThenTheObjectPastTheLimitIsRefused()
    {
        const string json = """{"sdt_inline.v1":{"box":[{"one":[{"|value":"a","|formatting":"p"}]}]}}""";

        Structured(Box, json, new SdtFormatOptions { MaxKeys = 5 }).Accepted();
        StructuredRefusal(Box, json, new SdtFormatOptions { MaxKeys = 4 }).ShouldBe(Limit("key-limit", ordinal: 2));
    }

    [Fact]
    public void GivenStructuredArrayAtAndAboveMaxArrayLength_WhenStaged_ThenRefusedBeforeReadingItsItems()
    {
        Structured(Box, BoxStructured, new SdtFormatOptions { MaxArrayLength = 3 }).Accepted();
        StructuredRefusal(Box, BoxStructured, new SdtFormatOptions { MaxArrayLength = 2 }).ShouldBe(Limit("array-limit", ordinal: 2));
    }

    [Fact]
    public void GivenStructuredNestingAtAndAboveMaxDepth_WhenStaged_ThenTheContainerPastTheLimitIsRefused()
    {
        Structured(Box, BoxStructured, new SdtFormatOptions { MaxDepth = 5 }).Accepted();
        StructuredRefusal(Box, BoxStructured, new SdtFormatOptions { MaxDepth = 4 }).ShouldBe(Limit("depth-limit", ordinal: 2));
    }

    [Fact]
    public void GivenRmNestingAtAndAboveMaxDepth_WhenStaged_ThenTheObjectPastTheLimitIsRefused()
    {
        const string json = """{"sdt_inline.v1/box/one":"c"}""";

        Flat(Box, json, new SdtFormatOptions { MaxDepth = 4 }).Accepted();
        FlatRefusal(Box, json, new SdtFormatOptions { MaxDepth = 3 }).ShouldBe(Limit("depth-limit", ordinal: 0));
    }

    [Fact]
    public void GivenRawFragmentNestingAtAndAboveMaxDepth_WhenStaged_ThenTheFragmentIsRefused()
    {
        const string json = """{"sdt_inline.v1/box|raw":{"_type":"CLUSTER","name":{"value":"b"}}}""";

        Flat(Box, json, new SdtFormatOptions { MaxDepth = 3 }).Accepted();
        FlatRefusal(Box, json, new SdtFormatOptions { MaxDepth = 2 }).ShouldBe(Limit("depth-limit", ordinal: 0));
    }

    [Fact]
    public void GivenStructuredSegmentsAtAndAboveMaxSegments_WhenStaged_ThenTheSegmentPastTheLimitIsRefused()
    {
        Structured(Box, BoxStructured, new SdtFormatOptions { MaxSegments = 3 }).Accepted();
        StructuredRefusal(Box, BoxStructured, new SdtFormatOptions { MaxSegments = 2 }).ShouldBe(Limit("segment-limit", ordinal: 2));
    }

    [Fact]
    public void GivenStructuredArrayPositionsAtAndAboveMaxIndex_WhenStaged_ThenRefusedBeforeEnteringTheArray()
    {
        Structured(Box, BoxStructured, new SdtFormatOptions { MaxIndex = 2 }).Accepted();
        StructuredRefusal(Box, BoxStructured, new SdtFormatOptions { MaxIndex = 1 }).ShouldBe(Limit("index-limit", ordinal: 2, span: (5, 0)));
    }

    [Fact]
    public void GivenStructuredContextArrayPositionsAboveMaxIndex_WhenStaged_ThenIndexLimit()
    {
        const string json = """{"sdt_inline.v1":{"box":[{"one":["c"]}]},"ctx":{"participation_name":["A","B"]}}""";

        Structured(Box, json, new SdtFormatOptions { MaxIndex = 1 }).Accepted();
        StructuredRefusal(Box, json, new SdtFormatOptions { MaxIndex = 0 }).ShouldBe(Limit("index-limit", ordinal: 4, span: (18, 0)));
    }

    [Fact]
    public void GivenTheSecondOccurrenceUnderMaxIndexZero_WhenStagedFromEitherShape_ThenBothAreIndexLimit()
    {
        var options = new SdtFormatOptions { MaxIndex = 0 };

        SdtIssue flat = FlatRefusal(Box, """{"sdt_inline.v1/box/three:0":"a","sdt_inline.v1/box/three:1":"b"}""", options);
        SdtIssue structured = StructuredRefusal(Box, """{"sdt_inline.v1":{"box":[{"three":["a","b"]}]}}""", options);

        flat.ShouldBe(Limit("index-limit", ordinal: 1, span: (24, 1)));
        (structured.Code, structured.Kind).ShouldBe((flat.Code, flat.Kind));
    }

    [Fact]
    public void GivenFlatKeyAtAndAboveMaxKeyLength_WhenStaged_ThenTheParserRefusesIt()
    {
        const string json = """{"sdt_inline.v1/box/one":"c"}""";

        Flat(Box, json, new SdtFormatOptions { MaxKeyLength = 21 }).Accepted();
        FlatRefusal(Box, json, new SdtFormatOptions { MaxKeyLength = 20 }).ShouldBe(Limit("key-length-limit", ordinal: 0, span: (20, 1)));
    }

    [Fact]
    public void GivenStructuredEquivalentKeyAtAndAboveMaxKeyLength_WhenStaged_ThenArrayPositionsCountAsIndices()
    {
        const string json = """{"sdt_inline.v1":{"box":[{"one":["c"]}]}}""";

        Structured(Box, json, new SdtFormatOptions { MaxKeyLength = 25 }).Accepted();
        StructuredRefusal(Box, json, new SdtFormatOptions { MaxKeyLength = 24 }).ShouldBe(Limit("key-length-limit", ordinal: 2));
    }

    [Fact]
    public void GivenValueAtAndAboveMaxValueBytes_WhenStaged_ThenTheEncodedValueIncludingQuotesIsMeasured()
    {
        const string json = """{"sdt_inline.v1/box/one":"abc"}""";

        Flat(Box, json, new SdtFormatOptions { MaxValueBytes = 5 }).Accepted();
        FlatRefusal(Box, json, new SdtFormatOptions { MaxValueBytes = 4 }).ShouldBe(Limit("value-limit", ordinal: 0));
    }

    [Fact]
    public void GivenInputAtAndAboveMaxInputBytes_WhenStaged_ThenRefusedBeforeReading()
    {
        int length = Encoding.UTF8.GetByteCount(BoxFlat);

        Flat(Box, BoxFlat, new SdtFormatOptions { MaxInputBytes = length }).Accepted();
        FlatRefusal(Box, BoxFlat, new SdtFormatOptions { MaxInputBytes = length - 1 }).ShouldBe(Limit("input-limit"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenMeasuredWork_WhenStagedWithExactlyThatBudgetAndOneLess_ThenOnlyTheSmallerIsRefused(bool structured)
    {
        string json = structured ? BoxStructured : BoxFlat;
        long need = Stage(structured, json, new SdtFormatOptions()).Ledger.Work;

        Stage(structured, json, new SdtFormatOptions { MaxWorkUnits = (int)need }).Accepted();
        Stage(structured, json, new SdtFormatOptions { MaxWorkUnits = (int)need - 1 }).Refused().Code.ShouldBe("work-limit");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenMeasuredNodes_WhenStagedWithExactlyThatBudgetAndOneLess_ThenOnlyTheSmallerIsRefused(bool structured)
    {
        string json = structured ? BoxStructured : BoxFlat;
        int need = Stage(structured, json, new SdtFormatOptions()).Ledger.Nodes;

        need.ShouldBe(8);
        Stage(structured, json, new SdtFormatOptions { MaxNodes = need }).Accepted();
        Stage(structured, json, new SdtFormatOptions { MaxNodes = need - 1 }).Refused().Code.ShouldBe("node-limit");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenMeasuredText_WhenStagedWithExactlyThatBudgetAndOneLess_ThenOnlyTheSmallerIsRefused(bool structured)
    {
        string json = structured ? BoxStructured : BoxFlat;
        long need = Stage(structured, json, new SdtFormatOptions()).Ledger.Text;

        Stage(structured, json, new SdtFormatOptions { MaxTextCharacters = need }).Accepted();
        Stage(structured, json, new SdtFormatOptions { MaxTextCharacters = need - 1 }).Refused().Code.ShouldBe("text-limit");
    }

    [Fact]
    public void GivenMoreFieldsInOneEvent_WhenStaged_ThenWorkGrowsLinearly()
    {
        long[] work = [.. Enumerable.Range(1, 3).Select(count => Flat(Box, Many(count * 100), new SdtFormatOptions()).Ledger.Work)];

        (work[2] - work[1]).ShouldBe(work[1] - work[0]);
    }

    [Fact]
    public void GivenDeeperSubPathBesideAFragment_WhenStaged_ThenWorkGrowsLinearlyWithDepth()
    {
        // Depths 5, 10 and 15 keep every charged string under 1 KiB, so ScanUnits' per-KiB rounding cannot add a step.
        long[] work = [.. Enumerable.Range(1, 3).Select(step => Flat(Eva, DeepRange(step * 5), new SdtFormatOptions()).Ledger.Work)];

        (work[2] - work[1]).ShouldBe(work[1] - work[0]);
    }

    [Fact]
    public void GivenManyFragmentsOnOneValue_WhenStaged_ThenFragmentOverlapWorkHasNoQuadraticTerm()
    {
        const int Step = 100;
        long[] work = [.. Enumerable.Range(1, 3).Select(step => Flat(Eva, Ranges(step * Step), new SdtFormatOptions()).Ledger.Work)];

        // Linear terms cancel in the second difference; what remains is the n log n sort of the object's fields. A
        // pairwise overlap check would add 2 * Step^2 = 20,000.
        long secondDifference = work[2] - (2 * work[1]) + work[0];
        secondDifference.ShouldBeLessThan(1_000);
    }

    [Fact]
    public void GivenMoreRootChildren_WhenAttributeFieldsAreStaged_ThenOnlyAOneTimeIndexCostGrows()
    {
        static long Extra(int fields) => Flat(Clusters(20), Links(fields), new SdtFormatOptions()).Ledger.Work - Flat(Clusters(2), Links(fields), new SdtFormatOptions()).Ledger.Work;

        Extra(20).ShouldBe(Extra(10));
    }

    [Fact]
    public void GivenHugeEscapedPropertyName_WhenStaged_ThenRefusedBeforeDecodingIt()
    {
        var options = new SdtFormatOptions { MaxKeyLength = 64 };
        using JsonDocument document = JsonDocument.Parse(EscapedName(1024 * 1024));
        using JsonDocument doubled = JsonDocument.Parse(EscapedName(2 * 1024 * 1024));
        SdtStaging.Flat(document.RootElement, Box, options);

        long allocated = FlatKeyParserLimitTests.Allocated(() => SdtStaging.Flat(document.RootElement, Box, options));
        long allocatedDoubled = FlatKeyParserLimitTests.Allocated(() => SdtStaging.Flat(doubled.RootElement, Box, options));

        SdtStaging.Flat(doubled.RootElement, Box, options).Issue.ShouldBe(Limit("key-length-limit", ordinal: 0, span: (64, 0)));
        allocated.ShouldBeLessThan(StagingRefusalEnvelope);
        allocatedDoubled.ShouldBeLessThan(StagingRefusalEnvelope);
    }

    [Fact]
    public void GivenHugeValue_WhenStaged_ThenRefusedWithoutDecodingIt()
    {
        var options = new SdtFormatOptions { MaxValueBytes = 64 };
        using JsonDocument document = JsonDocument.Parse("""{"sdt_inline.v1/box/one":" """ + new string('a', 4 * 1024 * 1024) + "\"}");
        SdtStaging.Flat(document.RootElement, Box, options);

        long allocated = FlatKeyParserLimitTests.Allocated(() => SdtStaging.Flat(document.RootElement, Box, options));

        SdtStaging.Flat(document.RootElement, Box, options).Issue.ShouldBe(Limit("value-limit", ordinal: 0));
        allocated.ShouldBeLessThan(StagingRefusalEnvelope);
    }

    [Theory]
    [InlineData("""{"CANARY/box/one":"a"}""", false)]
    [InlineData("""{"sdt_inline.v1/CANARY":"a"}""", false)]
    [InlineData("""{"sdt_inline.v1/box/_CANARY":"a"}""", false)]
    [InlineData("""{"sdt_inline.v1/box/one|CANARY":"a"}""", false)]
    [InlineData("""{"ctx/CANARY":"a"}""", false)]
    [InlineData("""{"sdt_inline.v1/box/one":"CANARY","sdt_inline.v1/box/one":"CANARY"}""", false)]
    [InlineData("""{"sdt_inline.v1":{"box":[{"CANARY":["a"]}]}}""", true)]
    [InlineData("""{"sdt_inline.v1":{"box":[{"one":[{"|other":"CANARY"}]}]}}""", true)]
    [InlineData("""{"ctx":{"CANARY":"a"}}""", true)]
    public void GivenCanaryInAKeyOrValue_WhenRefused_ThenNoIssueTextRepeatsIt(string json, bool structured)
    {
        SdtIssue issue = Stage(structured, json, new SdtFormatOptions()).Refused();

        issue.Path.ShouldNotContain("CANARY", Case.Insensitive);
        issue.Message.ShouldNotContain("CANARY", Case.Insensitive);
        issue.Code.ShouldNotContain("CANARY", Case.Insensitive);
    }

    /// <summary>Bytes of a staging refusal: the ledger, result, issue and reader state, independent of the input size.</summary>
    private const long StagingRefusalEnvelope = 8 * 1024;

    private static StagedOutcome Stage(bool structured, string json, SdtFormatOptions options) =>
        structured ? Structured(Box, json, options) : Flat(Box, json, options);

    private static string Many(int count) =>
        "{" + string.Join(',', Enumerable.Range(0, count).Select(index => $"\"sdt_inline.v1/box/many:{index}\":\"v\"")) + "}";

    private const string Quantity = "obs_eva.en.v1/minimal_1:0/quantity";

    private static WebTemplate Eva => WebTemplateTrees.Generate(ObsEva);

    /// <summary>One quantity range bound <paramref name="depth"/> intervals deep, beside a fragment of another range of the same value.</summary>
    private static string DeepRange(int depth) =>
        $$"""{"{{Quantity}}/_normal_range/upper|raw":{"_type":"DV_QUANTITY"},"{{Quantity}}{{string.Concat(Enumerable.Repeat("/_normal_range/lower", depth))}}|magnitude":1}""";

    /// <summary><paramref name="count"/> reference-range fragments of one quantity, each its own prefix of the value.</summary>
    private static string Ranges(int count) =>
        "{" + string.Join(',', Enumerable.Range(0, count).Select(index => $$"""
            "{{Quantity}}/_other_reference_ranges:{{index}}|raw":{"_type":"REFERENCE_RANGE"}
            """)) + "}";

    private static string Links(int count) =>
        "{" + string.Join(',', Enumerable.Range(0, count).Select(index => $"\"sdt_inline.v1/_link:{index}|type\":\"t\"")) + "}";

    /// <summary>A composition whose content holds <paramref name="count"/> clusters, so its root has that many more children.</summary>
    private static WebTemplate Clusters(int count) =>
        WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Composition(string.Concat(Enumerable.Range(0, count).Select(index => OptXml.Root(
            "CLUSTER",
            $"openEHR-EHR-CLUSTER.sibling_{index}.v1",
            OptXml.Multiple("items", OptXml.Element("at0001")),
            OptXml.Term("at0000", $"Cluster {index}") + OptXml.Term("at0001", "Text")))))));

    private static string EscapedName(int units) => "{\"" + string.Concat(Enumerable.Repeat("\\u0061", units)) + "\":\"a\"}";
}
