// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// Target resolution of the FHIR → openEHR direction (design §2, DECISION D3): template nodes resolve through the OPT,
/// RM leaves the OPT does not constrain through the RM, construction-context fields to the context, and a target absent
/// from both is a value-free issue, never an exception.
/// </summary>
public class OpenEhrTargetTests
{
    [Theory]
    [InlineData(PlanTemplate.Observation, "OBSERVATION")]
    [InlineData(PlanTemplate.History, "HISTORY")]
    [InlineData(PlanTemplate.Event, "POINT_EVENT")]
    [InlineData(PlanTemplate.Reading, "ELEMENT")]
    [InlineData(PlanTemplate.Analyte, "CLUSTER")]
    [InlineData(PlanTemplate.AnalyteComment, "ELEMENT")]
    [InlineData(PlanTemplate.ContextNote, "ELEMENT")]
    public void GivenTemplateNodePath_WhenResolved_ThenItIsTheNodeFindByPathSelects(string path, string rmType)
    {
        var target = Resolve(path).Target.ShouldNotBeNull();

        target.Kind.ShouldBe(OpenEhrTargetKind.Occurrence);
        target.RmTypeName.ShouldBe(rmType);
        target.Constraint.ShouldBeSameAs(PlanTemplate.Template.FindByPath(path).ShouldHaveSingleItem());
    }

    [Fact]
    public void GivenRoot_WhenResolved_ThenItIsTheCompositionOccurrence()
    {
        var target = Resolve("/").Target.ShouldNotBeNull();

        target.Kind.ShouldBe(OpenEhrTargetKind.Occurrence);
        target.RmTypeName.ShouldBe("COMPOSITION");
        target.ArchetypeId.ShouldBe(PlanTemplate.CompositionArchetype);
    }

    [Fact]
    public void GivenFilledSlot_WhenResolved_ThenTheTargetCarriesTheFilledArchetype()
    {
        var target = Resolve(PlanTemplate.Analyte).Target.ShouldNotBeNull();

        target.ArchetypeId.ShouldBe(PlanTemplate.AnalyteArchetype);
        Resolve(PlanTemplate.Reading).Target.ShouldNotBeNull().ArchetypeId.ShouldBeNull();
    }

    [Theory]
    [InlineData(PlanTemplate.Event + "/time", "DV_DATE_TIME")]
    [InlineData(PlanTemplate.History + "/origin", "DV_DATE_TIME")]
    public void GivenRmLeafTheTemplateDoesNotConstrain_WhenResolved_ThenItResolvesThroughTheRm(string path, string rmType)
    {
        PlanTemplate.Template.FindByPath(path).ShouldBeEmpty();

        var target = Resolve(path).Target.ShouldNotBeNull();

        target.Kind.ShouldBe(OpenEhrTargetKind.Leaf);
        target.RmTypeName.ShouldBe(rmType);
    }

    [Fact]
    public void GivenElementValue_WhenResolved_ThenItIsALeafOfTheTemplateAlternatives()
    {
        var target = Resolve(PlanTemplate.Reading + "/value").Target.ShouldNotBeNull();

        target.Kind.ShouldBe(OpenEhrTargetKind.Leaf);
        target.RmTypeName.ShouldBe("DATA_VALUE");
    }

    [Theory]
    [InlineData("/composer", "Composer")]
    [InlineData("/language", "Language")]
    [InlineData("/territory", "Territory")]
    [InlineData("/category", "Category")]
    [InlineData("/context/start_time", "StartTime")]
    [InlineData("/context/setting", "Setting")]
    [InlineData("/context/health_care_facility", "HealthCareFacility")]
    public void GivenConstructionContextField_WhenResolved_ThenItIsManaged(string path, string field)
    {
        var target = Resolve(path).Target.ShouldNotBeNull();

        target.Kind.ShouldBe(OpenEhrTargetKind.Managed);
        target.Managed.ShouldBe(Enum.Parse<ManagedContextField>(field));
    }

    [Theory]
    [InlineData(PlanTemplate.Event + "/data[at0003]/items[at0073]")]
    [InlineData("/perfomer")]
    [InlineData("/content[openEHR-EHR-OBSERVATION.unknown.v1]")]
    [InlineData(PlanTemplate.Observation + "/protocol[at0011]")]
    [InlineData(PlanTemplate.Taken + "/value/no_such_member")]
    public void GivenTargetAbsentFromTemplateAndRm_WhenResolved_ThenUnresolvedPathWithoutTarget(string path)
    {
        var resolution = Resolve(path);

        resolution.Target.ShouldBeNull();
        resolution.Code.ShouldBe(FhirConnectIssueCodes.UnresolvedPath);
        resolution.Message.ShouldNotBeNullOrWhiteSpace();
        resolution.Message.ShouldNotContain("at0073");
        resolution.Message.ShouldNotContain("perfomer");
    }

