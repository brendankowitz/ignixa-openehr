// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.Abstractions;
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
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public void GivenFormattedInputAroundEightMiB_WhenRead_ThenOnlyTheLargerSpanIsRefused(bool element, int extra)
    {
        var utf8 = new byte[(8 * 1024 * 1024) + extra];
        utf8.AsSpan().Fill((byte)' ');
        """{"resourceType":"Patient","""u8.CopyTo(utf8);
        ReadOnlySpan<byte> tail = "\"active\":true}"u8;
        tail.CopyTo(utf8.AsSpan(^tail.Length));

        using var document = element ? JsonDocument.Parse(utf8) : null;
        var source = document is null
            ? FhirSourceReader.Read(utf8, FhirVersion.R4, CancellationToken.None)
            : FhirSourceReader.Read(document.RootElement, FhirVersion.R4, CancellationToken.None);

        source.Codes().ShouldBe(extra == 0 ? [] : [(FhirConnectIssueCodes.InputLimit, "Resource")]);
        source.Entries.Count.ShouldBe(extra == 0 ? 1 : 0);
    }

    [Theory]
    [InlineData("raw", 0)]
    [InlineData("raw", 1)]
    [InlineData("element", 0)]
    [InlineData("element", 1)]
    [InlineData("node", 0)]
    [InlineData("node", 1)]
    [InlineData("node", 0, 64)] // Requires a second writer block, not just its initial scratch space.
    public void GivenADuplicateMemberAtTheSizeBoundary_WhenRead_ThenCommittedBytesDecideAdmission(string ingress, int extra, int members = 2)
    {
        const string Prefix = "{\"resourceType\":\"Patient\",\"name\":[{\"text\":\"";
        var suffix = "\"}],\"maritalStatus\":{" + string.Join(',', Enumerable.Repeat("\"a\":1", members)) + "}}";
        var json = Prefix + new string('p', (4 * 1024 * 1024) + extra - Prefix.Length - suffix.Length) + suffix;
        var utf8 = Encoding.UTF8.GetBytes(json);
        using var document = ingress == "element" ? JsonDocument.Parse(utf8) : null;
        var source = ingress switch
        {
            "raw" => FhirSourceReader.Read(utf8, FhirVersion.R4, CancellationToken.None),
            "element" => FhirSourceReader.Read(document!.RootElement, FhirVersion.R4, CancellationToken.None),
            _ => SourceFixture.Read(json),
        };

        source.Codes().ShouldBe(extra == 0
            ? [(FhirConnectIssueCodes.InvalidValue, "Patient.maritalStatus")]
            : [(FhirConnectIssueCodes.InputLimit, "Resource")]);
        source.Entries.Count.ShouldBe(extra == 0 ? 1 : 0);
    }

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

    public static TheoryData<string, string> OverCapSources() => new()
    {
        // 32 Mi characters of a member name.
        { "huge name", """{"resourceType":"Patient","name":[{" """.TrimEnd() + new string('n', 32 * 1024 * 1024) + "\":1}]}" },

        // 1.5 Mi items of "a", 4 bytes each with the comma: 6 MiB as written.
        { "wide array", """{"resourceType":"Patient","name":[{"given":[""" + string.Join(",", Enumerable.Repeat("\"a\"", 1536 * 1024)) + "]}]}" },

        // An oversized value under a duplicate name, which no expanded object can hold.
        { "duplicate names", """{"resourceType":"Patient","active":true,"x":{"a":1,"a":" """.TrimEnd() + new string('v', 5 * 1024 * 1024) + "\"}}" },
    };

    [Theory]
    [MemberData(nameof(OverCapSources))]
    public void GivenOverCapRawUtf8_WhenRead_ThenItIsRefusedBeforeAnyDomIsBuilt(string name, string json)
    {
        var utf8 = Encoding.UTF8.GetBytes(json);
        _ = FhirSourceReader.Read(Encoding.UTF8.GetBytes("""{"resourceType":"Patient"}"""), FhirVersion.R4, CancellationToken.None);

        var start = GC.GetAllocatedBytesForCurrentThread();
        var source = FhirSourceReader.Read(utf8, FhirVersion.R4, CancellationToken.None);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        output.WriteLine($"{name}: bytes={bytes}");
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InputLimit, "Resource")]);
        bytes.ShouldBeLessThan(256L * 1024);
    }

    [Theory]
    [MemberData(nameof(OverCapSources))]
    public void GivenOverCapParsedNode_WhenRead_ThenTheTreeAsGivenIsMeasuredAndRefused(string name, string json)
    {
        // A lazily parsed node is expanded as it is measured: bounding its parse is the caller's responsibility.
        var source = SourceFixture.Read(SourceFixture.Parse(json));

        source.Codes().ShouldBe([(FhirConnectIssueCodes.InputLimit, "Resource")], name);
        source.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"resourceType":"Patient","x":[ZEROS]}""")]
    [InlineData("""{"resourceType":"Patient","name":[{"given":[ZEROS]}]}""")]
    [InlineData("""{"resourceType":"Patient","x":{"a":1,"a":[ZEROS]}}""")]
    public void GivenMoreThanSixtyFiveThousandValuesInAnySubtree_WhenRead_ThenTheyAreCountedBeforeTheyAreVisited(string template)
    {
        // A million zeroes (2 MiB as written): within the size, past the 65,536 values, wherever they are.
        var json = template.Replace("ZEROS", string.Join(",", Enumerable.Repeat("0", 1_000_000)), StringComparison.Ordinal);

        var raw = FhirSourceReader.Read(Encoding.UTF8.GetBytes(json), FhirVersion.R4, CancellationToken.None);
        var node = SourceFixture.Read(json);

        raw.Codes().ShouldBe([(FhirConnectIssueCodes.InputLimit, "Resource")]);
        node.Codes().ShouldBe([(FhirConnectIssueCodes.InputLimit, "Resource")]);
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
        long written = Encoding.UTF8.GetByteCount(json.ToJsonString());

        outcome.ShouldBe(SourceWireMeasure.Outcome.Fits);
        bytes.ShouldBe(written);

        // The raw pass counts the same bytes from any spelling of the JSON: compact, or indented with escapes kept.
        SourceWireMeasure.Count(Encoding.UTF8.GetBytes(json.ToJsonString())).ShouldBe((SourceWireMeasure.Outcome.Fits, written));
        SourceWireMeasure.Count(Encoding.UTF8.GetBytes(json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }))).ShouldBe((SourceWireMeasure.Outcome.Fits, written));
    }
}
