// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>Values: the FHIR type chosen for a data value, null flavours, and how data-type converter results are carried.</summary>
public class EngineValueTests
{
    [Fact]
    public void GivenAMatchedConstantPastThePathBudget_WhenResolvingItsTarget_ThenThePartialBundleIsUnmapped()
    {
        var path = string.Concat(Enumerable.Repeat("action.", 29)) + "goalId";
        var repository = Load(MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
            - name: plan
              with: { fhir: "$resource.focus" }
              reference:
                resourceType: PlanDefinition
                mappings:
                  - name: goal
                    with: { fhir: "$fhirRoot.{{path}}", value: "omitted-goal" }
                  - name: status
                    with: { fhir: "$fhirRoot.status", value: active }
            """), Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation()));

        var plan = SingleResource(result)["contained"].ShouldNotBeNull().AsArray().ShouldHaveSingleItem().ShouldNotBeNull().AsObject();
        Text(plan, "status").ShouldBe("active");
        plan.ContainsKey("action").ShouldBeFalse();
        var refusal = result.Issues.ShouldHaveSingleItem();
        refusal.Code.ShouldBe(FhirConnectIssueCodes.FhirDepthLimit);
        (refusal.MappingName, refusal.FhirPath, refusal.Severity).ShouldBe(("goal", "PlanDefinition." + path, FhirConnectIssueSeverity.Warning));
        refusal.Message.ShouldNotContain("omitted-goal");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenInvalidSecurityInsideExtensionValueMeta_WhenConversionWritesIt_ThenOnlyTheExtensionValueIsRefused()
    {
        var repository = LabelRepository("""
            - name: extension
              with: { fhir: "$resource.extension.value.ofType(Meta)", openehr: "$archetype/data/events/data/items[at0004]" }
            """);
        var converter = new StubConverter(new ConversionResult<FhirValue>(new FhirValue("Meta", Ignixa.Abstractions.FhirVersion.R4,
            JsonNode.Parse("""{"security":[{"code":17}]}""")!, null), Fidelity.Lossless, []));

        var result = Run(repository, WithElement(DvText("source")), converter: converter);

        SingleResource(result).ToJsonString().ShouldBe("""{"resourceType":"Observation","status":"final"}""");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        result.Issues.ShouldHaveSingleItem().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
    }

    [Theory]
    [InlineData("$resource.meta.security.code.", false)]
    [InlineData("$fhirRoot.meta.security.code.", false)]
    [InlineData("meta.security.code.", false)]
    [InlineData("$resource.meta.security.code", true)]
    [InlineData("$fhirRoot.meta.security.code", true)]
    [InlineData("meta.security.code", true)]
    public void GivenAMalformedOrNullLabel_WhenDispatchingTheWrite_ThenOnlyTheMatchedResourceIsWithheld(string path, bool manual)
    {
        var mapping = manual ? $$"""
            - name: label
              with: { fhir: "$resource", openehr: "$archetype/data/events/data/items[at0004]" }
              manual:
                - name: constant
                  fhir:
                    - { path: "{{path}}", value: null }
            """ : $$"""
            - name: label
              with: { fhir: "{{path}}", openehr: "$archetype/data/events/data/items[at0004]" }
            """;

        if (manual)
        {
            AssertOnlyUnmatchedResourceSurvives(Run(LabelRepository(mapping), TwoLabelSources()));
        }
        else
        {
            var source = MapModel("OBSERVATION.a", ObservationArchetype, "Observation", mapping);
            FhirConnectRepository.Load([source]).Issues.ShouldHaveSingleItem().Code.ShouldBe(FhirConnectIssueCodes.FhirPath);
        }
    }

    [Theory]
    [InlineData("""{"meta":{"security":[]}}""")]
    [InlineData("""{"contained":[{"meta":{"security":[]}}]}""")]
    public void GivenAnEmptyWholeResourcePayloadWithALabelObligation_WhenAnotherMappingWroteTheOwner_ThenTheOwnerIsWithheld(string json)
    {
        // The writer, not the engine, decides an empty conversion: only it can see that the payload carried a label
        // obligation (its own meta.security, or a contained resource's lifted to the owner).
        var repository = LabelRepository("""
            - name: label
              with: { fhir: "$resource", openehr: "$archetype/data/events/data/items[at0004]" }
            """);
        var converter = new StubConverter(new ConversionResult<FhirValue>(
            new FhirValue("Observation", Ignixa.Abstractions.FhirVersion.R4, JsonNode.Parse(json)!, null), Fidelity.Lossless, []));

        var result = Run(repository, WithElement(DvText("sample payload")), converter: converter);

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        var issue = result.Issues.Single(i => i.Code == FhirConnectIssueCodes.ResourceWithheld);
        (issue.MappingName, issue.File, issue.FhirPath).ShouldBe(("label", "maps/OBSERVATION.a.yml", "Observation"));
        (issue.Line > 0 && issue.Column > 0).ShouldBeTrue();
        issue.OpenEhrPath.ShouldNotBeNull().ShouldEndWith("/items[at0004][1]");
        result.Issues.ShouldAllBe(i => !i.Message.Contains("sample payload") && !i.Message.Contains("security\":"));
    }

    [Theory]
    [InlineData("$fhirRoot.meta.security", null)]
    [InlineData("$resource.meta.security", "{}")]
    [InlineData("$resource", """{"meta":{"security":[{},{"code":"R"}]}}""")]
    [InlineData("$resource", """{"meta":{"security":[]},"status":"final"}""")]
    [InlineData("$resource", """{"meta":{"security":[]}}""")]
    public void GivenAMissingOrEmptyConvertedLabel_WhenWritingTheSelectedValue_ThenTheResourceIsWithheld(string path, string? json)
    {
        var repository = LabelRepository($$"""
            - name: label
              with: { fhir: "{{path}}", openehr: "$archetype/data/events/data/items[at0004]" }
            """);
        var converter = new StubConverter(json is null
            ? new ConversionResult<FhirValue>(null, Fidelity.Unmapped, [new ConversionIssue("value", ConversionIssueSeverity.Fatal, null, "conversion failed")])
            : new ConversionResult<FhirValue>(new FhirValue(path == "$resource" ? "Observation" : path.EndsWith("security", StringComparison.Ordinal) ? "Coding" : "Meta",
                Ignixa.Abstractions.FhirVersion.R4, JsonNode.Parse(json)!, null), Fidelity.Lossless, []));

        var result = Run(repository, TwoLabelSources(), converter: converter);

        AssertOnlyUnmatchedResourceSurvives(result);
        converter.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public void GivenANullManualLabelAtAContainedRoot_WhenMapping_ThenTheOwningDiagnosticReportIsWithheld()
    {
        var repository = Load(MapModel("OBSERVATION.a", ObservationArchetype, "DiagnosticReport", """
            - name: status
              with: { fhir: "$resource.status", value: final }
            - name: result
              with: { fhir: "$resource.result" }
              reference:
                resourceType: Observation
                mappings:
                  - name: childStatus
                    with: { fhir: "$fhirRoot.status", value: final }
                  - name: label
                    with: { fhir: "$fhirRoot.meta.security" }
                    manual:
                      - name: fields
                        fhir:
                          - { path: system, value: "urn:labels" }
                          - { path: code, value: null }
            """), Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation()));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        result.Issues.Single(i => i.Code == FhirConnectIssueCodes.ResourceWithheld).FhirPath.ShouldBe("Observation.meta.security.code");
    }

    [Fact]
    public void GivenASuccessfulLabelAndAnAbsentSource_WhenMapping_ThenBothResourcesSurvive()
    {
        var repository = LabelRepository("""
            - name: label
              with: { fhir: "$fhirRoot.meta.security", openehr: "$archetype/data/events/data/items[at0004]" }
            """);
        var converter = new StubConverter(new ConversionResult<FhirValue>(
            new FhirValue("Coding", Ignixa.Abstractions.FhirVersion.R4, JsonNode.Parse("""{"code":"R"}""")!, null), Fidelity.Lossless, []));

        var result = Run(repository, TwoLabelSources(), converter: converter);

        Resources(result.Value.ShouldNotBeNull()).Select(resource => resource.ToJsonString()).ShouldBe([
            """{"resourceType":"Observation","meta":{"security":[{"code":"R"}]},"status":"final"}""",
            """{"resourceType":"Observation","status":"final"}""",
        ]);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAnAbsoluteManualLabel_WhenItsParentTargetIsRefused_ThenTheMatchedOwnerIsStillWithheld()
    {
        var repository = LabelRepository("""
            - name: label
              with: { fhir: "$resource.unknown", openehr: "$archetype/data/events/data/items[at0004]" }
              manual:
                - name: constant
                  fhir:
                    - { path: "$resource.meta.security.code", value: "R" }
            """);

        AssertOnlyUnmatchedResourceSurvives(Run(repository, TwoLabelSources()));
    }

    private static FhirConnectRepository LabelRepository(string mapping) => Load(MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
        - name: status
          with: { fhir: "$resource.status", value: final }
        """ + "\n" + mapping), Context("OBSERVATION.a", ["OBSERVATION.a"]));

