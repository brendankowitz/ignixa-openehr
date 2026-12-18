// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Sdt.Ast;
using static Ignixa.OpenEhr.Sdt.Tests.Parsing.FlatKeyParserLimitTests;
using static Ignixa.OpenEhr.Sdt.Tests.Parsing.FlatKeyParserTests;

namespace Ignixa.OpenEhr.Sdt.Tests.Parsing;

public class FlatIdentifierListParserTests
{
    [Fact]
    public void GivenOneFullRow_WhenParsed_ThenComponentsAreIssuerAssignerIdType()
    {
        FlatIdentifierList list = Parsed("Hospital X::Dept Y::12 34::MR");

        list.Rows.Select(Describe).ShouldBe(["Hospital X|Dept Y|12 34|MR@0+29"]);
        list.Span.ShouldBe(new SdtSpan(0, 29));
    }

    [Fact]
    public void GivenEmptyOptionalComponents_WhenParsed_ThenTheyAreAbsent()
    {
        FlatIdentifierList list = Parsed("::::id::");

        FlatIdentifierRow row = list.Rows.ShouldHaveSingleItem();
        (row.Issuer, row.Assigner, row.Id, row.Type).ShouldBe((null, null, "id", null));
    }

    [Fact]
    public void GivenSeveralRows_WhenParsed_ThenRowsKeepTextOrderAndSpans()
    {
        FlatIdentifierList list = Parsed("a::b::c::d;::::e::;größe::::体温::");

        list.Rows.Select(Describe).ShouldBe(["a|b|c|d@0+10", "||e|@11+7", "größe||体温|@19+13"]);
        list.ToString().ShouldBe("a::b::c::d;::::e::;größe::::体温::");
    }

    [Theory]
    [InlineData("", 0, 0)]
    [InlineData("id", 2, 0)]
    [InlineData(";", 0, 1)]
    [InlineData("a::b::c", 7, 0)]
    [InlineData("a::b::::d", 6, 2)]
    [InlineData("a::b::;", 6, 1)]
    [InlineData("a::b::c::d::e", 10, 2)]
    [InlineData("a::b::c::d;", 11, 0)]
    [InlineData("a::b::c::d;;", 11, 1)]
    [InlineData("a:b::c::d::e", 1, 1)]
    [InlineData("a:::b::c::d", 3, 1)]
    [InlineData("a::b::c:", 7, 1)]
    [InlineData("::::::", 4, 2)]
    [InlineData("::::::::", 4, 2)]
    [InlineData("a;b", 1, 1)]
    [InlineData("a::;", 3, 1)]
    [InlineData("a::b::c::d::", 10, 2)]
    [InlineData("a::b::c::::", 9, 2)]
    [InlineData("::::id::t::::", 9, 2)]
    public void GivenMalformedList_WhenParsed_ThenInvalidValueAtTheOffendingToken(string text, int start, int length) =>
        Refused(text).ShouldBe(Issue("invalid-value", SdtIssueKind.Identifier, start, length));

    [Fact]
    public void GivenLoneSurrogate_WhenParsed_ThenInvalidCharacter() =>
        Refused("a::b::c\uD800::d").ShouldBe(Issue("invalid-character", SdtIssueKind.Character, 7, 1));

    [Fact]
    public void GivenCanaryInARefusedList_WhenParsed_ThenNoIssueTextRepeatsIt()
    {
        foreach (string text in new[] { "CANARY-1::b", "a::b::CANARY:x::d", "a::b::CANARY::d;;", "CANARY::::id::;::::id2::" })
        {
            SdtIssue issue = Refused(text, new SdtFormatOptions { MaxArrayLength = 1 });

            issue.ToString().ShouldNotContain("CANARY");
        }
    }

    [Fact]
    public void GivenRowCountAtAndAboveTheLimit_WhenParsed_ThenTheFirstExcessSeparatorIsReported()
    {
        const string text = "::::a::;::::b::;::::c::";

        Parsed(text, new SdtFormatOptions { MaxArrayLength = 3 }).Rows.Length.ShouldBe(3);
        Refused(text, new SdtFormatOptions { MaxArrayLength = 2 }).ShouldBe(Issue("array-limit", SdtIssueKind.Limit, 15, 1));
    }

    [Fact]
    public void GivenLengthAtAndAboveTheValueLimit_WhenParsed_ThenOnlyTheLongerOneIsRefused()
    {
        const string text = "i::a::id::t";

        Parsed(text, new SdtFormatOptions { MaxValueBytes = 11 }).Rows.Length.ShouldBe(1);
        Refused(text, new SdtFormatOptions { MaxValueBytes = 10 }).ShouldBe(Issue("value-limit", SdtIssueKind.Limit, 10, 1));
    }

