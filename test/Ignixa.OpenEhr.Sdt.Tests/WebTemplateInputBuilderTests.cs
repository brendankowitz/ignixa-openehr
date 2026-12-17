// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>Inputs of quantities, counts, proportions, booleans, temporal values, text and the structured value types (design C.6).</summary>
public class WebTemplateInputBuilderTests
{
    private const string BpRoot = "/content[openEHR-EHR-OBSERVATION.blood_pressure.v2]";
    private const string AllTypesObservation = "/content[openEHR-EHR-OBSERVATION.test_all_types.v1]";
    private const string AllTypesItems = "/data[at0001]/events[at0002]/data[at0003]/items";
    private const string Cluster = "/content[openEHR-EHR-CLUSTER.sdt_inputs.v1]";
    private const string PulseOximetry = "/content[openEHR-EHR-SECTION.vital_signs.v1]/items[openEHR-EHR-OBSERVATION.pulse_oximetry.v1]";
    private const string Minimal2Action = "/content[openEHR-EHR-ACTION.minimal_2.v1]";

    private static readonly string[] DurationFields = ["year", "month", "day", "week", "hour", "minute", "second"];

    private const string MmHgValidation =
        "\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":0.0,\"maxOp\":\"<\",\"max\":1000.0},\"precision\":{\"minOp\":\">=\",\"min\":0,\"maxOp\":\"<=\",\"max\":0}}";

    [Fact]
    public void GivenBloodPressureSystolic_WhenInputsBuilt_ThenMagnitudeAndTheSingleUnitCarryTheRowValidationAndTheUnitTerm()
    {
        var probe = InputProbe.Of(OptFixtures.BloodPressure, BpRoot, "/data[at0001]/events[at0006]/data[at0003]/items[at0004]/value");

        probe.Json.ShouldBe(
            "[{\"suffix\":\"magnitude\",\"type\":\"DECIMAL\"," + MmHgValidation + "},"
            + "{\"suffix\":\"unit\",\"type\":\"CODED_TEXT\",\"list\":[{\"value\":\"mm[Hg]\",\"label\":\"mm[Hg]\",\"localizedLabels\":{\"en\":\"mmHg\"}," + MmHgValidation + "}]}]");

        probe.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenQuantityWithTwoUnitsAndAssumedValue_WhenInputsBuilt_ThenEachUnitHasItsValidationAndUnitTermsLocalizeIt()
    {
        var probe = InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0016]/value");

        probe.Json.ShouldBe(
            "[{\"suffix\":\"magnitude\",\"type\":\"DECIMAL\",\"defaultValue\":170.0},"
            + "{\"suffix\":\"unit\",\"type\":\"CODED_TEXT\",\"list\":["
            + "{\"value\":\"cm\",\"label\":\"cm\",\"localizedLabels\":{\"en\":\"centimetre\",\"de\":\"Zentimeter\"},"
            + "\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":0.0,\"maxOp\":\"<=\",\"max\":300.0},\"precision\":{\"minOp\":\">=\",\"min\":1,\"maxOp\":\"<=\",\"max\":1}}},"
            + "{\"value\":\"[in_i]\",\"label\":\"[in_i]\",\"validation\":{\"range\":{\"minOp\":\">\",\"min\":0.0}}}],"
            + "\"defaultValue\":\"cm\"}]");
    }

    [Fact]
    public void GivenQuantityWithPropertyAndUnits_WhenInputsBuilt_ThenThePropertyIsRepresentedByTheUnitRows()
    {
        var probe = InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0016]/value");

        probe.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenQuantityWithPropertyButNoUnits_WhenInputsBuilt_ThenThePropertyIsReportedAsUnrepresented()
    {
        var probe = InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0026]/value");

