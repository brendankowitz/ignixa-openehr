// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Tests.Binding;
using Ignixa.OpenEhr.Sdt.Tests.Parsing;
using static Ignixa.OpenEhr.Sdt.Tests.Binding.Staged;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// A key part (root, segment, RM attribute, context field or suffix) over the 256-unit identifier limit is refused after
/// the tokenizer has read at most two units past the limit, and a property name is decoded no further than that: the
/// rest of an over-limit part is neither copied nor scanned, so the work and allocation of the refusal do not grow with
/// it. The whole-key limit, the <c>_</c> marker and index exclusions, and the fixed refusal are unchanged.
/// </summary>
public class SdtKeyPartBoundTests
{
    private const int Limit = 256;

    private static WebTemplate Box => SdtStagingIndexTests.Box;

    public static TheoryData<string, string, int> KeyForms => new()
    {
        { "root", string.Empty, 0 },
        { "path segment", "a/", 2 },
        { "RM attribute", "a/_", 3 },
        { "context field", "ctx/", 4 },
        { "suffix", "a|", 2 },
    };

    [Theory]
    [MemberData(nameof(KeyForms))]
    public void GivenAKeyPartFarOverTheLimit_WhenParsed_ThenItIsRefusedPastTheLimitForTheWorkOfOneJustOverIt(string form, string head, int start)
    {
        _ = form;
        FlatKeyParseResult near = FlatKeyParser.Parse(head + new string('x', Limit + 40), options: null, out long nearWork);
        FlatKeyParseResult far = FlatKeyParser.Parse(head + new string('x', 4000), options: null, out long farWork);

        far.Issue.ShouldBe(near.Issue);
        far.Issue!.Code.ShouldBe("key-length-limit");
        far.Issue.Kind.ShouldBe(SdtIssueKind.Limit);
        far.Issue.Message.ShouldBe("Format limit exceeded.");
        far.Issue.Span!.Value.Start.ShouldBe(start + Limit);
        farWork.ShouldBe(nearWork);
    }

    [Theory]
    [InlineData("x")]
    [InlineData("\U00010400")]
    public void GivenPartsAtTheLimitBesideTheirMarkerAndIndex_WhenParsed_ThenTheyAreAccepted(string unit)
    {
        // A surrogate pair is two units; the tokenizer stops only at a scalar boundary.
        string spelled = string.Concat(Enumerable.Repeat(unit, Limit / unit.Length));
        spelled.Length.ShouldBe(Limit);

        string word = new('x', Limit);

        FlatKeyParser.Parse("a/" + spelled + ":12345").IsSuccess.ShouldBeTrue();
        FlatKeyParser.Parse("a/_" + word + ":12345").IsSuccess.ShouldBeTrue();
        FlatKeyParser.Parse("a/b:0|" + word + ":3").IsSuccess.ShouldBeTrue();
        FlatKeyParser.Parse("a/" + spelled + unit + unit).Issue!.Span!.Value.Start.ShouldBe(2 + Limit);
        FlatKeyParser.Parse("a/_" + word + "xx").Issue!.Span!.Value.Start.ShouldBe(3 + Limit);
    }

