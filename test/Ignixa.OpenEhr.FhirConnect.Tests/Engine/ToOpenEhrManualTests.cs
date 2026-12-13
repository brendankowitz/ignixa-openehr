// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// Manual items and <c>with.value</c> constants in the FHIR → openEHR direction: one typed atomic write per applicable
/// item, dispatched on the item's own FHIR condition; FHIR-side constants are never read as openEHR assignments.
/// </summary>
public class ToOpenEhrManualTests
{
    private const string StatusMapping = """
        - name: "status"
          with: { fhir: "$resource", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0006]" }
          manual:
            - name: "registered"
              fhir:
                - { path: "status", value: "registered" }
              openehr:
                - { path: "defining_code/terminology_id", value: "local" }
                - { path: "defining_code/code_string", value: "at0010" }
                - { path: "value", value: "Registered" }
              fhirCondition: { targetRoot: "$fhirRoot", targetAttribute: "status", operator: "one of", criteria: "registered" }
            - name: "final"
              fhir:
                - { path: "status", value: "final" }
              openehr:
                - { path: "defining_code/terminology_id", value: "local" }
                - { path: "defining_code/code_string", value: "at0011" }
                - { path: "value", value: "Final" }
              fhirCondition: { targetRoot: "$fhirRoot", targetAttribute: "status", operator: "one of", criteria: "final" }
        """;

