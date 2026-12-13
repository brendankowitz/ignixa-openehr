// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// <c>fhirCondition</c> filters the FHIR source per match in the FHIR → openEHR direction: aligned with the match, OR over
/// its attributes before the operator, absent data satisfying only <c>empty</c> and <c>not of</c>, and failing closed with
/// an issue when the condition cannot be read.
/// </summary>
public class ToOpenEhrConditionTests
{
    private const string Comment = InboundTemplate.Comment;
    private const string Components = "$resource.component.code.coding.display";

    private static FhirConnectResult<Composition> RunComment(string condition, string extra = "", string fhir = "$resource.code.text") =>
        ToOpenEhrWalkTests.Run(
            $$"""
            - name: "comment"
              with: { fhir: "{{fhir}}", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
              fhirCondition: {{condition}}
            """,
            ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: extra));

    private static string?[] Comments(FhirConnectResult<Composition> result) => ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), Comment);

    [Fact]
    public void GivenAFalseCondition_WhenConverted_ThenNothingIsMappedAndNothingIsReported()
    {
        var result = RunComment("""{ targetRoot: "$resource", targetAttribute: "status", operator: "one of", criteria: "preliminary" }""");

        Comments(result).ShouldBeEmpty();
        result.Issues.ShouldNotContain(issue => issue.MappingName == "comment");
    }

    [Theory]
    [InlineData("one of", "final", true)]
    [InlineData("one of", "amended", false)]
    [InlineData("not of", "amended", true)]
    [InlineData("not of", "final", false)]
    public void GivenAPrimitiveCriterion_WhenConverted_ThenTheWireTextIsComparedOrdinally(string op, string criterion, bool holds)
    {
        var result = RunComment($$"""{ targetRoot: "$resource", targetAttribute: "status", operator: "{{op}}", criteria: "{{criterion}}" }""");

        Comments(result).ShouldBe(holds ? ["bp"] : []);
    }

    [Theory]
    [InlineData("empty", true)]
    [InlineData("not of", true)]
    [InlineData("not empty", false)]
    [InlineData("one of", false)]
    public void GivenAnAbsentTargetRoot_WhenConverted_ThenOnlyEmptyAndNotOfHold(string op, bool holds)
    {
        var criteria = op is "one of" or "not of" ? ", criteria: \"H\"" : string.Empty;

        var result = RunComment($$"""{ targetRoot: "$resource.interpretation", targetAttribute: "coding.code", operator: "{{op}}"{{criteria}} }""");

        Comments(result).ShouldBe(holds ? ["bp"] : []);
        result.Issues.ShouldNotContain(issue => issue.MappingName == "comment");
    }

    [Theory]
    [InlineData("empty", false)]
    [InlineData("not empty", true)]
    public void GivenAPresentTargetAttribute_WhenConverted_ThenPresenceDecides(string op, bool holds)
    {
        var result = RunComment($$"""{ targetRoot: "$resource", targetAttribute: "interpretation.coding.code", operator: "{{op}}" }""",
            extra: ""","interpretation":[{"coding":[{"code":"H"}]}]""");

        Comments(result).ShouldBe(holds ? ["bp"] : []);
    }

    [Fact]
    public void GivenSeveralAttributes_WhenNegated_ThenTheNegationAppliesToTheirAggregate()
    {
        // status is "final", so "not of final" fails on the first attribute although the second has no match.
        var result = RunComment("""{ targetRoot: "$resource", targetAttributes: ["code.text", "status"], operator: "not of", criteria: "final" }""");

        Comments(result).ShouldBeEmpty();
    }

    [Fact]
    public void GivenATargetRootWhoseReferenceDoesNotResolve_WhenNegated_ThenTheFailedReadIsNotTakenAsAbsence()
    {
        var result = RunComment("""{ targetRoot: "$resource.hasMember.resolve()", operator: "empty" }""",
            extra: ""","hasMember":[{"reference":"Observation/missing"}]""");

        Comments(result).ShouldBeEmpty();
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnresolvedReference && issue.MappingName == "comment");
    }

    [Fact]
    public void GivenAnInvalidTargetAttributeAndAnAbsentRoot_WhenConverted_ThenTheConditionFailsClosedWithAnIssue()
    {
        var result = RunComment("""{ targetRoot: "$resource.interpretation", targetAttribute: "coding[0].code", operator: "empty" }""");

        Comments(result).ShouldBeEmpty();
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.FhirPath && issue.MappingName == "comment");
    }

    [Theory]
    [InlineData("$resource", "statuz", "empty")]
    [InlineData("$resource", "statuz", "not of")]
    [InlineData("$resource.statuz", null, "empty")]
    [InlineData("$resource.interpretation", "codingz.code", "empty")]
    [InlineData("$resource.component", "code.codingz.code", "not of", Components)]
    [InlineData("$resource", "component.where(codez.text = 'x')", "empty")]
    public void GivenAConditionNamingAMemberItsR4TypeDoesNotHave_WhenConverted_ThenItFailsClosedWithAPositionedValueFreeIssue(string root, string? attribute, string op, string fhir = "$resource.code.text")
    {
        // A misspelled member selects nothing, which empty and not of would otherwise take as absence; it is invalid
        // whatever the data, so it is reported even when its root is absent.
        var attributes = attribute is null ? string.Empty : $", targetAttribute: \"{attribute}\"";
        var criteria = op == "not of" ? ", criteria: \"x\"" : string.Empty;

        var result = RunComment($$"""{ targetRoot: "{{root}}"{{attributes}}, operator: "{{op}}"{{criteria}} }""", fhir: fhir);

        Comments(result).ShouldBeEmpty();
        var issue = result.Issues.Where(issue => issue.MappingName == "comment").ShouldHaveSingleItem(InboundHarness.Describe(result));
        issue.Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
        issue.Line.ShouldBeGreaterThan(0);
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.ShouldNotDisclose(result, "bp");
    }

    [Theory]
    [InlineData("$resource.hasMember.resolve().statuz", false)]
    [InlineData("$resource.hasMember.resolve().issued", true)]
    [InlineData("$resource.hasMember.resolve().ofType(Observation).issued", true)]
    public void GivenAReferenceThatResolves_WhenTheStepsAfterItNameAMemberOfTheResolvedType_ThenOnlyAKnownAbsentMemberIsAbsence(string root, bool holds)
    {
        // The member resolves to a contained Observation: its actual type is checked before the steps after resolve() run.
        const string member = ""","contained":[{"resourceType":"Observation","id":"m","status":"final","code":{"text":"m"}}],"hasMember":[{"reference":"#m"}]""";
        var result = RunComment($$"""{ targetRoot: "{{root}}", operator: "empty" }""", extra: member);

        Comments(result).ShouldBe(holds ? ["bp"] : [], InboundHarness.Describe(result));
        if (holds)
        {
            result.Issues.ShouldNotContain(issue => issue.MappingName == "comment");
        }
        else
        {
            var issue = result.Issues.Where(issue => issue.MappingName == "comment").ShouldHaveSingleItem(InboundHarness.Describe(result));
            issue.Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
            issue.Line.ShouldBeGreaterThan(0);
        }
    }

    [Theory]
    [InlineData("$resource", "issued")]
    [InlineData("$resource.interpretation", "coding.code")]
    [InlineData("$resource.component", "value.ofType(Quantity).comparator", Components)]
    [InlineData("$resource.hasMember.resolve()", "statuz")]
    public void GivenAConditionOnAKnownOptionalMemberThatIsAbsent_WhenConverted_ThenEmptyHoldsWithoutAnIssue(string root, string attribute, string fhir = "$resource.code.text")
    {
        // Past a resolve() the resource type is known only from the data, so a member there is not checked statically.
        var result = RunComment($$"""{ targetRoot: "{{root}}", targetAttribute: "{{attribute}}", operator: "empty" }""", fhir: fhir);

        Comments(result).ShouldBe(fhir == Components ? ["Other", "Diastolic", "Systolic"] : ["bp"], InboundHarness.Describe(result));
        result.Issues.ShouldNotContain(issue => issue.MappingName == "comment");
    }

    [Theory]
    [InlineData("not of")]
    [InlineData("empty")]
    public void GivenAConditionOutsideTheReadDialect_WhenConverted_ThenItFailsClosedWithAnIssueEvenWhenNegated(string op)
    {
        var criteria = op == "not of" ? ", criteria: \"H\"" : string.Empty;

        var result = RunComment($$"""{ targetRoot: "$resource.interpretation[0]", targetAttribute: "coding.code", operator: "{{op}}"{{criteria}} }""");

        Comments(result).ShouldBeEmpty();
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.FhirPath && issue.MappingName == "comment");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenATargetRootNotAlignedWithTheMatch_WhenConverted_ThenTheMatchIsSkippedWithAnIssue()
    {
        var result = RunComment("""{ targetRoot: "$resource.component", targetAttribute: "code.coding.code", operator: "one of", criteria: "8480-6" }""");

        Comments(result).ShouldBeEmpty();
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.MappingSkipped && issue.MappingName == "comment");
    }

    [Fact]
    public void GivenAConditionOnOneComponent_WhenConverted_ThenItQualifiesOnlyThatComponent()
    {
        var result = RunComment("""{ targetRoot: "$resource.component", targetAttribute: "code.coding.code", operator: "one of", criteria: "8462-4" }""",
            fhir: "$resource.component.code.coding.display");

        Comments(result).ShouldBe(["Diastolic"]);
    }

    [Fact]
    public void GivenAMembershipConditionOverALargeComplexValueManyTimes_WhenConverted_ThenTheValueIsNeverCopiedAndLaterMappingsStillRun()
    {
        // 100 aligned components each read $resource.code, a CodeableConcept of 1,000 codings (about 4,000 JSON values):
        // copying it per comparison would cost about 400,000 steps of the 250,000-step budget. A complex value is never a
        // criterion, so it is decided without a copy and the budget is left for the mappings after it.
        var codings = string.Join(",", Enumerable.Repeat("""{"system":"http://example.org/cs","code":"c","display":"d"}""", 1_000));
        var components = string.Join(",", Enumerable.Repeat("""{"code":{"text":"x"}}""", 100));
        var json = $$$"""{"resourceType":"Observation","status":"final","effectiveDateTime":"2024-03-01T10:00:00+01:00","code":{"text":"bp","coding":[{{{codings}}}]},"component":[{{{components}}}]}""";

        var result = ToOpenEhrWalkTests.Run($$"""
            - name: "gate"
              with: { fhir: "$resource", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]" }
              type: "NONE"
              fhirCondition: { targetRoot: "$resource.component", targetAttribute: "$resource.code", operator: "one of", criteria: "x" }
            - name: "after"
              with: { fhir: "$resource.code.text", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
            """, json);

        Comments(result).ShouldBe(["bp"], InboundHarness.Describe(result));
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.MappingLimit || issue.MappingName == "gate", InboundHarness.Describe(result));
    }

    [Theory]
    [InlineData("Quantity", true)]
    [InlineData("QuantityType", true)]
    [InlineData("string", false)]
    public void GivenATypeCondition_WhenConverted_ThenTheActualR4TypeIsCheckedWithAliases(string criterion, bool holds)
    {
        var result = RunComment($$"""{ targetRoot: "$resource.component", targetAttribute: "value", operator: "type", criteria: "{{criterion}}" }""",
            fhir: "$resource.component.code.coding.display");

        Comments(result).Length.ShouldBe(holds ? 3 : 0);
    }
}
