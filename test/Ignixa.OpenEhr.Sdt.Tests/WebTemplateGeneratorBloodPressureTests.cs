// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// The web template of the openFHIR blood pressure template, checked against its OPT and the shape of the Simplified
/// Formats 4.1 example (which is generated from an older blood pressure template with a single event).
/// </summary>
public class WebTemplateGeneratorBloodPressureTests
{
    private const string Observation = "/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]";
    private const string AnyEvent = Observation + "/data[at0001]/events[at0006]";

    private static readonly Lazy<WebTemplate> Template = new(() => WebTemplateTrees.Generate(OptFixtures.BloodPressure));

    private static WebTemplateNode Tree => Template.Value.Tree;

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenTheTopLevelHasTheTemplateIdAndLanguage()
    {
        Template.Value.TemplateId.ShouldBe("Blood Pressure");
        Template.Value.DefaultLanguage.ShouldBe("en");
        Template.Value.Languages.ShouldBe(["en"]);
        Template.Value.Source.ShouldBeSameAs(OptFixtures.Load(OptFixtures.BloodPressure));
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenTheRootIsNamedAfterTheTemplateAndHasTheArchetypeIdAsNodeId()
    {
        Tree.Id.ShouldBe("blood_pressure");
        Tree.Name.ShouldBe("Blood Pressure");
        Tree.LocalizedName.ShouldBe("Blood Pressure");
        Tree.LocalizedNames.ShouldBe(new Dictionary<string, string> { ["en"] = "Blood Pressure" });
        Tree.RmType.ShouldBe("COMPOSITION");
        Tree.NodeId.ShouldBe("openEHR-EHR-COMPOSITION.blood_pressure.v0");
        (Tree.Min, Tree.Max).ShouldBe((1, 1));
        Tree.AqlPath.ShouldBe(string.Empty);
        Tree.InContext.ShouldBeFalse();
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenTheCompositionChildrenAreTheTemplateOnesInOrderThenLanguageTerritoryComposer()
    {
        Tree.ChildIds().ShouldBe(["category", "context", "blood_pressure", "language", "territory", "composer"]);
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenCategoryIsAnUnnamedContextNodeWithTheOpenEhrCode()
    {
        var category = Tree.At("category");

        category.Name.ShouldBeNull();
        category.LocalizedName.ShouldBeNull();
        category.NodeId.ShouldBe(string.Empty);
        category.RmType.ShouldBe("DV_CODED_TEXT");
        (category.Min, category.Max).ShouldBe((1, 1));
        category.AqlPath.ShouldBe("/category");
        category.InContext.ShouldBeTrue();
        category.InputsJson().ShouldBe("[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":[{\"value\":\"433\"}],\"terminology\":\"openehr\"}]");
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenContextHasSyntheticStartTimeAndSettingInContext()
    {
        var context = Tree.At("context");

        context.Name.ShouldBeNull();
        context.NodeId.ShouldBe(string.Empty);
        context.RmType.ShouldBe("EVENT_CONTEXT");
        (context.Min, context.Max).ShouldBe((1, 1));
        context.AqlPath.ShouldBe("/context");
        context.InContext.ShouldBeFalse();
        context.ChildIds().ShouldBe(["start_time", "setting"]);

        var startTime = context.At("start_time");
        startTime.Name.ShouldBe("Start_time");
        startTime.LocalizedName.ShouldBeNull();
        startTime.NodeId.ShouldBeNull();
        startTime.RmType.ShouldBe("DV_DATE_TIME");
        (startTime.Min, startTime.Max).ShouldBe((1, 1));
        startTime.AqlPath.ShouldBe("/context/start_time");
        startTime.InContext.ShouldBeTrue();
        startTime.InputsJson().ShouldBe("[{\"type\":\"DATETIME\"}]");

        var setting = context.At("setting");
        setting.Name.ShouldBe("Setting");
        setting.RmType.ShouldBe("DV_CODED_TEXT");
        setting.AqlPath.ShouldBe("/context/setting");
        setting.InContext.ShouldBeTrue();
        setting.InputsJson().ShouldBe("[{\"suffix\":\"code\",\"type\":\"TEXT\"},{\"suffix\":\"value\",\"type\":\"TEXT\"}]");
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenCompositionLanguageTerritoryAndComposerAreSyntheticContextNodes()
    {
        var language = Tree.At("language");
        language.Name.ShouldBe("Language");
        language.RmType.ShouldBe("CODE_PHRASE");
        language.NodeId.ShouldBeNull();
        (language.Min, language.Max).ShouldBe((1, 1));
        language.AqlPath.ShouldBe("/language");
        language.InContext.ShouldBeTrue();
        language.Inputs.ShouldBeEmpty();

        Tree.At("territory").AqlPath.ShouldBe("/territory");
        Tree.At("territory").InContext.ShouldBeTrue();

        var composer = Tree.At("composer");
        composer.RmType.ShouldBe("PARTY_PROXY");
        composer.InContext.ShouldBeTrue();
        composer.InputsJson().ShouldBe(
            "[{\"suffix\":\"id\",\"type\":\"TEXT\"},{\"suffix\":\"id_scheme\",\"type\":\"TEXT\"},"
            + "{\"suffix\":\"id_namespace\",\"type\":\"TEXT\"},{\"suffix\":\"name\",\"type\":\"TEXT\"}]");
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenTheObservationCarriesItsTermsAndBinding()
    {
        var observation = Tree.At("blood_pressure");

        observation.Name.ShouldBe("Blood pressure");
        observation.LocalizedName.ShouldBe("Blood pressure");
        observation.RmType.ShouldBe("OBSERVATION");
        observation.NodeId.ShouldBe("openEHR-EHR-OBSERVATION.blood_pressure.v2");
        (observation.Min, observation.Max).ShouldBe((0, 1));
        observation.AqlPath.ShouldBe(Observation);
        observation.LocalizedNames.ShouldBe(new Dictionary<string, string> { ["en"] = "Blood pressure" });
        observation.LocalizedDescriptions["en"].ShouldStartWith("The local measurement of arterial blood pressure");
        observation.Annotations.ShouldBe(new Dictionary<string, string>
        {
            ["comment"] = "Most commonly, use of the term 'blood pressure' refers to measurement of brachial artery pressure in the upper arm.",
        });
        observation.TermBindings.Keys.ShouldBe(["SNOMED-CT"]);
        observation.TermBindings["SNOMED-CT"].ShouldBe(new WebTemplateTermBinding("[SNOMED-CT(2003)::364090009]", "SNOMED-CT"));
    }

    [Fact]
    public void GivenBloodPressureWithTwoEvents_WhenGenerated_ThenBothEventsAreKeptBeforeTheProtocolAndTheEntryContext()
    {
        Tree.At("blood_pressure").ChildIds().ShouldBe(
        [
            "any_event", "a24_hour_average", "cuff_size", "location_of_measurement", "method", "mean_arterial_pressure_formula",
            "systolic_pressure_formula", "diastolic_pressure_formula", "diastolic_endpoint", "language", "encoding", "subject",
        ]);
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenAnyEventHoldsDataThenStateThenItsTime()
    {
        var anyEvent = Tree.At("blood_pressure", "any_event");

        anyEvent.Name.ShouldBe("Any event");
        anyEvent.RmType.ShouldBe("EVENT");
        anyEvent.NodeId.ShouldBe("at0006");
        (anyEvent.Min, anyEvent.Max).ShouldBe((0, -1));
        anyEvent.AqlPath.ShouldBe(AnyEvent);
        anyEvent.RouteAttributes().ShouldBe(["data", "events"]);
        anyEvent.ChildIds().ShouldBe(
        [
            "systolic", "diastolic", "mean_arterial_pressure", "pulse_pressure", "clinical_interpretation", "comment",
            "position", "confounding_factors", "sleep_status", "tilt", "time",
        ]);
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenSystolicIsTheCollapsedElementWithItsQuantityInputs()
    {
        var systolic = Tree.At("blood_pressure", "any_event", "systolic");

        systolic.Name.ShouldBe("Systolic");
        systolic.LocalizedName.ShouldBe("Systolic");
        systolic.RmType.ShouldBe("DV_QUANTITY");
        systolic.NodeId.ShouldBe("at0004");
        (systolic.Min, systolic.Max).ShouldBe((0, 1));
        systolic.AqlPath.ShouldBe(AnyEvent + "/data[at0003]/items[at0004]/value");
        systolic.LocalizedDescriptions["en"].ShouldStartWith("Peak systemic arterial blood pressure");
        systolic.TermBindings["SNOMED-CT"].ShouldBe(new WebTemplateTermBinding("[SNOMED-CT(2003)::271649006]", "SNOMED-CT"));
        systolic.InputsJson().ShouldBe(
            """[{"suffix":"magnitude","type":"DECIMAL","validation":{"range":{"minOp":">=","min":0.0,"maxOp":"<","max":1000.0},"precision":{"minOp":">=","min":0,"maxOp":"<=","max":0}}},{"suffix":"unit","type":"CODED_TEXT","list":[{"value":"mm[Hg]","label":"mm[Hg]","localizedLabels":{"en":"mmHg"},"validation":{"range":{"minOp":">=","min":0.0,"maxOp":"<","max":1000.0},"precision":{"minOp":">=","min":0,"maxOp":"<=","max":0}}}]}]""");
        systolic.Kind.ShouldBe(WebTemplateNodeKind.ElementValue);
        systolic.RouteAttributes().ShouldBe(["data", "items", "value"]);
        systolic.ValueBranches.Select(branch => branch.RmType).ShouldBe(["DV_QUANTITY"]);
        systolic.InContext.ShouldBeFalse();
        systolic.DependsOn.ShouldBeEmpty();
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenStateElementsDependOnTheEventData()
    {
        var position = Tree.At("blood_pressure", "any_event", "position");

        position.AqlPath.ShouldBe(AnyEvent + "/state[at0007]/items[at0008]/value");
        position.DependsOn.ShouldBe(["systolic", "diastolic", "mean_arterial_pressure", "pulse_pressure", "clinical_interpretation", "comment"]);
        Tree.At("blood_pressure", "any_event", "tilt").DependsOn.ShouldBe(position.DependsOn);
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenProtocolElementsDependOnBothEvents()
    {
        var method = Tree.At("blood_pressure", "method");

        method.AqlPath.ShouldBe(Observation + "/protocol[at0011]/items[at1035]/value");
        method.DependsOn.ShouldBe(["any_event", "a24_hour_average"]);
        Tree.At("blood_pressure", "language").DependsOn.ShouldBeEmpty();
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenTheEventTimeIsASyntheticContextNode()
    {
        var time = Tree.At("blood_pressure", "any_event", "time");

        time.Name.ShouldBe("Time");
        time.RmType.ShouldBe("DV_DATE_TIME");
        time.NodeId.ShouldBeNull();
        (time.Min, time.Max).ShouldBe((1, 1));
        time.AqlPath.ShouldBe(AnyEvent + "/time");
        time.InContext.ShouldBeTrue();
        time.Kind.ShouldBe(WebTemplateNodeKind.SyntheticAttribute);
        time.DependsOn.ShouldBeEmpty();
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenTheIntervalEventKeepsItsConstrainedMathFunctionAndWidth()
    {
        var average = Tree.At("blood_pressure", "a24_hour_average");

        average.Name.ShouldBe("24 hour average");
        average.RmType.ShouldBe("INTERVAL_EVENT");
        (average.Min, average.Max).ShouldBe((0, 1));
        average.ChildIds().ShouldBe(
        [
            "math_function", "width", "systolic", "diastolic", "mean_arterial_pressure", "pulse_pressure", "clinical_interpretation",
            "comment", "position", "confounding_factors", "sleep_status", "tilt", "time",
        ]);

        var mathFunction = average.At("math_function");
        mathFunction.Name.ShouldBeNull();
        mathFunction.NodeId.ShouldBe(string.Empty);
        mathFunction.AqlPath.ShouldBe(Observation + "/data[at0001]/events[at1042]/math_function");
        mathFunction.InContext.ShouldBeFalse();
        mathFunction.InputsJson().ShouldBe("[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":[{\"value\":\"146\"}],\"terminology\":\"openehr\"}]");
        average.At("width").RmType.ShouldBe("DV_DURATION");
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenLocationOfMeasurementMergesCodedTextAndText()
    {
        var location = Tree.At("blood_pressure", "location_of_measurement");

        location.RmType.ShouldBe("DV_CODED_TEXT");
        location.NodeId.ShouldBe("at0014");
        location.AqlPath.ShouldBe(Observation + "/protocol[at0011]/items[at0014]/value");
        location.Inputs.Select(input => input.Suffix).ShouldBe(["code", "other"]);
        location.Inputs[0].ListOpen.ShouldBeTrue();
        location.Inputs[0].List.Count.ShouldBe(12);
        location.Kind.ShouldBe(WebTemplateNodeKind.ElementValue);
        location.ValueBranches.Select(branch => branch.RmType).ShouldBe(["DV_CODED_TEXT", "DV_TEXT"]);
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenTheEntryContextIsSyntheticLanguageEncodingAndSubject()
    {
        var observation = Tree.At("blood_pressure");

        foreach (var (id, rmType) in new[] { ("language", "CODE_PHRASE"), ("encoding", "CODE_PHRASE"), ("subject", "PARTY_PROXY") })
        {
            var node = observation.At(id);
            node.RmType.ShouldBe(rmType);
            (node.Min, node.Max).ShouldBe((1, 1));
            node.AqlPath.ShouldBe(Observation + "/" + id);
            node.InContext.ShouldBeTrue();
            node.NodeId.ShouldBeNull();
        }

        observation.At("subject").Inputs.Select(input => input.Suffix).ShouldBe(["id", "id_scheme", "id_namespace", "name"]);
    }

    [Fact]
    public void GivenBloodPressure_WhenGenerated_ThenOnlyTheUndecomposedWidthRangeIsWarned()
    {
        // The interval event's width is constrained to PT24H..PT24H; a duration range is not split over the duration fields.
        Template.Value.Warnings().ShouldBe(["unrepresented-constraint@" + Observation + "/data[at0001]/events[at1042]/width/value"]);
    }
}
