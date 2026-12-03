// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>The v0.1 vertical slices load from the vendored files: blood pressure (openFHIR port) and the KDS Laborbericht lab case.</summary>
public class VendoredLoadSetTests
{
    private const string LabResult = "OBSERVATION.laboratory_test_result.v1";
    private const string LabContext = "KDS_laborbericht.context";

    [Fact]
    public void GivenPortedBloodPressureSet_WhenLoadingTheDirectory_ThenTheContextResolvesByTemplateIdFromTheCompositionModel()
    {
        var result = FhirConnectRepository.LoadDirectory(RepoRoot.Combine("vendor/openfhir-fixtures/ported/blood_pressure"));

        result.Issues.ShouldBeEmpty();
        var repository = result.Repository;
        repository.TryGetContext("Blood Pressure", out var context).ShouldBeTrue();
        repository.FindRootContextsByTemplateId("Blood Pressure").ShouldBe([context]);
        repository.TryGetRootContextByTemplateId("Blood Pressure", out var byTemplate, out var ambiguity).ShouldBeTrue();
        (byTemplate, ambiguity).ShouldBe((context, null));
        context.Start.Name.ShouldBe("openEHR-EHR-COMPOSITION.blood_pressure.v0");
        context.Start.Spec.OpenEhrArchetype.ShouldBe("openEHR-EHR-COMPOSITION.blood_pressure.v0");
    }

    [Fact]
    public void GivenPortedBloodPressureSet_WhenLoading_ThenEverySlotIncludingInsideReferencesResolves()
    {
        var context = FhirConnectRepository.LoadDirectory(RepoRoot.Combine("vendor/openfhir-fixtures/ported/blood_pressure")).Repository.Contexts["Blood Pressure"];

        var slots = context.Models.Values.SelectMany(model => All(model.Mappings)).Where(m => m.SlotArchetype is not null).ToList();

        slots.Select(m => (m.Name, m.SlotArchetype)).ShouldBe([("bpSlot", "OBSERVATION.blood_pressure.v2")]);
        context.TryResolveSlotArchetype(slots[0].SlotArchetype!, out var observation).ShouldBeTrue();
        observation.Spec.OpenEhrArchetype.ShouldBe("openEHR-EHR-OBSERVATION.blood_pressure.v2");
    }

    [Fact]
    public void GivenPortedBloodPressureSet_WhenLoading_ThenSystolicAndDiastolicHaveTheirConditionsAndFollowedBy()
    {
        var observation = FhirConnectRepository.LoadDirectory(RepoRoot.Combine("vendor/openfhir-fixtures/ported/blood_pressure"))
            .Repository.Contexts["Blood Pressure"].Models["OBSERVATION.blood_pressure.v2"];

        foreach (var (name, code) in new[] { ("systolic", "8480-6"), ("diastolic", "8462-4") })
        {
            var mapping = observation.Mappings.Single(m => m.Name == name);
            var condition = mapping.FhirCondition.ShouldNotBeNull();
            (condition.TargetRoot, condition.Operator).ShouldBe(("$resource.component", ConditionOperator.OneOf));
            condition.TargetAttributes.ShouldBe(["code.coding.code"]);
            condition.Criteria.ShouldBe([code]);
            mapping.FollowedBy.Select(m => m.Name).ShouldBe(["value", "loincCode"]);
            mapping.FollowedBy[1].Manual.ShouldHaveSingleItem().Fhir.ShouldBe([new ManualEntry("code.coding.code", code)]);
        }
    }

    [Fact]
    public void GivenPortedKdsLaborbericht_WhenLoadingTheDirectory_ThenTheContextResolvesByTemplateIdWithItsExtensions()
    {
        var result = FhirConnectRepository.LoadDirectory(RepoRoot.Combine("vendor/fhirconnect-mapping-lib/ported/kds-laborbericht"));

        result.HasFatal.ShouldBeFalse(string.Join("\n", result.Issues));
        result.Repository.TryGetRootContextByTemplateId("KDS_Laborbericht", out var context, out _).ShouldBeTrue();
        context.Name.ShouldBe(LabContext);
        context.Start.Name.ShouldBe(LabResult);
        context.Models[LabResult].AppliedExtensions.ShouldBe(["KDS_laborbericht"]);
        context.Models["COMPOSITION.report_result.v1.DiagnosticReport"].AppliedExtensions.ShouldBe(["KDS_composition.DiagnosticReport"]);
        context.Models["CLUSTER.specimen.v1"].AppliedExtensions.ShouldBeEmpty();
    }

