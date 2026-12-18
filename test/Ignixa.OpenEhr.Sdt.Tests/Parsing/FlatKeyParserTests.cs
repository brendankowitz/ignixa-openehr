// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Ast;

namespace Ignixa.OpenEhr.Sdt.Tests.Parsing;

public class FlatKeyParserTests
{
    [Theory]
    [InlineData("vital_signs/body_temperature:0/any_event:0/temperature|magnitude")]
    [InlineData("vital_signs/body_temperature:0/any_event:0/temperature/_normal_range/lower|magnitude")]
    [InlineData("ctx/language")]
    [InlineData("ctx/participation_name:1")]
    [InlineData("ctx/participation_identifiers:0|id:1")]
    [InlineData("ctx/health_care_facility|name")]
    [InlineData("path/observation:0/_link:0|meaning|code")]
    [InlineData("x/y|raw")]
    [InlineData("x/y|other")]
    [InlineData("x/party|_type")]
    [InlineData("vital_signs")]
    [InlineData("ctx")]
    [InlineData("ctx|x")]
    [InlineData("template.v1-x/node_2")]
    [InlineData(".root/-x")]
    [InlineData("körper/größe:3")]
    [InlineData("ÄBC/Δx/体温")]
    [InlineData("e\u0301/x\u0903")]
    [InlineData("a/b:99999")]
    [InlineData("a/_uid|raw")]
    public void GivenValidKey_WhenParsed_ThenTheKeyRendersAsTheText(string text)
    {
        FlatKeyParseResult result = FlatKeyParser.Parse(text);

        result.IsSuccess.ShouldBeTrue();
        result.Issue.ShouldBeNull();
        result.Expression.ToString().ShouldBe(text);
        result.Expression.Span.ShouldBe(new SdtSpan(0, text.Length));
    }

    [Theory]
    [InlineData("vital_signs/body_temperature:0/any_event:0/temperature|magnitude", "vital_signs / body_temperature=0 / any_event=0 / temperature | magnitude")]
    [InlineData("vital_signs/body_temperature:0/any_event:0/temperature/_normal_range/lower|magnitude", "vital_signs / body_temperature=0 / any_event=0 / temperature / rm:normal_range / lower | magnitude")]
    [InlineData("ctx/language", "ctx / language")]
    [InlineData("ctx/participation_name:1", "ctx / participation_name=1")]
    [InlineData("ctx/participation_identifiers:0|id:1", "ctx / participation_identifiers=0 | id=1")]
    [InlineData("ctx/health_care_facility|name", "ctx / health_care_facility | name")]
    [InlineData("path/observation:0/_link:0|meaning|code", "path / observation=0 / rm:link=0 | meaning | code")]
    [InlineData("x/y|raw", "x / y | raw")]
    [InlineData("x/y|other", "x / y | other")]
    [InlineData("x/party|_type", "x / party | _type")]
    [InlineData("vital_signs", "vital_signs")]
    [InlineData("ctx", "ctx")]
    [InlineData("ctx|x", "ctx | x")]
    [InlineData("template.v1-x/node_2", "template.v1-x / node_2")]
    [InlineData(".root/-x", ".root / -x")]
    [InlineData("körper/größe:3", "körper / größe=3")]
    [InlineData("ÄBC/Δx/体温", "ÄBC / Δx / 体温")]
    [InlineData("e\u0301/x\u0903", "e\u0301 / x\u0903")]
    [InlineData("a/b:99999", "a / b=99999")]
    [InlineData("a/_uid|raw", "a / rm:uid | raw")]
    public void GivenValidKey_WhenParsed_ThenNamesAndIndexesAreTheLiteralParts(string text, string expected)
    {
        FlatKeyExpression key = FlatKeyParser.Parse(text).Expression.ShouldNotBeNull();

        (IEnumerable<string> path, IEnumerable<string> suffixes) = key switch
        {
            FlatCompositionKey composition => (composition.Segments.Prepend(composition.Root).Select(Part), composition.Suffixes.Select(Part)),
            FlatContextKey context => (["ctx", Part(context.Field)], context.Suffixes.Select(Part)),
            _ => throw new InvalidOperationException("Unknown key kind."),
        };

        (string.Join(" / ", path) + string.Concat(suffixes.Select(suffix => " | " + suffix))).ShouldBe(expected);
    }

