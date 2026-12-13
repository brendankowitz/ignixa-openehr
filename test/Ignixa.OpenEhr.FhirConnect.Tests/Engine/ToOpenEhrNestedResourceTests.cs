// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

public class ToOpenEhrNestedResourceTests
{
    private const string Contained = ""","contained":[{"resourceType":"Observation","id":"child","status":"final","note":[{"text":"private note"}]}],"hasMember":[{"reference":"#child"}]""";
    private const string EventData = "$archetype/data[at0001]/events[at0002]/data[at0003]";
    private const string Result = "$composition/context/other_context[at0001]/items[at0002]";

    [Theory]
    [InlineData("contained.notte", false)]
    [InlineData("contained.interpretation.codingz", false)]
    [InlineData("contained.issued", true)]
    [InlineData("contained.ofType(Observation).issued", true)]
    public void GivenAConditionRootBelowAContainedResource_WhenEmptyIsTested_ThenOnlyKnownAbsencePasses(string path, bool written)
    {
        var result = ToOpenEhrWalkTests.Run($$"""
            - name: "test"
              with: { fhir: "$resource.code.text", openehr: "{{EventData}}/items[at0007]" }
              fhirCondition: { targetRoot: "$resource.{{path}}", operator: "empty" }
            """, ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: Contained));

        Check(result, written ? "bp" : null, InboundTemplate.Comment, schemaIssue: !written);
    }

    [Theory]
    [InlineData("notte", false)]
    [InlineData("issued", true)]
    public void GivenAManualSelectorBelowAContainedResource_WhenAnotherMemberIsEmpty_ThenOnlyKnownAbsenceWrites(string member, bool written)
    {
        var result = ToOpenEhrWalkTests.Run($$"""
            - name: "test"
              with: { fhir: "$resource.contained.{{member}}", openehr: "{{EventData}}/items[at0007]" }
              manual:
                - name: "none"
                  openehr: [{ path: "$openehrRoot", value: "absent" }]
                  fhirCondition: { targetRoot: "$resource", targetAttribute: "interpretation", operator: "empty" }
            """, ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: Contained));

        Check(result, written ? "absent" : null, InboundTemplate.Comment, schemaIssue: !written);
    }

    [Theory]
    [InlineData("notte", false)]
    [InlineData("issued", true)]
    public void GivenAResolvedDescendantRoot_WhenAStructuralMappingTestsItsAttribute_ThenOnlyKnownAbsenceRunsTheChild(string attribute, bool written)
    {
        var result = ToOpenEhrWalkTests.Run($$"""
            - name: "test"
              type: "NONE"
              with: { fhir: "$resource", openehr: "{{EventData}}" }
              fhirCondition: { targetRoot: "$resource.hasMember.resolve()", targetAttribute: "{{attribute}}", operator: "empty" }
              followedBy:
                mappings:
                  - name: "comment"
                    with: { fhir: "$resource.code.text", openehr: "items[at0007]" }
            """, ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: Contained));

        Check(result, written ? "bp" : null, InboundTemplate.Comment, schemaIssue: !written);
    }

    [Theory]
    [InlineData("entry.resource.notte", false)]
    [InlineData("entry.where(resource.notte.exists())", false)]
    [InlineData("entry.resource.parameter.resource.notte", false)]
    [InlineData("entry.resource.parameter.resource.issued", true)]
    [InlineData("entry.response.outcome.issue.detaills", false)]
    public void GivenABundleStartWithAnEmbeddedObservation_WhenEmptyIsTested_ThenEveryResourceBoundaryChecksItsSuffix(string path, bool written)
    {
        var result = RunBundle($$"""
            - name: "test"
              unidirectional: "fhir->openehr"
              with: { fhir: "$resource", openehr: "{{Result}}", value: "absent" }
              fhirCondition: { targetRoot: "$resource.{{path}}", operator: "empty" }
            """, """
            {"resourceType":"Bundle","type":"batch-response","entry":[{
              "resource":{"resourceType":"Parameters","parameter":[{"name":"item","resource":{"resourceType":"Observation","status":"final","note":[{"text":"private note"}]}}]},
              "response":{"status":"200","outcome":{"resourceType":"OperationOutcome","issue":[{"severity":"information","code":"informational"}]}}}]}
            """);

        Check(result, written ? "absent" : null, InboundTemplate.Note, schemaIssue: !written);
    }

    [Theory]
    [InlineData("entry.resource.code.text.first()", "first", true)]
    [InlineData("entry.resource.first().code.text", null, true)]
    [InlineData("entry.resource.ofType(Observation).code.text.first()", "first", false)]
    public void GivenDifferentInlineTypes_WhenReadingWithFirst_ThenSourceOrderAndCastArePreserved(string selector, string? expected, bool schemaIssue)
    {
        var result = RunBundle($$"""
            - name: "test"
              unidirectional: "fhir->openehr"
              with: { fhir: "$resource.{{selector}}", openehr: "{{Result}}" }
            """, """{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Patient"}},{"resource":{"resourceType":"Observation","code":{"text":"first"}}},{"resource":{"resourceType":"Observation","code":{"text":"second"}}}]}""");

        Check(result, expected, InboundTemplate.Note, schemaIssue);
    }

    [Theory]
    [InlineData("entry.resource.notte.empty()")]
    [InlineData("entry.where(resource.notte.empty())")]
    public void GivenAnInlineMemberMiss_WhenASelectorComputesEmptiness_ThenNoBooleanOrWrapperAuthorizesAWrite(string selector)
    {
        var result = RunBundle($$"""
            - name: "test"
              unidirectional: "fhir->openehr"
              with: { fhir: "$resource.{{selector}}", openehr: "{{Result}}", value: "absent" }
            """, """{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Observation","status":"final"}},{"resource":{"resourceType":"Patient"}}]}""");

        Check(result, null, InboundTemplate.Note, schemaIssue: true);
    }

    private static FhirConnectResult<Composition> RunBundle(string mappings, string json) =>
        InboundHarness.Run(InboundHarness.Repository(InboundTemplate.TemplateId, InboundTemplate.CompositionArchetype, "Bundle", mappings), InboundTemplate.Template, json);

    private static void Check(FhirConnectResult<Composition> result, string? expected, string path, bool schemaIssue)
    {
        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), path).ShouldBe(expected is null ? [] : [expected], InboundHarness.Describe(result));
        if (schemaIssue)
        {
            var issue = result.Issues.Where(issue => issue.MappingName == "test").ShouldHaveSingleItem(InboundHarness.Describe(result));
            issue.Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
            issue.Line.ShouldBeGreaterThan(0);
            InboundHarness.ShouldNotDisclose(result, "private note");
        }
        else
        {
            result.Issues.ShouldNotContain(issue => issue.MappingName == "test");
        }
    }
}
