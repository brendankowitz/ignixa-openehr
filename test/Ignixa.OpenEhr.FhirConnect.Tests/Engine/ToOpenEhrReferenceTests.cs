// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// References and slots in the FHIR → openEHR direction: a report's results resolved within the source, each its own
/// analyte cluster (also two results naming one Observation), inline Bundle entries as in blood pressure, cycles,
/// misplaced slots and slot re-entry.
/// </summary>
public class ToOpenEhrReferenceTests
{
    private const string AnalyteSlot = "$archetype/data[at0001]/events[at0002]/data[at0003]/items[openEHR-EHR-CLUSTER.inbound_analyte.v1]";

    private const string AnalyteModel = """
        - name: "result"
          with: { fhir: "$resource.value", openehr: "$archetype/items[at0001]" }
        - name: "name"
          with: { fhir: "$resource.code.text", openehr: "$archetype/items[at0002]" }
        """;

    private static FhirConnectResult<Composition> RunReport(string bundle, string analyteModel = AnalyteModel, string? slot = null) =>
        InboundHarness.Run(
            InboundHarness.Repository(InboundTemplate.TemplateId, InboundTemplate.ObservationArchetype, "DiagnosticReport", $$"""
                - name: "results"
                  with: { fhir: "$resource.result", openehr: "{{slot ?? AnalyteSlot}}" }
                  reference:
                    resourceType: "Observation"
                    mappings:
                      - name: "analyte"
                        with: { fhir: "$fhirRoot", openehr: "$openehrRoot" }
                        slotArchetype: "analyte"
                """, models: [EngineHarness.MapModel("analyte", InboundTemplate.AnalyteArchetype, "Observation", analyteModel)]),
            InboundTemplate.Template,
            bundle);

    private static string Report(string results, string observations) =>
        $$$"""
        {"resourceType":"Bundle","type":"collection","entry":[
          {"fullUrl":"http://example.org/fhir/DiagnosticReport/r","resource":{"resourceType":"DiagnosticReport","id":"r","status":"final","code":{"text":"lab"},
            "effectiveDateTime":"2024-04-01T08:00:00Z","result":[{{{results}}}]}}{{{observations}}}]}
        """;

    private static string Analyte(string id, string name, double value, string extra = "") =>
        $$$"""
        ,{"fullUrl":"http://example.org/fhir/Observation/{{{id}}}","resource":{"resourceType":"Observation","id":"{{{id}}}","status":"final","code":{"text":"{{{name}}}"},
          "effectiveDateTime":"2024-04-02T09:00:00Z","valueQuantity":{"value":{{{value}}},"code":"mmol/L"}{{{extra}}}}}
        """;

    /// <summary>A Bundle start (blood pressure style): each Observation entry drives one event; a slot maps its systolic pressure.</summary>
    internal static FhirConnectRepository BundleStartRepository() =>
        EngineHarness.Load(
            EngineHarness.MapModel("start", InboundTemplate.CompositionArchetype, "Bundle", """
                - name: "entries"
                  with: { fhir: "$resource.entry", openehr: "$composition/content[openEHR-EHR-OBSERVATION.inbound_test.v1]/data[at0001]/events[at0002]" }
                  fhirCondition: { targetRoot: "$resource.entry", targetAttribute: "resource", operator: "type", criteria: "Observation" }
                  followedBy:
                    mappings:
                      - name: "observation"
                        with: { fhir: "resource", openehr: "$reference" }
                        reference:
                          resourceType: "Observation"
                          mappings:
                            - name: "slot"
                              with: { fhir: "$fhirRoot", openehr: "$composition/content[openEHR-EHR-OBSERVATION.inbound_test.v1]" }
                              slotArchetype: "obs"
                """),
            EngineHarness.MapModel("obs", InboundTemplate.ObservationArchetype, "Observation", """
                - name: "systolic"
                  with: { fhir: "$resource.component", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]" }
                  fhirCondition: { targetRoot: "$resource.component", targetAttribute: "code.coding.code", operator: "one of", criteria: "8480-6" }
                  followedBy:
                    mappings:
                      - name: "value"
                        with: { fhir: "value", openehr: "items[at0004]" }
                """),
            EngineHarness.Context("start", ["start", "obs"], templateId: InboundTemplate.TemplateId));