    private static FhirConnectResult<Composition> Run(string mappings, string status = "final", string extra = "") =>
        ToOpenEhrWalkTests.Run(mappings, ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: extra).Replace("\"status\":\"final\"", $"\"status\":\"{status}\"", StringComparison.Ordinal));

    private static DvCodedText? Status(FhirConnectResult<Composition> result) =>
        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Status + "/value").Cast<DvCodedText>().SingleOrDefault();

    [Theory]
    [InlineData("final", "at0011", "Final")]
    [InlineData("registered", "at0010", "Registered")]
    public void GivenManualItemsUnderFhirConditions_WhenConverted_ThenTheApplicableItemIsOneCodedTextWrite(string status, string code, string text)
    {
        var result = Run(StatusMapping, status);

        var coded = Status(result).ShouldNotBeNull(InboundHarness.Describe(result));
        coded.Value.ShouldBe(text);
        coded.DefiningCode!.TerminologyId!.Value.ShouldBe("local");
        coded.DefiningCode.CodeString.ShouldBe(code);
        result.Issues.ShouldNotContain(issue => issue.MappingName == "status", InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenNoApplicableItem_WhenConverted_ThenNothingIsWrittenAndNothingIsReported()
    {
        var result = Run(StatusMapping, "amended");

        Status(result).ShouldBeNull();
        result.Issues.ShouldNotContain(issue => issue.MappingName == "status");
    }

    [Fact]
    public void GivenTheBloodPressureShorthand_WhenConverted_ThenTerminologyValueAndDefiningCodeFormOneCodedText()
    {
        var result = Run("""
            - name: "position"
              with: { openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0006]", fhir: "$resource" }
              manual:
                - name: "position"
                  openehr:
                    - { path: "terminology_id", value: "local" }
                    - { path: "value", value: "Final" }
                    - { path: "defining_code", value: "at0011" }
            """);

        var coded = Status(result).ShouldNotBeNull(InboundHarness.Describe(result));
        (coded.Value, coded.DefiningCode!.CodeString).ShouldBe(("Final", "at0011"));
    }

    [Fact]
    public void GivenAWholeValueEntry_WhenConverted_ThenItIsOnePlainText()
    {
        var result = Run("""
            - name: "remark"
              with: { openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]", fhir: "$resource" }
              manual:
                - name: "remark"
                  openehr:
                    - { path: "$openehrRoot", value: "confounding factor" }
            """);

        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), InboundTemplate.Comment).ShouldBe(["confounding factor"]);
    }

    [Theory]
    [InlineData("""- { path: "function", value: "result interpreter" }""")]
    [InlineData("""- { path: "defining_code/code_string", value: "at0011" }""")]
    [InlineData("- { path: \"value\", value: \"a\" }\n        - { path: \"value\", value: \"b\" }")]
    public void GivenAnEntryThatCannotBeLowered_WhenConverted_ThenTheItemWritesNothingAndIsReported(string entries)
    {
        var result = Run($$"""
            - name: "odd"
              with: { openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0006]", fhir: "$resource" }
              manual:
                - name: "odd"
                  openehr:
                    {{entries}}
            """);

        Status(result).ShouldBeNull();
        result.Issues.Where(issue => issue.MappingName == "odd").ShouldHaveSingleItem().Code.ShouldBe(FhirConnectIssueCodes.UnsupportedConstruct);
    }

    [Fact]
    public void GivenAManualItemForTheOtherDirection_WhenConverted_ThenItIsSkipped()
    {
        var result = Run(System.Text.RegularExpressions.Regex.Replace(StatusMapping, "(  - name: \"final\")(\r?\n)", "$1$2      unidirectional: \"openehr->fhir\"$2"));

        Status(result).ShouldBeNull();
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void GivenAnExplicitEmptyCondition_WhenTheMappedSourceIsAbsent_ThenTheItemActsOnceAtTheEnclosingScope(bool notes, bool written)
    {
        const string mappings = """
            - name: "noNotes"
              with: { fhir: "$resource.note", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
              manual:
                - name: "none"
                  openehr:
                    - { path: "$openehrRoot", value: "no notes" }
                  fhirCondition: { targetRoot: "$resource", targetAttribute: "note", operator: "empty" }
            """;

        var result = Run(mappings, extra: notes ? ""","note":[{"text":"a"},{"text":"b"}]""" : string.Empty);

        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), InboundTemplate.Comment).ShouldBe(written ? ["no notes"] : []);
    }

    [Theory]
    [InlineData("Observation/missing", false)]
    [InlineData(null, true)]
    public void GivenASelectorWhoseReferencesFailToResolve_WhenItMatchesNothing_ThenNoAbsenceActionIsTaken(string? member, bool written)
    {
        // A selector that skipped an unresolved reference did not establish absence; one with nothing to resolve did.
        const string mappings = """
            - name: "noMembers"
              unidirectional: "fhir->openehr"
              with: { fhir: "$resource.hasMember.resolve()", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
              manual:
                - name: "none"
                  openehr:
                    - { path: "$openehrRoot", value: "no members" }
                  fhirCondition: { targetRoot: "$resource", targetAttribute: "note", operator: "empty" }
            """;

        var result = Run(mappings, extra: member is null ? string.Empty : $$$""","hasMember":[{"reference":"{{{member}}}"}]""");

        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), InboundTemplate.Comment).ShouldBe(written ? ["no members"] : [], InboundHarness.Describe(result));
        if (!written)
        {
            result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnresolvedReference && issue.MappingName == "noMembers");
        }
    }

    [Theory]
    [InlineData("notte", false)]
    [InlineData("issued", true)]
    public void GivenASelectorAndAnEmptyItemOnAnotherMember_WhenTheSelectorMatchesNothing_ThenOnlyAKnownAbsentMemberActsAsAbsence(string member, bool written)
    {
        // The note is populated; a misspelled selector (notte) selects nothing but does not show that it is absent.
        var mappings = $$"""
            - name: "noNotes"
              with: { fhir: "$resource.{{member}}", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
              manual:
                - name: "none"
                  openehr:
                    - { path: "$openehrRoot", value: "nothing noted" }
                  fhirCondition: { targetRoot: "$resource", targetAttribute: "interpretation", operator: "empty" }
            """;

        var result = Run(mappings, extra: ""","note":[{"text":"a"}]""");

        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), InboundTemplate.Comment).ShouldBe(written ? ["nothing noted"] : [], InboundHarness.Describe(result));
        if (member == "notte")
        {
            var issue = result.Issues.Where(issue => issue.MappingName == "noNotes").ShouldHaveSingleItem(InboundHarness.Describe(result));
            issue.Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
            issue.Line.ShouldBeGreaterThan(0);
        }
    }

    [Fact]
    public void GivenANonEmptyConditionAndAnAbsentSource_WhenConverted_ThenNoAbsenceActionIsTaken()
    {
        const string mappings = """
            - name: "noNotes"
              with: { fhir: "$resource.note", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
              manual:
                - name: "none"
                  openehr:
                    - { path: "$openehrRoot", value: "no notes" }
                  fhirCondition: { targetRoot: "$resource", targetAttribute: "note", operator: "not of", criteria: "x" }
            """;

        ToOpenEhrWalkTests.Texts(InboundHarness.Value(Run(mappings)), InboundTemplate.Comment).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("fhir->openehr", true)]
    [InlineData(null, false)]
    public void GivenAWithValueConstant_WhenConverted_ThenItTargetsOpenEhrOnlyWhenTheMappingIsFhirToOpenEhr(string? direction, bool written)
    {
        var unidirectional = direction is null ? string.Empty : $"\n  unidirectional: \"{direction}\"";
        var mappings = $"- name: \"constant\"{unidirectional}\n  with: {{ fhir: \"$resource.status\", openehr: \"$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]\", value: \"constant text\" }}";

        var result = Run(mappings);

        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), InboundTemplate.Comment).ShouldBe(written ? ["constant text"] : []);
        result.Issues.ShouldNotContain(issue => issue.MappingName == "constant");
    }

    [Fact]
    public void GivenFhirSideManualConstantsOnly_WhenConverted_ThenTheyAreNotReadAsOpenEhrAssignments()
    {
        var result = Run("""
            - name: "loinc"
              with: { fhir: "$resource.code", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
              manual:
                - name: "loinc"
                  fhir:
                    - { path: "coding.code", value: "8480-6" }
            """);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Comment).ShouldBeEmpty();
        result.Fidelity.ShouldNotBe(Fidelity.Unmapped);
    }
}
