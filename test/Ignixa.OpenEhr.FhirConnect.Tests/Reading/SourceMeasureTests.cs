// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

/// <summary>
/// The source is measured before anything reads it, in the bytes System.Text.Json's default writer would emit, without
/// handing a value to the writer: escaped text is counted as it is scanned, so the check's own memory does not grow with
/// the input past the limit.
/// </summary>
public class SourceMeasureTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenAHugeStringThatEscapesSixFold_WhenRead_ThenItIsRefusedWithoutAnInputSizedAllocation(bool parsed)
    {
        // 32 Mi characters of '<', each written as \u003C: 192 MiB as written.
        var text = new string('<', 32 * 1024 * 1024);
        var json = parsed
            ? SourceFixture.Parse("""{"resourceType":"Patient","name":[{"text":" """.TrimEnd() + text + "\"}]}")
            : new JsonObject { ["resourceType"] = "Patient", ["name"] = new JsonArray(new JsonObject { ["text"] = text }) };
        _ = SourceFixture.Read("""{"resourceType":"Patient"}"""); // Warm up outside the measured interval.

        var start = GC.GetAllocatedBytesForCurrentThread();
        var source = SourceFixture.Read(json);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        output.WriteLine($"bytes={bytes}");
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InputLimit, "Resource")]);
        bytes.ShouldBeLessThan(8L * 1024 * 1024);
    }

    [Fact]
    public void GivenAHugePropertyNameInAParsedObject_WhenRead_ThenItIsRefusedWithoutDecodingTheName()
    {
        // 32 Mi characters of name in an object the caller parsed and has not expanded.
        var json = SourceFixture.Parse("""{"resourceType":"Patient","name":[{" """.TrimEnd() + new string('n', 32 * 1024 * 1024) + "\":1}]}");
        _ = SourceFixture.Read("""{"resourceType":"Patient"}""");

        var start = GC.GetAllocatedBytesForCurrentThread();
        var source = SourceFixture.Read(json);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        output.WriteLine($"bytes={bytes}");
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InputLimit, "Resource")]);
        bytes.ShouldBeLessThan(8L * 1024 * 1024);
    }

    [Fact]
    public void GivenAWideParsedArray_WhenRead_ThenItIsRefusedWithoutMaterializingItsItems()
    {
        // 1.5 Mi items of "a", 4 bytes each with the comma: 6 MiB as written.
        var json = SourceFixture.Parse("""{"resourceType":"Patient","name":[{"given":[""" + string.Join(",", Enumerable.Repeat("\"a\"", 1536 * 1024)) + "]}]}");
        _ = SourceFixture.Read("""{"resourceType":"Patient"}""");

        var start = GC.GetAllocatedBytesForCurrentThread();
        var source = SourceFixture.Read(json);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        output.WriteLine($"bytes={bytes}");
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InputLimit, "Resource")]);
        bytes.ShouldBeLessThan(8L * 1024 * 1024);
    }

    [Fact]
    public void GivenAnOversizedValueInAnObjectWithDuplicateNames_WhenRead_ThenItCountsAndTheSourceIsRefused()
    {
        var json = SourceFixture.Parse("""{"resourceType":"Patient","active":true,"x":{"a":1,"a":" """.TrimEnd() + new string('v', 5 * 1024 * 1024) + "\"}}");

        var source = SourceFixture.Read(json);

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InputLimit, "Resource")]);
    }

    [Fact]
    public void GivenEveryBasicMultilingualPlaneCharacter_WhenMeasured_ThenTheCountIsWhatTheDefaultWriterEmits()
    {
        var builder = new StringBuilder();
        for (var c = 0; c <= char.MaxValue; c++)
        {
            if (!char.IsSurrogate((char)c))
            {
                builder.Append((char)c);
            }
        }

        AssertExact(new JsonObject { ["resourceType"] = "Patient", ["name\n<é"] = builder.ToString(), ["x"] = new JsonArray(1.5m, true, null, "😀\"\\") });
        AssertExact(SourceFixture.Parse("""{"resourceType":"Patient","a\u003c":"\u00e9\n\"\\\/\ud83d\ude00<>&'+`","n":[1.50,-0,1e400,true,false,null,{}]}"""));
    }

    private static void AssertExact(JsonObject json)
    {
        var (outcome, bytes) = SourceWireMeasure.Count(json);

        outcome.ShouldBe(SourceWireMeasure.Outcome.Fits);
        bytes.ShouldBe(Encoding.UTF8.GetByteCount(json.ToJsonString()));
    }
}
