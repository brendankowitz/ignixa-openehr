// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

/// <summary>
/// Source admission reads only what the R4 JSON wire form says: a choice element by one schema-allowed type suffix, a
/// primitive by its JSON kind and lexical form, aligned with its <c>_name</c> sibling. Anything else is not read as the
/// element; the issue names the schema element, never the supplied key or value.
/// </summary>
public class SourceWireTests
{
    [Fact]
    public void GivenAChoiceKeyWithAnUnknownTypeSuffix_WhenRead_ThenItIsNotReadAsTheChoiceAndTheParentIsNamed()
    {
        var source = SourceFixture.Read("""{"resourceType":"Observation","status":"final","valueFoo":"x"}""");
        var observation = source.Entries.ShouldHaveSingleItem().Element;

        source.Select("value", observation).ShouldBeEmpty();
        source.Select("status", observation).Values().ShouldBe(["final"]);
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Observation")]);
        source.Issues[0].Message.ShouldNotContain("Foo");
        source.Fidelity.ShouldBe(Fidelity.Lossy);
    }

    [Fact]
    public void GivenTwoTypesOfOneChoiceElement_WhenRead_ThenNeitherIsRead()
    {
        var source = SourceFixture.Read("""{"resourceType":"Observation","status":"final","valueString":"x","valueQuantity":{"value":1}}""");

        source.Select("value", source.Entries[0].Element).ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Observation.value")]);
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Theory]
    [InlineData("""{"valueString":5}""", "Observation.value")]
    [InlineData("""{"valueQuantity":"5 mm"}""", "Observation.value")]
    [InlineData("""{"valueQuantity":[{"value":5}]}""", "Observation.value")]
    [InlineData("""{"status":5}""", "Observation.status")]
    [InlineData("""{"status":["final"]}""", "Observation.status")]
    [InlineData("""{"effectiveDateTime":"2024-02-30"}""", "Observation.effective")]
    [InlineData("""{"valueQuantity":{"value":1e400}}""", "Observation.value.value")]
    [InlineData("""{"category":{"text":"x"}}""", "Observation.category")]
    [InlineData("""{"category":[{"text":"x"},null]}""", "Observation.category")]
    [InlineData("""{"code":{}}""", "Observation.code")]
    public void GivenAnElementOfTheWrongWireShape_WhenRead_ThenTheWholeElementIsOmitted(string members, string path)
    {
        var json = JsonNode.Parse(members)!.AsObject();
        json.Insert(0, "resourceType", "Observation");
        var source = SourceFixture.Read(json);
        var observation = source.Entries.ShouldHaveSingleItem().Element;

        source.Select(string.Join('.', path.Split('.')[1..]), observation).ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, path)]);
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenAChoiceValue_WhenReadingIt_ThenTheExactWireFragmentAndTypeAreReturned()
    {
        var source = SourceFixture.Read("""{"resourceType":"Observation","status":"final","valueQuantity":{"value":1.50,"unit":"mm[Hg]"}}""");

        var value = source.ValueOf(source.Select("value.ofType(Quantity)", source.Entries[0].Element).ShouldHaveSingleItem()).ShouldNotBeNull();

        value.FhirType.ShouldBe("Quantity");
        value.Value.ToJsonString().ShouldBe("""{"value":1.50,"unit":"mm[Hg]"}""");
        value.PrimitiveElement.ShouldBeNull();
    }

    [Fact]
    public void GivenPrimitiveRepetitionsWithSiblings_WhenReadingThem_ThenEachValueIsAlignedWithItsOwnSibling()
    {
        var source = SourceFixture.Read("""
            {"resourceType":"Patient","name":[{"given":["a",null,"c"],"_given":[null,{"id":"g2"},{"id":"g3","extension":[{"url":"http://x","valueString":"e"}]}]}]}
            """);

        var given = source.Select("name.given", source.Entries[0].Element);

        given.Count.ShouldBe(3);
        var first = source.ValueOf(given[0]).ShouldNotBeNull();
        (first.FhirType, first.Value.ToJsonString(), first.PrimitiveElement).ShouldBe(("string", "\"a\"", null));
        source.ValueOf(given[1]).ShouldBeNull(); // Only metadata: the repetition exists, its value does not.
        var third = source.ValueOf(given[2]).ShouldNotBeNull();
        third.Value.ToJsonString().ShouldBe("\"c\"");
        third.PrimitiveElement.ShouldNotBeNull().ToJsonString().ShouldBe("""{"id":"g3","extension":[{"url":"http://x","valueString":"e"}]}""");
        source.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenASingletonPrimitiveWithItsSibling_WhenReadingIt_ThenBothAreReturned()
    {
        var source = SourceFixture.Read("""{"resourceType":"Observation","status":"final","_status":{"id":"s1"}}""");

        var status = source.ValueOf(source.Select("status", source.Entries[0].Element).ShouldHaveSingleItem()).ShouldNotBeNull();

        (status.FhirType, status.Value.ToJsonString()).ShouldBe(("code", "\"final\""));
        status.PrimitiveElement.ShouldNotBeNull().ToJsonString().ShouldBe("""{"id":"s1"}""");
    }

    [Theory]
    [InlineData("""{"given":["a","b"],"_given":[null,{"id":"g2"},{"id":"g3"}]}""")]
    [InlineData("""{"given":["a"],"_given":{"id":"g1"}}""")]
    [InlineData("""{"given":["a",null]}""")]
    [InlineData("""{"given":[null],"_given":[null]}""")]
    [InlineData("""{"given":["a"],"_given":["x"]}""")]
    [InlineData("""{"given":[]}""")]
    [InlineData("""{"given":null}""")]
    [InlineData("""{"given":null,"_given":null}""")]
    public void GivenMisalignedPrimitiveRepetitionsAndSiblings_WhenRead_ThenTheElementIsOmitted(string name)
    {
        var source = SourceFixture.Read($$"""{"resourceType":"Patient","name":[{{name}}]}""");

        source.Select("name.given", source.Entries[0].Element).ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Patient.name[0].given")]);
    }

    [Fact]
    public void GivenASiblingThatIsNotAnObject_WhenRead_ThenThePrimitiveIsOmitted()
    {
        var source = SourceFixture.Read("""{"resourceType":"Observation","status":"final","_status":"x"}""");

        source.Select("status", source.Entries[0].Element).ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Observation.status")]);
    }

    [Fact]
    public void GivenAComplexElementWithAnUnderscoreSibling_WhenRead_ThenTheElementIsOmitted()
    {
        var source = SourceFixture.Read("""{"resourceType":"Observation","code":{"text":"x"},"_code":{"id":"c"}}""");

        source.Select("code", source.Entries[0].Element).ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Observation.code")]);
    }

    [Fact]
    public void GivenAnExtensionOnlyPrimitive_WhenRead_ThenTheElementExistsWithoutAValue()
    {
        var source = SourceFixture.Read("""{"resourceType":"Observation","_status":{"extension":[{"url":"http://x","valueCode":"masked"}]}}""");

        var status = source.Select("status", source.Entries[0].Element).ShouldHaveSingleItem();

        source.ValueOf(status).ShouldBeNull();
        source.Select("status.extension.value", source.Entries[0].Element).Values().ShouldBe(["masked"]);
    }

    [Theory]
    [InlineData("""{"resourceType":"Observation","id":"not an id","status":"final"}""", "Observation.id")]
    [InlineData("""{"resourceType":"Observation","id":["o"],"status":"final"}""", "Observation.id")]
    [InlineData("""{"resourceType":"Observation","meta":{"versionId":"bad version"},"status":"final"}""", "Observation.meta.versionId")]
    [InlineData("""{"resourceType":"Observation","meta":{"unknown":1},"status":"final"}""", "Observation.meta")]
    [InlineData("""{"resourceType":"Observation","meta":{"security":[{"code":"R"},null]},"status":"final"}""", "Observation.meta.security")]
    [InlineData("""{"resourceType":"Observation","contained":[{"resourceType":"Patient","id":"bad id"}],"status":"final"}""", "Observation.contained[0].id")]
    [InlineData("""{"resourceType":"Observation","contained":[{"status":"x"}],"status":"final"}""", "Observation.contained[0]")]
    public void GivenAResourceWhoseIdentityOrMetadataIsMalformed_WhenRead_ThenTheWholeResourceIsNotRead(string json, string path)
    {
        var source = SourceFixture.Read(json);

        source.Entries.ShouldBeEmpty();
        source.Select("entry.resource").ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, path)]);
        source.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenAnObjectWithDuplicateNames_WhenRead_ThenThatElementIsOmittedWithoutThrowing()
    {
        var source = SourceFixture.Read("""{"resourceType":"Observation","status":"final","code":{"text":"a","text":"b"}}""");

        source.Select("code", source.Entries[0].Element).ShouldBeEmpty();
        source.Select("status", source.Entries[0].Element).Values().ShouldBe(["final"]);
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Observation.code")]);
    }

    [Fact]
    public void GivenAResourceWithDuplicateNames_WhenRead_ThenItIsNotRead()
    {
        var source = SourceFixture.Read("""{"resourceType":"Observation","id":"a","id":"b"}""");

        source.Entries.ShouldBeEmpty();
        source.Codes().ShouldBe([(FhirConnectIssueCodes.InvalidValue, "Resource")]);
    }

    [Fact]
    public void GivenProgrammaticClrValues_WhenRead_ThenTheyAreReadInTheirWireForm()
    {
        var json = new JsonObject
        {
            ["resourceType"] = "Observation",
            ["status"] = "final",
            ["valueQuantity"] = new JsonObject { ["value"] = 2.5m },
        };

        var source = SourceFixture.Read(json);

        source.ValueOf(source.Select("value.value", source.Entries[0].Element).ShouldHaveSingleItem())!.Value.ToJsonString().ShouldBe("2.5");
    }
}