    [Fact]
    public void GivenPortedKdsLaborbericht_WhenLoading_ThenTheLabResultModelHasTheKdsAddAppendAndOverwriteMerged()
    {
        var lab = LoadLab().Models[LabResult];
        var top = lab.Mappings.Select(m => m.Name).ToList();

        top.ShouldBe([
            "healthCareFacility", "participations", "composer", "performer", "otherParticipants", "effectivePeriod",
            "effectiveDateTime", "issued", "eventParent", "eventTime", "compositionMapping", "metaURL",
        ]);
        var composition = lab.Mappings[^2];
        (composition.SlotArchetype, composition.Extension, composition.Location.File).ShouldBe(
            ("COMPOSITION.report_result.v1.DiagnosticReport", null, "KDS_laborbericht.yml"));

        var eventParent = lab.Mappings.Single(m => m.Name == "eventParent");
        eventParent.FollowedBy.Select(m => m.Name).ShouldBe(["eventTime", "categoryLoinc", "code", "status", "conclusion", "issued", "specimen", "basedOn", "result"]);

        var result = eventParent.FollowedBy[^1];
        result.Location.File.ShouldBe("KDS_laborbericht.yml");
        var reference = result.FollowedBy.ShouldHaveSingleItem().Reference.ShouldNotBeNull();
        reference.ResourceType.ShouldBe("Observation");
        reference.Mappings.ShouldHaveSingleItem().SlotArchetype.ShouldBe("CLUSTER.laboratory_test_analyte.v1");

        var status = eventParent.FollowedBy[3];
        (status.Name, status.With.Fhir, status.With.OpenEhr, status.Manual.Count, status.Location.File).ShouldBe(
            ("status", "$resource.status", "$composition/context/other_context[at0001]/items[at0005]", 0, "KDS_laborbericht.yml"));
    }

    [Fact]
    public void GivenPortedKdsLaborbericht_WhenLoading_ThenEverySlotResolves()
    {
        var context = LoadLab();

        var slots = context.Models.Values.SelectMany(model => All(model.Mappings)).Select(m => m.SlotArchetype).OfType<string>().ToHashSet();

        slots.ShouldBe(
            ["CLUSTER.laboratory_test_analyte.v1", "CLUSTER.specimen.v1", "CLUSTER.case_identification.v0", "COMPOSITION.report_result.v1.DiagnosticReport"],
            ignoreOrder: true);
        foreach (var slot in slots)
        {
            context.TryResolveSlotArchetype(slot, out var model).ShouldBeTrue(slot);
            model.Name.ShouldBe(slot);
        }
    }

    [Fact]
    public void GivenUnmodifiedVendoredKdsLaborbericht_WhenLoading_ThenTheContextIsRejectedBecauseItsModelsUseLink()
    {
        string[] files =
        [
            "projects/org.highmed/KDS/laborbericht/KDS_composition.yml",
            "projects/org.highmed/KDS/laborbericht/KDS_laborbericht.context.yaml",
            "projects/org.highmed/KDS/laborbericht/KDS_laborbericht.yml",
            "model/cluster/org.openehr/case_identification.v0.yml",
            "model/cluster/org.openehr/laboratory_test_analyte.v1.yml",
            "model/cluster/org.openehr/specimen.v1.yml",
            "model/composition/org.openehr/report_result.v1.DiagnosticReport.yml",
            "model/observation/org.openehr/laboratory_test_result.v1.yml",
        ];
        var sources = files.Select(file => new FhirConnectSource(file, File.ReadAllText(RepoRoot.Combine("vendor/fhirconnect-mapping-lib/" + file))));

        var result = FhirConnectRepository.Load(sources);

        result.Repository.Contexts.ShouldBeEmpty();
        var fatals = result.Issues.Where(i => i.Severity == FhirConnectIssueSeverity.Fatal).ToList();
        fatals.Select(i => i.Code).Distinct().ShouldBe([FhirConnectIssueCodes.UnsupportedFeature, FhirConnectIssueCodes.DependencyRejected], ignoreOrder: true);
        fatals.Where(i => i.Code == FhirConnectIssueCodes.UnsupportedFeature).Select(i => i.FeatureId).Distinct().ShouldBe([FhirConnectFeatures.Link]);
        fatals.Where(i => i.Code == FhirConnectIssueCodes.DependencyRejected).Select(i => (i.File, i.Pointer)).ShouldBe(
        [
            ("projects/org.highmed/KDS/laborbericht/KDS_laborbericht.context.yaml", "/context/archetypes/0"),
            ("projects/org.highmed/KDS/laborbericht/KDS_laborbericht.context.yaml", "/context/archetypes/2"),
            ("projects/org.highmed/KDS/laborbericht/KDS_laborbericht.context.yaml", "/context/archetypes/3"),
            ("projects/org.highmed/KDS/laborbericht/KDS_laborbericht.context.yaml", "/context/extensions/1"),
        ]);
    }

    private static ResolvedContext LoadLab() =>
        FhirConnectRepository.LoadDirectory(RepoRoot.Combine("vendor/fhirconnect-mapping-lib/ported/kds-laborbericht")).Repository.Contexts[LabContext];

    private static IEnumerable<Mapping> All(IEnumerable<Mapping> mappings) =>
        mappings.SelectMany(m => All(m.FollowedBy).Concat(All(m.Reference?.Mappings ?? [])).Prepend(m));
}
