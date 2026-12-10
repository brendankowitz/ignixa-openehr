// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// A leaf mapping resolves its target and writes it as one change (F41(1)): a refused or unconvertible leaf below a
/// choice cast leaves the choice untyped, so a later mapping can still write another branch of it.
/// </summary>
public class ChoiceLeafWriteTests
{
    private const string Item = "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0005]";

    public static TheoryData<string> RejectedQuantityLeaves => new()
    {
        // The converter has no Quantity for a DV_TEXT: nothing reaches the writer.
        $$"""
        - name: first
          with: { fhir: "$resource.value.as(Quantity)", openehr: "{{Item}}" }
        """,

        // The writer refuses the constant below the cast.
        $$"""
        - name: first
          with: { fhir: "$resource.value.ofType(Quantity).value", openehr: "{{Item}}", value: "not a decimal" }
        """,

        // A manual entry: its resolve is cached for the entries after it.
        """
        - name: first
          with: { fhir: "$resource" }
          manual:
            - name: quantity
              fhir:
                - { path: "value.ofType(Quantity).value", value: "not a decimal" }
        """,
    };

    [Theory]
    [MemberData(nameof(RejectedQuantityLeaves))]
    public void GivenARejectedLeafBelowAChoiceCast_WhenALaterMappingWritesAnotherBranch_ThenThatBranchIsWritten(string first)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", first + $$"""

                - name: second
                  with: { fhir: "$resource.value", openehr: "{{Item}}" }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0005", DvText("a string value"))))));

