// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// A smoke run of the vendored blood pressure mappings and OPT over a self-authored R4 Observation: no exception, the
/// R5 result rule holds, and the mapped pressures land in one event. A full quantity's unit display and system are
/// DV_QUANTITY members the OPT does not declare, so they are dropped before staging with Lossy issues (DECISION
/// p11-value-projection). The full round trip is task 11.10.
/// </summary>
public class ToOpenEhrSmokeTests
{
    private const string Observation = """
        {"resourceType":"Observation","id":"bp","status":"final","code":{"text":"Blood pressure"},"effectiveDateTime":"2024-05-01T09:30:00+02:00",
         "component":[
           {"code":{"coding":[{"system":"http://loinc.org","code":"8480-6"}]},"valueQuantity":{"value":125,"code":"mm[Hg]"}},
           {"code":{"coding":[{"system":"http://loinc.org","code":"8462-4"}]},"valueQuantity":{"value":85,"code":"mm[Hg]"}}]}
        """;

    private const string Event = "/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at0006]";

    private static double[] Magnitudes(Composition composition, string item) =>
        [.. PathReader.Select(composition, ArchetypePath.Parse(Event + "/data[at0003]/" + item + "/value").Path!).Select(selection => selection.Node).OfType<DvQuantity>().Select(quantity => quantity.Magnitude)];

    [Fact]
    public void GivenTheVendoredKdsAggregateBundle_WhenConverted_ThenItsMixedSubjectsAreRejectedPositionedAndValueFree()
    {
        // DECISION p11-kds-aggregate (F104): the aggregate pair is a named exception to parity; its rejection is pinned.
        var template = EngineFixtures.Template(EngineFixtures.KdsOpt);
        var context = PlanFixture.Context() with { TemplateId = template.TemplateId };
        var bytes = File.ReadAllBytes(RepoRoot.Combine("vendor/openfhir-fixtures/kds/laborbericht/toOpenEHR/input/KDS_Laborbericht_bundle.json"));

        var result = new FhirConnectEngine(EngineFixtures.KdsRepository, null, [template])
            .ToOpenEhr(bytes, Abstractions.FhirVersion.R4, template.TemplateId, context);

        var rejection = result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.InvalidValue && issue.FhirPath == "Bundle.entry").ShouldHaveSingleItem(InboundHarness.Describe(result));
        rejection.Severity.ShouldBe(FhirConnectIssueSeverity.Error);
        rejection.Message.ShouldBe("the resources of the source name more than one subject, so none of them is read");
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.DataType || issue.Code == FhirConnectIssueCodes.UnmappedSource);
        (result.Value is null).ShouldBe(result.Issues.Any(issue => issue.Severity == FhirConnectIssueSeverity.Fatal));
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        (result.Value?.Content ?? []).ShouldBeEmpty();
    }

    [Fact]
    public void GivenTheVendoredBloodPressureMappings_WhenABareObservationIsConverted_ThenTheWalkCompletesWithinTheResultRule()
    {
        var template = EngineFixtures.Template(EngineFixtures.BloodPressureOpt);
        var context = PlanFixture.Context() with { TemplateId = template.TemplateId };

        var result = new FhirConnectEngine(EngineFixtures.BloodPressureRepository, null, [template])
            .ToOpenEhr(InboundHarness.Node(Observation), template.TemplateId, context);

        // The point event survives with both pressures and the Observation's time; the at1042 state constants are
        // reported as an unconstructible INTERVAL_EVENT before staging.
        var composition = InboundHarness.Value(result);
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.FhirSchema || issue.Code == FhirConnectIssueCodes.FhirPath, InboundHarness.Describe(result));
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnsupportedConstruct && issue.OpenEhrPath!.Contains("events[at1042]", StringComparison.Ordinal));
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.TemplateConstraint || issue.Code == FhirConnectIssueCodes.DataType, InboundHarness.Describe(result));
        Magnitudes(composition, "items[at0004]").ShouldBe([125]);
        Magnitudes(composition, "items[at0005]").ShouldBe([85]);
        PathReader.Select(composition, ArchetypePath.Parse(Event + "/time").Path!).Select(selection => selection.Node).OfType<DvDateTime>().Single().Value.ShouldBe("2024-05-01T09:30:00+02:00");
    }

    [Fact]
    public void GivenAFullQuantityWithUnitAndSystem_WhenConvertedWithTheVendoredBloodPressureTemplate_ThenItIsProjectedOntoItsDeclaredMembersWithLossyIssues()
    {
        // DECISION p11-value-projection (a): C-DT carries unit and system into units_display_name and units_system, which
        // the vendored OPT does not declare; both are dropped before staging, each with a positioned Lossy issue.
        var template = EngineFixtures.Template(EngineFixtures.BloodPressureOpt);
        var full = Observation.Replace("\"valueQuantity\":{\"value\":125,\"code\":\"mm[Hg]\"}", "\"valueQuantity\":{\"value\":125,\"unit\":\"mm[Hg]\",\"system\":\"http://unitsofmeasure.org\",\"code\":\"mm[Hg]\"}", StringComparison.Ordinal);

        var result = new FhirConnectEngine(EngineFixtures.BloodPressureRepository, null, [template])
            .ToOpenEhr(InboundHarness.Node(full), template.TemplateId, PlanFixture.Context() with { TemplateId = template.TemplateId });

        var composition = InboundHarness.Value(result);
        Magnitudes(composition, "items[at0004]").ShouldBe([125]);
        Magnitudes(composition, "items[at0005]").ShouldBe([85]);
        var systolic = PathReader.Select(composition, ArchetypePath.Parse(Event + "/data[at0003]/items[at0004]/value").Path!).Select(selection => selection.Node).OfType<DvQuantity>().Single();
        systolic.Units.ShouldBe("mm[Hg]");
        systolic.UnitsSystem.ShouldBeNull();
        systolic.UnitsDisplayName.ShouldBeNull();
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.TemplateConstraint, InboundHarness.Describe(result));
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.UndeclaredMember).Select(issue => issue.OpenEhrPath![(issue.OpenEhrPath!.IndexOf("items[at0004]", StringComparison.Ordinal))..])
            .ShouldBe(["items[at0004]/value/units_system", "items[at0004]/value/units_display_name"], ignoreOrder: true);
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.UndeclaredMember).ShouldAllBe(issue => issue.Severity == FhirConnectIssueSeverity.Warning && issue.MappingName != null);
    }
}
