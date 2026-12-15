// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// R11-2: an element admission drops because it does not have its R4 JSON form reads as absent, but the source supplied
/// something there. A read that reaches it is not proof of absence, like a read that skipped an unresolved reference
/// (<see cref="ToOpenEhrConditionTests.GivenATargetRootWhoseReferenceDoesNotResolve_WhenNegated_ThenTheFailedReadIsNotTakenAsAbsence"/>):
/// a condition over it fails closed whatever its operator, with a positioned, value-free issue at the mapping.
/// </summary>
public class ToOpenEhrRejectedReadTests
{
    private const string Comment = InboundTemplate.Comment;

    [Theory]
    [InlineData("""{ targetRoot: "$resource", targetAttribute: "issued", operator: "empty" }""", ""","issued":{"x":1}""", "Observation.issued")]
    [InlineData("""{ targetRoot: "$resource", targetAttribute: "issued", operator: "empty" }""", ""","issued":"not-a-date" """, "Observation.issued")]
    [InlineData("""{ targetRoot: "$resource", targetAttribute: "issued", operator: "not empty" }""", ""","issued":"not-a-date" """, "Observation.issued")]
    [InlineData("""{ targetRoot: "$resource.interpretation", targetAttribute: "coding.code", operator: "empty" }""", ""","interpretation":"H" """, "Observation.interpretation")]
    [InlineData("""{ targetRoot: "$resource", targetAttribute: "interpretation", operator: "empty" }""", ""","interpretation":"H" """, "Observation.interpretation")]
    [InlineData("""{ targetRoot: "$resource", targetAttribute: "interpretation.coding.code", operator: "empty" }""", ""","interpretation":[{"coding":[{"code":5}]}]""", "Observation.interpretation[0].coding[0].code")]
    [InlineData("""{ targetRoot: "$resource", targetAttribute: "value", operator: "empty" }""", ""","valueFoo":"x" """, "Observation.value")]
    [InlineData("""{ targetRoot: "$resource", targetAttribute: "value", operator: "empty" }""", ""","value":120""", "Observation.value")]
    public void GivenAConditionReachingAnElementAdmissionDropped_WhenConverted_ThenItFailsClosedWithAPositionedValueFreeIssue(string condition, string data, string fhirPath) =>
        ShouldFailClosed(Run(condition, ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: data)), fhirPath);

    [Fact]
    public void GivenAStatusWithoutItsR4Form_WhenANegatedMembershipConditionReadsIt_ThenItFailsClosed()
    {
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"status\":\"final\"", "\"status\":{\"v\":\"final\"}", StringComparison.Ordinal);

        ShouldFailClosed(Run("""{ targetRoot: "$resource", targetAttribute: "status", operator: "not of", criteria: "final" }""", json), "Observation.status");
    }

    [Theory]
    [InlineData("\"_status\":{\"extension\":\"x\"},", """{ targetRoot: "$resource", targetAttribute: "status", operator: "one of", criteria: "final" }""")]
    [InlineData("\"_status\":{\"foo\":1},", """{ targetRoot: "$resource", targetAttribute: "status", operator: "one of", criteria: "final" }""")]
    [InlineData("\"_status\":{\"extension\":[{\"url\":\"urn:x\",\"valueFoo\":1}]},", """{ targetRoot: "$resource", targetAttribute: "status", operator: "not empty" }""")]
    public void GivenAPrimitiveWhoseSiblingLostAMember_WhenAConditionReadsThePrimitive_ThenItFailsClosed(string sibling, string condition)
    {
        // R11c (g): the sibling's extensions may qualify the primitive, so the primitive is not the value supplied.
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"status\":\"final\"", sibling + "\"status\":\"final\"", StringComparison.Ordinal);

        ShouldFailClosed(Run(condition, json), "Observation.status");
    }

    [Fact]
    public void GivenAPrimitiveWithAWholeSibling_WhenAConditionReadsThePrimitive_ThenItHolds()
    {
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"status\":\"final\"", "\"_status\":{\"id\":\"s\"},\"status\":\"final\"", StringComparison.Ordinal);

        var result = Run("""{ targetRoot: "$resource", targetAttribute: "status", operator: "one of", criteria: "final" }""", json);

        Comments(result).ShouldBe(["bp"], InboundHarness.Describe(result));
        result.Issues.ShouldNotContain(issue => issue.MappingName == "comment", InboundHarness.Describe(result));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData(""","issued":"2024-03-01T10:00:00+01:00" """, false)]
    public void GivenAnAbsentOrValidElement_WhenAnEmptyConditionReadsIt_ThenPresenceDecidesWithoutAnIssue(string data, bool holds)
    {
        var result = Run("""{ targetRoot: "$resource", targetAttribute: "issued", operator: "empty" }""", ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: data));

        Comments(result).ShouldBe(holds ? ["bp"] : [], InboundHarness.Describe(result));
        result.Issues.ShouldNotContain(issue => issue.MappingName == "comment", InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenADroppedElementTheConditionDoesNotReach_WhenConverted_ThenTheConditionStillHolds()
    {
        var result = Run("""{ targetRoot: "$resource", targetAttribute: "issued", operator: "empty" }""", ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: ""","interpretation":"H" """));

        Comments(result).ShouldBe(["bp"], InboundHarness.Describe(result));
        result.Issues.ShouldNotContain(issue => issue.MappingName == "comment", InboundHarness.Describe(result));
    }

    [Theory]
    [InlineData(SourceLimits.MaxRejectedPositions, true)]
    [InlineData(SourceLimits.MaxRejectedPositions + 1, false)]
    public void GivenMoreDroppedElementsThanAreRetained_WhenAConditionReadsAnAbsentElement_ThenNoReadEstablishesAbsence(int dropped, bool holds)
    {
        // Each note's text is a number: one dropped position per note, none of them on the condition's path.
        var notes = string.Join(",", Enumerable.Range(0, dropped).Select(i => string.Create(CultureInfo.InvariantCulture, $"{{\"text\":{i}}}")));

        var result = Run("""{ targetRoot: "$resource", targetAttribute: "issued", operator: "empty" }""", ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: $$""","note":[{{notes}}]"""));

        Comments(result).ShouldBe(holds ? ["bp"] : [], InboundHarness.Describe(result));
        result.Issues.Count(issue => issue.Code == FhirConnectIssueCodes.InputLimit && issue.Category == FhirConnectIssueCategory.Limit && issue.FhirPath == "Observation")
            .ShouldBe(holds ? 0 : 1, InboundHarness.Describe(result));
    }

    private static void ShouldFailClosed(FhirConnectResult<Composition> result, string fhirPath)
    {
        Comments(result).ShouldBeEmpty(InboundHarness.Describe(result));
        var issue = result.Issues.Where(issue => issue.MappingName == "comment").ShouldHaveSingleItem(InboundHarness.Describe(result));
        (issue.Code, issue.Category, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.InvalidValue, FhirConnectIssueCategory.SourceData, fhirPath));
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.ShouldNotDisclose(result, "not-a-date");
        InboundHarness.ShouldNotDisclose(result, "\"v\"");
    }

    private static FhirConnectResult<Composition> Run(string condition, string json) =>
        ToOpenEhrWalkTests.Run(
            $$"""
            - name: "comment"
              with: { fhir: "$resource.code.text", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
              fhirCondition: {{condition}}
            """,
            json);

    private static string?[] Comments(FhirConnectResult<Composition> result) => ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), Comment);
}