        var resource = SingleResource(result);
        ((string?)resource["valueString"]).ShouldBe("a string value");
        resource.ContainsKey("valueQuantity").ShouldBeFalse();
        result.Issues.ShouldNotBeEmpty();
        result.Issues.ShouldAllBe(issue => issue.MappingName == "first");
    }

    [Fact]
    public void GivenAWrittenChoiceBranch_WhenALaterLeafBelowItIsRefused_ThenTheEarlierWriteIsKept()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: unit
                  with: { fhir: "$resource.value.ofType(Quantity).unit", openehr: "{{Item}}", value: "mg" }
                - name: refused
                  with: { fhir: "$resource.value.ofType(Quantity).value", openehr: "{{Item}}", value: "not a decimal" }
                - name: text
                  with: { fhir: "$resource.value", openehr: "{{Item}}" }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0005", DvText("a string value"))))));

        SingleResource(result)["valueQuantity"]!.ToJsonString().ShouldBe("""{"unit":"mg"}""");
        result.Issues.Select(issue => issue.MappingName).Distinct().ShouldBe(["refused", "text"]);
    }

    [Fact]
    public void GivenARefusedManualEntryBelowAChoiceCast_WhenALaterEntryOfTheItemUsesTheSameCast_ThenItWritesTheBranch()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: quantity
                  with: { fhir: "$resource" }
                  manual:
                    - name: quantity
                      fhir:
                        - { path: "value.ofType(Quantity).value", value: "not a decimal" }
                        - { path: "value.ofType(Quantity).unit", value: "mg" }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z"))));

        SingleResource(result)["valueQuantity"]!.ToJsonString().ShouldBe("""{"unit":"mg"}""");
        result.Issues.ShouldHaveSingleItem().FhirPath.ShouldBe("Observation.value.ofType(Quantity).value");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"_unit":{}}""")]
    [InlineData("""{"_unit":{"extension":[]}}""")]
    public void GivenAConverterReturningAnEmptyQuantity_WhenALaterMappingWritesAnotherBranch_ThenThatBranchIsWrittenAndTheEmptyValueIsUnmapped(string quantity) =>
        AssertQuantityRolledBack(quantity);

    [Fact]
    public void GivenANestedIncompleteExtensionInPrimitiveMetadata_WhenImportingAQuantity_ThenTheWholeValueAndCastRollBack() =>
        AssertQuantityRolledBack("""{"unit":"mg","_unit":{"extension":[{"url":"urn:outer","extension":[{"url":"urn:inner","_valueString":{}}]}]}}""");

    private static void AssertQuantityRolledBack(string quantity)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: first
                  with: { fhir: "$resource.value.as(Quantity)", openehr: "{{Item}}" }
                - name: second
                  with: { fhir: "$resource.value", openehr: "{{Item}}" }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0005", DvText("a string value"))))), converter: EmptyQuantity(quantity));

        var resource = SingleResource(result);
        ((string?)resource["valueString"]).ShouldBe("a string value");
        resource.ContainsKey("valueQuantity").ShouldBeFalse();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.FhirSchema, "first", "Observation.value.as(Quantity)"));
        issue.OpenEhrPath.ShouldNotBeNull();
        issue.Message.ShouldNotContain("a string value");
    }

    [Fact]
    public void GivenAConverterReturningMetadataOnlyQuantity_WhenALaterMappingWritesAnotherBranch_ThenTheQuantityKeepsTheChoice()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: first
                  with: { fhir: "$resource.value.as(Quantity)", openehr: "{{Item}}" }
                - name: second
                  with: { fhir: "$resource.value", openehr: "{{Item}}" }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));
        const string Quantity = """{"_unit":{"extension":[{"url":"http://example.org/unit-note","valueString":"note"}]}}""";

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0005", DvText("a string value"))))), converter: EmptyQuantity(Quantity));

        var resource = SingleResource(result);
        resource["valueQuantity"]!.ToJsonString().ShouldBe(Quantity);
        resource.ContainsKey("valueString").ShouldBeFalse();
        result.Issues.ShouldAllBe(issue => issue.MappingName == "second");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"extension":[]}""")]
    public void GivenAnExtensionWithEmptyValueMetadata_WhenWritingALabelOnAPopulatedOwner_ThenTheBundleWithholdsTheOwner(string metadata)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: status
                  with: { fhir: "$resource.status", value: final }
                - name: label
                  with: { fhir: "$resource.meta.security", openehr: "{{Item}}" }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));
        var converter = new OverridingConverter(type => type == "Coding"
            ? new ConversionResult<FhirValue>(new FhirValue(type, FhirVersion.R4,
                JsonNode.Parse($$"""{"extension":[{"url":"urn:private-label","_valueString":{{metadata}}}]}""")!, null), Fidelity.Lossless, [])
            : null);

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z",
            Element("at0005", DvCoded("source label", "local", "R"))))), converter: converter);

        var bundle = result.Value.ShouldNotBeNull();
        ((string?)bundle["resourceType"]).ShouldBe("Bundle");
        Resources(bundle).ShouldBeEmpty();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        result.Issues.Select(i => i.Code).ShouldBe([FhirConnectIssueCodes.FhirSchema, FhirConnectIssueCodes.ResourceWithheld]);
        result.Issues.ShouldAllBe(i => i.MappingName == "label" && i.FhirPath == "Observation.meta.security"
            && i.Line > 0 && i.Column > 0 && i.OpenEhrPath != null
            && !i.Message.Contains("private-label") && !i.Message.Contains("source label"));
    }

    [Fact]
    public void GivenAConverterReturningDuplicateMembers_WhenMapping_ThenTheValueIsRefusedWithAPositionedIssueAndSiblingsAreWritten()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: status
                  with: { fhir: "$resource.status", value: final }
                - name: first
                  with: { fhir: "$resource.value.as(Quantity)", openehr: "{{Item}}" }
                - name: second
                  with: { fhir: "$resource.value", openehr: "{{Item}}" }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));
        var converter = new OverridingConverter(fhirType => fhirType == "Quantity"
            ? new ConversionResult<FhirValue>(new FhirValue("Quantity", FhirVersion.R4, JsonNode.Parse("""{"unit":"secret-unit-1","unit":"secret-unit-2"}""")!, null), Fidelity.Lossless, [])
            : null);

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0005", DvText("a string value"))))), converter: converter);

        var resource = SingleResource(result);
        ((string?)resource["status"]).ShouldBe("final");
        ((string?)resource["valueString"]).ShouldBe("a string value");
        resource.ContainsKey("valueQuantity").ShouldBeFalse();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.FhirSchema, "first", "Observation.value.as(Quantity)"));
        issue.OpenEhrPath.ShouldNotBeNull();
        issue.Message.ShouldNotContain("secret-unit");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnUntypedOccurrenceCastByARejectedLeaf_WhenAnotherTypeIsWrittenThroughTheSameOccurrence_ThenItIsWritten(bool emptyConversion)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: value
                  with: { fhir: "$resource.value", openehr: "{{Item}}", type: NONE }
                  followedBy:
                    mappings:
                      - name: quantity
                        with: { fhir: "$fhirRoot.as(Quantity)", openehr: "$openehrRoot" }
                      - name: text
                        with: { fhir: "$fhirRoot", openehr: "$openehrRoot" }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0005", DvText("a string value"))))), converter: emptyConversion ? EmptyQuantity() : null);

        var resource = SingleResource(result);
        ((string?)resource["valueString"]).ShouldBe("a string value");
        resource.ContainsKey("valueQuantity").ShouldBeFalse();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        result.Issues.ShouldAllBe(issue => issue.MappingName == "quantity" && (issue.Code == FhirConnectIssueCodes.DataType || issue.Code == FhirConnectIssueCodes.FhirSchema));
    }

    // Parsed per call: the converter is asked once per mapping, and each write takes its own copy anyway.
    private static OverridingConverter EmptyQuantity(string json = "{}") => new(fhirType => fhirType == "Quantity"
        ? new ConversionResult<FhirValue>(new FhirValue("Quantity", FhirVersion.R4, JsonNode.Parse(json)!, null), Fidelity.Lossless, [])
        : null);
}
