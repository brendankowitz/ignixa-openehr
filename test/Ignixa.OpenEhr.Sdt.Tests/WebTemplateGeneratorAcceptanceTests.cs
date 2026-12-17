// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// Literal assertions on the generated web templates of the laboratory report, the all-types template, the nested template
/// and the time series template, each read off the OPT XML by hand (ids, RM types, paths, occurrences, inputs, names).
/// The blood pressure and minimal action templates are covered by their own test classes.
/// </summary>
public class WebTemplateGeneratorAcceptanceTests
{
    private const string LabObservation = "/content[openEHR-EHR-OBSERVATION.laboratory_test_result.v1]";
    private const string LabData = LabObservation + "/data[at0001]/events[at0002]/data[at0003]";
    private const string Specimen = LabData + "/items[openEHR-EHR-CLUSTER.specimen.v1]";
    private const string Analyte = LabData + "/items[openEHR-EHR-CLUSTER.laboratory_test_analyte.v1]";

    private const string AllTypesData = "/content[openEHR-EHR-OBSERVATION.test_all_types.v1]/data[at0001]/events[at0002]/data[at0003]/items";
    private const string AllTypesEvaluation = "/content[openEHR-EHR-EVALUATION.test_all_types.v1]/data[at0001]/items";

    private static readonly WebTemplate Lab = WebTemplateTrees.Generate(OptFixtures.KdsLaborbericht);
    private static readonly WebTemplate AllTypes = WebTemplateTrees.Generate(OptFixtures.AllTypes);

    [Fact]
    public void GivenLaboratoryReport_WhenGenerated_ThenTheTemplateAndItsThreeLanguagesAreDescribed()
    {
        Lab.TemplateId.ShouldBe("KDS_Laborbericht");
        Lab.DefaultLanguage.ShouldBe("en");
        Lab.Languages.ShouldBe(["en", "de", "nb"]);
        Lab.Tree.Id.ShouldBe("kds_laborbericht");
        Lab.Tree.RmType.ShouldBe("COMPOSITION");
        Lab.Tree.NodeId.ShouldBe("openEHR-EHR-COMPOSITION.report-result.v1");
        Lab.Tree.ChildIds().ShouldBe(["category", "context", "laborbefund", "language", "territory", "composer"]);
    }

    [Fact]
    public void GivenLaboratoryReport_WhenGenerated_ThenTheObservationIsNamedByTheTemplateAndKeepsTheOriginalNamesPerLanguage()
    {
        var observation = Lab.Tree.At("laborbefund");

        observation.Name.ShouldBe("Laborbefund");
        observation.RmType.ShouldBe("OBSERVATION");
        observation.AqlPath.ShouldBe(LabObservation);
        (observation.Min, observation.Max).ShouldBe((1, 1));
        observation.LocalizedNames.ShouldBe(new Dictionary<string, string> { ["en"] = "Laborbefund" });
        observation.LocalizedDescriptions.Keys.ShouldBe(["en", "de", "nb"]);
        observation.ChildIds().ShouldBe(["any_event", "test_request_details", "language", "encoding", "subject"]);
    }

    [Fact]
    public void GivenLaboratoryReport_WhenGenerated_ThenTheOpenContextSitsUnderTheOptContextAndAFhirValueSetIsATerminology()
    {
        var status = Lab.Tree.At("context", "status");

        status.AqlPath.ShouldBe("/context/other_context[at0001]/items[at0005]/value");
        status.RmType.ShouldBe("DV_CODED_TEXT");
        (status.Min, status.Max).ShouldBe((1, 1));
        status.LocalizedNames.ShouldBe(new Dictionary<string, string> { ["en"] = "Status", ["de"] = "Status", ["nb"] = "Status" });
        status.InputsJson().ShouldBe(
            """[{"suffix":"code","type":"TEXT","terminology":"http://hl7.org/fhir/ValueSet/diagnostic-report-status"},{"suffix":"value","type":"TEXT","terminology":"http://hl7.org/fhir/ValueSet/diagnostic-report-status"}]""");
        Lab.Tree.At("context").ChildIds().ShouldBe(["id", "status", "case_identification", "start_time", "setting"]);
    }