    [Theory]
    [InlineData("größe::::体温::", 19, 12)]
    [InlineData("a::b::c::体", 12, 9)]
    [InlineData("a::b::c::\U0001F600", 13, 9)]
    public void GivenNonAsciiText_WhenParsedAtAndBelowItsUtf8Size_ThenOnlyTheSmallerLimitIsRefused(string text, int bytes, int overflow)
    {
        text.Length.ShouldBeLessThan(bytes);
        Encoding.UTF8.GetByteCount(text).ShouldBe(bytes);

        Parsed(text, new SdtFormatOptions { MaxValueBytes = bytes }).Rows.ShouldHaveSingleItem();
        Refused(text, new SdtFormatOptions { MaxValueBytes = bytes - 1 })
            .ShouldBe(Issue("value-limit", SdtIssueKind.Limit, overflow, text.Length - overflow));
    }

    [Fact]
    public void GivenHugeText_WhenParsedUnderASmallValueLimit_ThenRefusedAllocatingFarLessThanTheText()
    {
        var options = new SdtFormatOptions { MaxValueBytes = 16 };
        string text = new('a', 4 * 1024 * 1024);
        string doubled = new('a', 8 * 1024 * 1024);
        FlatIdentifierListParser.Parse(text, options);

        long allocated = Allocated(() => FlatIdentifierListParser.Parse(text, options));
        long allocatedDoubled = Allocated(() => FlatIdentifierListParser.Parse(doubled, options));

        Refused(text, options).Code.ShouldBe("value-limit");
        allocated.ShouldBeLessThan(RefusalEnvelope);
        allocatedDoubled.ShouldBeLessThan(RefusalEnvelope);
    }

    [Fact]
    public void GivenRowsFarPastTheRowLimit_WhenParsed_ThenAllocationDoesNotGrowWithTheExcess()
    {
        var options = new SdtFormatOptions { MaxArrayLength = 2 };
        string text = Rows(10_000);
        string doubled = Rows(20_000);
        FlatIdentifierListParser.Parse(text, options);

        long allocated = Allocated(() => FlatIdentifierListParser.Parse(text, options));
        long allocatedDoubled = Allocated(() => FlatIdentifierListParser.Parse(doubled, options));

        Refused(doubled, options).Code.ShouldBe("array-limit");
        allocated.ShouldBeLessThan(TokenListEnvelope);
        allocatedDoubled.ShouldBeLessThan(TokenListEnvelope);
    }

    [Fact]
    public void GivenSeparatorsFarPastWhatARowCanHold_WhenParsed_ThenAllocationDoesNotGrowWithTheExcess()
    {
        string text = Repeat("::", 2 * 1024 * 1024);
        string doubled = Repeat("::", 4 * 1024 * 1024);
        FlatIdentifierListParser.Parse(text);

        long allocated = Allocated(() => FlatIdentifierListParser.Parse(text));
        long allocatedDoubled = Allocated(() => FlatIdentifierListParser.Parse(doubled));

        Refused(doubled).ShouldBe(Issue("invalid-value", SdtIssueKind.Identifier, 4, 2));
        allocated.ShouldBeLessThan(MisplacedTokenEnvelope);
        allocatedDoubled.ShouldBeLessThan(MisplacedTokenEnvelope);
        (allocatedDoubled - allocated).ShouldBeLessThan(256);
    }

    /// <summary>Bytes of a refusal reached through at most seven tokens: the tokenizer, grammar, token list and exception.</summary>
    private const long MisplacedTokenEnvelope = 8 * 1024;

    [Fact]
    public void GivenListsWithMoreRows_WhenParsed_ThenWorkGrowsByTheSameAmountPerRow()
    {
        long[] work = [.. Enumerable.Range(1, 200).Select(count =>
        {
            long workUnits = 0;
            FlatIdentifierListParser.Parse(Rows(count), null, units => workUnits += units).IsSuccess.ShouldBeTrue();
            return workUnits;
        })];

        work.Zip(work.Skip(1), (previous, next) => next - previous).Distinct().ShouldHaveSingleItem().ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GivenNullText_WhenParsed_ThenArgumentNullException() =>
        Should.Throw<ArgumentNullException>(() => FlatIdentifierListParser.Parse(null!)).ParamName.ShouldBe("text");

    private static FlatIdentifierList Parsed(string text, SdtFormatOptions? options = null)
    {
        FlatIdentifierListParseResult result = FlatIdentifierListParser.Parse(text, options);
        result.Issue.ShouldBeNull();
        return result.List.ShouldNotBeNull();
    }

    private static SdtIssue Refused(string text, SdtFormatOptions? options = null)
    {
        FlatIdentifierListParseResult result = FlatIdentifierListParser.Parse(text, options);
        result.IsSuccess.ShouldBeFalse();
        result.List.ShouldBeNull();
        return result.Issue;
    }

    private static string Describe(FlatIdentifierRow row) =>
        $"{row.Issuer}|{row.Assigner}|{row.Id}|{row.Type}@{row.Span.Start}+{row.Span.Length}";

    private static string Rows(int count) => string.Join(';', Enumerable.Repeat("i::a::id::t", count));

    private static string Repeat(string unit, int count) => string.Concat(Enumerable.Repeat(unit, count));
}
