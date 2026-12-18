// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Sdt.Tests.Compositions;
using Ignixa.OpenEhr.Sdt.Tests.Oracle;
using Xunit.Abstractions;
using static Ignixa.OpenEhr.Sdt.Tests.Limits.LimitHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// Hostile inputs through the public formats (design section 7): each input is built and parsed outside the
/// measurement, the read is warmed up, and the fewest bytes allocated over five runs are compared for the hostile part at
/// size n and 2n. A refusal must cost the same at both sizes, within a fixed envelope far below the hostile size; work
/// is asserted through counters (the ledger, or the smallest accepted work limit), never wall-clock time.
/// </summary>
public class SdtHostileInputTests(ITestOutputHelper output)
{
    /// <summary>Bytes a refused read of a readback may allocate, independent of the hostile part's size.</summary>
    private const long Envelope = 512 * 1024;

    /// <summary>Bytes the allocation at 2n may exceed the one at n by: noise, never a term in n.</summary>
    private const long Slack = 4 * 1024;

    private static readonly int[] PrefixedFields = [100, 200, 300];
    private static readonly int[] ContextLinks = [10, 20, 30];
    private static readonly FlatFormat Flat = new();
    private static readonly StructuredFormat Structured = new();

    [Fact]
    public void GivenDuplicateEscapedNames_WhenRead_ThenTheSecondIsRefusedWhateverTheNumberOfCopies()
    {
        var observation = Case(Observation);
        string escaped = string.Concat("minimal/_link:0|type".Select(character => $"\\u{(int)character:x4}"));
        string Build(int copies) => Spliced(observation, string.Concat(Enumerable.Repeat($",\"{escaped}\":\"t\"", copies)));

        Probe(observation, false, Build, 20_000, Options(), "duplicate-field");
    }

    [Fact]
    public void GivenASparseIndexAtTheMaximum_WhenRead_ThenTheMissingOccurrencesAreRefusedWithoutAllocatingThem()
    {
        var observation = Case(Observation);
        string Build(int index) => Spliced(observation, $",\"minimal/_link:{index}|type\":\"t\",\"minimal/_link:{index}|target\":\"ehr://t\",\"minimal/_link:{index}|meaning\":\"m\"");

        Probe(observation, false, Build, 1_000_000_000, Options(o => o with { MaxIndex = int.MaxValue - 1 }), "cardinality");
        Read(observation, false, Build(99_999), Options()).Issues.ShouldHaveSingleItem().Code.ShouldBe("cardinality");
    }

    [Fact]
    public void GivenManyFieldsBelowALongCommonPrefix_WhenStaged_ThenWorkHasNoQuadraticTerm()
    {
        var nested = Case(Nested);
        WebTemplate template = Template(nested);
        string prefix = "nesting/nested:0/nested:0/current_activity/nested:0/nested2:0/count" + string.Concat(Enumerable.Repeat("/_normal_range/lower", 40));
        string Build(int count) => "{" + string.Join(',', Enumerable.Range(0, count).Select(index => $"\"{prefix}/_other_reference_ranges:{index}|raw\":{{\"_type\":\"REFERENCE_RANGE\"}}")) + "}";

        long[] work = [.. PrefixedFields.Select(count => Binding.Staged.Flat(template, Build(count), Options()).Ledger.Work)];
        output.WriteLine($"work {string.Join(", ", work)}");

        prefix.Length.ShouldBeGreaterThan(800);
        (work[2] - (2 * work[1]) + work[0]).ShouldBeLessThan(1_000, "a re-walk of the prefix per field pair would add a term in n squared");
    }

    [Fact]
    public void GivenALoneSurrogateInAKey_WhenRead_ThenRefusedWithoutEchoAndAHugeOneUnderATinyKeyLengthIsRefusedFirst()
    {
        var observation = Case(Observation);

        SdtIssue refusal = Read(observation, false, Spliced(observation, ",\"minimal/_link:0|type\\ud800\":\"t\""), Options()).Issues.ShouldHaveSingleItem();
        output.WriteLine($"{refusal}");
        refusal.Code.ShouldBe("invalid-character");

        string Build(int units) => Spliced(observation, ",\"" + string.Concat(Enumerable.Repeat("\\u0061", units)) + "\\ud800\":\"t\"");
        Probe(observation, false, Build, 512 * 1024, Options(o => o with { MaxKeyLength = 64 }), "key-length-limit");
    }