    [Fact]
    public void GivenLaboratoryReport_WhenGenerated_ThenTheOriginalNamesOfNodesBecomeTheirIdsAndPredicatesStayOnNodeIds()
    {
        var specimen = Lab.Tree.At("laborbefund", "any_event", "probenmaterial");
        var analyte = Lab.Tree.At("laborbefund", "any_event", "pro_laboranalyt");

        specimen.AqlPath.ShouldBe(Specimen);
        (specimen.Min, specimen.Max).ShouldBe((0, -1));
        analyte.AqlPath.ShouldBe(Analyte);
        (analyte.Min, analyte.Max).ShouldBe((0, -1));
        Lab.Tree.At("laborbefund", "any_event", "labortest-bezeichnung").AqlPath.ShouldBe(LabData + "/items[at0005]/value");
        analyte.At("ger\u00e4teapplikation").AqlPath.ShouldBe(Analyte + "/items[openEHR-EHR-CLUSTER.device.v1]");
        specimen.At("k\u00f6rperstelle").Name.ShouldBe("K\u00f6rperstelle");
    }

    [Fact]
    public void GivenLaboratoryReport_WhenGenerated_ThenTwoElementsWithTheSameNodeIdAndNameKeepTheirOrderAndGetASuffix()
    {
        var specimen = Lab.Tree.At("laborbefund", "any_event", "probenmaterial");
        var coded = specimen.At("adequacy_for_testing");
        var text = specimen.At("adequacy_for_testing_1");

        coded.AqlPath.ShouldBe(Specimen + "/items[at0041,'Adequacy for testing']/value");
        text.AqlPath.ShouldBe(coded.AqlPath);
        (coded.RmType, text.RmType).ShouldBe(("DV_CODED_TEXT", "DV_TEXT"));
        coded.InputsJson().ShouldBe(
            """[{"suffix":"code","type":"TEXT","terminology":"http://hl7.org/fhir/ValueSet/specimen-status"},{"suffix":"value","type":"TEXT","terminology":"http://hl7.org/fhir/ValueSet/specimen-status"}]""");
        text.InputsJson().ShouldBe("""[{"type":"TEXT"}]""");
    }

    [Fact]
    public void GivenLaboratoryReport_WhenGenerated_ThenAnElementOfThreeValueTypesKeepsOneChoicePerTypeUnderTheElementPath()
    {
        var measurement = Lab.Tree.At("laborbefund", "any_event", "pro_laboranalyt", "messwert");

        measurement.RmType.ShouldBe("ELEMENT");
        measurement.AqlPath.ShouldBe(Analyte + "/items[at0001]");
        (measurement.Min, measurement.Max).ShouldBe((1, -1));
        measurement.ChildIds().ShouldBe(["quantity_value", "coded_text_value", "text_value"]);
        measurement.Children.Select(choice => (choice.RmType, choice.Min, choice.Max, choice.AqlPath)).ShouldBe(
        [
            ("DV_QUANTITY", 0, 1, Analyte + "/items[at0001]/value"),
            ("DV_CODED_TEXT", 0, 1, Analyte + "/items[at0001]/value"),
            ("DV_TEXT", 0, 1, Analyte + "/items[at0001]/value"),
        ]);
        measurement.At("quantity_value").InputsJson().ShouldBe("""[{"suffix":"magnitude","type":"DECIMAL"},{"suffix":"unit","type":"TEXT"}]""");
        measurement.At("quantity_value").LocalizedNames.Keys.ShouldBe(["en"]);
    }

    [Fact]
    public void GivenLaboratoryReport_WhenGenerated_ThenCodedTextOrTextMergesIntoCodedTextWithAnOtherInput()
    {
        var method = Lab.Tree.At("laborbefund", "any_event", "pro_laboranalyt", "test_method");

        method.RmType.ShouldBe("DV_CODED_TEXT");
        method.AqlPath.ShouldBe(Analyte + "/items[at0028]/value");
        method.LocalizedNames.ShouldBe(new Dictionary<string, string> { ["en"] = "Test method", ["de"] = "Testmethode", ["nb"] = "Testmetode" });
        method.InputsJson().ShouldBe("""[{"suffix":"code","type":"TEXT"},{"suffix":"value","type":"TEXT"},{"suffix":"other","type":"TEXT"}]""");
    }

    [Fact]
    public void GivenAllTypes_WhenGenerated_ThenTheCompositionChildrenAreTheEntriesInOrderThenTheSyntheticAttributes()
    {
        AllTypes.TemplateId.ShouldBe("test_all_types.en.v1");
        AllTypes.Tree.ChildIds().ShouldBe(["category", "context", "test_all_types", "test_all_types_1", "test_all_types_2", "language", "territory", "composer"]);
        AllTypes.Tree.Children.Select(node => node.RmType).ShouldBe(
            ["DV_CODED_TEXT", "EVENT_CONTEXT", "OBSERVATION", "EVALUATION", "SECTION", "CODE_PHRASE", "CODE_PHRASE", "PARTY_PROXY"]);
        AllTypes.Tree.Children.Select(node => node.NodeId).ShouldBe(
        [
            string.Empty, string.Empty, "openEHR-EHR-OBSERVATION.test_all_types.v1", "openEHR-EHR-EVALUATION.test_all_types.v1",
            "openEHR-EHR-SECTION.test_all_types.v1", null, null, null,
        ]);
    }

