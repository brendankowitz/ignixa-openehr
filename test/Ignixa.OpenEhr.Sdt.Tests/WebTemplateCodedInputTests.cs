// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>Inputs of coded text, ordinals and code phrases, and the merged coded-text-or-text node (design C.3, C.6).</summary>
public class WebTemplateCodedInputTests
{
    private const string BpRoot = "/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]";
    private const string BpPosition = "/data[at0001]/events[at0006]/state[at0007]/items[at0008]/value";
    private const string AllTypesObservation = "/content[openEHR-EHR-OBSERVATION.test_all_types.v1]";
    private const string AllTypesItems = "/data[at0001]/events[at0002]/data[at0003]/items";
    private const string Cluster = "/content[openEHR-EHR-CLUSTER.sdt_inputs.v1]";
    private const string Unrepresented = "A template constraint is not represented in the web template.";

    private const string PositionList =
        "\"list\":["
        + "{\"value\":\"at1000\",\"label\":\"Standing\",\"localizedLabels\":{\"en\":\"Standing\"},\"localizedDescriptions\":{\"en\":\"Standing at the time of blood pressure measurement.\"}},"
        + "{\"value\":\"at1001\",\"label\":\"Sitting\",\"localizedLabels\":{\"en\":\"Sitting\"},\"localizedDescriptions\":{\"en\":\"Sitting (for example on bed or chair) at the time of blood pressure measurement.\"}},"
        + "{\"value\":\"at1002\",\"label\":\"Reclining\",\"localizedLabels\":{\"en\":\"Reclining\"},\"localizedDescriptions\":{\"en\":\"Reclining at the time of blood pressure measurement.\"}},"
        + "{\"value\":\"at1003\",\"label\":\"Lying\",\"localizedLabels\":{\"en\":\"Lying\"},\"localizedDescriptions\":{\"en\":\"Lying flat at the time of blood pressure measurement.\"}},"
        + "{\"value\":\"at1014\",\"label\":\"Lying with tilt to left\",\"localizedLabels\":{\"en\":\"Lying with tilt to left\"},"
        + "\"localizedDescriptions\":{\"en\":\"Lying flat with some lateral tilt, usually angled towards the left side.   Commonly required in the last trimester of pregnancy to relieve aortocaval compression.\"}}]";