    [Fact]
    public void GivenSpecificationExample_WhenParsed_ThenEveryPartIsPositioned()
    {
        const string text = "vital_signs/body_temperature:0/any_event:0/temperature|magnitude";

        var key = FlatKeyParser.Parse(text).Expression.ShouldBeOfType<FlatCompositionKey>();

        Describe(key.Root).ShouldBe("vital_signs rm=False index= span=0+11 indexSpan=");
        key.Segments.Select(Describe).ShouldBe(
        [
            "body_temperature rm=False index=0 span=12+18 indexSpan=29+1",
            "any_event rm=False index=0 span=31+11 indexSpan=41+1",
            "temperature rm=False index= span=43+11 indexSpan=",
        ]);
        key.Suffixes.Select(Describe).ShouldBe(["magnitude index= span=55+9 indexSpan="]);
    }

    [Fact]
    public void GivenRmAttributeSegmentsAndIndexedSuffix_WhenParsed_ThenMarkerIsNotPartOfTheName()
    {
        const string text = "path/observation:0/_link:12|meaning:3|code";

        var key = FlatKeyParser.Parse(text).Expression.ShouldBeOfType<FlatCompositionKey>();

        key.Segments.Select(Describe).ShouldBe(
        [
            "observation rm=False index=0 span=5+13 indexSpan=17+1",
            "link rm=True index=12 span=19+8 indexSpan=25+2",
        ]);
        key.Suffixes.Select(Describe).ShouldBe(
        [
            "meaning index=3 span=28+9 indexSpan=36+1",
            "code index= span=38+4 indexSpan=",
        ]);
    }

    [Fact]
    public void GivenContextKey_WhenParsed_ThenTheFieldIsASegment()
    {
        var key = FlatKeyParser.Parse("ctx/participation_name:1|x").Expression.ShouldBeOfType<FlatContextKey>();

        Describe(key.Field).ShouldBe("participation_name rm=False index=1 span=4+20 indexSpan=23+1");
        key.Suffixes.Select(Describe).ShouldBe(["x index= span=25+1 indexSpan="]);
        key.Span.ShouldBe(new SdtSpan(0, 26));
    }

    [Fact]
    public void GivenCtxWithoutSlash_WhenParsed_ThenItIsACompositionRootNamedCtx()
    {
        var key = FlatKeyParser.Parse("ctx|x").Expression.ShouldBeOfType<FlatCompositionKey>();

        key.Root.Name.ShouldBe("ctx");
        key.Suffixes.Single().Name.ShouldBe("x");
    }