    private static Rm.Composition TwoLabelSources() => TestComposition(
        Observation(Event("2024-01-01T10:00:00Z", Element("at0004", DvText("label")))), Observation());

    private static void AssertOnlyUnmatchedResourceSurvives(FhirConnectResult<JsonObject> result)
    {
        SingleResource(result).ToJsonString().ShouldBe("""{"resourceType":"Observation","status":"final"}""");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        var issue = result.Issues.Single(i => i.Code == FhirConnectIssueCodes.ResourceWithheld);
        (issue.MappingName, issue.File).ShouldBe(("label", "maps/OBSERVATION.a.yml"));
        issue.OpenEhrPath.ShouldNotBeNull().ShouldEndWith("/items[at0004][1]");
        issue.Message.ShouldEndWith("security label could not be written; resource withheld");
    }

    [Theory]
    [InlineData("meta.security", true)]
    [InlineData("meta.security", false)]
    public void GivenARefusedSecurityLabel_WhenMappingTwoEntries_ThenOnlyTheAffectedEntryIsWithheldAndFidelityIsUnmapped(string path, bool converted)
    {
        var repository = Load(MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
            - name: status
              with: { fhir: "$resource.status", value: final }
            - name: label
              with: { fhir: "$resource.{{path}}", openehr: "$archetype/data/events/data/items[at0004]" }
            """), Context("OBSERVATION.a", ["OBSERVATION.a"]));
        var converter = new StubConverter(converted ? new ConversionResult<FhirValue>(
            new FhirValue("Coding", Ignixa.Abstractions.FhirVersion.R4, JsonNode.Parse("""{"code":17}""")!, null), Fidelity.Lossless, [])
            : new ConversionResult<FhirValue>(null, Fidelity.Unmapped, [new ConversionIssue("value", ConversionIssueSeverity.Fatal, null, "cannot convert")]));

        var result = Run(repository, TestComposition(Observation(Event("2024-01-01T10:00:00Z", Element("at0004", DvText("label")))), Observation()), converter: converter);

        SingleResource(result).ToJsonString().ShouldBe("""{"resourceType":"Observation","status":"final"}""");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        var issue = result.Issues.Single(i => i.Code == "resource-withheld");
        (issue.MappingName, issue.FhirPath).ShouldBe(("label", "Observation." + path));
    }

    [Fact]
    public void GivenARejectedChoiceSuffix_WhenWritingAnUncastValue_ThenTheSourceSelectsTheType()
    {
        var repository = Load(MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
            - name: pending
              with: { fhir: "$resource.value", type: NONE }
            - name: rejected
              with: { fhir: "$resource.value.as(Quantity).unknown", value: "unused" }
            - name: accepted
              with: { fhir: "$resource.value", openehr: "$archetype/data/events/data/items[at0004]" }
            """), Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, WithElement(DvText("accepted")));

