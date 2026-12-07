// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

public class OpenEhrJsonWriterTests
{
    [Fact]
    public void GivenNestedRmObjects_WhenSerialized_ThenEveryObjectStartsWithTypeAndAttributesFollowRmOrder()
    {
        // Name is set after DefiningCode in C# and Value last, so CLR declaration or assignment order cannot produce RM order.
        var codedText = new DvCodedText
        {
            DefiningCode = new CodePhrase { CodeString = "at0004", TerminologyId = new TerminologyId { Value = "local" } },
            Value = "Systolic",
        };

        var json = OpenEhrJson.Serialize(codedText);

        json.ShouldBe(
            """{"_type":"DV_CODED_TEXT","value":"Systolic","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"at0004"}}""");
    }

    [Fact]
    public void GivenInheritedAttributes_WhenSerialized_ThenRootMostAncestorAttributesComeFirst()
    {
        var element = new Element
        {
            Value = new DvBoolean { Value = true },
            ArchetypeNodeId = "at0001",
            Name = new DvText { Value = "Flag" },
        };

        var json = OpenEhrJson.Serialize(element);

        json.ShouldBe("""{"_type":"ELEMENT","name":{"_type":"DV_TEXT","value":"Flag"},"archetype_node_id":"at0001","value":{"_type":"DV_BOOLEAN","value":true}}""");
    }

    [Fact]
    public void GivenNullAttributesAndEmptyContainers_WhenSerialized_ThenTheyAreOmitted()
    {
        var text = new DvText { Value = "x", Mappings = [], Hyperlink = null };
        var details = new TranslationDetails { OtherDetails = [] };
        var multimedia = new DvMultimedia { Data = [], Size = 0 };

        OpenEhrJson.Serialize(text).ShouldBe("""{"_type":"DV_TEXT","value":"x"}""");
        OpenEhrJson.Serialize(details).ShouldBe("""{"_type":"TRANSLATION_DETAILS"}""");
        OpenEhrJson.Serialize(multimedia).ShouldBe("""{"_type":"DV_MULTIMEDIA","size":0}""");
    }

    [Fact]
    public void GivenEmptyMandatoryContainers_WhenSerialized_ThenTheyAreWrittenAndReadBackEmpty()
    {
        // Omitting them would turn a valid empty value into a missing mandatory attribute on read-back.
        var description = new ResourceDescription { OriginalAuthor = [], Details = [], OtherDetails = [] };
        var cluster = new Cluster { Items = [] };
        var translation = new TranslationDetails { Author = [], OtherDetails = [] };

        var descriptionJson = OpenEhrJson.Serialize(description);
        var clusterJson = OpenEhrJson.Serialize(cluster);

        descriptionJson.ShouldBe("""{"_type":"RESOURCE_DESCRIPTION","original_author":{},"details":{}}""");
        clusterJson.ShouldBe("""{"_type":"CLUSTER","items":[]}""");
        OpenEhrJson.Serialize(translation).ShouldBe("""{"_type":"TRANSLATION_DETAILS","author":{}}""");
        OpenEhrJson.Deserialize<ResourceDescription>(descriptionJson).OriginalAuthor.ShouldNotBeNull().ShouldBeEmpty();
        OpenEhrJson.Deserialize<Cluster>(clusterJson).Items.ShouldNotBeNull().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("2020-01")]
    [InlineData("2021-07-01T10:00:00.123456789+05:30")]
    [InlineData("20210701T100000,5Z")]
    public void GivenTemporalValue_WhenSerialized_ThenTheLexicalStringIsWrittenByteForByte(string value)
    {
        var json = OpenEhrJson.Serialize(new DvDateTime { Value = value });

        json.ShouldBe($$"""{"_type":"DV_DATE_TIME","value":"{{value}}"}""");
    }

    [Fact]
    public void GivenNonAsciiAndHtmlSensitiveText_WhenSerialized_ThenOnlyJsonRequiredCharactersAreEscaped()
    {
        var text = new DvText { Value = "Blutdruck é <b> & 'x' \"q\" \\ \n" };

        var json = OpenEhrJson.Serialize(text);

        json.ShouldBe("""{"_type":"DV_TEXT","value":"Blutdruck é <b> & 'x' \"q\" \\ \n"}""");
    }

