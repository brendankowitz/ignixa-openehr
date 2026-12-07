// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>The semantic comparer the KDS parity test relies on.</summary>
public class SemanticJsonTests
{
    [Fact]
    public void GivenAGoldenWithCommentLinesAndUrls_WhenParsing_ThenOnlyLinesStartingWithDoubleSlashAreRemoved()
    {
        var golden = SemanticJson.ParseGolden("""
            {
              "system": "http://loinc.org",
            //  "dataAbsentReason": { "code": "unknown" },
                  // "note": "indented comment"
              "url": "https://example.org//a"
            }
            """);

        golden.ToJsonString().ShouldBe("""{"system":"http://loinc.org","url":"https://example.org//a"}""");
    }

    [Fact]
    public void GivenObjectsWithMembersInAnotherOrderAndEqualNumbers_WhenComparing_ThenThereIsNoDifference()
    {
        var differences = SemanticJson.Compare(JsonNode.Parse("""{"a":17.0,"b":{"c":"x","d":[1,2]}}"""), JsonNode.Parse("""{"b":{"d":[1.0,2],"c":"x"},"a":17}"""));

        differences.ShouldBeEmpty();
    }

    [Fact]
    public void GivenMissingExtraReorderedAndChangedValues_WhenComparing_ThenEveryDifferenceIsListedWithItsPointer()
    {
        var expected = JsonNode.Parse("""{"a":[1,2],"b":"x","c/d":true,"gone":{"k":1}}""");
        var actual = JsonNode.Parse("""{"a":[2,1,3],"b":"y","c/d":"true","extra":null}""");

        var differences = SemanticJson.Compare(expected, actual);

        differences.Select(difference => difference.ToString()).ShouldBe(
        [
            "/a/0: expected 1, actual 2",
            "/a/1: expected 2, actual 1",
            "/a/2: expected (absent), actual 3",
            "/b: expected \"x\", actual \"y\"",
            "/c~1d: expected true, actual \"true\"",
            "/gone: expected {\"k\":1}, actual (absent)",
            "/extra: expected (absent), actual null",
        ]);
    }

    [Fact]
    public void GivenAnObjectWhereAValueIsExpected_WhenComparing_ThenTheKindDifferenceIsListed()
    {
        SemanticJson.Compare(JsonNode.Parse("""{"a":"x"}"""), JsonNode.Parse("""{"a":{"b":1}}""")).ShouldHaveSingleItem().Pointer.ShouldBe("/a");
    }

    [Theory]
    [InlineData("17", "17.0")]
    [InlineData("17", "1.7e1")]
    [InlineData("1e-400", "10e-401")]
    [InlineData("1e400", "10e399")]
    [InlineData("-0.50", "-5E-1")]
    [InlineData("0", "-0.0")]
    [InlineData("123456789012345678901234567890.5", "1234567890123456789012345678905e-1")]
    public void GivenNumbersOfEqualExactValue_WhenComparing_ThenThereIsNoDifference(string expected, string actual)
    {
        SemanticJson.Compare(JsonNode.Parse($$"""{"n":{{expected}}}"""), JsonNode.Parse($$"""{"n":{{actual}}}""")).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("1e-400", "0")]
    [InlineData("1e-400", "2e-400")]
    [InlineData("1e400", "1e401")]
    [InlineData("0.3", "0.30000000000000004")]
    [InlineData("9007199254740993", "9007199254740992")]
    [InlineData("123456789012345678901234567890.5", "123456789012345678901234567890.6")]
    [InlineData("1", "-1")]
    public void GivenNumbersOfDifferentExactValue_WhenComparing_ThenTheDifferenceIsListed(string expected, string actual)
    {
        SemanticJson.Compare(JsonNode.Parse($$"""{"n":{{expected}}}"""), JsonNode.Parse($$"""{"n":{{actual}}}""")).ShouldHaveSingleItem().Pointer.ShouldBe("/n");
    }

    [Fact]
    public void GivenNullsOnBothSides_WhenComparing_ThenTheyAreEqualAndNullAgainstAValueIsADifference()
    {
        SemanticJson.Compare(JsonNode.Parse("""{"a":null,"b":[null]}"""), JsonNode.Parse("""{"a":null,"b":[null]}""")).ShouldBeEmpty();
        SemanticJson.Compare(JsonNode.Parse("""{"a":null}"""), JsonNode.Parse("""{"a":0}""")).ShouldHaveSingleItem().Pointer.ShouldBe("/a");
        SemanticJson.Compare(JsonNode.Parse("""{"a":"null"}"""), JsonNode.Parse("""{"a":null}""")).ShouldHaveSingleItem().Pointer.ShouldBe("/a");
    }
}