    [Theory]
    [InlineData(PlanTemplate.UnfilledSlot, FhirConnectIssueCodes.UnsupportedConstruct)]
    [InlineData(PlanTemplate.UnfilledSlot + "/items[at0001]", FhirConnectIssueCodes.UnsupportedConstruct)]
    [InlineData("/context/end_time", FhirConnectIssueCodes.UnsupportedConstruct)]
    [InlineData("/context/participations", FhirConnectIssueCodes.UnsupportedConstruct)]
    [InlineData(PlanTemplate.Observation + "/subject", FhirConnectIssueCodes.UnsupportedConstruct)]
    [InlineData(PlanTemplate.Reading + "/name", FhirConnectIssueCodes.UnsupportedConstruct)]
    [InlineData("/composer/name", FhirConnectIssueCodes.UnsupportedConstruct)]
    [InlineData(PlanTemplate.Event + "/data[at0003]/items[at0004,'Reading']", FhirConnectIssueCodes.UnsupportedConstruct)]
    [InlineData(PlanTemplate.Event + "/data[at0003]/items[at0004][1]", FhirConnectIssueCodes.UnsupportedConstruct)]
    [InlineData(PlanTemplate.Reading + "/value/magnitude", FhirConnectIssueCodes.UnsupportedConstruct)]
    [InlineData(PlanTemplate.Taken + "/value/value", FhirConnectIssueCodes.UnsupportedConstruct)]
    [InlineData(PlanTemplate.Taken + "/null_flavour/defining_code", FhirConnectIssueCodes.NullFlavour)]
    public void GivenRealTargetConstructionCannotWrite_WhenResolved_ThenPositionedIssueWithoutTarget(string path, string code)
    {
        var resolution = Resolve(path);

        resolution.Target.ShouldBeNull();
        resolution.Code.ShouldBe(code);
    }

    [Fact]
    public void GivenRelativeOrParentStepPath_WhenResolved_ThenUnresolvedPath()
    {
        Resolve("content").Code.ShouldBe(FhirConnectIssueCodes.UnresolvedPath);
        Resolve(PlanTemplate.Reading + "/..").Code.ShouldBe(FhirConnectIssueCodes.UnresolvedPath);
    }

    [Fact]
    public void GivenRepeatableAndSingletonSteps_WhenResolved_ThenRepetitionFollowsTheTemplate()
    {
        var target = Resolve(PlanTemplate.AnalyteComment).Target.ShouldNotBeNull();

        // content (0..1), data, events (0..*), data, items[analyte] (0..*), items[at0003] (0..*)
        target.Steps.Select(step => step.Repeatable).ShouldBe([false, false, true, false, true, true]);
        Resolve(PlanTemplate.Reading).Target.ShouldNotBeNull().Steps[^1].Repeatable.ShouldBeFalse();
    }

    [Theory]
    [InlineData("/composer", "Managed", null)]
    [InlineData("/context/start_time", "Managed", null)]
    [InlineData("/context/health_care_facility", "Managed", null)]
    [InlineData(KdsEvent + "/time", "Leaf", null)]
    [InlineData("/context/other_context[at0001]/items[at0005]", "Occurrence", null)]
    [InlineData(KdsEvent + "/data[at0003]/items[openEHR-EHR-CLUSTER.laboratory_test_analyte.v1]", "Occurrence", null)]
    [InlineData(KdsEvent + "/data[at0003]/items[at0073]", null, FhirConnectIssueCodes.UnresolvedPath)]
    [InlineData("/perfomer", null, FhirConnectIssueCodes.UnresolvedPath)]
    public void GivenKdsTemplate_WhenDesignTargetsAreResolved_ThenEachFollowsD3(string path, string? kind, string? code)
    {
        var resolution = OpenEhrTarget.Resolve(KdsTemplate.Value, ArchetypePath.Parse(path).Path!);

        resolution.Target?.Kind.ShouldBe(Enum.Parse<OpenEhrTargetKind>(kind!));
        resolution.Code.ShouldBe(code);
        (resolution.Target is null).ShouldBe(kind is null);
    }

    [Theory]
    [InlineData("/context/start_time", "Managed", null)]
    [InlineData("/context/health_care_facility", "Managed", null)]
    [InlineData("/context/other_context", null, FhirConnectIssueCodes.UnsupportedConstruct)]
    [InlineData("/context/end_time", null, FhirConnectIssueCodes.UnsupportedConstruct)]
    [InlineData("/context", null, FhirConnectIssueCodes.UnsupportedConstruct)]
    public void GivenTemplateWithoutContext_WhenContextFieldsAreResolved_ThenOnlyManagedFieldsResolveThroughTheRm(string path, string? kind, string? code)
    {
        var resolution = OpenEhrTarget.Resolve(MinimalTemplate.Value, ArchetypePath.Parse(path).Path!);

        resolution.Target?.Kind.ShouldBe(Enum.Parse<OpenEhrTargetKind>(kind!));
        resolution.Code.ShouldBe(code);
        (resolution.Target is null).ShouldBe(kind is null);
    }

    private const string KdsEvent = "/content[openEHR-EHR-OBSERVATION.laboratory_test_result.v1]/data[at0001]/events[at0002]";

    private static readonly Lazy<OperationalTemplate> KdsTemplate = new(() => EngineFixtures.Template(EngineFixtures.KdsOpt));

    // A CNF template whose COMPOSITION declares no context: its context fields resolve through the RM only.
    private static readonly Lazy<OperationalTemplate> MinimalTemplate =
        new(() => EngineFixtures.Template("vendor/openehr-cnf-templates/valid_templates/minimal/minimal_observation.opt"));

    private static OpenEhrTargetResolution Resolve(string path) =>
        OpenEhrTarget.Resolve(PlanTemplate.Template, ArchetypePath.Parse(path).Path!);
}
