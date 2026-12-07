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
}