    [Theory]
    [InlineData("", "invalid-segment", SdtIssueKind.Segment, 0, 0)]
    [InlineData("/a", "invalid-segment", SdtIssueKind.Segment, 0, 1)]
    [InlineData("a//b", "invalid-segment", SdtIssueKind.Segment, 2, 1)]
    [InlineData("a/", "invalid-segment", SdtIssueKind.Segment, 2, 0)]
    [InlineData("a/_", "invalid-segment", SdtIssueKind.Segment, 2, 1)]
    [InlineData("a/_/b", "invalid-segment", SdtIssueKind.Segment, 2, 1)]
    [InlineData("a/_Link", "invalid-segment", SdtIssueKind.Segment, 2, 5)]
    [InlineData("a/__x", "invalid-segment", SdtIssueKind.Segment, 2, 3)]
    [InlineData("_a/b", "invalid-segment", SdtIssueKind.Segment, 0, 2)]
    [InlineData("1a/b", "invalid-segment", SdtIssueKind.Segment, 0, 2)]
    [InlineData("a/9", "invalid-segment", SdtIssueKind.Segment, 2, 1)]
    [InlineData("|x", "invalid-segment", SdtIssueKind.Segment, 0, 1)]
    [InlineData(":0", "invalid-segment", SdtIssueKind.Segment, 0, 1)]
    [InlineData("ctx/", "invalid-segment", SdtIssueKind.Segment, 4, 0)]
    [InlineData("ctx/Language", "invalid-segment", SdtIssueKind.Segment, 4, 8)]
    [InlineData("ctx/_language", "invalid-segment", SdtIssueKind.Segment, 4, 9)]
    [InlineData("ctx/a/b", "invalid-segment", SdtIssueKind.Segment, 5, 1)]
    [InlineData("a|", "invalid-suffix", SdtIssueKind.Suffix, 2, 0)]
    [InlineData("a/b|", "invalid-suffix", SdtIssueKind.Suffix, 4, 0)]
    [InlineData("a/b||c", "invalid-suffix", SdtIssueKind.Suffix, 4, 1)]
    [InlineData("a/b|c/d", "invalid-suffix", SdtIssueKind.Suffix, 5, 1)]
    [InlineData("a/b|Magnitude", "invalid-suffix", SdtIssueKind.Suffix, 4, 9)]
    [InlineData("a/b|_x", "invalid-suffix", SdtIssueKind.Suffix, 4, 2)]
    [InlineData("a/b|_", "invalid-suffix", SdtIssueKind.Suffix, 4, 1)]
    [InlineData("a/b|9", "invalid-suffix", SdtIssueKind.Suffix, 4, 1)]
    [InlineData("ctx/language|", "invalid-suffix", SdtIssueKind.Suffix, 13, 0)]
    [InlineData("a/b:", "invalid-index", SdtIssueKind.Index, 4, 0)]
    [InlineData("a/b:/c", "invalid-index", SdtIssueKind.Index, 4, 1)]
    [InlineData("a/b:|c", "invalid-index", SdtIssueKind.Index, 4, 1)]
    [InlineData("a/b:01", "invalid-index", SdtIssueKind.Index, 4, 2)]
    [InlineData("a/b:00", "invalid-index", SdtIssueKind.Index, 4, 2)]
    [InlineData("a/b:-1", "invalid-index", SdtIssueKind.Index, 4, 2)]
    [InlineData("a/b:1x", "invalid-index", SdtIssueKind.Index, 4, 2)]
    [InlineData("a/b:x", "invalid-index", SdtIssueKind.Index, 4, 1)]
    [InlineData("a/b:0:1", "invalid-index", SdtIssueKind.Index, 5, 1)]
    [InlineData("a:0/b", "invalid-index", SdtIssueKind.Index, 1, 1)]
    [InlineData("ctx:0/language", "invalid-index", SdtIssueKind.Index, 3, 1)]
    [InlineData("a/b|c:", "invalid-index", SdtIssueKind.Index, 6, 0)]
    [InlineData("a/b|c:1:2", "invalid-index", SdtIssueKind.Index, 7, 1)]
    [InlineData("a/b::", "invalid-index", SdtIssueKind.Index, 4, 1)]
    [InlineData("a/b::0", "invalid-index", SdtIssueKind.Index, 4, 1)]
    [InlineData("a/b:::0", "invalid-index", SdtIssueKind.Index, 4, 1)]
    [InlineData("a/b:0::", "invalid-index", SdtIssueKind.Index, 5, 1)]
    [InlineData("a/b|c::", "invalid-index", SdtIssueKind.Index, 6, 1)]
    [InlineData("a|b|c|d", "suffix-limit", SdtIssueKind.Limit, 5, 1)]
    [InlineData("a/b c", "invalid-character", SdtIssueKind.Character, 3, 1)]
    [InlineData(" a/b", "invalid-character", SdtIssueKind.Character, 0, 1)]
    [InlineData("a/b\t", "invalid-character", SdtIssueKind.Character, 3, 1)]
    [InlineData("a/b\u00A0", "invalid-character", SdtIssueKind.Character, 3, 1)]
    [InlineData("a/b#", "invalid-character", SdtIssueKind.Character, 3, 1)]
    [InlineData("a/b[at0001]", "invalid-character", SdtIssueKind.Character, 3, 1)]
    [InlineData("a/b:\u0663", "invalid-character", SdtIssueKind.Character, 4, 1)]
    [InlineData("a/b\U0001F600", "invalid-character", SdtIssueKind.Character, 3, 2)]
    [InlineData("a/b|c d", "invalid-character", SdtIssueKind.Character, 5, 1)]
    public void GivenMalformedKey_WhenParsed_ThenOnePositionedIssueWithTheFixedMessage(string text, string code, SdtIssueKind kind, int start, int length)
    {
        SdtIssue issue = Refused(text);

        issue.ShouldBe(new SdtIssue("/", code, MessageFor(code), SdtIssueSeverity.Error, kind, new SdtSpan(start, length)));
    }

    [Fact]
    public void GivenLoneHighSurrogate_WhenParsed_ThenInvalidCharacterAtTheSurrogate() =>
        Refused("a/b\uD800c").ShouldBe(Issue("invalid-character", SdtIssueKind.Character, 3, 1));

