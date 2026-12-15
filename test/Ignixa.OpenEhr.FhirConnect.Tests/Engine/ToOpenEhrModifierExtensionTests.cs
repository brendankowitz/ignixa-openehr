// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.InboundTemplate;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// R11b-6b (parent decision): a modifier extension may change the meaning of what holds it, and v0.1 understands none,
/// so per FHIR modifier semantics nothing it modifies is converted. A resource with one is not read; any other element
/// with one is not read as a whole. Each is one positioned, value-free <c>invalid-value</c>.
/// </summary>
public class ToOpenEhrModifierExtensionTests
{
    private const string Modifier = "\"modifierExtension\":[{\"url\":\"http://example.org/SECRET-modifier\",\"valueBoolean\":true}],";

    [Fact]
    public void GivenABareObservationWithAModifierExtension_WhenConverted_ThenNothingOfItIsConverted()
    {
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"status\":\"final\"", Modifier + "\"status\":\"final\"", StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, json);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Observation).ShouldBeEmpty(InboundHarness.Describe(result));
        var issue = result.Issues.Where(issue => issue.FhirPath == "Observation.modifierExtension").ShouldHaveSingleItem(InboundHarness.Describe(result));
        (issue.Code, issue.Category).ShouldBe((FhirConnectIssueCodes.InvalidValue, FhirConnectIssueCategory.SourceData));
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenAnEntryWithAModifierExtensionBesideOneWithout_WhenConverted_ThenOnlyTheOtherEntryIsConverted()
    {
        var modified = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"status\":\"final\"", Modifier + "\"status\":\"final\"", StringComparison.Ordinal);
        var bundle = "{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"entry\":[{\"resource\":" + modified + "},{\"resource\":" + ToOpenEhrWalkTests.Pressure("o2", 130, 85) + "}]}";

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, bundle);

        ToOpenEhrWalkTests.Magnitudes(InboundHarness.Value(result), Systolic).ShouldBe([130], InboundHarness.Describe(result));
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.InvalidValue && issue.FhirPath == "Bundle.entry[0].resource.modifierExtension", InboundHarness.Describe(result));
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenAComponentWithAModifierExtension_WhenConverted_ThenNoComponentIsConverted()
    {
        // Repetitions are kept all or none, so the component element is not read as a whole.
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"valueQuantity\":{\"value\":120,", Modifier + "\"valueQuantity\":{\"value\":120,", StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, json);

        var composition = InboundHarness.Value(result);
        ToOpenEhrWalkTests.Magnitudes(composition, Systolic).ShouldBeEmpty(InboundHarness.Describe(result));
        ToOpenEhrWalkTests.Magnitudes(composition, Diastolic).ShouldBeEmpty();
        var issue = result.Issues.Where(issue => issue.FhirPath == "Observation.component" && issue.MappingName is null).ShouldHaveSingleItem(InboundHarness.Describe(result));
        issue.Code.ShouldBe(FhirConnectIssueCodes.InvalidValue);
        issue.Message.ShouldBe("an occurrence of the element has a modifier extension, which may change its meaning and is not understood, so the element is not read");
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenAConditionOnAComponentWithAModifierExtension_WhenNegated_ThenItFailsClosed()
    {
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"valueQuantity\":{\"value\":120,", Modifier + "\"valueQuantity\":{\"value\":120,", StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run("""
            - name: "comment"
              with: { fhir: "$resource.code.text", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
              fhirCondition: { targetRoot: "$resource", targetAttribute: "component", operator: "empty" }
            """, json);

        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), Comment).ShouldBeEmpty(InboundHarness.Describe(result));
        result.Issues.ShouldContain(issue => issue.MappingName == "comment" && issue.FhirPath == "Observation.component", InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenAnExtensionThatIsNotAModifier_WhenConverted_ThenTheResourceIsStillConverted()
    {
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"status\":\"final\"", Modifier.Replace("modifierExtension", "extension", StringComparison.Ordinal) + "\"status\":\"final\"", StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, json);

        ToOpenEhrWalkTests.Magnitudes(InboundHarness.Value(result), Systolic).ShouldBe([120], InboundHarness.Describe(result));
    }
}
