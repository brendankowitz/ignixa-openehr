// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// Values in the FHIR → openEHR direction: the RM type a value converts to, the R5 result rule per value (a usable lossy
/// value is staged with warnings, an unmapped one is omitted alone), value-free converter diagnostics, the template's
/// coding context and the null-flavour role.
/// </summary>
public class ToOpenEhrValueTests
{
    private const string Items = "$archetype/data[at0001]/events[at0002]/data[at0003]/items";

    private static FhirConnectResult<Composition> RunLeaf(string fhir, string openEhr, string extra = "", string type = "")
    {
        var typeLine = type.Length == 0 ? string.Empty : $"\n  type: \"{type}\"";
        return ToOpenEhrWalkTests.Run(
            ToOpenEhrWalkTests.PressureMappings + $"\n- name: \"leaf\"\n  with: {{ fhir: \"{fhir}\", openehr: \"{openEhr}\" }}{typeLine}",
            ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: extra));
    }

    private static FhirConnectIssue[] LeafIssues(FhirConnectResult<Composition> result) => [.. result.Issues.Where(issue => issue.MappingName == "leaf")];

    [Fact]
    public void GivenAValueTheConverterCannotMap_WhenConverted_ThenOnlyThatValueIsOmittedAndTheResultIsUnmapped()
    {
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"value\":120,\"code\":\"mm[Hg]\"", "\"value\":120", StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, json);

        var composition = InboundHarness.Value(result);
        ToOpenEhrWalkTests.Magnitudes(composition, InboundTemplate.Systolic).ShouldBeEmpty();
        ToOpenEhrWalkTests.Magnitudes(composition, InboundTemplate.Diastolic).ShouldBe([80]);
        var issue = InboundHarness.Mapped(result).ShouldHaveSingleItem(InboundHarness.Describe(result));
        issue.Code.ShouldBe(FhirConnectIssueCodes.DataType);
        issue.Severity.ShouldBe(FhirConnectIssueSeverity.Warning);
        issue.DataTypeIssue.ShouldNotBeNull().Severity.ShouldBe(ConversionIssueSeverity.Fatal);
        issue.DataTypeIssue.Message.ShouldBe("The value was not converted (data-type converter, fatal).");
        issue.FhirPath.ShouldBe("Observation.component[2].valueQuantity");
        issue.MappingName.ShouldBe("value");
        issue.OpenEhrPath.ShouldBe(InboundTemplate.Systolic);
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenALossyButUsableValue_WhenConverted_ThenItIsStagedWithAPositionedValueFreeWarning()
    {
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"value\":120,\"code\":\"mm[Hg]\"",
            "\"value\":120,\"code\":\"mm[Hg]\",\"extension\":[{\"url\":\"http://example.org/SECRET-url\",\"valueString\":\"SECRET-value\"}]", StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, json);

        ToOpenEhrWalkTests.Magnitudes(InboundHarness.Value(result), InboundTemplate.Systolic).ShouldBe([120]);
        InboundHarness.Mapped(result).ShouldNotBeEmpty();
        InboundHarness.Mapped(result).ShouldAllBe(issue => issue.Code == FhirConnectIssueCodes.DataType && issue.DataTypeIssue!.Severity == ConversionIssueSeverity.Warning);
        result.Fidelity.ShouldBe(Fidelity.Lossy);
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenATargetWithSeveralTypes_WhenTheFhirTypeHasAnAdmittedPreference_ThenThatTypeIsChosen()
    {
        var result = RunLeaf("$resource.value", Items + "[at0008]", extra: ""","valueBoolean":true""");

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Either + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvBoolean>().Value.ShouldBeTrue();
        LeafIssues(result).ShouldBeEmpty();
    }

    [Fact]
    public void GivenATargetWithSeveralTypes_WhenNoAdmittedTypeIsPreferred_ThenTheValueIsAmbiguousAndOmitted()
    {
        var result = RunLeaf("$resource.code.text", Items + "[at0008]");

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Either).ShouldBeEmpty();
        var issue = LeafIssues(result).ShouldHaveSingleItem();
        issue.Code.ShouldBe(FhirConnectIssueCodes.AmbiguousType);
        issue.Message.ShouldContain("DV_COUNT, DV_BOOLEAN");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenAnExplicitMappingTypeThatDoesNotAcceptTheFhirType_WhenConverted_ThenTheValueIsAmbiguousAndOmitted()
    {
        var result = RunLeaf("$resource.code.text", Items + "[at0007]", type: "QUANTITY");

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Comment).ShouldBeEmpty();
        LeafIssues(result).ShouldHaveSingleItem().Code.ShouldBe(FhirConnectIssueCodes.AmbiguousType);
    }

    [Fact]
    public void GivenAnExplicitMappingTypeThatAcceptsTheFhirType_WhenConverted_ThenTheValueMaps()
    {
        var result = RunLeaf("$resource.code.text", Items + "[at0007]", type: "STRING");

        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), InboundTemplate.Comment).ShouldBe(["bp"]);
        LeafIssues(result).ShouldBeEmpty();
    }

    [Fact]
    public void GivenACodedTargetBoundToATerminology_WhenABareCodeIsConverted_ThenTheTemplatesTerminologyIsItsCodingContext()
    {
        // A bare FHIR code carries no system; the converter takes it from the selected coded constraint (local).
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"status\":\"final\"", "\"status\":\"at0011\"", StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run(
            ToOpenEhrWalkTests.PressureMappings + "\n- name: \"leaf\"\n  with: { fhir: \"$resource.status\", openehr: \"" + Items + "[at0006]\" }", json);

        var status = InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Status + "/value").ShouldHaveSingleItem(InboundHarness.Describe(result)).ShouldBeOfType<DvCodedText>();
        status.DefiningCode!.TerminologyId!.Value.ShouldBe("local");
        status.DefiningCode.CodeString.ShouldBe("at0011");
    }

    [Fact]
    public void GivenADataAbsentReasonForAnElementsNullFlavour_WhenConverted_ThenItIsWrittenAsTheNullFlavour()
    {
        const string absent = ""","dataAbsentReason":{"coding":[{"system":"http://terminology.hl7.org/CodeSystem/data-absent-reason","code":"unknown"}]}""";
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: absent);

        var result = ToOpenEhrWalkTests.Run("""
            - name: "absent"
              with: { fhir: "$resource.dataAbsentReason", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]/null_flavour" }
            """, json);

        var composition = InboundHarness.Value(result);
        InboundHarness.Select(composition, InboundTemplate.Systolic + "/null_flavour").ShouldHaveSingleItem().ShouldBeOfType<DvCodedText>().DefiningCode!.CodeString.ShouldBe("253");
        InboundHarness.Select(composition, InboundTemplate.Systolic + "/value").ShouldBeEmpty();
    }

    [Fact]
    public void GivenALeafMappingOnStructure_WhenConverted_ThenItIsNotADataValue()
    {
        var result = RunLeaf("$resource.code.text", "$archetype/data[at0001]/events[at0002]/data[at0003]");

        LeafIssues(result).ShouldHaveSingleItem().Code.ShouldBe(FhirConnectIssueCodes.UnsupportedConstruct);
    }

    [Fact]
    public void GivenAPartyTargetWithoutALiteralReference_WhenConverted_ThenTheCallersValueIsKeptAndTheReferenceIsReported()
    {
        // The party adapter (ToOpenEhrPartyTests) needs a reference resolved within the source; a display names nothing.
        var result = RunLeaf("$resource.performer", "$composition/composer", extra: ""","performer":[{"display":"SECRET-name"}]""");

        InboundHarness.Value(result).Composer.ShouldBeOfType<PartySelf>();
        LeafIssues(result).Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.UnresolvedReference, FhirConnectIssueCodes.MappingSkipped]);
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenACallerSuppliedConverter_WhenItsIssueSpellsSourceText_ThenNeitherItsPathNorItsLedgerRowIsShown()
    {
        var converter = new InboundConverter(new ConversionIssue("PatientABC", ConversionIssueSeverity.Warning, "PatientABC", "PatientABC was not carried."));
        var repository = ToOpenEhrWalkTests.Repository(ToOpenEhrWalkTests.PressureMappings);

        var result = new FhirConnectEngine(repository, converter, [InboundTemplate.Template])
            .ToOpenEhr(InboundHarness.Node(ToOpenEhrWalkTests.Pressure("o1", 120, 80)), InboundTemplate.TemplateId, InboundHarness.Context(InboundTemplate.TemplateId));

        ToOpenEhrWalkTests.Magnitudes(InboundHarness.Value(result), InboundTemplate.Systolic).ShouldBe([120]);
        var issue = result.Issues.First(issue => issue.Code == FhirConnectIssueCodes.DataType);
        issue.DataTypeIssue.ShouldNotBeNull().Path.ShouldBe("Quantity");
        issue.DataTypeIssue.LedgerRow.ShouldBeNull();
        InboundHarness.ShouldNotDisclose(result, "PatientABC");
    }

    [Theory]
    [InlineData("31415926", "31415926")]
    [InlineData("1234567890", "1234567890")]
    [InlineData("1].foo[2", "foo")]
    [InlineData("1].secretName", "secretName")]
    [InlineData("a.b", "a.b")]
    [InlineData("x[1].y", "x[1]")]
    [InlineData("urn:secret.extension[1].name", "secret")]
    public void GivenAnUnknownExtensionWithAHostileUrl_WhenTheEngineConverterReportsIt_ThenThePathKeepsNoneOfTheUrl(string url, string marker)
    {
        // The engine's own converter keys an unknown extension by its URL: whatever the URL spells (an index, a step, a
        // name) must not reach the path.
        var json = ToOpenEhrWalkTests.Pressure("o1", 120, 80)
            .Replace("\"valueQuantity\":{\"value\":120,", "\"valueQuantity\":{\"value\":120,\"extension\":[{\"url\":\"" + url + "\",\"valueString\":\"x\"}],", StringComparison.Ordinal);

        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings, json);

        ToOpenEhrWalkTests.Magnitudes(InboundHarness.Value(result), InboundTemplate.Systolic).ShouldBe([120]);
        var issue = result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.DataType && issue.DataTypeIssue?.Path?.Contains("extension", StringComparison.Ordinal) == true)
            .ShouldHaveSingleItem(InboundHarness.Describe(result));
        issue.DataTypeIssue!.Path.ShouldBe("Quantity.extension");
        InboundHarness.ShouldNotDisclose(result, marker);
    }

    [Fact]
    public void GivenAMappedStartTime_WhenConverted_ThenTheMappedValueWinsOverTheCallers()
    {
        var result = RunLeaf("$resource.issued", "$composition/context/start_time", extra: ""","issued":"2024-03-05T08:00:00Z" """);

        InboundHarness.Value(result).Context!.StartTime!.Value.ShouldBe("2024-03-05T08:00:00Z");
    }

    [Fact]
    public void GivenAManagedFieldAndAnExplicitLeafWithFollowedBy_WhenConverted_ThenBothTakeTheValueAndTheChildrenRun()
    {
        var result = ToOpenEhrWalkTests.Run(ToOpenEhrWalkTests.PressureMappings + """

            - name: "start"
              with: { fhir: "$resource.issued", openehr: "$composition/context/start_time" }
              followedBy:
                mappings:
                  - name: "startChild"
                    with: { fhir: "$resource.code.text", openehr: "$composition/context/other_context[at0001]/items[at0002]" }
            - name: "time"
              with: { fhir: "$resource.issued", openehr: "$archetype/data[at0001]/events[at0002]/time" }
              followedBy:
                mappings:
                  - name: "timeChild"
                    with: { fhir: "$resource.code.text", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
            """, ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: ""","issued":"2024-03-05T08:00:00Z" """));

        var composition = InboundHarness.Value(result);
        composition.Context!.StartTime!.Value.ShouldBe("2024-03-05T08:00:00Z");
        InboundHarness.Select(composition, InboundTemplate.Event + "/time").ShouldHaveSingleItem().ShouldBeOfType<DvDateTime>().Value.ShouldBe("2024-03-05T08:00:00Z");
        ToOpenEhrWalkTests.Texts(composition, InboundTemplate.Note).ShouldBe(["bp"]);
        ToOpenEhrWalkTests.Texts(composition, InboundTemplate.Comment).ShouldBe(["bp"]);
    }
}
