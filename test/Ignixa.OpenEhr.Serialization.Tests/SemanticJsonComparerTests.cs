// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;

namespace Ignixa.OpenEhr.Serialization.Tests;

public class SemanticJsonComparerTests
{
    [Fact]
    public void GivenIdenticalDocuments_WhenCompared_ThenThereIsNoDifference()
    {
        Compare("""{"a":"x","b":[1,2],"c":{"d":true,"e":null}}""", """{"a":"x","b":[1,2],"c":{"d":true,"e":null}}""")
            .ShouldBeNull();
    }

    [Fact]
    public void GivenReorderedProperties_WhenCompared_ThenThereIsNoDifference()
    {
        Compare("""{"a":1,"b":{"c":2,"d":3}}""", """{"b":{"d":3,"c":2},"a":1}""").ShouldBeNull();
    }

    [Fact]
    public void GivenAddedTypeNamingARegisteredConcreteType_WhenCompared_ThenThereIsNoDifference()
    {
        Compare("""{"code_string":"at1"}""", """{"_type":"CODE_PHRASE","code_string":"at1"}""").ShouldBeNull();
    }

    [Fact]
    public void GivenAddedTypeOnANestedObject_WhenCompared_ThenThereIsNoDifference()
    {
        Compare("""{"_type":"ELEMENT","value":{"value":"x"}}""", """{"_type":"ELEMENT","value":{"_type":"DV_TEXT","value":"x"}}""")
            .ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"a":null}""", """{}""")]
    [InlineData("""{"a":[]}""", """{}""")]
    [InlineData("""{"a":{}}""", """{}""")]
    public void GivenInputPropertyThatIsNullOrEmpty_WhenOutputOmitsIt_ThenThereIsNoDifference(string input, string output)
    {
        Compare(input, output).ShouldBeNull();
    }

    [Theory]
    [InlineData("120", "120.0")]
    [InlineData("1.50", "1.5")]
    [InlineData("1E2", "100")]
    [InlineData("-0.0", "0")]
    public void GivenEqualNumbersWithDifferentText_WhenCompared_ThenThereIsNoDifference(string input, string output)
    {
        Compare($$"""{"n":{{input}}}""", $$"""{"n":{{output}}}""").ShouldBeNull();
    }

    [Fact]
    public void GivenChangedString_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("""{"a":{"b":"x"}}""", """{"a":{"b":"y"}}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.a.b:");
    }

    [Fact]
    public void GivenMissingProperty_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("""{"a":1,"b":2}""", """{"a":1}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.b:");
    }

    [Fact]
    public void GivenReorderedArray_WhenCompared_ThenTheDifferenceNamesTheIndex()
    {
        var difference = Compare("""{"a":[1,2,3]}""", """{"a":[1,3,2]}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.a[1]:");
    }

    [Fact]
    public void GivenArrayWithDifferentLength_WhenCompared_ThenTheDifferenceNamesTheArray()
    {
        var difference = Compare("""{"a":[1,2]}""", """{"a":[1,2,3]}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.a:");
    }

    [Fact]
    public void GivenExtraPropertyInOutput_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("""{"a":1}""", """{"a":1,"extra":"x"}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.extra:");
    }

    [Fact]
    public void GivenExtraPropertyOverAnInputThatWasNull_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("""{"a":null}""", """{"a":"x"}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.a:");
    }

    [Fact]
    public void GivenAddedTypeThatIsNotARegisteredType_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("""{"a":1}""", """{"_type":"DV_NOPE","a":1}""");

        difference.ShouldNotBeNull().ShouldStartWith("$._type:");
    }

    [Fact]
    public void GivenAddedTypeThatIsAbstract_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("""{"a":1}""", """{"_type":"DATA_VALUE","a":1}""");

        difference.ShouldNotBeNull().ShouldStartWith("$._type:");
    }

    [Fact]
    public void GivenChangedType_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("""{"_type":"DV_TEXT","value":"x"}""", """{"_type":"DV_CODED_TEXT","value":"x"}""");

        difference.ShouldNotBeNull().ShouldStartWith("$._type:");
    }

    [Fact]
    public void GivenDifferentNumber_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("""{"a":[{"n":120}]}""", """{"a":[{"n":121}]}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.a[0].n:");
    }

    [Fact]
    public void GivenNumberWhereStringWasExpected_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("""{"a":"1"}""", """{"a":1}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.a:");
    }

    [Fact]
    public void GivenBooleanFlipped_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("""{"a":true}""", """{"a":false}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.a:");
    }

    [Fact]
    public void GivenPropertyNameThatIsNotAnIdentifier_WhenCompared_ThenThePathUsesBrackets()
    {
        var difference = Compare("""{"details":{"en-GB":"x"}}""", """{"details":{"en-GB":"y"}}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.details['en-GB']:");
    }

    private static string? Compare(string input, string output)
    {
        using var inputDocument = JsonDocument.Parse(input);
        using var outputDocument = JsonDocument.Parse(output);
        return SemanticJsonComparer.FirstDifference(inputDocument.RootElement, outputDocument.RootElement);
    }
}