        Text(SingleResource(result), "valueString").ShouldBe("accepted");
        result.Issues.ShouldHaveSingleItem().MappingName.ShouldBe("rejected");
    }

    [Fact]
    public void GivenAYearZeroDateTime_WhenMappingToFhir_ThenTheValueIsAbsentAndFidelityIsUnmapped()
    {
        var result = Run(SingleMapping("$resource.effective.as(dateTime)"), WithElement(DvDateTime("0000-01-01T10:00:00Z")));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenInvalidConvertedDateTimeText_WhenTheWriterRefusesIt_ThenTheWriterIssueIsReportedAndFidelityIsUnmapped()
    {
        var converter = new StubConverter(new ConversionResult<FhirValue>(
            new FhirValue("dateTime", Ignixa.Abstractions.FhirVersion.R4, JsonValue.Create("not-a-dateTime"), null), Fidelity.Lossless, []));

        var result = Run(SingleMapping("$resource.effective.as(dateTime)"), WithElement(DvDateTime("2024-01-01T10:00:00Z")), converter: converter);

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.Severity, issue.MappingName, issue.FhirPath).ShouldBe(
            (FhirConnectIssueCodes.InvalidValue, FhirConnectIssueSeverity.Warning, "value", "Observation.effective.as(dateTime)"));
        issue.DataTypeIssue.ShouldBeNull();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenARefusedPrimitiveConstant_WhenALaterWriteSucceeds_ThenTheValueIsKeptAndFidelityRemainsUnmapped(bool manual)
    {
        var refused = manual ? """
            - name: refused
              with: { fhir: "$resource" }
              manual:
                - name: flag
                  fhir:
                    - { path: "value.as(boolean)", value: "invalid" }
            """ : """
            - name: refused
              with: { fhir: "$resource.value.as(boolean)", value: "invalid" }
            """;
        const string Accepted = """
            - name: accepted
              with: { fhir: "$resource.status", value: "final" }
            """;
        var repository = Load(MapModel("OBSERVATION.a", ObservationArchetype, "Observation", refused + "\n" + Accepted),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation()));

        var resource = SingleResource(result);
        resource.ContainsKey("valueBoolean").ShouldBeFalse();
        Text(resource, "status").ShouldBe("final");
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.Severity, issue.MappingName).ShouldBe((FhirConnectIssueCodes.InvalidValue, FhirConnectIssueSeverity.Warning, "refused"));
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Theory]
    [InlineData("", new[] { "DV_CODED_TEXT.defining_code.terminology_id", "DV_CODED_TEXT.defining_code.preferred_term", "DV_CODED_TEXT.value" })]
    [InlineData("/value/defining_code", new[] { "CODE_PHRASE.terminology_id", "CODE_PHRASE.preferred_term" })]
    public void GivenACodedStatus_WhenWritingOnlyAPrimitiveCode_ThenTheCodeStringIsKeptAndEveryLossIsReported(string suffix, string[] lossPaths)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "DiagnosticReport", $$"""
                - name: status
                  with: { fhir: "$resource.status", openehr: "$archetype/data/events/data/items[at0004]{{suffix}}" }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));
        const string CodedStatus = """
            {"_type":"DV_CODED_TEXT","value":"Completed report","defining_code":{"terminology_id":{"value":"local"},"code_string":"final","preferred_term":"Final"}}
            """;

        var result = Run(repository, WithElement(CodedStatus));

        Text(SingleResource(result), "status").ShouldBe("final");
        result.Fidelity.ShouldBe(Fidelity.Lossy);
        result.Issues.Select(issue => issue.DataTypeIssue?.Path).ShouldBe(lossPaths);
        result.Issues.ShouldAllBe(issue => issue.MappingName == "status" && issue.FhirPath == "DiagnosticReport.status"
            && issue.Code == FhirConnectIssueCodes.DataType && issue.Severity == FhirConnectIssueSeverity.Warning
            && issue.DataTypeIssue!.Severity == ConversionIssueSeverity.Warning);
    }

    [Theory]
    [InlineData("value", """{"_type":"DV_QUANTITY","magnitude":17.0,"units":"/nL"}""", "valueQuantity")]
    [InlineData("value", """{"_type":"DV_TEXT","value":"text"}""", "valueString")]
    [InlineData("value", """{"_type":"DV_CODED_TEXT","value":"High","defining_code":{"terminology_id":{"value":"local"},"code_string":"at0001"}}""", "valueCodeableConcept")]
    [InlineData("effective", """{"_type":"DV_DATE_TIME","value":"2024-02-15T09:00:00Z"}""", "effectiveDateTime")]
    [InlineData("effective.as(instant)", """{"_type":"DV_DATE_TIME","value":"2024-02-15T09:00:00Z"}""", "effectiveInstant")]
    public void GivenAChoiceTarget_WhenMappingADataValue_ThenTheCastOrTheRmPreferenceTableChoosesTheType(string fhirPath, string value, string expectedKey)
    {
        var observation = SingleResource(Run(SingleMapping($"$resource.{fhirPath}"), WithElement(value)));

        observation.ContainsKey(expectedKey).ShouldBeTrue(observation.ToJsonString());
    }

    [Fact]
    public void GivenAMappingTypeHint_WhenTheTargetIsAChoice_ThenTheHintChoosesTheTypeOverThePreferenceTable()
    {
        var converter = new StubConverter(new ConversionResult<FhirValue>(
            new FhirValue("string", Ignixa.Abstractions.FhirVersion.R4, JsonValue.Create("High"), null), Fidelity.Lossless, []));

        var result = Run(SingleMapping("$resource.value", type: "STRING"), WithElement("""{"_type":"DV_CODED_TEXT","value":"High","defining_code":{"terminology_id":{"value":"local"},"code_string":"at0001"}}"""), converter: converter);

        converter.Requests.ShouldBe([("DV_CODED_TEXT", "string")]);
        ((string?)SingleResource(result)["valueString"]).ShouldBe("High");
    }

    [Fact]
    public void GivenAChoiceThatAllowsNoPreferredTypeOfTheValue_WhenMapping_ThenAnAmbiguousTypeIssueIsReportedAndNothingWritten()
    {
        var result = Run(SingleMapping("$resource.effective"), WithElement("""{"_type":"DV_TEXT","value":"text"}"""));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code, issue.MappingName, issue.FhirPath).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.AmbiguousType, "value", "Observation.effective"));
        issue.OpenEhrPath.ShouldBe("/content[openEHR-EHR-OBSERVATION.test.v1][1]/data[at0001]/events[at0002][1]/data[at0003]/items[at0004][1]");
        result.Fidelity.ShouldBe(Fidelity.Lossy);
    }

    [Fact]
    public void GivenAnOrdinalTheConverterCannotMap_WhenMapping_ThenItsUnmappedResultIsCarriedWithItsPathAndSeverityAndTheBundleIsKept()
    {
        var result = Run(SingleMapping("$resource.value"), WithElement(DvOrdinal(2, "moderate", "at0002")));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.DataType, "Observation.value"));
        var converterIssue = issue.DataTypeIssue.ShouldNotBeNull();
        converterIssue.Severity.ShouldBe(ConversionIssueSeverity.Fatal);
        converterIssue.Path.ShouldBe("DV_ORDINAL");
    }

    [Fact]
    public void GivenAConverterResultWithAWarning_WhenMapping_ThenTheValueIsWrittenTheIssueKeepsItsLedgerRowAndTheResultIsLossy()
    {
        var converter = new StubConverter(new ConversionResult<FhirValue>(
            new FhirValue("string", Ignixa.Abstractions.FhirVersion.R4, JsonValue.Create("converted"), null),
            Fidelity.Lossy,
            [new ConversionIssue("DV_TEXT.formatting", ConversionIssueSeverity.Warning, "dv-text-to-string#dv-text.formatting", "formatting was not carried")]));

        var result = Run(SingleMapping("$resource.code.text"), WithElement("""{"_type":"DV_TEXT","value":"text"}"""), converter: converter);

        Text(SingleResource(result), "code", "text").ShouldBe("converted");
        result.Fidelity.ShouldBe(Fidelity.Lossy);
        var issue = result.Issues.ShouldHaveSingleItem();
        issue.DataTypeIssue.ShouldBe(new ConversionIssue("DV_TEXT.formatting", ConversionIssueSeverity.Warning, "dv-text-to-string#dv-text.formatting", "Information at this field was not carried (data-type converter, warning)."));
        converter.Requests.ShouldBe([("DV_TEXT", "string")]);
    }

    [Fact]
    public void GivenAnElementWithANullFlavourAtAValueChoice_WhenMapping_ThenANullFlavourIssueIsReportedAndNothingIsWritten()
    {
        var result = Run(SingleMapping("$resource.value"), TestComposition(Observation(Event("2024-02-15T10:00:00Z", NullFlavourElement("at0004")))));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        result.Issues.ShouldHaveSingleItem().Code.ShouldBe(FhirConnectIssueCodes.NullFlavour);
    }

    [Fact]
    public void GivenAnElementWithANullFlavourAtAValueCastToCodeableConcept_WhenMapping_ThenTheCastDoesNotMakeItADataAbsentReason()
    {
        var result = Run(SingleMapping("$resource.value.ofType(CodeableConcept)"), TestComposition(Observation(Event("2024-02-15T10:00:00Z", NullFlavourElement("at0004")))));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.NullFlavour, "Observation.value.ofType(CodeableConcept)"));
    }

    [Fact]
    public void GivenAnElementWithANullFlavourAtADataAbsentReason_WhenMapping_ThenItIsWrittenThroughTheConverter()
    {
        var result = Run(SingleMapping("$resource.dataAbsentReason"), TestComposition(Observation(Event("2024-02-15T10:00:00Z", NullFlavourElement("at0004")))));

        Text(SingleResource(result), "dataAbsentReason", "coding", "code").ShouldBe("unknown");
    }

    [Fact]
    public void GivenAStructuralNodeAtALeafMapping_WhenMapping_ThenItIsReportedAsNotADataValue()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "tree"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, WithElement("""{"_type":"DV_TEXT","value":"text"}"""));

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName).ShouldBe((FhirConnectIssueCodes.UnsupportedConstruct, "tree"));
        issue.Message.ShouldContain("ITEM_TREE is not a data value");
    }

    [Fact]
    public void GivenAValueTheConverterCannotMap_WhenMapping_ThenNoIssueMessageRepeatsTheClinicalValue()
    {
        var result = Run(SingleMapping("$resource.effective.as(dateTime)"), WithElement("""{"_type":"DV_TEXT","value":"patient-secret-42"}"""));

        result.Issues.ShouldNotBeEmpty();
        result.Issues.ShouldAllBe(issue => !issue.Message.Contains("patient-secret-42"));
    }

    [Fact]
    public void GivenAConverterIssueWhoseMessageQuotesTheSourceValue_WhenMapping_ThenTheWholeIssueKeepsPathSeverityAndLedgerRowButNotTheValue()
    {
        var result = Run(SingleMapping("$resource.effective.as(dateTime)"), WithElement("""{"_type":"DV_DATE_TIME","value":"2024-99-99T10:00:00Z"}"""));

        var issue = result.Issues.ShouldHaveSingleItem();
        issue.ShouldBe(new FhirConnectIssue(
            FhirConnectIssueSeverity.Warning,
            FhirConnectIssueCodes.DataType,
            "mapping 'value': the DV_DATE_TIME value cannot be converted to FHIR dateTime (dv-date-time-to-date-time#dv-date-time.value)",
            "maps/OBSERVATION.a.yml",
            14,
            3,
            string.Empty,
            FhirPath: "Observation.effective.as(dateTime)",
            OpenEhrPath: "/content[openEHR-EHR-OBSERVATION.test.v1][1]/data[at0001]/events[at0002][1]/data[at0003]/items[at0004][1]",
            MappingName: "value",
            DataTypeIssue: new ConversionIssue("DV_DATE_TIME.value", ConversionIssueSeverity.Fatal, "dv-date-time-to-date-time#dv-date-time.value", "The value was not converted (data-type converter, fatal).")));
        issue.ToString().ShouldNotContain("2024-99-99");
    }

    [Theory]
    [InlineData(null, new[] { "seen" })]
    [InlineData("$archetype/data[at0001]/events[at0002]", new[] { "seen", "seen" })]
    [InlineData("$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]", new[] { "seen" })]
    [InlineData("$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0099]", new[] { "seen" })]
    public void GivenAWithValueConstant_WhenMapping_ThenALeafWritesItOncePerInvocationOrOncePerEventSliceAsOpenFhirDoes(string? openEhrPath, string[] expected)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "constant"
                  with:
                    fhir: "$resource.note.text"
                {{(openEhrPath is null ? string.Empty : $"    openehr: \"{openEhrPath}\"\n")}}    value: "seen"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(
            Event("2024-02-15T10:00:00Z", Element("at0004", DvText("first"))),
            Event("2024-02-15T11:00:00Z", Element("at0004", DvText("second"))))));

        Items(SingleResource(result), "note").Select(note => (string?)note!["text"]).ShouldBe(expected);
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("$archetype/data/events")]
    [InlineData("$archetype/state/events[at0099]")]
    [InlineData("$archetype/data/events/time/..")]
    public void GivenALeafConstantOnADeclaredEventPath_WhenNoEventExists_ThenNoSliceIsWritten(string path)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: event
                  with:
                    openehr: "{{path}}"
                    fhir: "$resource.note.text"
                    value: "seen"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation()));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("$archetype/data[at0001]/nosuch", FhirConnectIssueCodes.UnresolvedPath)]
    [InlineData("$archetype/data[at0001", FhirConnectIssueCodes.UnresolvedPath)]
    public void GivenAWithValueConstantOnAnInvalidOpenEhrPath_WhenMapping_ThenNothingIsWrittenAndOnlyThePathIsReported(string openEhrPath, string code)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "constant"
                  with:
                    fhir: "$resource.status"
                    openehr: "{{openEhrPath}}"
                    value: "final"
                - name: "code"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, WithElement("""{"_type":"DV_TEXT","value":"code"}"""));

        SingleResource(result).ContainsKey("status").ShouldBeFalse();
        result.Issues.Select(issue => (issue.Code, issue.MappingName)).ShouldBe([(code, "constant")]);
    }

    [Fact]
    public void GivenAWithValueConstantOnAMappingWithFollowedByAndData_WhenMapping_ThenItIsWrittenOnceAndTheChildrenDoNotRun()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "constant"
                  with:
                    fhir: "$resource.note.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[openEHR-EHR-CLUSTER.test.v1]"
                    value: "seen"
                  followedBy:
                    mappings:
                      - name: "child"
                        with:
                          fhir: "$resource.component.code.text"
                          openehr: "items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event(
            "2024-02-15T10:00:00Z",
            Cluster(ClusterArchetype, Element("at0004", DvText("first"))),
            Cluster(ClusterArchetype, Element("at0004", DvText("second")))))));

        var observation = SingleResource(result);
        Items(observation, "note").Select(note => (string?)note!["text"]).ShouldBe(["seen"]);
        observation.ContainsKey("component").ShouldBeFalse();
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAWithValueConstantOnEventsWithFollowedBy_WhenMapping_ThenEachEventSliceGetsTheConstantAndRunsTheChildren()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "event"
                  with:
                    fhir: "$resource.component.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]"
                    value: "event"
                  followedBy:
                    mappings:
                      - name: "identifier"
                        with:
                          fhir: "$resource.identifier.value"
                          openehr: "data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(
            Event("2024-02-15T10:00:00Z", Element("at0004", DvText("first"))),
            Event("2024-02-15T11:00:00Z", Element("at0004", DvText("second"))))));

        var observation = SingleResource(result);
        Items(observation, "component").Select(component => Text(component, "code", "text")).ShouldBe(["event", "event"]);
        Items(observation, "identifier").Select(identifier => (string?)identifier!["value"]).ShouldBe(["first", "second"]);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAWithValueConstantWithAnOmittedSourcePathAndFollowedBy_WhenMapping_ThenTheConstantIsWrittenOnceAndTheChildrenRun()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "constant"
                  with:
                    fhir: "$resource.code.text"
                    value: "fixed"
                  followedBy:
                    mappings:
                      - name: "identifier"
                        with:
                          fhir: "$resource.identifier.value"
                          openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, WithElement("""{"_type":"DV_TEXT","value":"first"}"""));

        var observation = SingleResource(result);
        Text(observation, "code", "text").ShouldBe("fixed");
        Items(observation, "identifier").Select(identifier => (string?)identifier!["value"]).ShouldBe(["first"]);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAWithValueConstantWithAnExplicitAbsentSourcePathAndFollowedBy_WhenMapping_ThenNothingIsWrittenAsInOpenFhir()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "constant"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0099]"
                    value: "fixed"
                  followedBy:
                    mappings:
                      - name: "identifier"
                        with:
                          fhir: "$resource.identifier.value"
                          openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, WithElement("""{"_type":"DV_TEXT","value":"first"}"""));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAWithValueConstantOnAFhirToOpenEhrMapping_WhenMapping_ThenItDoesNotApply()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "constant"
                  with:
                    fhir: "$resource.status"
                    value: "final"
                  unidirectional: "fhir->openehr"
                - name: "code"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, WithElement("""{"_type":"DV_TEXT","value":"code"}"""));

        SingleResource(result).ContainsKey("status").ShouldBeFalse();
        result.Issues.ShouldBeEmpty();
    }

    private static FhirConnectRepository SingleMapping(string fhirPath, string? type = null) => Load(
        MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
            - name: "value"
              with:
                fhir: "{{fhirPath}}"
                openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
            {{(type is null ? string.Empty : $"    type: \"{type}\"")}}
            """),
        Context("OBSERVATION.a", ["OBSERVATION.a"]));

    private static Ignixa.OpenEhr.Rm.Composition WithElement(string value) =>
        TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", value))));

}
