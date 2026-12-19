// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Tests.Binding;
using static Ignixa.OpenEhr.Sdt.Tests.Binding.Staged;

namespace Ignixa.OpenEhr.Sdt.Tests.Fields;

/// <summary>JSON shapes the FLAT and STRUCTURED readers accept and refuse.</summary>
public class SdtFieldShapeTests
{
    private static WebTemplate Box => SdtStagingIndexTests.Box;

    [Theory]
    [InlineData("[ \"a\" ]")]
    [InlineData("null")]
    [InlineData("{ \"value\": \"a\" }")]
    public void GivenFlatValueThatIsNotAPrimitive_WhenStaged_ThenInvalidShape(string value) =>
        FlatRefusal(Box, $$"""{ "sdt_inline.v1/box/one": "a", "sdt_inline.v1/box/three:0": {{value}} }""")
            .ShouldBe(Issue("invalid-shape", "Invalid JSON shape.", ordinal: 1));

    [Theory]
    [InlineData("\"a\"")]
    [InlineData("1")]
    [InlineData("true")]
    public void GivenFlatPrimitiveForRaw_WhenStaged_ThenInvalidRaw(string value) =>
        FlatRefusal(Box, $$"""{ "sdt_inline.v1/box/one|raw": {{value}} }""")
            .ShouldBe(Issue("invalid-raw", "Invalid canonical fragment.", kind: SdtIssueKind.Suffix, span: (22, 3), ordinal: 0));

    [Theory]
    [InlineData("[ ]")]
    [InlineData("\"a\"")]
    [InlineData("1")]
    public void GivenFlatDocumentThatIsNotAnObject_WhenStaged_ThenInvalidShape(string json) =>
        FlatRefusal(Box, json).ShouldBe(Issue("invalid-shape", "Invalid JSON shape."));

    [Fact]
    public void GivenFlatPrimitivesOfEveryKind_WhenStaged_ThenTheyAreKeptAsUndecodedTokens() =>
        FlatLines(Box, """{ "sdt_inline.v1/box/three:0": "a\u0062", "sdt_inline.v1/box/three:1": 1.50, "sdt_inline.v1/box/three:2": false }""")
            .Where(line => line.Contains('=', StringComparison.Ordinal))
            .ShouldBe(["        = @ \"a\\u0062\"", "        = @ 1.50", "        = @ false"]);

    [Fact]
    public void GivenFlatEmptyStringValue_WhenTheKeyIsUnknown_ThenTheKeyIsStillRefused() =>
        FlatRefusal(Box, """{ "sdt_inline.v1/box/nope": "" }""").Code.ShouldBe("unknown-key");

    [Fact]
    public void GivenFlatMalformedKey_WhenStaged_ThenTheParserIssueCarriesTheOrdinal() =>
        FlatRefusal(Box, """{ "sdt_inline.v1/box/one": "a", "sdt_inline.v1//one": "a" }""")
            .ShouldBe(Issue("invalid-segment", "Expected a field segment.", kind: SdtIssueKind.Segment, span: (14, 1), ordinal: 1));

    [Fact]
    public void GivenFlatKeyWithALoneSurrogateEscape_WhenStaged_ThenInvalidCharacter() =>
        FlatRefusal(Box, """{ "sdt_inline.v1/box/\ud800": "a" }""")
            .ShouldBe(Issue("invalid-character", "Invalid field character.", kind: SdtIssueKind.Character, span: (0, 0), ordinal: 0));

    [Theory]
    [InlineData("{ \"sdt_inline.v1\": { \"box\": [ { } ] } }", 1)]
    [InlineData("{ \"sdt_inline.v1\": { \"box\": [ ] } }", 1)]
    [InlineData("{ \"sdt_inline.v1\": { \"box\": [ [ \"a\" ] ] } }", 1)]
    [InlineData("{ \"sdt_inline.v1\": { \"box\": [ null ] } }", 1)]
    [InlineData("{ \"sdt_inline.v1\": { \"box\": { \"one\": [ \"a\" ] } } }", 1)]
    [InlineData("{ \"sdt_inline.v1\": { \"box\": [ { \"one\": \"a\" } ] } }", 2)]
    [InlineData("{ \"sdt_inline.v1\": { \"box\": [ { \"one\": [ { \"|value\": [ \"a\" ] } ] } ] } }", 3)]
    [InlineData("{ \"sdt_inline.v1\": { \"box\": [ { \"one\": [ { \"|value\": null } ] } ] } }", 3)]
    [InlineData("{ \"sdt_inline.v1\": { } }", 0)]
    [InlineData("{ \"sdt_inline.v1\": [ { \"box\": [ { \"one\": [ \"a\" ] } ] } ] }", 0)]
    [InlineData("{ \"sdt_inline.v1\": { \"box\": [ { \"one\": [ \"a\" ] } ] }, \"ctx\": [ ] }", 3)]
    [InlineData("{ \"sdt_inline.v1\": { \"box\": [ { \"one\": [ \"a\" ] } ] }, \"ctx\": { \"language\": [ [ \"en\" ] ] } }", 4)]
    [InlineData("{ \"sdt_inline.v1\": { \"box\": [ { \"one\": [ \"a\" ] } ] }, \"ctx\": { \"language\": { \"code\": \"en\" } } }", 5)]
    public void GivenStructuredContainerOfTheWrongShape_WhenStaged_ThenInvalidShape(string json, int ordinal) =>
        StructuredRefusal(Box, json).ShouldBe(Issue("invalid-shape", "Invalid JSON shape.", ordinal: ordinal));

    [Fact]
    public void GivenStructuredDocumentThatIsNotAnObject_WhenStaged_ThenInvalidShape() =>
        StructuredRefusal(Box, "[ ]").ShouldBe(Issue("invalid-shape", "Invalid JSON shape."));

    [Fact]
    public void GivenStructuredPropertyWithASlash_WhenStaged_ThenInvalidSegmentInThatProperty() =>
        StructuredRefusal(Box, """{ "sdt_inline.v1": { "box/one": [ "a" ] } }""")
            .ShouldBe(Issue("invalid-segment", "Expected a field segment.", kind: SdtIssueKind.Segment, span: (3, 1), ordinal: 1));

    [Fact]
    public void GivenStructuredRaw_WhenStaged_ThenTheFragmentIsNotTraversed() =>
        StructuredLines(Box, """{ "sdt_inline.v1": { "box": [ { "one": [ { "|raw": {"_type":"DV_TEXT","value":[1]} } ] } ] } }""")
            .ShouldContain("        = |raw {\"_type\":\"DV_TEXT\",\"value\":[1]}");

    [Fact]
    public void GivenStructuredPrimitiveForRaw_WhenStaged_ThenInvalidRaw() =>
        StructuredRefusal(Box, """{ "sdt_inline.v1": { "box": [ { "one": [ { "|raw": "x" } ] } ] } }""")
            .ShouldBe(Issue("invalid-raw", "Invalid canonical fragment.", kind: SdtIssueKind.Suffix, span: (1, 3), ordinal: 3));

    [Fact]
    public void GivenStructuredSuffixPropertyWithTwoSuffixes_WhenStaged_ThenItIsOneFieldWithBoth() =>
        StructuredLines(Box, """{ "sdt_inline.v1": { "box": [ { "_link": [ { "|meaning|code": "c" } ] } ] } }""")
            .ShouldContain("    = links:0|meaning|code \"c\"");
}