    [Fact]
    public void GivenAllTypes_WhenGenerated_ThenTheObservationElementsCarryTheirValueTypesAndInputs()
    {
        var observation = AllTypes.Tree.At("test_all_types");

        observation.ChildIds().ShouldBe(
        [
            "text", "coded_text", "coded_text_terminology", "quantity", "count", "date", "datetime", "datetime_any", "time", "ordinal", "boolean",
            "duration_any", "multimedia_any", "parsable_any", "identifier", "proportion_any", "time_1", "language", "encoding", "subject",
        ]);
        observation.Children.Take(16).Select(node => node.RmType).ShouldBe(
        [
            "DV_TEXT", "DV_CODED_TEXT", "DV_CODED_TEXT", "DV_QUANTITY", "DV_COUNT", "DV_DATE", "DV_DATE_TIME", "DV_DATE_TIME", "DV_TIME", "DV_ORDINAL",
            "DV_BOOLEAN", "DV_DURATION", "DV_MULTIMEDIA", "DV_PARSABLE", "DV_IDENTIFIER", "DV_PROPORTION",
        ]);
        observation.At("quantity").AqlPath.ShouldBe(AllTypesData + "[at0007]/value");
        observation.At("quantity").InputsJson().ShouldBe(
            """[{"suffix":"magnitude","type":"DECIMAL"},{"suffix":"unit","type":"CODED_TEXT","list":[{"value":"mg","label":"mg"},{"value":"kg","label":"kg"}]}]""");
        observation.At("datetime").InputsJson().ShouldBe("""[{"type":"DATETIME","validation":{"pattern":"yyyy-mm-ddTHH:MM:SS"}}]""");
        observation.At("count").InputsJson().ShouldBe("""[{"type":"INTEGER"}]""");
        observation.At("proportion_any").ProportionTypes.ShouldBe(["ratio", "unitary", "percent", "fraction", "integer_fraction"]);
        observation.At("time_1").Name.ShouldBe("Time");
        observation.At("time_1").InContext.ShouldBeTrue();
        observation.At("time_1").AqlPath.ShouldEndWith("/events[at0002]/time");
    }

    [Fact]
    public void GivenAllTypes_WhenGenerated_ThenTheOrdinalListsEachRowWithItsOrdinalAndTerms()
    {
        AllTypes.Tree.At("test_all_types", "ordinal").InputsJson().ShouldBe(
            """[{"type":"CODED_TEXT","list":[{"value":"at0014","label":"ord1","ordinal":0,"localizedLabels":{"en":"ord1"},"localizedDescriptions":{"en":"*"}},{"value":"at0015","label":"ord1","ordinal":1,"localizedLabels":{"en":"ord1"},"localizedDescriptions":{"en":"*"}},{"value":"at0016","label":"ord3","ordinal":2,"localizedLabels":{"en":"ord3"},"localizedDescriptions":{"en":"*"}}]}]""");
    }

    [Fact]
    public void GivenAllTypes_WhenGenerated_ThenTheContextCodedTextListsItsLocalCodesWithoutTerminologyAndTheOpenEhrCategoryIsFixed()
    {
        var coded = AllTypes.Tree.At("context", "context_coded_text");

        coded.AqlPath.ShouldBe("/context/other_context[at0004]/item[at0005]/value");
        (coded.Min, coded.Max).ShouldBe((1, 1));
        coded.InputsJson().ShouldBe(
            """[{"suffix":"code","type":"CODED_TEXT","list":[{"value":"at0006","label":"value1","localizedLabels":{"en":"value1"},"localizedDescriptions":{"en":"*"}},{"value":"at0007","label":"value2","localizedLabels":{"en":"value2"},"localizedDescriptions":{"en":"*"}},{"value":"at0008","label":"value3","localizedLabels":{"en":"value3"},"localizedDescriptions":{"en":"*"}}]}]""");
        AllTypes.Tree.At("category").InputsJson().ShouldBe("""[{"suffix":"code","type":"CODED_TEXT","list":[{"value":"433"}],"terminology":"openehr"}]""");
    }