    [Fact]
    public void GivenALoneSurrogateInAValue_WhenRead_ThenRefusedAndAHugeOneUnderATinyValueLimitIsRefusedFirst()
    {
        var observation = Case(Observation);

        SdtIssue refusal = Read(observation, false, Spliced(observation, ",\"minimal/_link:0|type\":\"t\\ud800\",\"minimal/_link:0|target\":\"ehr://t\",\"minimal/_link:0|meaning\":\"m\""), Options()).Issues.ShouldHaveSingleItem();
        output.WriteLine($"{refusal}");
        refusal.Code.ShouldBe("invalid-value");

        string Build(int length) => Spliced(observation, ",\"minimal/_link:0|type\":\"" + new string('a', length) + "\\ud800\"");
        Probe(observation, false, Build, 2 * 1024 * 1024, Options(o => o with { MaxValueBytes = 64 }), "value-limit");
    }

    [Fact]
    public void GivenDeeplyNestedStructuredArrays_WhenRead_ThenTheFirstNestedArrayIsRefusedAtTheSameCost()
    {
        // STRUCTURED has no arrays of arrays: the shape is refused at the second level, before any depth is spent.
        var observation = Case(Observation);
        string Build(int levels) => NestArrays(Wire(observation, true, wire => wire["minimal"]!["minimal"] = Placeholder), levels);

        Probe(observation, true, Build, 2_000, Options(), "invalid-shape");
    }

    [Fact]
    public void GivenADeeplyNestedFragment_WhenRead_ThenTheDepthLimitRefusesItBeforeDeserializing()
    {
        var observation = Case(Observation);
        string Build(int levels) => NestArrays(Wire(observation, false, wire => SdtReadLimitTests.AddRawComposer(wire, false, "deep", Placeholder)), levels);

        Probe(observation, false, Build, 2_000, Options(o => o with { MaxDepth = 8 }), "depth-limit");
    }

    [Fact]
    public void GivenANestedThumbnailChain_WhenRead_ThenTheKeyIsRefusedAtTheSameCostAndAChainAtTheCeilingIsGuarded()
    {
        var action = Case(MultimediaCase);
        string Build(int links) => Spliced(action, $",\"minimal/minimal:0/multimedia{string.Concat(Enumerable.Repeat("/_thumbnail", links))}|mediatype\":\"image/png\"");

        // Decoding a key is bounded by the key length limit: a chain longer than it costs no more however long it is.
        Probe(action, false, Build, 20_000, Options(), "key-length-limit");

        // A chain the key length admits is refused by its segments; one at the nesting ceiling is bound and materialized
        // to its end without recursion (each thumbnail then lacks its required size).
        Read(action, false, Build(200), Options()).Issues.ShouldHaveSingleItem().Code.ShouldBe("segment-limit");
        Read(action, false, Build(250), Options(o => o with { MaxSegments = 256, MaxDepth = 256 })).Issues.ShouldHaveSingleItem().Code.ShouldBe("missing-required");
        Read(action, false, Build(250), Options(o => o with { MaxSegments = 256, MaxDepth = 200 })).Issues.ShouldHaveSingleItem().Code.ShouldBe("depth-limit");
    }

    [Fact]
    public void GivenAFragmentWhoseTypeComesLast_WhenRead_ThenItsMembersAreBoundedBeforeTheTypeIsFound()
    {
        var observation = Case(Observation);
        string Build(int members) => Wire(observation, false, wire =>
        {
            var raw = new JsonObject();
            for (int index = 0; index < members; index++)
            {
                raw["m" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)] = 1;
            }

            raw["_type"] = "PARTY_IDENTIFIED";
            SdtReadLimitTests.AddRawComposer(wire, false, "name", "N");
            wire["minimal/composer|raw"] = raw;
        });

