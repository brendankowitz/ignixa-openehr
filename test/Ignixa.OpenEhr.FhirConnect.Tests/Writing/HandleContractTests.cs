// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// The occurrence-handle contract between the engine and the writer (task 10 design E8), exercised the way the engine
/// drives it: one blood pressure component per binding, and one referenced lab analyte.
/// </summary>
public class HandleContractTests
{
    private readonly WriterSession _session = new();

    [Fact]
    public void GivenBloodPressureBindings_WhenTheEngineWritesComponentsThroughHandles_ThenEachBindingFillsOneComponent()
    {
        // blood-pressure-parent: $resource is the output Bundle, and the reference at Bundle.entry.resource becomes an inline entry.
        var bundle = new FhirBundleBuilder(_session.Issues);
        var observation = bundle.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();

        // blood_pressure.model: "systolic"/"diastolic" with fhir $resource.component, followedBy "value" (fhir: value)
        // and "loincCode" (fhir: $fhirRoot, manual path code.coding.code).
        WriteComponent(observation, "8480-6", 120);
        WriteComponent(observation, "8462-4", 80);

        bundle.Build().ShouldBeJson("""
            {"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Observation","component":[
              {"code":{"coding":[{"code":"8480-6"}]},"valueQuantity":{"value":120,"unit":"mm[Hg]","system":"http://unitsofmeasure.org","code":"mm[Hg]"}},
              {"code":{"coding":[{"code":"8462-4"}]},"valueQuantity":{"value":80,"unit":"mm[Hg]","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}]}}]}
            """);
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenLabAnalyte_WhenTheEngineWritesItAsAReferencedContainedObservation_ThenTheReportReferencesIt()
    {
        var report = _session.Create("DiagnosticReport");
        _session.Write(report, report.Root, "status", "final");

        // laboratory_test_analyte: a reference mapping at $resource.result creates the analyte Observation.
        var analyte = report.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        report.SetReference(_session.Resolve(report, report.Root, "result", createNew: true), analyte).ShouldBeTrue();
        _session.Write(report, analyte.Root, "status", "final");
        var coding = _session.Resolve(report, analyte.Root, "code.coding");
        _session.Write(report, coding, "system", "http://loinc.org");
        _session.Write(report, coding, "code", "26464-8");
        var value = _session.Resolve(report, analyte.Root, "value");
        report.ElementTypes(value).Select(type => type.Code).ShouldContain("Quantity");
        report.SetValue(value, "Quantity", JsonNode.Parse("""{"value":17.0,"unit":"/nL","system":"http://unitsofmeasure.org","code":"/nL"}""")!, null).ShouldBeTrue();

        // The analyte's own specimen (Probe ID) is contained in the report too.
        var specimen = report.CreateContained("Specimen", WriterSession.Origin).ShouldNotBeNull();
        report.SetReference(_session.Resolve(report, analyte.Root, "specimen"), specimen).ShouldBeTrue();
        _session.Write(report, specimen.Root, "identifier.value", "BP_000001");

        report.Build().ShouldBeJson("""
            {"resourceType":"DiagnosticReport",
             "contained":[
               {"resourceType":"Observation","id":"1","status":"final","code":{"coding":[{"system":"http://loinc.org","code":"26464-8"}]},
                "valueQuantity":{"value":17.0,"unit":"/nL","system":"http://unitsofmeasure.org","code":"/nL"},"specimen":{"reference":"#2"}},
               {"resourceType":"Specimen","id":"2","identifier":[{"value":"BP_000001"}]}],
             "status":"final",
             "result":[{"reference":"#1"}]}
            """);
        _session.Issues.ShouldBeEmpty();
    }

    private void WriteComponent(FhirTargetWriter writer, string loinc, int millimetres)
    {
        var component = _session.Resolve(writer, writer.Root, "component", createNew: true);

        var value = _session.Resolve(writer, component, "value");
        writer.ElementTypes(value).Select(type => type.Code).ShouldContain("Quantity");
        var quantity = new JsonObject { ["value"] = millimetres, ["unit"] = "mm[Hg]", ["system"] = "http://unitsofmeasure.org", ["code"] = "mm[Hg]" };
        writer.SetValue(value, "Quantity", quantity, null).ShouldBeTrue();

        var fhirRoot = _session.Resolve(writer, component, string.Empty);
        _session.Write(writer, fhirRoot, "code.coding.code", loinc);
    }
}
