// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;

namespace Ignixa.OpenEhr.Serialization.Tests;

public class TemporalTextComparerTests
{
    [Theory]
    [InlineData("DV_DATE", "2020-01-02")]
    [InlineData("DV_TIME", "10:20:30+05:30")]
    [InlineData("DV_DATE_TIME", "2020-01-02T10:20:30.123Z")]
    [InlineData("DV_DURATION", "P1DT2H")]
    public void GivenIdenticalTemporalText_WhenCompared_ThenItIsCountedWithoutDifference(string type, string value)
    {
        var json = $$"""{"_type":"{{type}}","value":"{{value}}"}""";

        var result = Compare(json, json);

        result.Difference.ShouldBeNull();
        result.Compared.ShouldBe(1);
    }

    [Fact]
    public void GivenTemporalTextWithOtherWhitespace_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var result = Compare(
            """{"context":{"start_time":{"_type":"DV_DATE_TIME","value":"2020-01-02T10:20:30Z"}}}""",
            """{"context":{"start_time":{"_type":"DV_DATE_TIME","value":"2020-01-02T10:20:30Z "}}}""");

        result.Difference.ShouldNotBeNull().ShouldStartWith("$.context.start_time.value:");
    }

    [Fact]
    public void GivenTemporalTextEscapedDifferently_WhenCompared_ThenTheDifferenceIsReported()
    {
        // Equal as JSON strings, different as bytes: this is the escaping drift the check exists to catch.
        var result = Compare(
            """{"_type":"DV_TIME","value":"10:20:30+05:30"}""",
            """{"_type":"DV_TIME","value":"10:20:30\u002B05:30"}""");

        result.Difference.ShouldNotBeNull().ShouldStartWith("$.value:");
    }

    [Fact]
    public void GivenTemporalObjectInAnArray_WhenCompared_ThenItIsFoundThroughTheArray()
    {
        var json = """{"events":[{"time":{"_type":"DV_DATE_TIME","value":"2020-01-02T10:20:30Z"}},{"time":{"_type":"DV_DATE_TIME","value":"2020-01-03T10:20:30Z"}}]}""";

        var result = Compare(json, json);

        result.Difference.ShouldBeNull();
        result.Compared.ShouldBe(2);
    }

    [Fact]
    public void GivenTemporalTypeInferredFromTheSlot_WhenCompared_ThenTheOutputTypeStillSelectsTheNode()
    {
        var result = Compare(
            """{"time":{"value":"2020-01-02T10:20:30Z"}}""",
            """{"time":{"_type":"DV_DATE_TIME","value":"2020-01-02T10:20:30Z"}}""");

        result.Difference.ShouldBeNull();
        result.Compared.ShouldBe(1);
    }

    [Fact]
    public void GivenValueOfANonTemporalType_WhenCompared_ThenItIsNotChecked()
    {
        var result = Compare(
            """{"_type":"DV_TEXT","value":"a"}""",
            """{"_type":"DV_TEXT","value":"b"}""");

        result.Difference.ShouldBeNull();
        result.Compared.ShouldBe(0);
    }

    private static TemporalTextComparison Compare(string input, string output)
    {
        using var inputDocument = JsonDocument.Parse(input);
        using var outputDocument = JsonDocument.Parse(output);
        return TemporalTextComparer.Compare(inputDocument.RootElement, outputDocument.RootElement);
    }
}