    [Theory]
    [InlineData(120d, "120")]
    [InlineData(0.1d, "0.1")]
    [InlineData(-2.5d, "-2.5")]
    [InlineData(1e21d, "1E+21")]
    public void GivenRealMagnitude_WhenSerialized_ThenTheShortestRoundTripNumberIsWritten(double magnitude, string expected)
    {
        var quantity = new DvQuantity { Magnitude = magnitude, Units = "mm[Hg]", Precision = 0 };

        var json = OpenEhrJson.Serialize(quantity);

        json.ShouldBe($$"""{"_type":"DV_QUANTITY","magnitude":{{expected}},"precision":0,"units":"mm[Hg]"}""");
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void GivenNonFiniteReal_WhenSerialized_ThenTheErrorNamesThePath(double magnitude)
    {
        var element = new Element { Value = new DvQuantity { Magnitude = magnitude, Units = "1" } };

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Serialize(element));

        error.JsonPath.ShouldBe("$.value.magnitude");
        error.Message.ShouldContain("$.value.magnitude");
    }

    [Fact]
    public void GivenIntegerAttributes_WhenSerialized_ThenTheyAreJsonIntegers()
    {
        var count = new DvCount { Magnitude = 9_007_199_254_740_993L };
        var proportion = new DvProportion { Numerator = 1, Denominator = 4, Type = 2 };

        OpenEhrJson.Serialize(count).ShouldBe("""{"_type":"DV_COUNT","magnitude":9007199254740993}""");
        OpenEhrJson.Serialize(proportion).ShouldBe("""{"_type":"DV_PROPORTION","numerator":1,"denominator":4,"type":2}""");
    }

    [Fact]
    public void GivenEnumerationValues_WhenSerialized_ThenTheirRmValuesAreWritten()
    {
        OpenEhrJson.Serialize(ProportionKind.PkPercent).ShouldBe("2");
        OpenEhrJson.Serialize(ViewStatus.Inactive).ShouldBe("\"inactive\"");
    }

    [Fact]
    public void GivenOctetArray_WhenSerialized_ThenItIsBase64()
    {
        var multimedia = new DvMultimedia { Data = [0x00, 0xFF, 0x10], Size = 3 };

        var json = OpenEhrJson.Serialize(multimedia);

        json.ShouldBe("""{"_type":"DV_MULTIMEDIA","data":"AP8Q","size":3}""");
    }

    [Fact]
    public void GivenHash_WhenSerialized_ThenItIsAJsonObjectInInsertionOrder()
    {
        var details = new TranslationDetails
        {
            Author = new Dictionary<string, string> { ["name"] = "A. Author", ["email"] = "a@example.org" },
        };

        var json = OpenEhrJson.Serialize(details);

        json.ShouldBe("""{"_type":"TRANSLATION_DETAILS","author":{"name":"A. Author","email":"a@example.org"}}""");
    }

    [Fact]
    public void GivenHashOfRmObjects_WhenSerialized_ThenValuesAreTypedObjects()
    {
        var description = new ResourceDescription
        {
            Details = new Dictionary<string, ResourceDescriptionItem> { ["en"] = new() { Purpose = "Test" } },
        };

        var json = OpenEhrJson.Serialize(description);

        json.ShouldBe("""{"_type":"RESOURCE_DESCRIPTION","details":{"en":{"_type":"RESOURCE_DESCRIPTION_ITEM","purpose":"Test"}}}""");
    }

    [Fact]
    public void GivenObjectTypedAttributes_WhenSerialized_ThenEachValueIsWrittenByItsRuntimeType()
    {
        var count = new DvCount { Accuracy = 0.5, Magnitude = 3 };
        var date = new DvDate { Value = "2020-01", Accuracy = new DvDuration { Value = "P1D" } };

        OpenEhrJson.Serialize(count).ShouldBe("""{"_type":"DV_COUNT","accuracy":0.5,"magnitude":3}""");
        OpenEhrJson.Serialize(date).ShouldBe("""{"_type":"DV_DATE","accuracy":{"_type":"DV_DURATION","value":"P1D"},"value":"2020-01"}""");
    }