    private static (string? Name, double Value)[] Analytes(Composition composition)
    {
        var names = InboundHarness.Select(composition, InboundTemplate.AnalyteName + "/value").Cast<DvText>().Select(text => text.Value).ToList();
        var values = InboundHarness.Select(composition, InboundTemplate.AnalyteResult + "/value").Cast<DvQuantity>().Select(quantity => quantity.Magnitude).ToList();
        names.Count.ShouldBe(values.Count);
        return [.. names.Zip(values)];
    }

    [Fact]
    public void GivenAReportWithResults_WhenConverted_ThenEachResultIsItsOwnAnalyteAndTheEventTakesTheReportsTime()
    {
        var bundle = Report("""{"reference":"Observation/a"},{"reference":"Observation/b"},{"reference":"Observation/a"}""",
            Analyte("a", "sodium", 140) + Analyte("b", "potassium", 4));

        var result = RunReport(bundle);

        var composition = InboundHarness.Value(result);
        Analytes(composition).ShouldBe([("sodium", 140), ("potassium", 4), ("sodium", 140)]);
        InboundHarness.Select(composition, InboundTemplate.Event + "/time").ShouldHaveSingleItem().ShouldBeOfType<DvDateTime>().Value.ShouldBe("2024-04-01T08:00:00Z");
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.OpenEhrConflict || issue.Code == FhirConnectIssueCodes.TemplateConstraint, InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenAResultThatResolvesToNothing_WhenConverted_ThenOnlyThatBranchIsSkippedWithAValueFreeIssue()
    {
        var bundle = Report("""{"reference":"Observation/SECRET-missing"},{"reference":"Observation/b"}""", Analyte("b", "potassium", 4));

        var result = RunReport(bundle);

        Analytes(InboundHarness.Value(result)).ShouldBe([("potassium", 4)]);
        var issue = InboundHarness.Mapped(result).ShouldHaveSingleItem(InboundHarness.Describe(result));
        issue.Code.ShouldBe(FhirConnectIssueCodes.UnresolvedReference);
        issue.FhirPath.ShouldBe("Bundle.entry[0].resource.result[0]");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenAReferenceBackToTheResourceItIsIn_WhenConverted_ThenTheCycleIsSkippedAndTheRestMaps()
    {
        const string cyclic = AnalyteModel + """

            - name: "member"
              with: { fhir: "$resource.hasMember", openehr: "$archetype" }
              reference:
                resourceType: "Observation"
                mappings:
                  - name: "nested"
                    with: { fhir: "$fhirRoot.code.text", openehr: "$archetype/items[at0002]" }
            """;
        var bundle = Report("""{"reference":"Observation/a"}""", Analyte("a", "sodium", 140, extra: ""","hasMember":[{"reference":"Observation/a"}]"""));

        var result = RunReport(bundle, cyclic);

        Analytes(InboundHarness.Value(result)).ShouldBe([("sodium", 140)]);
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnresolvedReference && issue.MappingName == "member");
    }

    [Fact]
    public void GivenASlotAtANodeOfAnotherArchetype_WhenConverted_ThenTheModelIsSkippedWithAnIssue()
    {
        var bundle = Report("""{"reference":"Observation/a"}""", Analyte("a", "sodium", 140));

        var result = RunReport(bundle, slot: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]");

        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.MappingSkipped && issue.MappingName == "analyte");
        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Analyte).ShouldBeEmpty();
    }

    [Fact]
    public void GivenASlotThatReentersItsModelAtTheSameOccurrenceAndSource_WhenConverted_ThenItIsNotAppliedAgain()
    {
        const string reentering = AnalyteModel + """

            - name: "again"
              with: { fhir: "$fhirRoot", openehr: "$archetype" }
              slotArchetype: "analyte"
            """;
        var bundle = Report("""{"reference":"Observation/a"}""", Analyte("a", "sodium", 140));

        var result = RunReport(bundle, reentering);

        Analytes(InboundHarness.Value(result)).ShouldBe([("sodium", 140)]);
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.MappingSkipped).ShouldHaveSingleItem().MappingName.ShouldBe("again");
    }

    [Theory]
    [InlineData("0001-01-01T00:00:00+01:00", "2024-03-02T10:00:00+01:00", "0001-01-01T00:00:00+01:00")]
    [InlineData("9999-12-31T23:59:59-01:00", "2024-03-02T10:00:00+01:00", "2024-03-02T10:00:00+01:00")]
    [InlineData("2024-03-02T10:00:00.5+01:00", "2024-03-02T09:00:00.25Z", "2024-03-02T09:00:00.25Z")]
    public void GivenEventTimesAtTheEndsOfTheAdmittedRange_WhenTheOriginIsDerived_ThenTheEarliestInstantIsChosenWithoutTheClrRange(string first, string second, string origin)
    {
        var bundle = $$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{{{ToOpenEhrWalkTests.Pressure("o1", 120, 80, first)}}}},{"resource":{{{ToOpenEhrWalkTests.Pressure("o2", 130, 85, second)}}}}]}
            """;

        var result = InboundHarness.Run(BundleStartRepository(), InboundTemplate.Template, bundle);

        var composition = InboundHarness.Value(result);
        InboundHarness.Select(composition, InboundTemplate.Event + "/time").Cast<DvDateTime>().Select(time => time.Value).ShouldBe([first, second]);
        InboundHarness.Select(composition, InboundTemplate.History + "/origin").ShouldHaveSingleItem().ShouldBeOfType<DvDateTime>().Value.ShouldBe(origin);
    }

    [Fact]
    public void GivenEventTimesThatCannotBeCompared_WhenTheOriginIsDerived_ThenItIsReportedPositionedAndNoOriginIsGuessed()
    {
        var bundle = $$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{{{ToOpenEhrWalkTests.Pressure("o1", 120, 80, "2024-03-01")}}}},{"resource":{{{ToOpenEhrWalkTests.Pressure("o2", 130, 85, "2024-03-02T10:00:00+01:00")}}}}]}
            """;

        var result = InboundHarness.Run(BundleStartRepository(), InboundTemplate.Template, bundle);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.History + "/origin").ShouldBeEmpty();
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnsupportedConstruct && issue.OpenEhrPath == InboundTemplate.History + "/origin");
        InboundHarness.ShouldNotDisclose(result, "2024-03");
    }

    [Theory]
    [InlineData("2016-12-31T23:59:60.900Z", "2017-01-01T00:00:00.100Z")]
    [InlineData("2017-01-01T00:00:00.100Z", "2016-12-31T23:59:60.900Z")]
    public void GivenALeapSecondAmongTheEventTimes_WhenTheOriginIsDerived_ThenTheComparisonIsReportedAndNoOriginIsDerived(string first, string second)
    {
        // A leap second shares its whole-second key with the next minute's first second, so it is not ordered by it. With no
        // origin the history is incomplete, and the plan omits it (positioned) rather than taking a wrong one.
        var bundle = $$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{{{ToOpenEhrWalkTests.Pressure("o1", 120, 80, first)}}}},{"resource":{{{ToOpenEhrWalkTests.Pressure("o2", 130, 85, second)}}}}]}
            """;

        var result = InboundHarness.Run(BundleStartRepository(), InboundTemplate.Template, bundle);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.History + "/origin").ShouldBeEmpty();
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnsupportedConstruct && issue.OpenEhrPath == InboundTemplate.History + "/origin");
        InboundHarness.ShouldNotDisclose(result, "23:59:60");
    }

    [Fact]
    public void GivenABundleStartDrivingEventsFromObservationsWithoutASlot_WhenConverted_ThenEachEventTakesItsObservationsTime()
    {
        var repository = EngineHarness.Load(
            EngineHarness.MapModel("start", InboundTemplate.CompositionArchetype, "Bundle", """
                - name: "observations"
                  with: { fhir: "$resource.entry.resource.ofType(Observation)", openehr: "$composition/content[openEHR-EHR-OBSERVATION.inbound_test.v1]/data[at0001]/events[at0002]" }
                  type: "NONE"
                  followedBy:
                    mappings:
                      - name: "systolic"
                        with: { fhir: "component.where(code.coding.code = '8480-6').value", openehr: "data[at0003]/items[at0004]" }
                """),
            EngineHarness.Context("start", ["start"], templateId: InboundTemplate.TemplateId));
        var bundle = $$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{{{ToOpenEhrWalkTests.Pressure("o1", 120, 80)}}}},{"resource":{{{ToOpenEhrWalkTests.Pressure("o2", 130, 85, "2024-03-02T10:00:00+01:00")}}}}]}
            """;

        var composition = InboundHarness.Value(InboundHarness.Run(repository, InboundTemplate.Template, bundle));

        ToOpenEhrWalkTests.Magnitudes(composition, InboundTemplate.Systolic).ShouldBe([120, 130]);
        InboundHarness.Select(composition, InboundTemplate.Event + "/time").Cast<DvDateTime>().Select(time => time.Value).ShouldBe(["2024-03-01T10:00:00+01:00", "2024-03-02T10:00:00+01:00"]);
    }

    [Fact]
    public void GivenABundleStartWritingAnObservationsValueDirectlyToASingletonElement_WhenConverted_ThenTheEventTakesThatObservationsTime()
    {
        // No frame drives the event: the Bundle root is not its owner, the first writer's Observation is.
        var repository = EngineHarness.Load(
            EngineHarness.MapModel("start", InboundTemplate.CompositionArchetype, "Bundle", """
                - name: "systolic"
                  with: { fhir: "$resource.entry.resource.ofType(Observation).component.where(code.coding.code = '8480-6').value", openehr: "$composition/content[openEHR-EHR-OBSERVATION.inbound_test.v1]/data[at0001]/events[at0002]/data[at0003]/items[at0004]" }
                """),
            EngineHarness.Context("start", ["start"], templateId: InboundTemplate.TemplateId));
        var bundle = $$$"""
            {"resourceType":"Bundle","type":"collection","entry":[{"resource":{{{ToOpenEhrWalkTests.Pressure("o1", 120, 80, "2024-03-02T10:00:00+01:00")}}}}]}
            """;

        var result = InboundHarness.Run(repository, InboundTemplate.Template, bundle);

        var composition = InboundHarness.Value(result);
        ToOpenEhrWalkTests.Magnitudes(composition, InboundTemplate.Systolic).ShouldBe([120], InboundHarness.Describe(result));
        InboundHarness.Select(composition, InboundTemplate.Event + "/time").Cast<DvDateTime>().Select(time => time.Value).ShouldBe(["2024-03-02T10:00:00+01:00"]);
    }

    [Fact]
    public void GivenAReportWithoutATimeWhoseResultsHaveOne_WhenConverted_ThenNoResultsTimeStandsInForTheReports()
    {
        var bundle = Report("""{"reference":"Observation/a"}""", Analyte("a", "sodium", 140)).Replace("\"effectiveDateTime\":\"2024-04-01T08:00:00Z\",", string.Empty, StringComparison.Ordinal);

        var result = RunReport(bundle);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Event).ShouldBeEmpty();
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.TemplateConstraint);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenABundleStartOverEntries_WhenConverted_ThenEachObservationEntryDrivesOneEventOfOneObservation(bool bare)
    {
        var repository = BundleStartRepository();
        var source = bare
            ? ToOpenEhrWalkTests.Pressure("o1", 120, 80)
            : $$$"""
              {"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Device","id":"d"}},
                {"resource":{{{ToOpenEhrWalkTests.Pressure("o1", 120, 80)}}}},{"resource":{{{ToOpenEhrWalkTests.Pressure("o2", 130, 85, "2024-03-02T10:00:00+01:00")}}}}]}
              """;

        var composition = InboundHarness.Value(InboundHarness.Run(repository, InboundTemplate.Template, source));

        InboundHarness.Select(composition, InboundTemplate.Observation).ShouldHaveSingleItem();
        ToOpenEhrWalkTests.Magnitudes(composition, InboundTemplate.Systolic).ShouldBe(bare ? [120] : [120, 130]);
        InboundHarness.Select(composition, InboundTemplate.Event + "/time").Cast<DvDateTime>().Select(time => time.Value)
            .ShouldBe(bare ? ["2024-03-01T10:00:00+01:00"] : ["2024-03-01T10:00:00+01:00", "2024-03-02T10:00:00+01:00"]);
        InboundHarness.Select(composition, InboundTemplate.History + "/origin").ShouldHaveSingleItem().ShouldBeOfType<DvDateTime>().Value.ShouldBe("2024-03-01T10:00:00+01:00");
    }
}
