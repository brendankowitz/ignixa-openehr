// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization.Tests;

public class OpenEhrJsonReaderTests
{
    [Fact]
    public void GivenTypeAfterOtherProperties_WhenDeserialized_ThenTheTypeIsStillHonoured()
    {
        var text = OpenEhrJson.Deserialize<DataValue>("""{"value":"x","_type":"DV_CODED_TEXT","defining_code":{"code_string":"at1","_type":"CODE_PHRASE"}}""");

        var coded = text.ShouldBeOfType<DvCodedText>();
        coded.Value.ShouldBe("x");
        coded.DefiningCode!.CodeString.ShouldBe("at1");
    }

    [Fact]
    public void GivenMissingTypeOnConcreteSlot_WhenDeserialized_ThenTheStaticTypeIsUsed()
    {
        var code = OpenEhrJson.Deserialize<CodePhrase>("""{"terminology_id":{"value":"local"},"code_string":"at1"}""");

        code.TerminologyId.ShouldBeOfType<TerminologyId>().Value.ShouldBe("local");
        code.CodeString.ShouldBe("at1");
    }

    [Theory]
    [InlineData("""{"_type":"ELEMENT","value":{"value":"x"}}""", "ELEMENT", "$.value", "DATA_VALUE")]
    [InlineData("""{"_type":"COMPOSITION","content":[{"archetype_node_id":"at0"}]}""", "COMPOSITION", "$.content[0]", "CONTENT_ITEM")]
    [InlineData("""{"value":"x"}""", "DATA_VALUE", "$", "DATA_VALUE")]
    public void GivenMissingTypeOnAbstractSlot_WhenDeserialized_ThenTheErrorNamesThePathAndType(string json, string rootType, string path, string abstractType)
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize(json, rootType));

        error.JsonPath.ShouldBe(path);
        error.Message.ShouldBe($"_type is required for abstract type {abstractType} at {path}.");
    }

    [Fact]
    public void GivenMissingTypeOnAbstractRootOfGenericDeserialize_WhenDeserialized_ThenTheErrorIsAtTheRoot()
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DataValue>("""{"value":"x"}"""));

        error.JsonPath.ShouldBe("$");
    }

    [Fact]
    public void GivenUnknownType_WhenDeserialized_ThenTheErrorNamesThePathAndTheName()
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<Element>("""{"_type":"ELEMENT","value":{"_type":"DV_NOPE"}}"""));

        error.JsonPath.ShouldBe("$.value._type");
        error.Message.ShouldContain("'DV_NOPE'");
    }

    [Theory]
    [InlineData("DV_TEXT")]
    [InlineData("DV_COUNT")]
    public void GivenIntervalBoundNotConformingToTheQuantityInterval_WhenDeserialized_ThenTheErrorNamesThePath(string boundType)
    {
        // DV_COUNT is a DV_ORDERED, so the stored DvInterval<DvOrdered> could hold it; the logical DV_INTERVAL<DV_QUANTITY> cannot.
        var json = $$"""{"_type":"DV_QUANTITY","normal_range":{"_type":"DV_INTERVAL","lower":{"_type":"{{boundType}}"},"lower_unbounded":false,"upper_unbounded":true,"lower_included":true,"upper_included":false},"magnitude":1,"units":"1"}""";

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DvQuantity>(json));

        error.JsonPath.ShouldBe("$.normal_range.lower._type");
        error.Message.ShouldContain($"'{boundType}'");
        error.Message.ShouldContain("DV_QUANTITY");
    }

    [Fact]
    public void GivenEventWhereHistoryIsRequired_WhenDeserialized_ThenTheErrorNamesThePath()
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<Observation>("""{"_type":"OBSERVATION","data":{"_type":"POINT_EVENT"}}"""));

        error.JsonPath.ShouldBe("$.data._type");
        error.Message.ShouldContain("'POINT_EVENT'");
    }

    [Theory]
    [InlineData("""{"_type":"ELEMENT","name":"x"}""", "ELEMENT", "$.name")]
    [InlineData("""{"_type":"ELEMENT","name":[]}""", "ELEMENT", "$.name")]
    [InlineData("""{"_type":"DV_TEXT","value":1}""", "DV_TEXT", "$.value")]
    [InlineData("""{"_type":"DV_BOOLEAN","value":"true"}""", "DV_BOOLEAN", "$.value")]
    [InlineData("""{"_type":"CLUSTER","items":{}}""", "CLUSTER", "$.items")]
    [InlineData("""{"_type":"CLUSTER","items":[1]}""", "CLUSTER", "$.items[0]")]
    [InlineData("""{"_type":"RESOURCE_DESCRIPTION","other_details":[]}""", "RESOURCE_DESCRIPTION", "$.other_details")]
    [InlineData("""{"_type":"DV_MULTIMEDIA","data":[0,1]}""", "DV_MULTIMEDIA", "$.data")]
    [InlineData("""{"_type":"TERM_MAPPING","match":"=="}""", "TERM_MAPPING", "$.match")]
    [InlineData("""{"_type":1}""", "DV_TEXT", "$._type")]
    [InlineData("""[]""", "DV_TEXT", "$")]
    [InlineData("""1""", "VIEW_STATUS", "$")]
    [InlineData("""{"_type":"DV_COUNT","accuracy":"x"}""", "DV_COUNT", "$.accuracy")]
    public void GivenWrongJsonKind_WhenDeserialized_ThenTheErrorNamesThePath(string json, string rootType, string path)
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize(json, rootType));

        error.JsonPath.ShouldBe(path);
    }

    [Theory]
    [InlineData("""{"_type":"DV_PROPORTION","type":2147483648}""", "DV_PROPORTION", "$.type")]
    [InlineData("""{"_type":"DV_PROPORTION","type":1.5}""", "DV_PROPORTION", "$.type")]
    [InlineData("""{"_type":"DV_COUNT","magnitude":9223372036854775808}""", "DV_COUNT", "$.magnitude")]
    [InlineData("""{"_type":"DV_QUANTITY","magnitude":1e400}""", "DV_QUANTITY", "$.magnitude")]
    public void GivenNumberOutOfRangeForTheAttribute_WhenDeserialized_ThenTheErrorNamesThePath(string json, string rootType, string path)
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize(json, rootType));

        error.JsonPath.ShouldBe(path);
    }

    [Fact]
    public void GivenIntegerAndRealNumbers_WhenDeserialized_ThenTheyKeepTheirExactValues()
    {
        var count = OpenEhrJson.Deserialize<DvCount>("""{"_type":"DV_COUNT","accuracy":0.5,"magnitude":9007199254740993}""");
        var quantity = OpenEhrJson.Deserialize<DvQuantity>("""{"_type":"DV_QUANTITY","magnitude":120,"precision":-1}""");

        count.Magnitude.ShouldBe(9_007_199_254_740_993L);
        count.Accuracy.ShouldBe(0.5d);
        quantity.Magnitude.ShouldBe(120d);
        quantity.Precision.ShouldBe(-1);
    }

    [Fact]
    public void GivenUnknownProperty_WhenDeserialized_ThenTheErrorNamesItsPath()
    {
        var json = """{"_type":"COMPOSITION","content":[{"_type":"OBSERVATION","data":{"_type":"HISTORY","events":[{"_type":"POINT_EVENT"},{"_type":"POINT_EVENT","tim":"x"}]}}]}""";

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<Composition>(json));

        error.JsonPath.ShouldBe("$.content[0].data.events[1].tim");
        error.Message.ShouldContain("'tim'");
    }

    [Fact]
    public void GivenUnknownPropertyWithNullValue_WhenDeserialized_ThenItIsStillUnknown()
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DvText>("""{"_type":"DV_TEXT","value":"x","typo":null}"""));

        error.JsonPath.ShouldBe("$.typo");
        error.Message.ShouldContain("'typo'");
    }

    [Fact]
    public void GivenUnknownPropertyInsideAHash_WhenDeserialized_ThenThePathUsesTheBracketedKey()
    {
        var json = """{"_type":"RESOURCE_DESCRIPTION","details":{"en":{"_type":"RESOURCE_DESCRIPTION_ITEM","bogus":1}}}""";

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<ResourceDescription>(json));

        error.JsonPath.ShouldBe("$.details['en'].bogus");
    }

    [Theory]
    [InlineData("""{"_type":"DV_TEXT","value":"x","value":"y"}""", "$.value")]
    [InlineData("""{"_type":"DV_TEXT","_type":"DV_TEXT"}""", "$._type")]
    public void GivenDuplicateProperty_WhenDeserialized_ThenTheErrorNamesThePath(string json, string path)
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DvText>(json));

        error.JsonPath.ShouldBe(path);
    }

    [Theory]
    [InlineData("""{"_type":"CLUSTER","items":[null]}""", "CLUSTER", "$.items[0]")]
    [InlineData("""{"_type":"TRANSLATION_DETAILS","author":{"name":null}}""", "TRANSLATION_DETAILS", "$.author['name']")]
    public void GivenNullContainerElement_WhenDeserialized_ThenTheErrorNamesThePath(string json, string rootType, string path)
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize(json, rootType));

        error.JsonPath.ShouldBe(path);
    }

    [Fact]
    public void GivenNullProperties_WhenDeserialized_ThenTheyAreTreatedAsAbsent()
    {
        var quantity = OpenEhrJson.Deserialize<DvQuantity>("""{"_type":null,"magnitude":2.5,"precision":null,"normal_range":null,"other_reference_ranges":null,"units":"kg"}""");

        quantity.Magnitude.ShouldBe(2.5);
        quantity.Precision.ShouldBeNull();
        quantity.NormalRange.ShouldBeNull();
        quantity.OtherReferenceRanges.ShouldBeNull();
        quantity.Units.ShouldBe("kg");
    }

    [Theory]
    [InlineData("""{"_type":"DV_QUANTITY","units":"kg"}""", "DV_QUANTITY", "$.magnitude")]
    [InlineData("""{"_type":"DV_QUANTITY","magnitude":null,"units":"kg"}""", "DV_QUANTITY", "$.magnitude")]
    [InlineData("""{"_type":"DV_BOOLEAN"}""", "DV_BOOLEAN", "$.value")]
    [InlineData("""{"_type":"DV_BOOLEAN","value":null}""", "DV_BOOLEAN", "$.value")]
    [InlineData("""{"_type":"DV_COUNT"}""", "DV_COUNT", "$.magnitude")]
    [InlineData("""{"_type":"ELEMENT","value":{"_type":"DV_QUANTITY","units":"kg"}}""", "ELEMENT", "$.value.magnitude")]
    public void GivenMissingOrNullNonNullablePrimitive_WhenDeserialized_ThenItIsRejectedInsteadOfDefaulted(string json, string rootType, string path)
    {
        // The one mandatory rule the reader enforces: the CLR property cannot represent absence, so reading on
        // would invent a value (magnitude 0, value false) that RmValidator could no longer tell apart.
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize(json, rootType));

        error.JsonPath.ShouldBe(path);
        error.Message.ShouldContain("mandatory");
    }

    [Fact]
    public void GivenMissingMandatoryReferenceAttribute_WhenDeserialized_ThenItIsLeftForTheValidator()
    {
        // DV_QUANTITY.units is mandatory but a string, which can hold absence: RmValidator reports it.
        var quantity = OpenEhrJson.Deserialize<DvQuantity>("""{"_type":"DV_QUANTITY","magnitude":1}""");

        quantity.Units.ShouldBeNull();
        RmValidator.CheckMandatory(quantity).ShouldContain(issue => issue.Path == "/units");
    }

    [Fact]
    public void GivenBareIntervalOfQuantitiesUnderNormalRange_WhenDeserialized_ThenItIsStoredAsOrderedIntervalAndReserializesIdentically()
    {
        var json = """{"_type":"DV_QUANTITY","normal_range":{"_type":"DV_INTERVAL","lower":{"_type":"DV_QUANTITY","magnitude":3.5,"units":"mmol/l"},"upper":{"_type":"DV_QUANTITY","magnitude":5,"units":"mmol/l"},"lower_unbounded":false,"upper_unbounded":false,"lower_included":true,"upper_included":true},"magnitude":4.2,"units":"mmol/l"}""";

        var quantity = OpenEhrJson.Deserialize<DvQuantity>(json);

        var range = quantity.NormalRange.ShouldBeOfType<DvInterval<DvOrdered>>();
        range.Lower.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(3.5);
        range.Upper.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(5d);
        range.LowerIncluded.ShouldBeTrue();
        OpenEhrJson.Serialize(quantity).ShouldBe(json);
    }

    [Fact]
    public void GivenReferenceRangesOfQuantities_WhenDeserialized_ThenListAndNestedIntervalUseStorableClosures()
    {
        var json = """{"_type":"DV_QUANTITY","other_reference_ranges":[{"_type":"REFERENCE_RANGE","meaning":{"_type":"DV_TEXT","value":"high"},"range":{"_type":"DV_INTERVAL","lower":{"_type":"DV_QUANTITY","magnitude":5,"units":"1"},"lower_unbounded":false,"upper_unbounded":true,"lower_included":false,"upper_included":false}}],"magnitude":1,"units":"1"}""";

        var quantity = OpenEhrJson.Deserialize<DvQuantity>(json);

        var reference = quantity.OtherReferenceRanges.ShouldHaveSingleItem().ShouldBeOfType<ReferenceRange<DvOrdered>>();
        reference.Range.ShouldBeOfType<DvInterval<DvOrdered>>().Lower.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(5d);
        OpenEhrJson.Serialize(quantity).ShouldBe(json);
    }

    [Fact]
    public void GivenReferenceRangeBoundNotConformingToQuantity_WhenDeserialized_ThenTheLogicalConstraintIsEnforcedThroughTheList()
    {
        var json = """{"_type":"DV_QUANTITY","other_reference_ranges":[{"_type":"REFERENCE_RANGE","range":{"_type":"DV_INTERVAL","lower":{"_type":"DV_COUNT","magnitude":5}}}]}""";

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DvQuantity>(json));

        error.JsonPath.ShouldBe("$.other_reference_ranges[0].range.lower._type");
    }

    [Fact]
    public void GivenObservationHistoryWithPointEvents_WhenDeserialized_ThenTheClosuresOverItemStructureAreCreated()
    {
        var json = """{"_type":"OBSERVATION","data":{"_type":"HISTORY","origin":{"_type":"DV_DATE_TIME","value":"2020-01-01T00:00:00Z"},"events":[{"_type":"POINT_EVENT","time":{"_type":"DV_DATE_TIME","value":"2020-01-01T00:00:00Z"},"data":{"_type":"ITEM_TREE","items":[{"_type":"ELEMENT","value":{"_type":"DV_COUNT","magnitude":3}}]}}]}}""";

        var observation = OpenEhrJson.Deserialize<Observation>(json);

        var history = observation.Data.ShouldBeOfType<History<ItemStructure>>();
        var pointEvent = history.Events.ShouldHaveSingleItem().ShouldBeOfType<PointEvent<ItemStructure>>();
        pointEvent.Time!.Value.ShouldBe("2020-01-01T00:00:00Z");
        var element = pointEvent.Data.ShouldBeOfType<ItemTree>().Items.ShouldHaveSingleItem().ShouldBeOfType<Element>();
        element.Value.ShouldBeOfType<DvCount>().Magnitude.ShouldBe(3L);
        OpenEhrJson.Serialize(observation).ShouldBe(json);
    }

    [Fact]
    public void GivenGenericRootStaticType_WhenBareTypeIsRead_ThenTheStaticClosureIsCreated()
    {
        var json = """{"_type":"ORIGINAL_VERSION","data":{"_type":"COMPOSITION","archetype_node_id":"openEHR-EHR-COMPOSITION.x.v1"}}""";

        var version = OpenEhrJson.Deserialize<OriginalVersion<Composition>>(json);
        var anyVersion = OpenEhrJson.Deserialize(json, "ORIGINAL_VERSION");

        version.Data!.ArchetypeNodeId.ShouldBe("openEHR-EHR-COMPOSITION.x.v1");
        anyVersion.ShouldBeOfType<OriginalVersion<object>>().Data.ShouldBeOfType<Composition>();
    }

    [Fact]
    public void GivenGenericRootStaticType_WhenNestedDataDoesNotConform_ThenTheErrorNamesThePath()
    {
        var error = Should.Throw<OpenEhrJsonException>(
            () => OpenEhrJson.Deserialize<OriginalVersion<Composition>>("""{"_type":"ORIGINAL_VERSION","data":{"_type":"EHR_STATUS"}}"""));

        error.JsonPath.ShouldBe("$.data._type");
    }

    [Fact]
    public void GivenRootTypeNotConformingToTheStaticType_WhenDeserialized_ThenTheErrorIsAtTheRootType()
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DvText>("""{"_type":"DV_BOOLEAN","value":true}"""));

        error.JsonPath.ShouldBe("$._type");
    }

    [Theory]
    [InlineData("0", "PROPORTION_KIND", ProportionKind.PkRatio)]
    [InlineData("4", "PROPORTION_KIND", ProportionKind.PkIntegerFraction)]
    [InlineData("\"active\"", "VIEW_STATUS", ViewStatus.Active)]
    [InlineData("\"inactive\"", "VIEW_STATUS", ViewStatus.Inactive)]
    public void GivenEnumerationRmValue_WhenDeserialized_ThenTheEnumMemberIsReturned(string json, string rmType, object expected)
    {
        OpenEhrJson.Deserialize(json, rmType).ShouldBe(expected);
    }

    [Theory]
    [InlineData("5", "PROPORTION_KIND")]
    [InlineData("\"2\"", "PROPORTION_KIND")]
    [InlineData("\"Active\"", "VIEW_STATUS")]
    public void GivenUnknownEnumerationValue_WhenDeserialized_ThenTheErrorIsAtThePath(string json, string rmType)
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize(json, rmType));

        error.JsonPath.ShouldBe("$");
    }

    [Fact]
    public void GivenHashesOctetsAndCharacters_WhenDeserialized_ThenTheirValuesAreRead()
    {
        var description = OpenEhrJson.Deserialize<ResourceDescription>(
            """{"_type":"RESOURCE_DESCRIPTION","other_contributors":["a","b"],"details":{"en":{"_type":"RESOURCE_DESCRIPTION_ITEM","purpose":"p"}},"other_details":{"k":"v"}}""");
        var multimedia = OpenEhrJson.Deserialize<DvMultimedia>("""{"_type":"DV_MULTIMEDIA","data":"AP8Q","size":3}""");
        var mapping = OpenEhrJson.Deserialize<TermMapping>("""{"_type":"TERM_MAPPING","match":"="}""");

        description.OtherContributors.ShouldBe(["a", "b"]);
        description.Details!["en"].Purpose.ShouldBe("p");
        description.OtherDetails!["k"].ShouldBe("v");
        multimedia.Data.ShouldBe(new byte[] { 0x00, 0xFF, 0x10 });
        mapping.Match.ShouldBe('=');
    }

    [Fact]
    public void GivenInvalidBase64_WhenDeserialized_ThenTheErrorNamesThePath()
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DvMultimedia>("""{"_type":"DV_MULTIMEDIA","data":"@@"}"""));

        error.JsonPath.ShouldBe("$.data");
    }

    [Theory]
    [InlineData("\"x\"", "x")]
    [InlineData("true", true)]
    [InlineData("3", 3)]
    [InlineData("3000000000", 3_000_000_000L)]
    [InlineData("2.5", 2.5d)]
    [InlineData("1e30", 1e30d)]
    [InlineData("9223372036854775809.0", 9223372036854775809.0d)]
    public void GivenPrimitiveInAnAnyTypedAttribute_WhenDeserialized_ThenTheJsonPrimitiveIsKept(string value, object expected)
    {
        var usage = OpenEhrJson.Deserialize<ResourceUsage>($$"""{"_type":"RESOURCE_USAGE","reference":{{value}}}""");

        usage.Reference.ShouldBe(expected);
        usage.Reference!.GetType().ShouldBe(expected.GetType());
    }

    [Theory]
    [InlineData("9223372036854775808")]
    [InlineData("9223372036854775809")]
    [InlineData("-9223372036854775809")]
    [InlineData("100000000000000000000000000000")]
    public void GivenIntegerBeyondInteger64InAnAnyTypedAttribute_WhenDeserialized_ThenItIsRejectedRatherThanRounded(string value)
    {
        var error = Should.Throw<OpenEhrJsonException>(
            () => OpenEhrJson.Deserialize<ResourceUsage>($$"""{"_type":"RESOURCE_USAGE","reference":{{value}}}"""));

        error.JsonPath.ShouldBe("$.reference");
        error.Message.ShouldContain(value);
    }

    [Fact]
    public void GivenObjectWithoutTypeInAnAnyTypedAttribute_WhenDeserialized_ThenTypeIsRequired()
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<ResourceUsage>("""{"_type":"RESOURCE_USAGE","reference":{"value":"x"}}"""));

        error.JsonPath.ShouldBe("$.reference");
        error.Message.ShouldContain("abstract type Any");
    }

    [Fact]
    public void GivenRmObjectInAnAnyTypedAttribute_WhenDeserialized_ThenItsTypeIsCreated()
    {
        var usage = OpenEhrJson.Deserialize<ResourceUsage>("""{"_type":"RESOURCE_USAGE","reference":{"_type":"DV_TEXT","value":"x"}}""");

        usage.Reference.ShouldBeOfType<DvText>().Value.ShouldBe("x");
    }

    [Fact]
    public void GivenUtf8Input_WhenDeserialized_ThenItMatchesTheStringOverload()
    {
        var text = OpenEhrJson.Deserialize<DvText>("""{"_type":"DV_TEXT","value":"é"}"""u8);

        text.Value.ShouldBe("é");
    }

    [Fact]
    public void GivenTruncatedJson_WhenDeserializedThroughEveryStandaloneOverload_ThenAnOpenEhrJsonExceptionCarriesTheLineAndPosition()
    {
        const string json = """{"_type":"DV_TEXT",""";

        var errors = new[]
        {
            Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DvText>(json)),
            Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DvText>(Encoding.UTF8.GetBytes(json))),
            Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize(json, "DV_TEXT")),
        };

        foreach (var error in errors)
        {
            error.JsonPath.ShouldBe("$");
            error.LineNumber.ShouldBe(0);
            error.BytePositionInLine.ShouldBe(18); // as System.Text.Json reports it
            error.Message.ShouldContain("LineNumber: 0 | BytePositionInLine: 18");
            error.InnerException.ShouldBeAssignableTo<JsonException>();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenInvalidTokenOnALaterLine_WhenDeserialized_ThenTheLineAndPositionLocateIt(bool utf8)
    {
        const string json = "{\n  \"_type\": x\n}";

        var error = utf8
            ? Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DvText>(Encoding.UTF8.GetBytes(json)))
            : Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DvText>(json));

        error.LineNumber.ShouldBe(1);
        error.BytePositionInLine.ShouldBe(11);
        error.JsonPath.ShouldBe("$");
    }

    [Fact]
    public void GivenTrailingContentAfterTheValue_WhenDeserializedFromUtf8_ThenAnOpenEhrJsonExceptionLocatesIt()
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DvText>(Encoding.UTF8.GetBytes("""{"_type":"DV_TEXT"} {}""")));

        error.JsonPath.ShouldBe("$");
        error.LineNumber.ShouldBe(0);
        error.BytePositionInLine.ShouldNotBeNull();
    }

    [Fact]
    public void GivenUnregisteredStaticType_WhenDeserialized_ThenArgumentExceptionIsThrown()
    {
        Should.Throw<ArgumentException>(() => OpenEhrJson.Deserialize<string>("\"x\""));
        Should.Throw<ArgumentException>(() => OpenEhrJson.Deserialize("{}", "NOT_A_TYPE"));
    }

    [Theory]
    [InlineData("""{"_type":"DV_TEXT","value":"a\uD800"}""", "DV_TEXT", "$.value")]
    [InlineData("""{"_type":"\uDC00"}""", "DV_TEXT", "$._type")]
    [InlineData("""{"_type":"TERM_MAPPING","match":"\uD800"}""", "TERM_MAPPING", "$.match")]
    [InlineData("""{"_type":"RESOURCE_USAGE","reference":"\uD800"}""", "RESOURCE_USAGE", "$.reference")]
    [InlineData("""{"_type":"RESOURCE_DESCRIPTION","other_contributors":["ok","\uDBFF"]}""", "RESOURCE_DESCRIPTION", "$.other_contributors[1]")]
    [InlineData("\"\\uD800\"", "VIEW_STATUS", "$")]
    [InlineData("""{"_type":"DV_TEXT","\uD800":"x"}""", "DV_TEXT", "$")]
    [InlineData("""{"_type":"TRANSLATION_DETAILS","author":{"\uDC00":"x"}}""", "TRANSLATION_DETAILS", "$.author")]
    public void GivenUnpairedSurrogateEscape_WhenDeserialized_ThenTheErrorNamesThePath(string json, string rootType, string path)
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize(json, rootType));

        error.JsonPath.ShouldBe(path);
    }

    [Fact]
    public void GivenUnpairedSurrogateEscapeInOctets_WhenDeserialized_ThenTheErrorNamesThePath()
    {
        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DvMultimedia>("""{"_type":"DV_MULTIMEDIA","data":"\uD800"}"""));

        error.JsonPath.ShouldBe("$.data");
    }

    [Fact]
    public void GivenRawUnpairedSurrogateInTheInputString_WhenDeserialized_ThenBothStringOverloadsReportAJsonErrorAtTheRoot()
    {
        // A regular (not raw) literal: \uD800 here is a lone UTF-16 surrogate in the .NET string, not a JSON escape.
        var json = "{\"_type\":\"DV_TEXT\",\"value\":\"a\uD800\"}";

        var generic = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DvText>(json));
        var byName = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize(json, "DV_TEXT"));

        generic.JsonPath.ShouldBe("$");
        byName.JsonPath.ShouldBe("$");
    }

    [Theory]
    [InlineData("""{"_type":"DV_TEXT","value":"#"}""", "$.value")]
    [InlineData("""{"_type":"DV_TEXT","#":"x"}""", "$")]
    public void GivenInvalidUtf8Bytes_WhenDeserialized_ThenTheErrorNamesThePath(string template, string path)
    {
        // '#' marks where a lone 0xFF byte (never valid in UTF-8) replaces the character.
        var utf8 = Encoding.UTF8.GetBytes(template).Select(b => b == (byte)'#' ? (byte)0xFF : b).ToArray();

        var error = Should.Throw<OpenEhrJsonException>(() => OpenEhrJson.Deserialize<DvText>(utf8));

        error.JsonPath.ShouldBe(path);
    }
}