    [Fact]
    public void GivenGenericClosures_WhenSerialized_ThenTheBareGenericNameIsWritten()
    {
        var observation = new Observation
        {
            Data = new History<ItemStructure>
            {
                Origin = new DvDateTime { Value = "2020-01-01T00:00:00Z" },
                Events = [new PointEvent<ItemStructure> { Time = new DvDateTime { Value = "2020-01-01T00:00:00Z" }, Data = new ItemTree() }],
            },
        };

        var json = OpenEhrJson.Serialize(observation);

        json.ShouldBe(
            """{"_type":"OBSERVATION","data":{"_type":"HISTORY","origin":{"_type":"DV_DATE_TIME","value":"2020-01-01T00:00:00Z"},"events":[{"_type":"POINT_EVENT","time":{"_type":"DV_DATE_TIME","value":"2020-01-01T00:00:00Z"},"data":{"_type":"ITEM_TREE"}}]}}""");
    }

    [Fact]
    public void GivenListWithNullElement_WhenSerialized_ThenTheErrorNamesTheElementPath()
    {
        var cluster = new Cluster { Items = [new Element(), null!] };

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Serialize(cluster));

        error.JsonPath.ShouldBe("$.items[1]");
    }

    [Fact]
    public void GivenHashWithNullValue_WhenSerialized_ThenTheErrorNamesTheKeyPath()
    {
        var description = new ResourceDescription { Details = new Dictionary<string, ResourceDescriptionItem> { ["en"] = null! } };

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Serialize(description));

        error.JsonPath.ShouldBe("$.details['en']");
    }

    [Fact]
    public void GivenUnregisteredValueInObjectTypedAttribute_WhenSerialized_ThenTheErrorNamesThePath()
    {
        var count = new DvCount { Accuracy = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc) };

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Serialize(count));

        error.JsonPath.ShouldBe("$.accuracy");
        error.Message.ShouldContain("System.DateTime");
    }

    [Fact]
    public void GivenUnregisteredRoot_WhenSerialized_ThenArgumentExceptionIsThrown()
    {
        Should.Throw<ArgumentException>(() => OpenEhrJson.Serialize("not an RM object"));
    }

    [Fact]
    public void GivenCyclicGraph_WhenSerialized_ThenTheDepthLimitStopsItWithAPath()
    {
        var cluster = new Cluster();
        cluster.Items = [cluster];

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Serialize(cluster));

        error.JsonPath.ShouldStartWith("$.items[0].items[0].items[0]");
    }

    [Fact]
    public void GivenAnRmObject_WhenSerializedToUtf8BytesOrAWriter_ThenTheBytesMatchTheString()
    {
        var text = new DvText { Value = "é" };
        var expected = """{"_type":"DV_TEXT","value":"é"}""";

        Encoding.UTF8.GetString(OpenEhrJson.SerializeToUtf8Bytes(text)).ShouldBe(expected);

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            OpenEhrJson.Serialize(writer, text);
        }

        Encoding.UTF8.GetString(buffer.ToArray()).ShouldBe(expected);
    }

    public static TheoryData<string, object, string> UnpairedSurrogates() => new()
    {
        { "string ending in a high surrogate", new DvText { Value = "a\uD800" }, "$.value" },
        { "string starting with a low surrogate", new DvText { Value = "\uDC00b" }, "$.value" },
        { "Character", new TermMapping { Match = '\uD800' }, "$.match" },
        { "hash key", new TranslationDetails { Author = new Dictionary<string, string> { ["ok"] = "x", ["\uD800"] = "y" } }, "$.author" },
        { "hash value", new TranslationDetails { Author = new Dictionary<string, string> { ["name"] = "\uDFFF" } }, "$.author['name']" },
        { "list element", new ResourceDescription { OtherContributors = ["ok", "\uDBFF"] }, "$.other_contributors[1]" },
        { "Any slot", new ResourceUsage { Reference = "\uD800" }, "$.reference" },
    };

    [Theory]
    [MemberData(nameof(UnpairedSurrogates))]
    public void GivenUnpairedSurrogate_WhenSerialized_ThenTheErrorNamesThePathInsteadOfWritingAReplacementCharacter(string caseName, object value, string path)
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Serialize(value), caseName);

        error.JsonPath.ShouldBe(path, caseName);
    }

    public static TheoryData<string, object, string> ValuesOutsideTheirLogicalSlot() => new()
    {
        { "Real where DV_TEMPORAL.accuracy is a DV_DURATION", new DvDateTime { Value = "2020", Accuracy = 5.0 }, "$.accuracy" },
        { "RM object where DV_AMOUNT.accuracy is a Real", new DvCount { Accuracy = new DvText { Value = "x" } }, "$.accuracy" },
        { "string where DV_AMOUNT.accuracy is a Real", new DvCount { Accuracy = "0.5" }, "$.accuracy" },
        { "octets where DV_AMOUNT.accuracy is a Real", new DvCount { Accuracy = new byte[] { 1 } }, "$.accuracy" },
        { "octets in an Any slot", new ResourceUsage { Reference = new byte[] { 1 } }, "$.reference" },
        {
            "DV_COUNT bound where DV_QUANTITY.normal_range is DV_INTERVAL<DV_QUANTITY>",
            new DvQuantity { Magnitude = 1, Units = "1", NormalRange = new DvInterval<DvOrdered> { Lower = new DvCount { Magnitude = 1 } } },
            "$.normal_range.lower"
        },
        {
            "DV_COUNT bound in a DV_QUANTITY reference range",
            new DvQuantity { Magnitude = 1, Units = "1", OtherReferenceRanges = [new ReferenceRange<DvOrdered> { Range = new DvInterval<DvOrdered> { Upper = new DvCount() } }] },
            "$.other_reference_ranges[0].range.upper"
        },
        { "DV_TEXT where GENERIC_CONTENT_ITEM.item is a LOCATABLE", new GenericContentItem { Item = new DvText { Value = "x" } }, "$.item" },
        { "enumeration in an RM-object slot", new DvDate { Value = "2020", Accuracy = ViewStatus.Active }, "$.accuracy" },
    };

    [Theory]
    [MemberData(nameof(ValuesOutsideTheirLogicalSlot))]
    public void GivenValueOutsideItsLogicalSlotType_WhenSerialized_ThenTheErrorNamesTheValuePath(string caseName, object value, string path)
    {

        // Each of these would be written, then rejected by the reader of the same library.
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Serialize(value), caseName);

        error.JsonPath.ShouldBe(path, caseName);
    }

    public static TheoryData<string, object> ValuesWithinTheirLogicalSlot() => new()
    {
        { "DV_QUANTITY bounds in normal_range", new DvQuantity { Magnitude = 4, Units = "1", NormalRange = new DvInterval<DvOrdered> { Lower = new DvQuantity { Magnitude = 1, Units = "1" } } } },
        { "DV_QUANTITY reference range", new DvQuantity { Magnitude = 4, Units = "1", OtherReferenceRanges = [new ReferenceRange<DvOrdered> { Range = new DvInterval<DvOrdered> { Upper = new DvQuantity { Magnitude = 9, Units = "1" } } }] } },
        { "DV_COUNT bounds in DV_COUNT.normal_range", new DvCount { Magnitude = 4, NormalRange = new DvInterval<DvOrdered> { Upper = new DvCount { Magnitude = 9 } } } },
        { "DV_DURATION accuracy of a DV_DATE_TIME", new DvDateTime { Value = "2020", Accuracy = new DvDuration { Value = "P1D" } } },
        { "integer Real accuracy", new DvCount { Magnitude = 1, Accuracy = 2 } },
        { "enumeration and RM object in Any slots", new OriginalVersion<object> { Data = new ResourceUsage { Reference = ViewStatus.Active } } },
        {
            "history of item structure with point events",
            new Observation { Data = new History<ItemStructure> { Events = [new PointEvent<ItemStructure> { Data = new ItemTree { Items = [new Element { Value = new DvBoolean { Value = true } }] } }] } }
        },
    };

    [Theory]
    [MemberData(nameof(ValuesWithinTheirLogicalSlot))]
    public void GivenValueWithinItsLogicalSlotType_WhenSerialized_ThenTheReaderAcceptsTheJsonAndWritesItBackUnchanged(string caseName, object value)
    {
        AssertReadsBack(value, caseName);
    }

    /// <summary>The writer's guarantee: whatever it emits, the reader of the same library accepts, and writing that again is a fixed point.</summary>
    private static void AssertReadsBack(object value, string because)
    {
        var json = OpenEhrJson.Serialize(value);
        var rmName = RmTypeRegistry.TryGetByClrType(value.GetType(), out var info) ? info.RmName : throw new ArgumentException("not an RM type", nameof(value));

        OpenEhrJson.Serialize(OpenEhrJson.Deserialize(json, rmName)).ShouldBe(json, because);
    }

    [Theory]
    [InlineData(1.0d, "1.0")]
    [InlineData(-0.0d, "-0.0")]
    [InlineData(0.5d, "0.5")]
    [InlineData(123456789012d, "123456789012.0")]
    [InlineData(1e21d, "1E+21")]
    public void GivenDoubleInAnAnySlot_WhenSerializedAndRead_ThenItIsWrittenAsARealAndReadBackAsADouble(double reference, string expected)
    {
        var json = OpenEhrJson.Serialize(new ResourceUsage { Reference = reference });

        json.ShouldBe($$"""{"_type":"RESOURCE_USAGE","reference":{{expected}}}""");
        var read = OpenEhrJson.Deserialize<ResourceUsage>(json).Reference.ShouldBeOfType<double>();
        read.ShouldBe(reference);
        double.IsNegative(read).ShouldBe(double.IsNegative(reference));
    }

    [Theory]
    [InlineData(1, "1")]
    [InlineData(3_000_000_000L, "3000000000")]
    public void GivenIntegerInAnAnySlot_WhenSerializedAndRead_ThenItReadsBackAsTheNarrowestIntegerType(object reference, string expected)
    {
        var json = OpenEhrJson.Serialize(new ResourceUsage { Reference = reference });

        json.ShouldBe($$"""{"_type":"RESOURCE_USAGE","reference":{{expected}}}""");
        OpenEhrJson.Deserialize<ResourceUsage>(json).Reference.ShouldBe(reference);
        OpenEhrJson.Deserialize<ResourceUsage>(json).Reference!.GetType().ShouldBe(reference.GetType());
    }

    [Fact]
    public void GivenIntegerInAnObjectTypedRealSlot_WhenSerialized_ThenItIsWrittenAsTheRealTheReaderReturns()
    {
        var json = OpenEhrJson.Serialize(new DvCount { Magnitude = 1, Accuracy = 2 });

        json.ShouldBe("""{"_type":"DV_COUNT","accuracy":2.0,"magnitude":1}""");
        OpenEhrJson.Deserialize<DvCount>(json).Accuracy.ShouldBeOfType<double>().ShouldBe(2d);
    }

    [Theory]
    [InlineData(9_007_199_254_740_993L)]
    [InlineData(long.MaxValue)]
    [InlineData(-9_007_199_254_740_993L)]
    public void GivenLongThatNoDoubleRepresentsInAnObjectTypedRealSlot_WhenSerialized_ThenTheErrorNamesThePath(long accuracy)
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Serialize(new DvCount { Magnitude = 1, Accuracy = accuracy }));

        error.JsonPath.ShouldBe("$.accuracy");
    }

    [Theory]
    [InlineData(9_007_199_254_740_992L, "9007199254740992.0")]
    [InlineData(1L << 60, "1.152921504606847E+18")]
    [InlineData(long.MinValue, "-9.223372036854776E+18")]
    public void GivenLongThatADoubleRepresentsExactlyInAnObjectTypedRealSlot_WhenSerialized_ThenItIsWrittenAsAReal(long accuracy, string expected)
    {
        var json = OpenEhrJson.Serialize(new DvCount { Magnitude = 1, Accuracy = accuracy });

        json.ShouldBe($$"""{"_type":"DV_COUNT","accuracy":{{expected}},"magnitude":1}""");
        OpenEhrJson.Deserialize<DvCount>(json).Accuracy.ShouldBe((double)accuracy);
    }
    [Fact]
    public void GivenHashWithTwoDistinctKeysOfTheSameText_WhenSerialized_ThenTheErrorNamesTheHashPath()
    {
        // A reference-equality comparer keeps two "k" strings apart; JSON property names are compared by text.
        var author = new Dictionary<string, string>(new ReferenceStringComparer()) { ["k"] = "a", [new string('k', 1)] = "b" };

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Serialize(new TranslationDetails { Author = author }));

        error.JsonPath.ShouldBe("$.author");
        error.Message.ShouldContain("'k'");
    }

    [Fact]
    public void GivenSurrogatePair_WhenSerializedAndRead_ThenTheTextIsUnchanged()
    {
        var text = new DvText { Value = "smile \uD83D\uDE00" };

        OpenEhrJson.Deserialize<DvText>(OpenEhrJson.Serialize(text)).Value.ShouldBe("smile \uD83D\uDE00");
    }

    private sealed class ReferenceStringComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => ReferenceEquals(x, y);

        public int GetHashCode(string obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
