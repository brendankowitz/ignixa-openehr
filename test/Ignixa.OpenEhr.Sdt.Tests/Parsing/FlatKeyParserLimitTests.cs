// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.Parsing.FlatKeyParserTests;

namespace Ignixa.OpenEhr.Sdt.Tests.Parsing;

public class FlatKeyParserLimitTests
{
    [Fact]
    public void GivenKeyLengthAtAndAboveTheLimit_WhenParsed_ThenOnlyTheLongerOneIsRefused()
    {
        string text = "a/" + new string('b', 98);

        Accepted(text, new SdtFormatOptions { MaxKeyLength = 100 });
        Refused(text, new SdtFormatOptions { MaxKeyLength = 99 }).ShouldBe(Issue("key-length-limit", SdtIssueKind.Limit, 99, 1));
    }

    [Fact]
    public void GivenDefaultOptions_WhenKeyIsLongerThan4096_ThenItIsRefused()
    {
        // Each segment is an identifier of at most 256 characters, so the key reaches 4096 over seventeen of them.
        string text = "a" + string.Concat(Enumerable.Repeat("/" + new string('b', 255), 15)) + "/" + new string('b', 254);
        text.Length.ShouldBe(4096);

        Accepted(text);
        Refused(text + "c").ShouldBe(Issue("key-length-limit", SdtIssueKind.Limit, 4096, 1));
    }

    [Fact]
    public void GivenSegmentCountAtAndAboveTheLimit_WhenParsed_ThenTheFirstExcessSlashIsReported()
    {
        string text = Segments(5);

        Accepted(text, new SdtFormatOptions { MaxSegments = 5 });
        Refused(text, new SdtFormatOptions { MaxSegments = 4 }).ShouldBe(Issue("segment-limit", SdtIssueKind.Limit, 7, 1));
    }

    [Fact]
    public void GivenDefaultOptions_WhenKeyHas129Segments_ThenItIsRefusedAt128()
    {
        Accepted(Segments(128));
        Refused(Segments(129)).ShouldBe(Issue("segment-limit", SdtIssueKind.Limit, 255, 1));
    }

    [Fact]
    public void GivenTheSegmentCeiling_WhenKeyHas256Segments_ThenItIsAccepted() =>
        Accepted(Segments(256), new SdtFormatOptions { MaxSegments = 256 });

    [Fact]
    public void GivenContextKey_WhenOneSegmentIsAllowed_ThenCtxCountsAsASegment()
    {
        Accepted("ctx/language", new SdtFormatOptions { MaxSegments = 2 });
        Refused("ctx/language", new SdtFormatOptions { MaxSegments = 1 }).ShouldBe(Issue("segment-limit", SdtIssueKind.Limit, 3, 1));
    }

    [Fact]
    public void GivenSuffixCountAtAndAboveTheLimit_WhenParsed_ThenTheFirstExcessPipeIsReported()
    {
        Accepted("a|b|c", new SdtFormatOptions { MaxSuffixes = 2 });
        Accepted("a|b", new SdtFormatOptions { MaxSuffixes = 1 });
        Refused("a|b|c", new SdtFormatOptions { MaxSuffixes = 1 }).ShouldBe(Issue("suffix-limit", SdtIssueKind.Limit, 3, 1));
    }

    [Fact]
    public void GivenIndexAtAndAboveTheLimit_WhenParsed_ThenOnlyTheLargerOneIsRefused()
    {
        Accepted("a/b:7", new SdtFormatOptions { MaxIndex = 7 });
        Refused("a/b:7", new SdtFormatOptions { MaxIndex = 6 }).ShouldBe(Issue("index-limit", SdtIssueKind.Limit, 4, 1));
    }

    [Fact]
    public void GivenMaxIndexZero_WhenParsed_ThenOnlyIndexZeroIsAccepted()
    {
        var options = new SdtFormatOptions { MaxIndex = 0 };

        Accepted("a/b:0", options);
        Refused("a/b:1", options).ShouldBe(Issue("index-limit", SdtIssueKind.Limit, 4, 1));
        Refused("a/b:9", options).ShouldBe(Issue("index-limit", SdtIssueKind.Limit, 4, 1));
    }

    [Fact]
    public void GivenDefaultOptions_WhenIndexIs100000_ThenItIsRefused()
    {
        Accepted("a/b:99999");
        Refused("a/b:100000").ShouldBe(Issue("index-limit", SdtIssueKind.Limit, 4, 6));
        Refused("a|id:100000").ShouldBe(Issue("index-limit", SdtIssueKind.Limit, 5, 6));
    }

    [Fact]
    public void GivenTheIndexCeiling_WhenIndexIsNearInt32Max_ThenItIsCheckedWithoutOverflow()
    {
        var options = new SdtFormatOptions { MaxIndex = int.MaxValue - 1 };

        FlatKeyParser.Parse("a/b:2147483646", options).Expression.ShouldBeOfType<Ast.FlatCompositionKey>().Segments[0].Index.ShouldBe(int.MaxValue - 1);
        Refused("a/b:2147483647", options).ShouldBe(Issue("index-limit", SdtIssueKind.Limit, 4, 10));
        Refused("a/b:21474836460", options).ShouldBe(Issue("index-limit", SdtIssueKind.Limit, 4, 11));
        Refused("a/b:99999999999999999999", options).ShouldBe(Issue("index-limit", SdtIssueKind.Limit, 4, 20));
    }

    [Fact]
    public void GivenTwentyDigitIndex_WhenParsedWithDefaults_ThenIndexLimit() =>
        Refused("a/b:99999999999999999999").ShouldBe(Issue("index-limit", SdtIssueKind.Limit, 4, 20));