        probe.Issues.ShouldBe([new WebTemplateIssue(probe.Path + "/property", "unrepresented-constraint", "A template constraint is not represented in the web template.")]);
    }

    [Fact]
    public void GivenQuantityUnitsWithoutRanges_WhenInputsBuilt_ThenUnitsHaveNoValidation() =>
        InputProbe.Of(OptFixtures.AllTypes, AllTypesObservation, AllTypesItems + "[at0007]/value").Json.ShouldBe(
            "[{\"suffix\":\"magnitude\",\"type\":\"DECIMAL\"},"
            + "{\"suffix\":\"unit\",\"type\":\"CODED_TEXT\",\"list\":[{\"value\":\"mg\",\"label\":\"mg\"},{\"value\":\"kg\",\"label\":\"kg\"}]}]");

    [Fact]
    public void GivenQuantityWithoutUnitRows_WhenInputsBuilt_ThenUnitIsFreeText() =>
        InputProbe.Of(OptFixtures.AllTypes, "/content[openEHR-EHR-EVALUATION.test_all_types.v1]", "/data[at0001]/items[at0004]/value/upper").Json
            .ShouldBe("[{\"suffix\":\"magnitude\",\"type\":\"DECIMAL\"},{\"suffix\":\"unit\",\"type\":\"TEXT\"}]");

    [Fact]
    public void GivenUnconstrainedQuantity_WhenInputsBuilt_ThenUnitIsFreeText() =>
        InputProbe.Unconstrained("DV_QUANTITY").Json.ShouldBe("[{\"suffix\":\"magnitude\",\"type\":\"DECIMAL\"},{\"suffix\":\"unit\",\"type\":\"TEXT\"}]");

    [Fact]
    public void GivenCountRangeWithAssumedValue_WhenInputsBuilt_ThenItIsAnIntegerRangeWithDefault() =>
        InputProbe.Of(OptFixtures.VitalSigns, "/context/other_context[at0001]/items[openEHR-EHR-CLUSTER.ehrn_metadata.v0]", "/items[at0001]/value").Json
            .ShouldBe("[{\"type\":\"INTEGER\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":0,\"maxOp\":\"<=\",\"max\":10}},\"defaultValue\":0}]");

    [Fact]
    public void GivenCountWithExclusiveBounds_WhenInputsBuilt_ThenBoundsAreInclusiveAndTheAssumedValueIsTheDefault() =>
        InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0007]/value").Json
            .ShouldBe("[{\"type\":\"INTEGER\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":1,\"maxOp\":\"<=\",\"max\":9}},\"defaultValue\":5}]");

    [Fact]
    public void GivenCountList_WhenInputsBuilt_ThenEachValueIsAnUnlabelledItem() =>
        InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0008]/value").Json
            .ShouldBe("[{\"type\":\"INTEGER\",\"list\":[{\"value\":\"1\"},{\"value\":\"2\"},{\"value\":\"3\"}]}]");

    [Fact]
    public void GivenUnconstrainedCount_WhenInputsBuilt_ThenItIsOneInteger() =>
        InputProbe.Of(OptFixtures.AllTypes, AllTypesObservation, AllTypesItems + "[at0008]/value").Json.ShouldBe("[{\"type\":\"INTEGER\"}]");

    [Fact]
    public void GivenPercentProportion_WhenInputsBuilt_ThenDenominatorIsFixedTo100()
    {
        var probe = InputProbe.Of(OptFixtures.VitalSigns, PulseOximetry, "/data[at0001]/events[at0002]/data[at0003]/items[at0006]/value");

        probe.Json.ShouldBe(
            "[{\"suffix\":\"numerator\",\"type\":\"DECIMAL\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":0.0,\"maxOp\":\"<=\",\"max\":100.0}}},"
            + "{\"suffix\":\"denominator\",\"type\":\"DECIMAL\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":100.0,\"maxOp\":\"<=\",\"max\":100.0}}}]");
        probe.Result.ProportionTypes.ShouldBe(["percent"]);
        probe.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenUnitaryProportion_WhenInputsBuilt_ThenDenominatorIsFixedToOne()
    {
        var probe = InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0018]/value");

        probe.Json.ShouldBe(
            "[{\"suffix\":\"numerator\",\"type\":\"DECIMAL\"},"
            + "{\"suffix\":\"denominator\",\"type\":\"DECIMAL\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":1.0,\"maxOp\":\"<=\",\"max\":1.0}}}]");
        probe.Result.ProportionTypes.ShouldBe(["unitary"]);
    }

    [Fact]
    public void GivenFractionProportion_WhenInputsBuilt_ThenTheRealRangesAreKeptAndBothTypesListed()
    {
        var probe = InputProbe.Of(OptFixtures.MinimalAction2, Minimal2Action, "/description[at0001]/items[at0002]/value");

        probe.Json.ShouldBe(
            "[{\"suffix\":\"numerator\",\"type\":\"DECIMAL\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":0.0}}},"
            + "{\"suffix\":\"denominator\",\"type\":\"DECIMAL\",\"validation\":{\"range\":{\"minOp\":\">\",\"min\":0.0}}}]");
        probe.Result.ProportionTypes.ShouldBe(["fraction", "integer_fraction"]);
        probe.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenUnconstrainedProportion_WhenInputsBuilt_ThenAllFiveTypesAreAllowed()
    {
        var probe = InputProbe.Of(OptFixtures.AllTypes, AllTypesObservation, AllTypesItems + "[at0022]/value");

        probe.Json.ShouldBe("[{\"suffix\":\"numerator\",\"type\":\"DECIMAL\"},{\"suffix\":\"denominator\",\"type\":\"DECIMAL\"}]");
        probe.Result.ProportionTypes.ShouldBe(["ratio", "unitary", "percent", "fraction", "integer_fraction"]);
    }

    [Fact]
    public void GivenProportionTypeOutsideZeroToFourOnly_WhenInputsBuilt_ThenAllFiveTypesAreAllowedWithWarning()
    {
        var probe = InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0019]/value");

        probe.Result.ProportionTypes.ShouldBe(["ratio", "unitary", "percent", "fraction", "integer_fraction"]);
        probe.Issues.ShouldBe([new WebTemplateIssue(probe.Path + "/type", "unrepresented-constraint", "A template constraint is not represented in the web template.")]);
    }

    [Fact]
    public void GivenPercentProportionWithAnotherDenominatorRange_WhenInputsBuilt_ThenTheFixedDenominatorWinsWithWarning()
    {
        var probe = InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0020]/value");

        probe.Json.ShouldBe(
            "[{\"suffix\":\"numerator\",\"type\":\"DECIMAL\"},"
            + "{\"suffix\":\"denominator\",\"type\":\"DECIMAL\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":100.0,\"maxOp\":\"<=\",\"max\":100.0}}}]");
        probe.Result.ProportionTypes.ShouldBe(["percent"]);
        probe.Issues.ShouldBe(
        [
            new WebTemplateIssue(probe.Path + "/type", "unrepresented-constraint", "A template constraint is not represented in the web template."),
            new WebTemplateIssue(probe.Path + "/denominator", "unrepresented-constraint", "A template constraint is not represented in the web template."),
        ]);
    }

    [Fact]
    public void GivenProportionIsIntegralConstraint_WhenInputsBuilt_ThenItIsReportedAsUnrepresented()
    {
        var probe = InputProbe.Of(OptFixtures.ProportionIsIntegral, Minimal2Action, "/description[at0001]/items[at0002]/value");

        probe.Issues.ShouldBe([new WebTemplateIssue(probe.Path + "/is_integral", "unrepresented-constraint", "A template constraint is not represented in the web template.")]);
    }

    [Fact]
    public void GivenUnconstrainedDuration_WhenInputsBuilt_ThenEveryFieldIsANonNegativeInteger() =>
        InputProbe.Of(OptFixtures.AllTypes, AllTypesObservation, AllTypesItems + "[at0018]/value").Json.ShouldBe(
            "[" + string.Join(",", DurationFields.Select(DurationField)) + "]");

    [Fact]
    public void GivenDurationPattern_WhenInputsBuilt_ThenOnlyTheAllowedFieldsAreInputs()
    {
        InputProbe.Of(OptFixtures.ObservationInstruction, "/content[openEHR-EHR-INSTRUCTION.minimal.v1]", "/activities[at0001]/description[at0002]/items[at0003]/value").Json
            .ShouldBe("[" + DurationField("day") + "," + DurationField("hour") + "]");
        InputProbe.Of("cnf/valid_templates/minimal/minimal_instruction.opt", "/content[openEHR-EHR-INSTRUCTION.minimal.v1]", "/activities[at0001]/description[at0002]/items[at0003]/value").Json
            .ShouldBe("[" + DurationField("minute") + "]");
    }

    [Fact]
    public void GivenDurationPatternWithWeeksAndTimeFields_WhenInputsBuilt_ThenWeekAndTheTimeSideMinuteAreInputs() =>
        InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0022]/value").Json
            .ShouldBe("[" + DurationField("day") + "," + DurationField("week") + "," + DurationField("hour") + "," + DurationField("minute") + "]");

    [Fact]
    public void GivenDateOnlyDurationPattern_WhenInputsBuilt_ThenThereAreNoTimeFields() =>
        InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0023]/value").Json
            .ShouldBe("[" + DurationField("year") + "," + DurationField("month") + "," + DurationField("day") + "]");

    [Fact]
    public void GivenDurationRange_WhenInputsBuilt_ThenTheRangeIsReportedAsUnrepresented()
    {
        var probe = InputProbe.Of(OptFixtures.BloodPressure, BpRoot, "/data[at0001]/events[at1042]/width");

        probe.Result.Inputs.Select(input => input.Suffix).ShouldBe(["year", "month", "day", "week", "hour", "minute", "second"]);
        probe.Issues.ShouldBe([new WebTemplateIssue(probe.Path + "/value", "unrepresented-constraint", "A template constraint is not represented in the web template.")]);
    }

    [Fact]
    public void GivenBooleanWithBothValuesValid_WhenInputsBuilt_ThenThereIsNoList() =>
        InputProbe.Of(OptFixtures.AllTypes, AllTypesObservation, AllTypesItems + "[at0017]/value").Json.ShouldBe("[{\"type\":\"BOOLEAN\"}]");

    [Fact]
    public void GivenBooleanWithOnlyFalseValid_WhenInputsBuilt_ThenTheListHoldsFalse() =>
        InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0009]/value").Json.ShouldBe("[{\"type\":\"BOOLEAN\",\"list\":[{\"value\":\"false\"}]}]");

    [Fact]
    public void GivenDatePattern_WhenInputsBuilt_ThenThePatternIsTheValidation() =>
        InputProbe.Of(
                OptFixtures.AllTypes,
                "/content[openEHR-EHR-SECTION.test_all_types.v1]/items[at0001]/items[at0002]/items[openEHR-EHR-INSTRUCTION.test_all_types.v1]",
                "/activities[at0001]/description[at0002]/items[at0003]/value")
            .Json.ShouldBe("[{\"type\":\"DATE\",\"validation\":{\"pattern\":\"yyyy-??-XX\"}}]");

    [Fact]
    public void GivenDateTimeRangeAndPattern_WhenInputsBuilt_ThenTheRangeHasTextBounds() =>
        InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0017]/value").Json.ShouldBe(
            "[{\"type\":\"DATETIME\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":\"2020-01-01T00:00:00\",\"maxOp\":\"<\",\"max\":\"2030-01-01T00:00:00\"},"
            + "\"pattern\":\"yyyy-mm-ddTHH:MM:SS\"}}]");

    [Fact]
    public void GivenUnconstrainedTime_WhenInputsBuilt_ThenItIsOneTime() =>
        InputProbe.Of(OptFixtures.AllTypes, AllTypesObservation, AllTypesItems + "[at0012]/value").Json.ShouldBe("[{\"type\":\"TIME\"}]");

    [Fact]
    public void GivenUnconstrainedText_WhenInputsBuilt_ThenItIsOneText()
    {
        var probe = InputProbe.Of(OptFixtures.AllTypes, AllTypesObservation, AllTypesItems + "[at0004]/value");

        probe.Json.ShouldBe("[{\"type\":\"TEXT\"}]");
        probe.Result.ProportionTypes.ShouldBeEmpty();
    }

    [Fact]
    public void GivenOpenTextList_WhenInputsBuilt_ThenEntriesAreLabelledItemsAndTheListIsOpen() =>
        InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0005]/value").Json.ShouldBe(
            "[{\"type\":\"TEXT\",\"list\":[{\"value\":\"alpha\",\"label\":\"alpha\"},{\"value\":\"beta\",\"label\":\"beta\"}],\"listOpen\":true,\"defaultValue\":\"beta\"}]");

    [Fact]
    public void GivenTextPattern_WhenInputsBuilt_ThenThePatternIsTheValidation() =>
        InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0006]/value").Json.ShouldBe("[{\"type\":\"TEXT\",\"validation\":{\"pattern\":\"[a-z]+\"}}]");

    [Fact]
    public void GivenStringAttributeWithPattern_WhenInputsBuilt_ThenItIsTextWithThePattern() =>
        InputProbe.Of(
                OptFixtures.AllTypes,
                "/content[openEHR-EHR-SECTION.test_all_types.v1]/items[at0001]/items[at0002]/items[openEHR-EHR-INSTRUCTION.test_all_types.v1]",
                "/activities[at0001]/action_archetype_id",
                rmType: "String")
            .Json.ShouldBe("[{\"type\":\"TEXT\",\"validation\":{\"pattern\":\"openEHR-EHR-ACTION\\\\.test_all_types\\\\.v1\"}}]");

    [Theory]
    [InlineData("String")]
    [InlineData("STRING")]
    [InlineData("DV_TEXT")]
    [InlineData("DV_URI")]
    [InlineData("DV_EHR_URI")]
    [InlineData("DV_MULTIMEDIA")]
    public void GivenUnconstrainedFreeTextType_WhenInputsBuilt_ThenItIsOneText(string rmType) =>
        InputProbe.Unconstrained(rmType).Json.ShouldBe("[{\"type\":\"TEXT\"}]");

    [Theory]
    [InlineData("DV_IDENTIFIER", "id,type,issuer,assigner")]
    [InlineData("DV_PARSABLE", "value,formalism")]
    [InlineData("DV_STATE", "code,value")]
    [InlineData("PARTY_PROXY", "id,id_scheme,id_namespace,name")]
    [InlineData("PARTY_IDENTIFIED", "id,id_scheme,id_namespace,name")]
    [InlineData("PARTY_SELF", "id,id_scheme,id_namespace,name")]
    [InlineData("PARTY_RELATED", "id,id_scheme,id_namespace,name")]
    public void GivenStructuredType_WhenInputsBuilt_ThenEachPartIsATextInput(string rmType, string suffixes) =>
        InputProbe.Unconstrained(rmType).Json.ShouldBe(
            "[" + string.Join(",", suffixes.Split(',').Select(suffix => "{\"suffix\":\"" + suffix + "\",\"type\":\"TEXT\"}")) + "]");

    [Fact]
    public void GivenPartyProxyFromTheSpecExample_WhenInputsBuilt_ThenTheyMatchTheComposerInputs() =>
        InputProbe.Unconstrained("PARTY_PROXY").Json.ShouldBe(
            "[{\"suffix\":\"id\",\"type\":\"TEXT\"},{\"suffix\":\"id_scheme\",\"type\":\"TEXT\"},{\"suffix\":\"id_namespace\",\"type\":\"TEXT\"},{\"suffix\":\"name\",\"type\":\"TEXT\"}]");

    [Theory]
    [InlineData("DV_INTERVAL<DV_COUNT>")]
    [InlineData("CODE_PHRASE")]
    [InlineData("EVENT_CONTEXT")]
    [InlineData("DV_SCALE")]
    public void GivenTypeWithoutInputs_WhenInputsBuilt_ThenThereAreNone(string rmType) =>
        InputProbe.Unconstrained(rmType).Result.Inputs.ShouldBeEmpty();

    [Fact]
    public void GivenConstrainedTypeWithoutInputs_WhenInputsBuilt_ThenItsConstraintsAreReportedAsUnrepresented()
    {
        var probe = InputProbe.Of(OptFixtures.InputConstraints, Cluster, "/items[at0025]/value");

        probe.Result.Inputs.ShouldBeEmpty();
        probe.Issues.ShouldBe([new WebTemplateIssue(probe.Path + "/value", "unrepresented-constraint", "A template constraint is not represented in the web template.")]);
    }

    [Fact]
    public void GivenConstrainedInterval_WhenInputsBuilt_ThenThereAreNoInputsAndItsBoundsAreNotReported()
    {
        // lower and upper become child nodes with their own inputs (design C.6), so they are not unrepresented.
        var probe = InputProbe.Of(OptFixtures.AllTypes, "/content[openEHR-EHR-EVALUATION.test_all_types.v1]", "/data[at0001]/items[at0004]/value");

        probe.Result.Inputs.ShouldBeEmpty();
        probe.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenMultimediaWithMediaTypes_WhenInputsBuilt_ThenTheMediaTypesAreReportedAsUnrepresented()
    {
        var probe = InputProbe.Of(OptFixtures.MinimalAction, "/content[openEHR-EHR-ACTION.minimal.v1]", "/description[at0001]/items[at0002]/value");

        probe.Json.ShouldBe("[{\"type\":\"TEXT\"}]");
        probe.Issues.ShouldBe([new WebTemplateIssue(probe.Path + "/media_type", "unrepresented-constraint", "A template constraint is not represented in the web template.")]);
    }

    private static string DurationField(string suffix) =>
        "{\"suffix\":\"" + suffix + "\",\"type\":\"INTEGER\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":0}}}";
}