    [Theory]
    [InlineData("", "index-limit")]
    [InlineData("x", "invalid-index")]
    public void GivenALongIndexAfterAPart_WhenParsed_ThenItIsStillReadInFullAsAnIndexNotBoundedAsAPart(string tail, string code)
    {
        FlatKeyParserTests.Refused("a/b:" + new string('9', 600) + tail).Code.ShouldBe(code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenALongMalformedIndex_WhenStaged_ThenItIsDecodedInFullAndRefusedAsAnInvalidIndex(bool structured)
    {
        string json = structured
            ? $$$"""{"sdt_inline.v1":{"box:{{{new string('9', 600)}}}x":["a"]}}"""
            : $$"""{"sdt_inline.v1/box:{{new string('9', 600)}}x/one":"a"}""";

        Staged(structured, json).Code.ShouldBe("invalid-index");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAPropertyNameWithAPartFarOverTheLimit_WhenStaged_ThenOnlyItsBoundedPrefixIsDecoded(bool structured)
    {
        using JsonDocument near = JsonDocument.Parse(Document(structured, 1000));
        using JsonDocument far = JsonDocument.Parse(Document(structured, 4000));
        SdtStagingResult Stage(JsonDocument document) => structured
            ? SdtStaging.Structured(document.RootElement, Box)
            : SdtStaging.Flat(document.RootElement, Box);
        Stage(near);

        long allocatedNear = FlatKeyParserLimitTests.Allocated(() => Stage(near));
        long allocatedFar = FlatKeyParserLimitTests.Allocated(() => Stage(far));

        Stage(far).Issue.ShouldBe(Stage(near).Issue);
        Stage(far).Issue!.Code.ShouldBe("key-length-limit");
        (allocatedFar - allocatedNear).ShouldBeLessThan(512);
    }

    [Theory]
    [InlineData(false, "x", "\\u0078")]
    [InlineData(true, "x", "\\u0078")]
    [InlineData(false, "\U00010400", "\\uD801\\uDC00")]
    [InlineData(true, "\U00010400", "\\ud801\\udc00")]
    [InlineData(true, "\U00010400", "\U00010400")]
    public void GivenAnEscapedPartFarOverTheLimit_WhenStaged_ThenTheRefusalIsThatOfTheUnescapedSpelling(bool structured, string unit, string spelling)
    {
        string plain = Document(structured, 3000).Replace(new string('x', 3000), string.Concat(Enumerable.Repeat(unit, 3000 / unit.Length)), StringComparison.Ordinal);
        string escaped = Document(structured, 3000).Replace(new string('x', 3000), string.Concat(Enumerable.Repeat(spelling, 3000 / unit.Length)), StringComparison.Ordinal);

        SdtIssue refusal = Staged(structured, escaped);

        refusal.ShouldBe(Staged(structured, plain));
        refusal.Code.ShouldBe("key-length-limit");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenALoneSurrogateEscapeAfterAnOverLimitPart_WhenStaged_ThenItIsStillAnInvalidCharacter(bool structured)
    {
        string json = Document(structured, 3000).Replace(new string('x', 3000), new string('x', 3000) + "\\uD800", StringComparison.Ordinal);

        Staged(structured, json).Code.ShouldBe("invalid-character");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnOverLimitPartInAKeyOverTheWholeKeyLimit_WhenStaged_ThenTheWholeKeyLimitIsReportedAsBefore(bool structured)
    {
        var options = new SdtFormatOptions { MaxKeyLength = 1000 };

        Staged(structured, Document(structured, 3000), options).ShouldBe(Limit("key-length-limit", ordinal: structured ? 1 : 0, span: (1000, structured ? 2000 : 2014)));
    }

    [Theory]
    [InlineData("""{"sdt_inline.v1\/box\/three:0":"a","sdt_inline.v1\u002fbox/three:1":"b","sdt\u005finline.v1/box/\u006fne":"c"}""")]
    [InlineData("""{"sdt_inline.v1/box/three:0":"a","sdt_inline.v1/box/three:\u0031":"b","sdt_inline.v1/box/one":"c"}""")]
    public void GivenEscapedKeys_WhenStaged_ThenTheyDecodeAsTheirUnescapedSpelling(string json)
    {
        FlatLines(Box, json).ShouldBe(FlatLines(Box, """{"sdt_inline.v1/box/three:0":"a","sdt_inline.v1/box/three:1":"b","sdt_inline.v1/box/one":"c"}"""));
    }

    private static string Document(bool structured, int width) => structured
        ? $$$"""{"sdt_inline.v1":{"{{{new string('x', width)}}}":["a"]}}"""
        : $$"""{"sdt_inline.v1/{{new string('x', width)}}":"a"}""";

    private static SdtIssue Staged(bool structured, string json, SdtFormatOptions? options = null) =>
        structured ? StructuredRefusal(Box, json, options) : FlatRefusal(Box, json, options);
}