    [Fact]
    public void GivenAllTypes_WhenGenerated_ThenIntervalsHaveLowerAndUpperChildrenAndAChoiceKeepsItsTwoTypes()
    {
        var evaluation = AllTypes.Tree.At("test_all_types_1");
        var interval = evaluation.At("interval_quantity");

        interval.RmType.ShouldBe("DV_INTERVAL<DV_QUANTITY>");
        interval.AqlPath.ShouldBe(AllTypesEvaluation + "[at0004]/value");
        interval.ChildIds().ShouldBe(["lower", "upper"]);
        interval.Children.Select(bound => (bound.RmType, bound.Min, bound.Max)).ShouldBe([("DV_QUANTITY", 0, 1), ("DV_QUANTITY", 0, 1)]);
        interval.At("upper").AqlPath.ShouldBe(AllTypesEvaluation + "[at0004]/value/upper");
        interval.At("lower").InputsJson().ShouldBe("""[{"suffix":"magnitude","type":"DECIMAL"},{"suffix":"unit","type":"TEXT"}]""");
        evaluation.At("choice").ChildIds().ShouldBe(["quantity_value", "count_value"]);
        evaluation.At("choice", "quantity_value").InputsJson().ShouldBe(
            """[{"suffix":"magnitude","type":"DECIMAL"},{"suffix":"unit","type":"CODED_TEXT","list":[{"value":"mm[H20]","label":"mm[H20]"},{"value":"mm[Hg]","label":"mm[Hg]"}]}]""");
    }

    [Fact]
    public void GivenAllTypes_WhenGenerated_ThenSectionsNestAndAnEntryBesideASectionSitsUnderTheSameParent()
    {
        var parent = AllTypes.Tree.At("test_all_types_2", "section_2");
        var section = parent.At("section_3");
        var adminEntry = parent.At("test_all_types");

        parent.AqlPath.ShouldBe("/content[openEHR-EHR-SECTION.test_all_types.v1]/items[at0001]");
        parent.ChildIds().ShouldBe(["section_3", "test_all_types"]);
        section.AqlPath.ShouldBe(parent.AqlPath + "/items[at0002]");
        section.ChildIds().ShouldBe(["test_all_types", "test_all_types_1"]);
        section.Children.Select(node => node.RmType).ShouldBe(["INSTRUCTION", "ACTION"]);
        adminEntry.RmType.ShouldBe("ADMIN_ENTRY");
        adminEntry.At("count_3").AqlPath.ShouldBe(parent.AqlPath + "/items[openEHR-EHR-ADMIN_ENTRY.test_all_types.v1]/data[at0001]/item[at0002]/value");
        section.At("test_all_types", "current_activity", "action_archetype_id").RmType.ShouldBe("STRING");
    }

    [Fact]
    public void GivenNested_WhenGenerated_ThenSectionInstructionActivityAndClustersNestWithTheirPaths()
    {
        var template = WebTemplateTrees.Generate("cnf/valid_templates/nested/nested.opt");
        var nested = template.Tree.At("nested", "nested", "current_activity", "nested");

        template.Tree.At("nested").RmType.ShouldBe("SECTION");
        template.Tree.At("nested", "nested").AqlPath.ShouldBe("/content[openEHR-EHR-SECTION.nested.v1]/items[openEHR-EHR-INSTRUCTION.nested.v1]");
        template.Tree.At("nested", "nested", "current_activity").AqlPath.ShouldEndWith("/activities[at0001]");
        nested.AqlPath.ShouldEndWith("/description[openEHR-EHR-ITEM_TREE.nested.v1]/items[openEHR-EHR-CLUSTER.nested.v1]");
        nested.ChildIds().ShouldBe(["text", "date", "nested2"]);
        nested.At("nested2").ChildIds().ShouldBe(["boolean", "count"]);
        nested.At("nested2", "boolean").InputsJson().ShouldBe("""[{"type":"BOOLEAN"}]""");
        template.Tree.At("nested", "nested", "current_activity", "ordinal").InputsJson().ShouldBe("""[{"type":"CODED_TEXT"}]""");
    }

    [Fact]
    public void GivenTimeSeries_WhenGenerated_ThenTheRepeatingEventIsKeptWithItsQuantityAndTime()
    {
        var template = WebTemplateTrees.Generate(OptFixtures.TimeSeries);
        var anyEvent = template.Tree.At("time_series", "any_event");

        anyEvent.AqlPath.ShouldBe("/content[openEHR-EHR-OBSERVATION.time_series.v1]/data[at0001]/events[at0002]");
        (anyEvent.Min, anyEvent.Max).ShouldBe((0, -1));
        anyEvent.ChildIds().ShouldBe(["quantity", "time"]);
        anyEvent.At("quantity").AqlPath.ShouldEndWith("/events[at0002]/data[at0003]/items[at0004]/value");
        anyEvent.At("quantity").RmType.ShouldBe("DV_QUANTITY");
    }
}