    [Fact]
    public void GivenLoneLowSurrogate_WhenParsed_ThenInvalidCharacterAtTheSurrogate() =>
        Refused("a/b\uDC00").ShouldBe(Issue("invalid-character", SdtIssueKind.Character, 3, 1));

    [Fact]
    public void GivenReversedSurrogatePair_WhenParsed_ThenInvalidCharacterAtTheFirstUnit() =>
        Refused("\uDE00\uD83D/a").ShouldBe(Issue("invalid-character", SdtIssueKind.Character, 0, 1));

    [Fact]
    public void GivenTwoErrors_WhenParsed_ThenTheLeftmostIsReported() =>
        Refused("a//b c|").ShouldBe(Issue("invalid-segment", SdtIssueKind.Segment, 2, 1));

    [Fact]
    public void GivenErrorBeforeASegmentLimit_WhenParsed_ThenTheErrorIsReported()
    {
        var options = new SdtFormatOptions { MaxSegments = 2 };

        Refused("a/_/b/c", options).ShouldBe(Issue("invalid-segment", SdtIssueKind.Segment, 2, 1));
    }

    [Theory]
    [InlineData("a/b CANARY-7f3a")]
    [InlineData("a/_CANARY-7f3a")]
    [InlineData("a/b|CANARY-7f3a")]
    [InlineData("a/b|c|d|CANARY-7f3a")]
    [InlineData("a/b:CANARY-7f3a")]
    [InlineData("CANARY-7f3a:0")]
    [InlineData("ctx/CANARY-7f3a")]
    [InlineData("a/CANARY-7f3a/#")]
    public void GivenCanaryInARefusedKey_WhenParsed_ThenNoIssueTextRepeatsIt(string text)
    {
        SdtIssue issue = Refused(text);

        issue.ToString().ShouldNotContain("CANARY");
        issue.Message.ShouldNotContain("CANARY");
        issue.Path.ShouldBe("/");
    }

    [Fact]
    public void GivenCanaryInAnOverlongKey_WhenParsed_ThenNoIssueTextRepeatsIt()
    {
        string text = "a/" + new string('b', 100) + "CANARY";

        SdtIssue issue = Refused(text, new SdtFormatOptions { MaxKeyLength = 10 });

        issue.ToString().ShouldNotContain("CANARY");
        issue.Code.ShouldBe("key-length-limit");
    }

    [Fact]
    public void GivenNullText_WhenParsed_ThenArgumentNullException() =>
        Should.Throw<ArgumentNullException>(() => FlatKeyParser.Parse(null!)).ParamName.ShouldBe("text");

    internal static SdtIssue Refused(string text, SdtFormatOptions? options = null)
    {
        FlatKeyParseResult result = FlatKeyParser.Parse(text, options);
        result.IsSuccess.ShouldBeFalse();
        result.Expression.ShouldBeNull();
        return result.Issue;
    }

    internal static SdtIssue Issue(string code, SdtIssueKind kind, int start, int length) =>
        new("/", code, MessageFor(code), SdtIssueSeverity.Error, kind, new SdtSpan(start, length));

    internal static string MessageFor(string code) => code switch
    {
        "invalid-character" => "Invalid field character.",
        "invalid-segment" => "Expected a field segment.",
        "invalid-index" => "Invalid occurrence index.",
        "invalid-suffix" => "Invalid field suffix.",
        "invalid-value" => "Invalid field value.",
        _ when code.EndsWith("-limit", StringComparison.Ordinal) => "Format limit exceeded.",
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, null),
    };

    private static string Part(FlatSegment segment) =>
        $"{(segment.IsRmAttribute ? "rm:" : string.Empty)}{segment.Name}{(segment.Index is { } index ? $"={index}" : string.Empty)}";

    private static string Part(FlatSuffix suffix) => $"{suffix.Name}{(suffix.Index is { } index ? $"={index}" : string.Empty)}";

    private static string Describe(FlatSegment segment) =>
        $"{segment.Name} rm={segment.IsRmAttribute} index={segment.Index} span={Describe(segment.Span)} indexSpan={Describe(segment.IndexSpan)}";

    private static string Describe(FlatSuffix suffix) =>
        $"{suffix.Name} index={suffix.Index} span={Describe(suffix.Span)} indexSpan={Describe(suffix.IndexSpan)}";

    private static string Describe(SdtSpan? span) => span is { } s ? $"{s.Start}+{s.Length}" : string.Empty;
}
