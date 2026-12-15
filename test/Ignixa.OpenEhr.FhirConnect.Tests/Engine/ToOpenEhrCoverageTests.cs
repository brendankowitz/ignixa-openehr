// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// Loss accounting in the FHIR → openEHR direction: capped, positioned <c>unmapped-source</c> coverage warnings at the
/// highest wholly unused node, and labelled source resources withheld whole.
/// </summary>
public class ToOpenEhrCoverageTests
{
    private static string[] Uncovered(FhirConnectResult<Composition> result) =>
        [.. result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.UnmappedSource).Select(issue => issue.FhirPath ?? "(summary)")];

    [Fact]
    public void GivenAPartlyMappedObservation_WhenConverted_ThenEachUnusedNodeIsReportedOnceAtItsHighestUnusedLevel()
    {
        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, ToOpenEhrWalkTests.Pressure("o1", 120, 80));

        // Consumed: both pressures, every component's code (condition evidence) and the effective time (event adapter).
        Uncovered(result).ShouldBe([
            "Observation.status",
            "Observation.code",
            "Observation.component[0].code.coding[0].system",
            "Observation.component[0].code.coding[0].display",
            "Observation.component[0].valueQuantity",
            "Observation.component[1].code.coding[0].system",
            "Observation.component[1].code.coding[0].display",
            "Observation.component[2].code.coding[0].system",
            "Observation.component[2].code.coding[0].display",
        ]);
        result.Issues.ShouldAllBe(issue => issue.Severity == FhirConnectIssueSeverity.Warning && issue.Code == FhirConnectIssueCodes.UnmappedSource);
        result.Fidelity.ShouldBe(Fidelity.Lossy);
    }

    [Fact]
    public void GivenAnEntryNoMappingReads_WhenConverted_ThenTheWholeEntryIsOneWarning()
    {
        var bundle = $$$"""
            {"resourceType":"Bundle","type":"collection","entry":[{"resource":{{{ToOpenEhrWalkTests.Pressure("o1", 120, 80)}}}},
              {"fullUrl":"urn:uuid:5b6f1c1e-0000-4000-8000-000000000001","resource":{"resourceType":"Device","id":"d","status":"active"}},
              {"fullUrl":"urn:uuid:5b6f1c1e-0000-4000-8000-000000000002","resource":{"resourceType":"Device","id":"e"}}]}
            """;

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, bundle);

        // The second Device holds only identity metadata, so it holds nothing to lose.
        Uncovered(result).ShouldContain("Bundle.entry[1]");
        Uncovered(result).ShouldNotContain(path => path.StartsWith("Bundle.entry[1].", StringComparison.Ordinal) || path.StartsWith("Bundle.entry[2]", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(64, false)]
    [InlineData(65, true)]
    public void GivenMoreUnusedNodesThanTheCap_WhenConverted_ThenTheCapIsListedAndOneSummaryCountsTheRest(int components, bool summarized)
    {
        var parts = string.Join(",", Enumerable.Repeat("""{"code":{"coding":[{"code":"x"}]},"valueQuantity":{"value":1,"code":"mm[Hg]"}}""", components));
        var json = $$$"""{"resourceType":"Observation","component":[{{{parts}}}]}""";

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, json);

        var uncovered = Uncovered(result);
        uncovered.Count(path => path != "(summary)").ShouldBe(64);
        uncovered.Contains("(summary)").ShouldBe(summarized);
        result.Fidelity.ShouldBe(Fidelity.Lossy);
    }

    [Fact]
    public void GivenALabelledObservation_WhenConverted_ThenNoneOfItIsConvertedAndItIsReportedOnceValueFree()
    {
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"status\":\"final\"",
            "\"meta\":{\"security\":[{\"system\":\"http://example.org/SECRET-system\",\"code\":\"SECRET-code\"}]},\"status\":\"final\"", StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, json);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Observation).ShouldBeEmpty();
        var issue = result.Issues.ShouldHaveSingleItem(InboundHarness.Describe(result));
        issue.Code.ShouldBe(FhirConnectIssueCodes.ResourceWithheld);
        issue.FhirPath.ShouldBe("Observation");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenALabelledEntryBesideAnUnlabelledOne_WhenConverted_ThenOnlyTheUnlabelledEntryIsConverted()
    {
        var labelled = ToOpenEhrWalkTests.Pressure("o2", 130, 85).Replace("\"status\":\"final\"", "\"meta\":{\"security\":[{\"code\":\"R\"}]},\"status\":\"final\"", StringComparison.Ordinal);
        var bundle = $$$"""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{{{ToOpenEhrWalkTests.Pressure("o1", 120, 80)}}}},{"resource":{{{labelled}}}}]}""";

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, bundle);

        ToOpenEhrWalkTests.Magnitudes(InboundHarness.Value(result), InboundTemplate.Systolic).ShouldBe([120]);
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldHaveSingleItem().FhirPath.ShouldBe("Bundle.entry[1].resource");
        Uncovered(result).ShouldNotContain(path => path.StartsWith("Bundle.entry[1]", StringComparison.Ordinal));
    }

    private const string LabelledBundle = """
        {"resourceType":"Bundle","type":"collection","entry":[
          {"fullUrl":"http://example.org/fhir/Observation/a","resource":{"resourceType":"Observation","id":"a","meta":{"security":[{"code":"R"}]},"status":"final",
            "code":{"text":"SECRET-text"},"hasMember":[{"reference":"Observation/b"}]}},
          {"fullUrl":"http://example.org/fhir/Observation/b","resource":{"resourceType":"Observation","id":"b","status":"amended","code":{"text":"b-text"}}}]}
        """;

    private static FhirConnectResult<Composition> RunBundle(string mappings) =>
        InboundHarness.Run(
            EngineHarness.Load(
                EngineHarness.MapModel("start", InboundTemplate.CompositionArchetype, "Bundle", mappings),
                EngineHarness.Context("start", ["start"], templateId: InboundTemplate.TemplateId)),
            InboundTemplate.Template,
            LabelledBundle);

    private static void ShouldBeWithheldWithoutTheNote(FhirConnectResult<Composition> result)
    {
        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Note).ShouldBeEmpty(InboundHarness.Describe(result));
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldHaveSingleItem().FhirPath.ShouldBe("Bundle.entry[0].resource");
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenAnUnlabelledEntryWrapperHoldingALabelledResource_WhenItsValueIsConverted_ThenTheConverterNeverReceivesIt()
    {
        // The wrapper belongs to the unlabelled Bundle and selecting it looks inside nothing, but its copy would carry the
        // labelled resource to the converter.
        var converter = new InboundConverter();
        var repository = EngineHarness.Load(
            EngineHarness.MapModel("start", InboundTemplate.CompositionArchetype, "Bundle", """
                - name: "wrapper"
                  unidirectional: "fhir->openehr"
                  with: { fhir: "$resource.entry.first()", openehr: "$composition/context/other_context[at0001]/items[at0002]" }
                """),
            EngineHarness.Context("start", ["start"], templateId: InboundTemplate.TemplateId));

        var result = new FhirConnectEngine(repository, converter, [InboundTemplate.Template])
            .ToOpenEhr(InboundHarness.Node(LabelledBundle), InboundTemplate.TemplateId, InboundHarness.Context(InboundTemplate.TemplateId));

        converter.Calls.ShouldBe(0, InboundHarness.Describe(result));
        ShouldBeWithheldWithoutTheNote(result);
    }

    [Fact]
    public void GivenAFilterOverALabelledEntry_WhenItSelectsTheUnlabelledEntryWrapper_ThenTheReadFailsClosedAndNoConstantIsWritten()
    {
        ShouldBeWithheldWithoutTheNote(RunBundle("""
            - name: "finalExists"
              unidirectional: "fhir->openehr"
              with: { fhir: "$resource.entry.where(resource.status = 'final')", openehr: "$composition/context/other_context[at0001]/items[at0002]", value: "a final entry exists" }
            """));
    }

    [Fact]
    public void GivenAReferenceALabelledResourceHolds_WhenAReadResolvesItToAnUnlabelledTarget_ThenTheReadFailsClosed()
    {
        ShouldBeWithheldWithoutTheNote(RunBundle("""
            - name: "member"
              unidirectional: "fhir->openehr"
              with: { fhir: "$resource.entry.resource.hasMember.resolve().code.text", openehr: "$composition/context/other_context[at0001]/items[at0002]" }
            """));
    }

    [Fact]
    public void GivenAConditionThatFiltersOverALabelledEntry_WhenEvaluated_ThenItFailsClosedAndNoConstantIsWritten()
    {
        ShouldBeWithheldWithoutTheNote(RunBundle("""
            - name: "finalExists"
              unidirectional: "fhir->openehr"
              with: { fhir: "$resource", openehr: "$composition/context/other_context[at0001]/items[at0002]", value: "a final entry exists" }
              fhirCondition: { targetRoot: "$resource", targetAttribute: "entry.where(resource.status = 'final')", operator: "not empty" }
            """));
    }

    [Fact]
    public void GivenPerEntryReadsOverALabelledAndAnUnlabelledEntry_WhenConverted_ThenOnlyTheUnlabelledEntryIsConverted()
    {
        var result = RunBundle("""
            - name: "entries"
              with: { fhir: "$resource.entry", openehr: "$composition/context/other_context[at0001]" }
              type: "NONE"
              followedBy:
                mappings:
                  - name: "text"
                    with: { fhir: "resource.code.text", openehr: "items[at0003]" }
            """);

        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), InboundTemplate.Remark).ShouldBe(["b-text"]);
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldHaveSingleItem().FhirPath.ShouldBe("Bundle.entry[0].resource");
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenALabelOnAContainedResource_WhenConverted_ThenItsContainerIsWithheld()
    {
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"status\":\"final\"",
            "\"contained\":[{\"resourceType\":\"Device\",\"id\":\"dev\",\"meta\":{\"security\":[{\"code\":\"R\"}]}}],\"device\":{\"reference\":\"#dev\"},\"status\":\"final\"", StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, json);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Observation).ShouldBeEmpty();
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldHaveSingleItem().FhirPath.ShouldBe("Observation");
    }
}