    [Fact]
    public void GivenBloodPressurePosition_WhenInputsBuilt_ThenLocalCodesAreLabelledWithoutTerminology()
    {
        var probe = InputProbe.Of(OptFixtures.BloodPressure, BpRoot, BpPosition);

        probe.Json.ShouldBe("[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\"," + PositionList + "}]");
        probe.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenLocalCodesInSeveralLanguages_WhenInputsBuilt_ThenItemsAreLocalizedAndAMissingTermLeavesTheValueOnly()
    {
        var probe = InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0004]/value");

        probe.Json.ShouldBe(
            "[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":["
            + "{\"value\":\"at0010\",\"label\":\"Red\",\"localizedLabels\":{\"en\":\"Red\",\"ar\":\"أحمر\",\"de\":\"Rot\"},"
            + "\"localizedDescriptions\":{\"en\":\"The colour red.\",\"de\":\"Die Farbe Rot.\"}},"
            + "{\"value\":\"at0011\",\"label\":\"Green\",\"localizedLabels\":{\"en\":\"Green\",\"de\":\"Grün\"},\"localizedDescriptions\":{\"de\":\"Die Farbe Grün.\"}},"
            + "{\"value\":\"at0012\"}],"
            + "\"listOpen\":true,\"defaultValue\":\"at0011\"}]");
        probe.Issues.ShouldBe([new WebTemplateIssue(probe.Path, "missing-term", "A code has no term in the default language.")]);
    }

    [Fact]
    public void GivenTemplateWithoutLanguage_WhenInputsBuilt_ThenLabelsAreInTheFallbackLanguage()
    {
        const string actionRoot = "/content[openEHR-EHR-ACTION.minimal.v1]";
        const string careflowStep = "/ism_transition[at0003]/careflow_step";

        InputProbe.Of(OptFixtures.RemovedLanguage, actionRoot, careflowStep).Json.ShouldBe(
            "[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":[{\"value\":\"at0003\",\"label\":\"Planned\",\"localizedLabels\":{\"en\":\"Planned\"},\"localizedDescriptions\":{\"en\":\"*\"}}]}]");
        InputProbe.Of(OptFixtures.RemovedLanguage, actionRoot, careflowStep, new WebTemplateOptions { DefaultLanguage = "es" }).Json.ShouldBe(
            "[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":[{\"value\":\"at0003\",\"label\":\"Planned\",\"localizedLabels\":{\"es\":\"Planned\"},\"localizedDescriptions\":{\"es\":\"*\"}}]}]");
    }

    [Fact]
    public void GivenOpenEhrCategoryWithoutRubrics_WhenInputsBuilt_ThenItemsCarryOnlyTheCode()
    {
        var probe = InputProbe.Of(OptFixtures.MinimalAction, "/", "/category");

        probe.Json.ShouldBe("[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":[{\"value\":\"433\"}],\"terminology\":\"openehr\"}]");
        probe.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenOpenEhrCategoryWithRubrics_WhenInputsBuilt_ThenItMatchesTheSpecExample()
    {
        var rubrics = new FakeRubrics(("433", "en", "event"));

        InputProbe.Of(OptFixtures.MinimalAction, "/", "/category", new WebTemplateOptions { OpenEhrTermRubrics = rubrics }).Json.ShouldBe(
            "[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":[{\"value\":\"433\",\"label\":\"event\",\"localizedLabels\":{\"en\":\"event\"}}],\"terminology\":\"openehr\"}]");
        rubrics.Calls.ShouldBe(1);
    }

    [Fact]
    public void GivenRubricsInSeveralLanguages_WhenInputsBuilt_ThenEachKnownLanguageIsALocalizedLabel()
    {
        var rubrics = new FakeRubrics(("433", "en", "event"), ("433", "de", "Ereignis"));

        InputProbe.Of(OptFixtures.KdsLaborbericht, "/", "/category", new WebTemplateOptions { OpenEhrTermRubrics = rubrics }).Json.ShouldBe(
            "[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":[{\"value\":\"433\",\"label\":\"event\",\"localizedLabels\":{\"en\":\"event\",\"de\":\"Ereignis\"}}],\"terminology\":\"openehr\"}]");
        rubrics.Calls.ShouldBe(3);
    }

    [Fact]
    public void GivenOtherTerminologyCodes_WhenInputsBuilt_ThenItemsCarryOnlyTheCode() =>
        InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0015]/value").Json.ShouldBe(
            "[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":[{\"value\":\"260385009\"},{\"value\":\"373066001\"}],\"terminology\":\"SNOMED-CT\"}]");

    [Fact]
    public void GivenTerminologyReference_WhenInputsBuilt_ThenCodeAndValueAreTextInThatTerminology()
    {
        var probe = InputProbe.Of(OptFixtures.AllTypes, AllTypesObservation, AllTypesItems + "[at0006]/value");

        probe.Json.ShouldBe("[{\"suffix\":\"code\",\"type\":\"TEXT\",\"terminology\":\"SNOMED-CT\"},{\"suffix\":\"value\",\"type\":\"TEXT\",\"terminology\":\"SNOMED-CT\"}]");
        probe.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenValueSetReference_WhenInputsBuilt_ThenTheTerminologyIsTheCanonicalUrl() =>
        InputProbe.Of(OptFixtures.KdsLaborbericht, "/", "/context/other_context[at0001]/items[at0005]/value").Json.ShouldBe(
            "[{\"suffix\":\"code\",\"type\":\"TEXT\",\"terminology\":\"http://hl7.org/fhir/ValueSet/diagnostic-report-status\"},"
            + "{\"suffix\":\"value\",\"type\":\"TEXT\",\"terminology\":\"http://hl7.org/fhir/ValueSet/diagnostic-report-status\"}]");

    [Fact]
    public void GivenUnrecognisedCodeReference_WhenInputsBuilt_ThenTheRawTextIsTheTerminologyWithWarning()
    {
        var probe = InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0014]/value");

        probe.Json.ShouldBe("[{\"suffix\":\"code\",\"type\":\"TEXT\",\"terminology\":\"urn:example:colours\"},{\"suffix\":\"value\",\"type\":\"TEXT\",\"terminology\":\"urn:example:colours\"}]");
        probe.Issues.ShouldBe([new WebTemplateIssue(
            probe.Path + "/defining_code", "unrecognised-code-reference", "A code reference has no recognised form; its text is used as the terminology.")]);
    }

    [Fact]
    public void GivenConstraintRef_WhenInputsBuilt_ThenCodeAndValueAreTextWithoutTerminologyAndWarning()
    {
        var probe = InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0013]/value");

        probe.Json.ShouldBe("[{\"suffix\":\"code\",\"type\":\"TEXT\"},{\"suffix\":\"value\",\"type\":\"TEXT\"}]");
        probe.Issues.ShouldBe([new WebTemplateIssue(probe.Path + "/defining_code", "unrepresented-constraint", Unrepresented)]);
    }

    // A local terminology names no terminology to look codes up in, as for listed local codes.
    [Fact]
    public void GivenLocalTerminologyWithoutCodes_WhenInputsBuilt_ThenCodeAndValueAreTextWithoutTerminology() =>
        InputProbe.Of(OptFixtures.AllTypes, AllTypesObservation, AllTypesItems + "[at0005]/value").Json.ShouldBe(
            "[{\"suffix\":\"code\",\"type\":\"TEXT\"},{\"suffix\":\"value\",\"type\":\"TEXT\"}]");

    [Fact]
    public void GivenUnconstrainedCodedText_WhenInputsBuilt_ThenCodeAndValueAreText() =>
        InputProbe.Unconstrained("DV_CODED_TEXT").Json.ShouldBe("[{\"suffix\":\"code\",\"type\":\"TEXT\"},{\"suffix\":\"value\",\"type\":\"TEXT\"}]");

    [Fact]
    public void GivenOrdinalRows_WhenInputsBuilt_ThenEachRowIsALabelledItemWithItsOrdinal()
    {
        static string Item(string code, string label, int ordinal) =>
            "{\"value\":\"" + code + "\",\"label\":\"" + label + "\",\"ordinal\":" + ordinal
            + ",\"localizedLabels\":{\"en\":\"" + label + "\"},\"localizedDescriptions\":{\"en\":\"*\"}}";

        InputProbe.Of(OptFixtures.AllTypes, AllTypesObservation, AllTypesItems + "[at0013]/value").Json.ShouldBe(
            "[{\"type\":\"CODED_TEXT\",\"list\":[" + Item("at0014", "ord1", 0) + "," + Item("at0015", "ord1", 1) + "," + Item("at0016", "ord3", 2) + "]}]");
    }

    [Fact]
    public void GivenOrdinalWithAssumedValue_WhenInputsBuilt_ThenTheSymbolCodeIsTheDefault()
    {
        var probe = InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0021]/value");

        probe.Json.ShouldBe(
            "[{\"type\":\"CODED_TEXT\",\"list\":["
            + "{\"value\":\"at0030\",\"label\":\"Low\",\"ordinal\":1,\"localizedLabels\":{\"en\":\"Low\"}},"
            + "{\"value\":\"at0031\",\"label\":\"High\",\"ordinal\":2,\"localizedLabels\":{\"en\":\"High\"}}],"
            + "\"defaultValue\":\"at0031\"}]");
        probe.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenOrdinalWithoutRows_WhenInputsBuilt_ThenItIsOneCodedTextWithoutList() =>
        InputProbe.Of("cnf/valid_templates/alternative_types/alternative_types.opt", "/content[openEHR-EHR-OBSERVATION.alternative_types.v1]",         AllTypesItems + "[at0004]/value", alternative: "DV_ORDINAL")
            .Json.ShouldBe("[{\"type\":\"CODED_TEXT\"}]");

    [Fact]
    public void GivenConstrainedCodePhrase_WhenInputsBuilt_ThenItIsTheCodeInputOnly()
    {
        InputProbe.Of(OptFixtures.MinimalAction, "/", "/category/defining_code").Json
            .ShouldBe("[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":[{\"value\":\"433\"}],\"terminology\":\"openehr\"}]");
        InputProbe.Of(OptFixtures.AllTypes, AllTypesObservation, AllTypesItems + "[at0019]/value/media_type").Json
            .ShouldBe("[{\"suffix\":\"code\",\"type\":\"TEXT\",\"terminology\":\"IANA_media-types\"}]");
    }

    [Fact]
    public void GivenCodedTextOrTextChoice_WhenMerged_ThenTheCodeListIsOpenAndOtherIsLast()
    {
        var probe = InputProbe.CodedOrText(OptFixtures.BloodPressure, BpRoot, BpPosition);

        probe.Json.ShouldBe(
            "[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\"," + PositionList + ",\"listOpen\":true},{\"suffix\":\"other\",\"type\":\"TEXT\"}]");
    }

    [Fact]
    public void GivenUnconstrainedCodedTextOrTextChoice_WhenMerged_ThenCodeThenValueThenOtherAreTextWithoutListOpen()
    {
        var template = OptFixtures.Load(OptFixtures.BloodPressure);
        var context = OptFixtures.Context(template);

        var inputs = WebTemplateInputBuilder.BuildCodedTextOrText(null, null, template.Definition, "/x", context).Inputs;

        // listOpen qualifies a list; a free-text code has none.
        OptFixtures.Json(inputs).ShouldBe(
            "[{\"suffix\":\"code\",\"type\":\"TEXT\"},{\"suffix\":\"value\",\"type\":\"TEXT\"},{\"suffix\":\"other\",\"type\":\"TEXT\"}]");
    }

    [Fact]
    public void GivenCodedTextOrTextChoiceWithTextPattern_WhenMerged_ThenOtherIsPlainTextAndThePatternIsReported()
    {
        var probe = InputProbe.CodedOrText(OptFixtures.InputConstraints, Cluster, "/items[at0024]/value");

        probe.Json.ShouldBe(
            "[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":["
            + "{\"value\":\"at0030\",\"label\":\"Low\",\"localizedLabels\":{\"en\":\"Low\"}},{\"value\":\"at0031\",\"label\":\"High\",\"localizedLabels\":{\"en\":\"High\"}}],"
            + "\"listOpen\":true},{\"suffix\":\"other\",\"type\":\"TEXT\"}]");
        probe.Issues.ShouldBe([new WebTemplateIssue(probe.Path + "/value", "unrepresented-constraint", Unrepresented)]);
    }

    [Fact]
    public void GivenCodedTextOrTextChoice_WhenSerializedAsNode_ThenTheNodeCarriesTheMergedInputs()
    {
        var probe = InputProbe.CodedOrText(OptFixtures.InputConstraints, Cluster, "/items[at0015]/value");
        var node = new WebTemplateNode("colour", "DV_CODED_TEXT", probe.Path, 0, 1) { Inputs = probe.Result.Inputs };

        WebTemplateJson.Serialize(new WebTemplate("t", "en", ["en"], node)).ShouldContain(
            "\"inputs\":[{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":[{\"value\":\"260385009\"},{\"value\":\"373066001\"}],\"listOpen\":true,\"terminology\":\"SNOMED-CT\"},"
            + "{\"suffix\":\"other\",\"type\":\"TEXT\"}]");
    }
}
