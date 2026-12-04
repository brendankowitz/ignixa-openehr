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
        Compare(
            "DV_TEXT",
            """{"value":"x","mappings":[{"match":"="}],"language":{"code_string":"en"}}""",
            """{"value":"x","mappings":[{"match":"="}],"language":{"code_string":"en"}}""")
            .ShouldBeNull();
    }

    [Fact]
    public void GivenReorderedProperties_WhenCompared_ThenThereIsNoDifference()
    {
        Compare("DV_QUANTITY", """{"magnitude":1,"units":"mg"}""", """{"units":"mg","magnitude":1}""").ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"code_string":"at1"}""", """{"_type":"CODE_PHRASE","code_string":"at1"}""")]
    [InlineData("""{"terminology_id":{"value":"local"}}""", """{"terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"}}""")]
    public void GivenAddedTypeEqualToTheInferredSlotType_WhenCompared_ThenThereIsNoDifference(string input, string output)
    {
        Compare("CODE_PHRASE", input, output).ShouldBeNull();
    }

    [Fact]
    public void GivenAddedTypeThatIsARegisteredSubtypeOfTheSlot_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("PARTICIPATION", """{"function":{"value":"x"}}""", """{"function":{"_type":"DV_CODED_TEXT","value":"x"}}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.function._type:");
        difference.ShouldContain("DV_TEXT");
    }

    [Theory]
    [InlineData("DV_NOPE")]
    [InlineData("DATA_VALUE")]
    [InlineData("CODE_PHRASE")]
    public void GivenAddedTypeThatIsNotTheInferredSlotType_WhenCompared_ThenTheDifferenceNamesThePath(string addedType)
    {
        var difference = Compare("PARTICIPATION", """{"function":{"value":"x"}}""", $$$"""{"function":{"_type":"{{{addedType}}}","value":"x"}}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.function._type:");
    }

    [Fact]
    public void GivenAddedTypeOnTheRoot_WhenItIsNotTheStaticType_ThenTheDifferenceNamesTheRoot()
    {
        var difference = Compare("CODE_PHRASE", """{"code_string":"at1"}""", """{"_type":"TERMINOLOGY_ID","code_string":"at1"}""");

        difference.ShouldNotBeNull().ShouldStartWith("$._type:");
    }

    [Fact]
    public void GivenInputTypeNull_WhenTheOutputAddsTheInferredType_ThenThereIsNoDifference()
    {
        Compare("PARTICIPATION", """{"function":{"_type":null,"value":"x"}}""", """{"function":{"_type":"DV_TEXT","value":"x"}}""")
            .ShouldBeNull();
    }

    [Fact]
    public void GivenInputTypeNull_WhenTheOutputAddsAnotherType_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("PARTICIPATION", """{"function":{"_type":null,"value":"x"}}""", """{"function":{"_type":"DV_CODED_TEXT","value":"x"}}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.function._type:");
    }

    [Fact]
    public void GivenInputTypeOnASubtype_WhenCompared_ThenItSelectsTheAttributesOfTheNextLevel()
    {
        // defining_code exists only on DV_CODED_TEXT; its CODE_PHRASE type is then inferred from that attribute.
        Compare(
            "PARTICIPATION",
            """{"function":{"_type":"DV_CODED_TEXT","value":"x","defining_code":{"code_string":"at1"}}}""",
            """{"function":{"_type":"DV_CODED_TEXT","value":"x","defining_code":{"_type":"CODE_PHRASE","code_string":"at1"}}}""")
            .ShouldBeNull();
    }

    [Fact]
    public void GivenInputTypeThatDiffersFromTheOutputType_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare(
            "PARTICIPATION",
            """{"function":{"_type":"DV_CODED_TEXT","value":"x"}}""",
            """{"function":{"_type":"DV_TEXT","value":"x"}}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.function._type:");
    }

    [Fact]
    public void GivenInputTypeThatDoesNotFitTheSlot_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("PARTICIPATION", """{"function":{"_type":"CODE_PHRASE"}}""", """{"function":{"_type":"CODE_PHRASE"}}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.function._type:");
    }

    [Fact]
    public void GivenAnAttributeTheTypeDoesNotHave_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("DV_TEXT", """{"value":"x","nope":1}""", """{"value":"x","nope":1}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.nope:");
    }

    [Theory]
    [InlineData("""{"hyperlink":null}""", """{}""")]
    [InlineData("""{"mappings":[]}""", """{}""")]
    public void GivenInputPropertyThatIsNullOrAnEmptyArray_WhenOutputOmitsIt_ThenThereIsNoDifference(string input, string output)
    {
        Compare("DV_TEXT", input, output).ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"hyperlink":null}""", """{"hyperlink":null}""", "$.hyperlink:")]
    [InlineData("""{"mappings":[]}""", """{"mappings":[]}""", "$.mappings:")]
    [InlineData("""{"hyperlink":null}""", """{"mappings":[]}""", "$.mappings:")]
    [InlineData("""{"value":"x"}""", """{"value":"x","formatting":null}""", "$.formatting:")]
    [InlineData("""{"value":"x"}""", """{"value":"x","mappings":[]}""", "$.mappings:")]
    public void GivenOutputPropertyThatIsNullOrAnEmptyArray_WhenCompared_ThenTheDifferenceNamesThePath(string input, string output, string path)
    {
        // The writer never emits null or an empty container, so one in the output is an added property
        // even where the input had the same null or empty value.
        var difference = Compare("DV_TEXT", input, output);

        difference.ShouldNotBeNull().ShouldStartWith(path);
    }

    [Fact]
    public void GivenEmptyInputObject_WhenOutputOmitsIt_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("PARTICIPATION", """{"function":{}}""", """{}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.function:");
    }

    [Fact]
    public void GivenEmptyInputObject_WhenOutputAddsTheInferredType_ThenThereIsNoDifference()
    {
        Compare("PARTICIPATION", """{"function":{}}""", """{"function":{"_type":"DV_TEXT"}}""").ShouldBeNull();
    }

    [Fact]
    public void GivenEmptyInputObject_WhenOutputAddsAnotherType_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("PARTICIPATION", """{"function":{}}""", """{"function":{"_type":"DV_CODED_TEXT"}}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.function._type:");
    }

    [Theory]
    [InlineData("RESOURCE_DESCRIPTION", """{"other_details":{}}""", """{}""")]
    [InlineData("RESOURCE_DESCRIPTION", """{"other_details":{},"lifecycle_state":"draft"}""", """{"lifecycle_state":"draft"}""")]
    [InlineData("TRANSLATION_DETAILS", """{"other_details":{},"accreditaton":"x"}""", """{"accreditaton":"x"}""")]
    public void GivenEmptyInputOptionalHash_WhenOutputOmitsIt_ThenThereIsNoDifference(string rmTypeName, string input, string output)
    {
        // The writer omits empty optional containers, Hash included (C-JSON@1).
        Compare(rmTypeName, input, output).ShouldBeNull();
    }

    [Theory]
    [InlineData("DV_TEXT", """{"value":"x","typo":null}""", """{"value":"x"}""", "$.typo:")]
    [InlineData("DV_TEXT", """{"value":"x","typo":[]}""", """{"value":"x"}""", "$.typo:")]
    [InlineData("DV_TEXT", """{"value":"x","typo":{}}""", """{"value":"x"}""", "$.typo:")]
    public void GivenUnknownInputProperty_WhenItsValueIsNullOrEmpty_ThenItIsStillADifference(string rmTypeName, string input, string output, string path)
    {
        // Absence equivalence needs a known attribute: an unknown property is never normalised away.
        Compare(rmTypeName, input, output).ShouldNotBeNull().ShouldStartWith(path);
    }

    [Theory]
    [InlineData("DV_TEXT", """{"value":[]}""", """{}""", "$.value:")]
    [InlineData("DV_TEXT", """{"value":"x","formatting":[]}""", """{"value":"x"}""", "$.formatting:")]
    [InlineData("RESOURCE_DESCRIPTION", """{"other_details":[]}""", """{}""", "$.other_details:")]
    [InlineData("DV_MULTIMEDIA", """{"data":[],"size":0}""", """{"size":0}""", "$.data:")]
    [InlineData("DV_TEXT", """{"value":"x","mappings":{}}""", """{"value":"x"}""", "$.mappings:")]
    public void GivenEmptyContainerOfTheWrongShapeForTheAttribute_WhenOutputOmitsIt_ThenItIsADifference(string rmTypeName, string input, string output, string path)
    {
        // [] is absent only for an optional List/Set/Array, {} only for an optional Hash; Array<Octet> is a base64 string.
        Compare(rmTypeName, input, output).ShouldNotBeNull().ShouldStartWith(path);
    }
    [Fact]
    public void GivenEmptyBase64ForAnOptionalOctetArray_WhenOutputOmitsIt_ThenThereIsNoDifference()
    {
        // The reader decodes "" as an empty Array<Octet>, which the writer omits as an empty optional container.
        const string input = """{"_type":"DV_MULTIMEDIA","data":"","size":0}""";

        var output = OpenEhrJson.Serialize(OpenEhrJson.Deserialize(input, "DV_MULTIMEDIA"));

        output.ShouldBe("""{"_type":"DV_MULTIMEDIA","size":0}""");
        Compare("DV_MULTIMEDIA", input, output).ShouldBeNull();
    }

    [Fact]
    public void GivenEmptyStringForAnOptionalStringAttribute_WhenOutputOmitsIt_ThenItIsADifference()
    {
        // Only an Array<Octet> reads "" as an empty container; for a String, "" is a value.
        Compare("DV_MULTIMEDIA", """{"alternate_text":"","size":0}""", """{"size":0}""").ShouldNotBeNull().ShouldStartWith("$.alternate_text:");
    }

    [Theory]
    [InlineData("RESOURCE_DESCRIPTION", """{"original_author":{}}""", """{"original_author":{}}""")]
    [InlineData("TRANSLATION_DETAILS", """{"author":{}}""", """{"author":{}}""")]
    [InlineData("CLUSTER", """{"items":[]}""", """{"items":[]}""")]
    public void GivenEmptyMandatoryContainer_WhenOutputKeepsIt_ThenThereIsNoDifference(string rmTypeName, string input, string output)
    {
        // The writer keeps empty mandatory containers: omitting one would turn a valid value into a missing attribute.
        Compare(rmTypeName, input, output).ShouldBeNull();
    }

    [Theory]
    [InlineData("RESOURCE_DESCRIPTION", """{"original_author":{}}""", """{}""", "$.original_author:")]
    [InlineData("TRANSLATION_DETAILS", """{"author":{}}""", """{}""", "$.author:")]
    [InlineData("CLUSTER", """{"items":[]}""", """{}""", "$.items:")]
    public void GivenEmptyMandatoryContainer_WhenOutputOmitsIt_ThenTheDifferenceNamesThePath(string rmTypeName, string input, string output, string path)
    {
        Compare(rmTypeName, input, output).ShouldNotBeNull().ShouldStartWith(path);
    }

    [Fact]
    public void GivenEmptyInputHash_WhenReadAndWrittenBack_ThenTheComparerAcceptsTheOmission()
    {
        const string input = """{"_type":"RESOURCE_DESCRIPTION","other_details":{},"lifecycle_state":"draft"}""";

        var output = OpenEhrJson.Serialize(OpenEhrJson.Deserialize(input, "RESOURCE_DESCRIPTION"));

        output.ShouldBe("""{"_type":"RESOURCE_DESCRIPTION","lifecycle_state":"draft"}""");
        Compare("RESOURCE_DESCRIPTION", input, output).ShouldBeNull();
    }

    [Fact]
    public void GivenEmptyHashInTheOutput_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        // Like null and [], the writer never emits an empty hash, so one in the output is an added property.
        var difference = Compare("RESOURCE_DESCRIPTION", """{"other_details":{}}""", """{"other_details":{}}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.other_details:");
    }

    [Theory]
    [InlineData("PARTICIPATION", """{"function":{}}""", """{}""", "$.function:")]
    [InlineData("CODE_PHRASE", """{"terminology_id":{},"code_string":"x"}""", """{"code_string":"x"}""", "$.terminology_id:")]
    public void GivenEmptyInputRmObject_WhenOutputOmitsIt_ThenItIsStillADifference(string rmTypeName, string input, string output, string path)
    {
        // Only a Hash may be dropped when empty: an empty RM object is a value (its static type, all attributes absent).
        Compare(rmTypeName, input, output).ShouldNotBeNull().ShouldStartWith(path);
    }

    [Theory]
    [InlineData("120", "120.0")]
    [InlineData("120", "1.2e2")]
    [InlineData("120.0", "1.2E+2")]
    [InlineData("1.50", "1.5")]
    [InlineData("1E2", "100")]
    [InlineData("0.00120", "1.2e-3")]
    [InlineData("-0.0", "0")]
    [InlineData("1E+400", "10E+399")]
    public void GivenEqualNumbersWithDifferentText_WhenCompared_ThenThereIsNoDifference(string input, string output)
    {
        Compare("DV_QUANTITY", $$"""{"magnitude":{{input}}}""", $$"""{"magnitude":{{output}}}""").ShouldBeNull();
    }

    [Theory]
    [InlineData("1e-29", "2e-29")]
    [InlineData("1e-400", "2e-400")]
    [InlineData("0.1", "0.10000000000000001")]
    [InlineData("120", "121")]
    [InlineData("120", "-120")]
    [InlineData("120", "1.2e3")]
    [InlineData("1E+400", "1E+401")]
    public void GivenDifferentNumbers_WhenCompared_ThenTheDifferenceNamesThePath(string input, string output)
    {
        var difference = Compare("DV_QUANTITY", $$"""{"magnitude":{{input}}}""", $$"""{"magnitude":{{output}}}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.magnitude:");
    }

    [Fact]
    public void GivenChangedString_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("DV_TEXT", """{"language":{"code_string":"en"}}""", """{"language":{"code_string":"fr"}}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.language.code_string:");
    }

    [Fact]
    public void GivenMissingProperty_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("DV_QUANTITY", """{"magnitude":1,"units":"mg"}""", """{"magnitude":1}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.units:");
    }

    [Fact]
    public void GivenReorderedArray_WhenCompared_ThenTheDifferenceNamesTheIndex()
    {
        var difference = Compare("DV_TEXT", """{"mappings":[{"match":"="},{"match":"<"}]}""", """{"mappings":[{"match":"<"},{"match":"="}]}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.mappings[0].match:");
    }

    [Fact]
    public void GivenArrayWithDifferentLength_WhenCompared_ThenTheDifferenceNamesTheArray()
    {
        var difference = Compare("DV_TEXT", """{"mappings":[{"match":"="}]}""", """{"mappings":[{"match":"="},{"match":"<"}]}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.mappings:");
    }

    [Fact]
    public void GivenExtraPropertyInOutput_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("DV_QUANTITY", """{"magnitude":1}""", """{"magnitude":1,"units":"mg"}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.units:");
    }

    [Fact]
    public void GivenInputPropertyThatWasNull_WhenOutputHasAValue_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("DV_QUANTITY", """{"units":null}""", """{"units":"mg"}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.units:");
    }

    [Fact]
    public void GivenNumberWhereStringWasExpected_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("DV_QUANTITY", """{"units":"1"}""", """{"units":1}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.units:");
    }

    [Fact]
    public void GivenBooleanFlipped_WhenCompared_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare("DV_BOOLEAN", """{"value":true}""", """{"value":false}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.value:");
    }

    [Fact]
    public void GivenHashOfObjects_WhenTheOutputAddsTheInferredValueType_ThenThereIsNoDifference()
    {
        // Hash keys are not attributes, and each value is a slot of the hash's value type.
        Compare(
            "RESOURCE_DESCRIPTION",
            """{"details":{"en-GB":{"purpose":"p"}}}""",
            """{"details":{"en-GB":{"_type":"RESOURCE_DESCRIPTION_ITEM","purpose":"p"}}}""")
            .ShouldBeNull();
    }

    [Fact]
    public void GivenHashOfObjects_WhenTheOutputAddsAnotherType_ThenTheDifferenceNamesThePath()
    {
        var difference = Compare(
            "RESOURCE_DESCRIPTION",
            """{"details":{"en-GB":{"purpose":"p"}}}""",
            """{"details":{"en-GB":{"_type":"CODE_PHRASE","purpose":"p"}}}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.details['en-GB']._type:");
    }

    [Fact]
    public void GivenHashOfStrings_WhenAValueChanges_ThenThePathUsesBrackets()
    {
        var difference = Compare("RESOURCE_DESCRIPTION", """{"original_author":{"name":"a"}}""", """{"original_author":{"name":"b"}}""");

        difference.ShouldNotBeNull().ShouldStartWith("$.original_author['name']:");
    }

    private static string? Compare(string rmTypeName, string input, string output)
    {
        using var inputDocument = JsonDocument.Parse(input);
        using var outputDocument = JsonDocument.Parse(output);
        return SemanticJsonComparer.FirstDifference(inputDocument.RootElement, outputDocument.RootElement, rmTypeName);
    }
}