        Probe(observation, false, Build, 100_000, Options(o => o with { MaxValueBytes = 1024 }), "value-limit");
    }

    [Fact]
    public void GivenAnEnormousValueInAPrebuiltDocument_WhenRead_ThenTheValueLimitRefusesItWithoutDecoding()
    {
        var observation = Case(Observation);
        string Build(int length) => Spliced(observation, ",\"minimal/_link:0|type\":\"" + new string('é', length) + "\"");

        Probe(observation, false, Build, 2 * 1024 * 1024, Options(o => o with { MaxValueBytes = 64 }), "value-limit");
    }

    [Fact]
    public void GivenAnEnormousKeyInAPrebuiltDocument_WhenRead_ThenTheKeyLengthLimitRefusesItWithoutDecoding()
    {
        var observation = Case(Observation);
        string Build(int length) => Spliced(observation, ",\"minimal/" + new string('a', length) + "\":\"t\"");

        Probe(observation, false, Build, 2 * 1024 * 1024, Options(o => o with { MaxKeyLength = 64 }), "key-length-limit");
    }

    [Fact]
    public void GivenLargeBase64Data_WhenReadUnderASmallValueLimit_ThenRefusedBeforeDecoding()
    {
        var action = Case(MultimediaCase);
        string Build(int bytes) => Wire(action, false, wire => wire["minimal/minimal:0/multimedia|data"] = Convert.ToBase64String(new byte[bytes]));

        Probe(action, false, Build, 3 * 1024 * 1024, Options(o => o with { MaxValueBytes = 1024 }), "value-limit");
    }

    [Fact]
    public void GivenLargeInvalidBase64Data_WhenRead_ThenRefusedInvalidValueWithoutAllocatingItsBytes()
    {
        var action = Case(MultimediaCase);
        string Build(int length) => Wire(action, false, wire => wire["minimal/minimal:0/multimedia|data"] = new string('A', length) + "!!!!");

        Probe(action, false, Build, 2 * 1024 * 1024, Options(), "invalid-value");
    }

    [Fact]
    public void GivenRepeatedContextLinks_WhenRead_ThenEveryCopyIsChargedAndWorkGrowsLinearly()
    {
        var observation = Case(Observation);
        string Build(int links) => Spliced(observation, string.Concat(Enumerable.Range(0, links).Select(index => $",\"ctx/link:{index}|type\":\"t\",\"ctx/link:{index}|target\":\"ehr://t\",\"ctx/link:{index}|meaning\":\"m\"")));

        int[] need = [.. ContextLinks.Select(links => SmallestAccepted(units => Read(observation, false, Build(links), Options(o => o with { MaxWorkUnits = units })), 1, 4_000_000, "work-limit"))];
        output.WriteLine($"work need {string.Join(", ", need)}");

        (need[2] - need[1]).ShouldBe(need[1] - need[0]);
        Probe(observation, false, Build, 5_000, Options(o => o with { MaxWorkUnits = need[0] }), "work-limit");
    }

    [Theory]
    [InlineData('é')]
    [InlineData('\u2028')]
    public void GivenAHugeMultibyteTextUnderASmallOutputCap_WhenWritten_ThenRefusedBeforeEncodingIt(char character)
    {
        WebTemplate template = CompositionHarness.Template(OptFixtures.MinimalObservation);
        Rm.Composition Build(int length)
        {
            Rm.Composition composition = CompositionHarness.Parse(CompositionReadTests.ObservationCanonical);
            ((Rm.DvText)((Rm.Element)((Rm.ItemTree)((Rm.Observation)composition.Content![0]).Data!.Events![0].Data!).Items![0]).Value!).Value = new string(character, length);
            return composition;
        }

        var options = new SdtFormatOptions { MaxOutputBytes = 256 };

        Rm.Composition small = Build(1024 * 1024);
        Rm.Composition large = Build(2 * 1024 * 1024);
        foreach (bool structured in new[] { false, true })
        {
            Func<Rm.Composition, JsonElement> write = structured ? composition => Structured.Write(composition, template, options) : composition => Flat.Write(composition, template, options);
            Should.Throw<SdtWriteException>(() => write(small)).Issue.Code.ShouldBe("output-limit");
            Should.Throw<SdtWriteException>(() => write(large)).Issue.Code.ShouldBe("output-limit");
            long allocated = Allocated(() => Refuse(() => write(small)));
            long doubled = Allocated(() => Refuse(() => write(large)));
            output.WriteLine($"{(structured ? "STRUCTURED" : "FLAT")} {allocated} {doubled}");

            allocated.ShouldBeLessThan(Envelope);
            doubled.ShouldBeLessThan(allocated + Slack);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenALongTextWrittenInSegments_WhenRead_ThenItRoundTripsAndTheOutputNeedIsItsExactSize(bool structured)
    {
        // Longer than one segment, with a surrogate pair across the first segment boundary and characters JSON escapes.
        WebTemplate template = CompositionHarness.Template(OptFixtures.MinimalObservation);
        string text = new string('a', 4095) + "\U0001F600" + string.Concat(Enumerable.Repeat("é\u2028\"\\<\U0001F600", 2000));
        Rm.Composition composition = CompositionHarness.Parse(CompositionReadTests.ObservationCanonical);
        ((Rm.DvText)((Rm.Element)((Rm.ItemTree)((Rm.Observation)composition.Content![0]).Data!.Events![0].Data!).Items![0]).Value!).Value = text;
        Func<SdtFormatOptions, JsonElement> write = structured ? options => Structured.Write(composition, template, options) : options => Flat.Write(composition, template, options);

        JsonElement written = write(new SdtFormatOptions());
        int need = Encoding.UTF8.GetByteCount(written.GetRawText());

        CompositionHarness.Canonical(Read(template, structured, written.GetRawText(), Options()).Accepted()).ShouldBe(CompositionHarness.Canonical(composition));
        write(new SdtFormatOptions { MaxOutputBytes = need }).GetRawText().ShouldBe(written.GetRawText());
        Should.Throw<SdtWriteException>(() => write(new SdtFormatOptions { MaxOutputBytes = need - 1 })).Issue.Code.ShouldBe("output-limit");
    }

    private const string MultimediaCase = SdtReadLimitTests.MultimediaCase;

    /// <summary>A string member replaced by nested arrays after serialization (JsonNode writes at most 1,000 levels).</summary>
    private const string Placeholder = "nested-arrays-placeholder";

    /// <summary><paramref name="json"/> with its <see cref="Placeholder"/> string replaced by <paramref name="levels"/> nested arrays.</summary>
    private static string NestArrays(string json, int levels) =>
        json.Replace("\"" + Placeholder + "\"", new string('[', levels) + new string(']', levels), StringComparison.Ordinal);

    /// <summary>The case's FLAT capture, compact, with <paramref name="members"/> (each starting with a comma) appended.</summary>
    private static string Spliced(CompositionOracleCase oracleCase, string members)
    {
        string wire = Wire(oracleCase, false);
        return wire[..^1] + members + "}";
    }

    private static void Refuse(Action action)
    {
        try
        {
            action();
        }
        catch (SdtWriteException)
        {
        }
    }

    /// <summary>
    /// Builds the hostile document at <paramref name="size"/> and twice that, parses both outside the measurement, checks
    /// both are refused with <paramref name="code"/>, and compares the fewest bytes each refused read allocates.
    /// </summary>
    private void Probe(CompositionOracleCase oracleCase, bool structured, Func<int, string> build, int size, SdtFormatOptions options, string code)
    {
        WebTemplate template = Template(oracleCase);
        var documentOptions = new JsonDocumentOptions { MaxDepth = 8192 };
        using JsonDocument small = JsonDocument.Parse(build(size), documentOptions);
        using JsonDocument large = JsonDocument.Parse(build(2 * size), documentOptions);
        Func<JsonElement, SdtReadResult> read = structured ? element => Structured.Read(element, template, options) : element => Flat.Read(element, template, options);

        foreach (JsonDocument document in new[] { small, large })
        {
            SdtIssue issue = read(document.RootElement).Issues.ShouldHaveSingleItem();
            issue.Code.ShouldBe(code);
            issue.Severity.ShouldBe(SdtIssueSeverity.Error);
        }

        long allocated = Allocated(() => read(small.RootElement));
        long doubled = Allocated(() => read(large.RootElement));
        output.WriteLine($"{code}: {allocated} bytes at n, {doubled} at 2n (input {Encoding.UTF8.GetByteCount(small.RootElement.GetRawText())} bytes at n)");

        allocated.ShouldBeLessThan(Envelope);
        doubled.ShouldBeLessThan(allocated + Slack, "the refusal must not cost more for a larger hostile part");
    }
}