    [Fact]
    public void GivenHugeDigitRun_WhenParsed_ThenIndexLimitOverTheWholeRun()
    {
        Refused("a/b:" + new string('9', 4000)).ShouldBe(Issue("index-limit", SdtIssueKind.Limit, 4, 4000));
        Refused("a/b:" + new string('9', 4000) + "x").ShouldBe(Issue("invalid-index", SdtIssueKind.Index, 4, 4001));
    }

    [Fact]
    public void GivenKeyOfFourMebiCharacters_WhenParsedWithDefaults_ThenRefusedAllocatingFarLessThanTheKey()
    {
        string text = new('a', 4 * 1024 * 1024);
        string doubled = new('a', 8 * 1024 * 1024);
        FlatKeyParser.Parse(text);

        long allocated = Allocated(() => FlatKeyParser.Parse(text));
        long allocatedDoubled = Allocated(() => FlatKeyParser.Parse(doubled));

        Refused(text).ShouldBe(Issue("key-length-limit", SdtIssueKind.Limit, 4096, text.Length - 4096));
        allocated.ShouldBeLessThan(RefusalEnvelope);
        allocatedDoubled.ShouldBeLessThan(RefusalEnvelope);
    }

    [Fact]
    public void GivenColonsFarPastWhatAKeyCanHold_WhenParsed_ThenAllocationDoesNotGrowWithTheExcess()
    {
        var options = new SdtFormatOptions { MaxKeyLength = 8 * 1024 * 1024 };
        string[] runs = [":", ":0"];
        foreach (string unit in runs)
        {
            string text = "a" + string.Concat(Enumerable.Repeat(unit, 1024 * 1024));
            string doubled = "a" + string.Concat(Enumerable.Repeat(unit, 2 * 1024 * 1024));
            FlatKeyParser.Parse(text, options);

            long allocated = Allocated(() => FlatKeyParser.Parse(text, options));
            long allocatedDoubled = Allocated(() => FlatKeyParser.Parse(doubled, options));

            Refused(doubled, options).Code.ShouldBe("invalid-index");
            allocated.ShouldBeLessThan(ColonRunEnvelope);
            allocatedDoubled.ShouldBeLessThan(ColonRunEnvelope);
            (allocatedDoubled - allocated).ShouldBeLessThan(256);
        }
    }

    [Fact]
    public void GivenKeysFarPastTheSegmentLimit_WhenParsed_ThenAllocationDoesNotGrowWithTheExcess()
    {
        var options = new SdtFormatOptions { MaxKeyLength = 1024 * 1024 };
        string text = Segments(10_000);
        string doubled = Segments(20_000);
        FlatKeyParser.Parse(text, options);

        long allocated = Allocated(() => FlatKeyParser.Parse(text, options));
        long allocatedDoubled = Allocated(() => FlatKeyParser.Parse(doubled, options));

        Refused(doubled, options).Code.ShouldBe("segment-limit");
        allocated.ShouldBeLessThan(TokenListEnvelope);
        allocatedDoubled.ShouldBeLessThan(TokenListEnvelope);
    }

    [Fact]
    public void GivenKeysWithMoreSegments_WhenParsed_ThenWorkGrowsByTheSameAmountPerSegment()
    {
        var options = new SdtFormatOptions { MaxSegments = 256 };

        long[] work = [.. Enumerable.Range(1, 256).Select(count => Work(Segments(count), options))];

        work.Zip(work.Skip(1), (previous, next) => next - previous).Skip(1).Distinct().ShouldHaveSingleItem().ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GivenLongerNamesAndDigitRuns_WhenParsed_ThenWorkGrowsByTheSameAmountPerCharacter()
    {
        long[] names = [.. Enumerable.Range(1, 200).Select(length => Work("a/" + new string('b', length), SdtFormatOptions.Default))];
        long[] digits = [.. Enumerable.Range(10, 200).Select(length => Work("a/b:" + new string('9', length), SdtFormatOptions.Default))];

        names.Zip(names.Skip(1), (previous, next) => next - previous).Distinct().ShouldHaveSingleItem().ShouldBeGreaterThan(0);
        digits.Zip(digits.Skip(1), (previous, next) => next - previous).Distinct().ShouldHaveSingleItem().ShouldBeGreaterThan(0);
    }

    /// <summary>Bytes of a refusal: the result and its issue, independent of the input size.</summary>
    internal const long RefusalEnvelope = 1024;

    /// <summary>Bytes of a refusal reached through at most five tokens: the tokenizer, grammar, token list and exception.</summary>
    private const long ColonRunEnvelope = 8 * 1024;

    /// <summary>Bytes of a refusal after at most 128 segments' tokens (about 50 KiB); the excess input would need several hundred KiB more.</summary>
    internal const long TokenListEnvelope = 128 * 1024;

    /// <summary>
    /// The fewest bytes <paramref name="action"/> allocated on this thread over a few runs. The runtime occasionally
    /// charges a few hundred bytes of its own to one call; the minimum is the action's own allocation.
    /// </summary>
    internal static long Allocated(Action action)
    {
        long fewest = long.MaxValue;
        for (int run = 0; run < 5; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            fewest = Math.Min(fewest, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return fewest;
    }

    private static void Accepted(string text, SdtFormatOptions? options = null)
    {
        FlatKeyParseResult result = FlatKeyParser.Parse(text, options);
        result.Issue.ShouldBeNull();
        result.Expression.ShouldNotBeNull().ToString().ShouldBe(text);
    }

    private static long Work(string text, SdtFormatOptions options)
    {
        FlatKeyParser.Parse(text, options, out long workUnits);
        return workUnits;
    }

    private static string Segments(int count) => string.Join('/', Enumerable.Repeat("a", count));
}
