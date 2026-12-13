// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineFixtures;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>Conditions are input-side in openEHR to FHIR: openehrCondition filters matches, fhirCondition creates and filters nothing (but openFHIR's type guard).</summary>
public class EngineConditionTests
{
    [Theory]
    [InlineData("$resource.effective.as(DateTimeType)", "Period", false)]
    [InlineData("$resource.effective", "DateTimeType", true)]
    public void GivenAPopulatedDateTime_WhenTheTypeGuardUsesAnAlias_ThenItUsesTheWriterType(string path, string criterion, bool runs)
    {
        var repository = Load(MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
            - name: date
              with: { fhir: "$resource.effective.as(DateTimeType)", value: "2024-02" }
            - name: guarded
              with: { fhir: "$resource.status", value: final }
              fhirCondition:
                targetRoot: "{{path}}"
                operator: type
                criteria: "{{criterion}}"
            """), Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation()));

        var resource = SingleResource(result);
        Text(resource, "effectiveDateTime").ShouldBe("2024-02");
        ((string?)resource["status"]).ShouldBe(runs ? "final" : null);
        result.Issues.Select(issue => issue.Code).ShouldBe(runs ? [] : [FhirConnectIssueCodes.MappingSkipped]);
    }

    [Theory]
    [InlineData("one of", "criteria: \"at0018\"", new[] { "final" })]
    [InlineData("one of", "criteria: \"at0099\"", new string[0])]
    [InlineData("not of", "criteria: \"at0018\"", new[] { "partial" })]
    [InlineData("not empty", "", new[] { "final", "partial" })]
    [InlineData("empty", "", new string[0])]
    public void GivenAnOpenEhrConditionOnTheMatch_WhenMapping_ThenOnlyMatchesSatisfyingItAreMapped(string op, string criteria, string[] expected)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "notes"
                  with:
                    fhir: "$resource.component.code"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0006]"
                  openehrCondition:
                    targetRoot: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0006]"
                    targetAttribute: "defining_code/code_string"
                    operator: "{{op}}"
                    {{criteria}}
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event(
            "2024-02-15T10:00:00Z",
            Element("at0006", DvCoded("final", "local", "at0018")),
            Element("at0006", DvCoded("partial", "local", "at0016"))))));

        Items(Resources(result.Value.ShouldNotBeNull()).SingleOrDefault(), "component").Select(component => Text(component, "code", "text")).ShouldBe(expected);
    }

    [Theory]
    [InlineData("DV_DATE_TIME", "2024-02-15T09:00:00Z")]
    [InlineData("DV_INTERVAL", null)]
    public void GivenATypeCondition_WhenMapping_ThenTheMappingRunsOnlyForTheMatchingRmType(string type, string? expected)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "effective"
                  with:
                    fhir: "$resource.effective.as(dateTime)"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]"
                  openehrCondition:
                    targetRoot: "$archetype/data[at0001]/events[at0002]/data[at0003]"
                    targetAttribute: "items[at0007]"
                    operator: "type"
                    criteria: "{{type}}"
                - name: "code"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("x")), Element("at0007", DvDateTime("2024-02-15T09:00:00Z"))))));

        ((string?)SingleResource(result)["effectiveDateTime"]).ShouldBe(expected);
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"_type":"DV_IDENTIFIER","issuer":"https://example.org/specimens","id":"BP_000001"}""", "reference")]
    [InlineData("""{"_type":"DV_TEXT","value":"BP_000001"}""", "identifier")]
    public void GivenLinksConditionsOnAnElementWithoutLinks_WhenMapping_ThenAnIdentifierCountsAsLinkedAsInOpenFhirAndOtherValuesDoNot(string value, string expectedBranch)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "specimen"
                  with:
                    fhir: "$resource.specimen"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0026]"
                    type: "NONE"
                  followedBy:
                    mappings:
                      - name: "identifier"
                        with:
                          fhir: "$fhirRoot.as(Reference).display"
                          openehr: "$openehrRoot"
                        openehrCondition:
                          targetRoot: "$openehrRoot"
                          targetAttribute: "links"
                          operator: "empty"
                      - name: "reference"
                        with:
                          fhir: "$fhirRoot"
                          openehr: "$reference"
                        openehrCondition:
                          targetRoot: "$openehrRoot"
                          targetAttribute: "links"
                          operator: "not empty"
                        reference:
                          resourceType: "Specimen"
                          mappings:
                            - name: "note"
                              with:
                                fhir: "$fhirRoot.note.text"
                                openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("specimen note")), Element("at0026", value)))));

        var specimen = SingleResource(result)["specimen"]!.AsObject();
        (specimen.ContainsKey("reference") ? "reference" : "identifier").ShouldBe(expectedBranch);
    }

    [Fact]
    public void GivenAFhirConditionOneOf_WhenMapping_ThenNoCodingIsSynthesizedFromIt()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "systolic"
                  with:
                    fhir: "$resource.component"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]"
                  fhirCondition:
                    targetRoot: "$resource.component"
                    targetAttribute: "code.coding.code"
                    operator: "one of"
                    criteria: "8480-6"
                  followedBy:
                    mappings:
                      - name: "text"
                        with:
                          fhir: "code.text"
                          openehr: "items[at0004]"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("systolic"))))));

        SingleResource(result)["component"]!.ToJsonString().ShouldBe("""[{"code":{"text":"systolic"}}]""");
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Observation", true)]
    [InlineData("CodeableConcept", false)]
    public void GivenAFhirTypeConditionOnTheResource_WhenMapping_ThenOpenFhirsTypeGuardComparesTheResourceType(string criterion, bool runs)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "code"
                  with:
                    fhir: "$resource.code"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0006]"
                  fhirCondition:
                    targetRoot: "$resource"
                    targetAttribute: "code"
                    operator: "type"
                    criteria: "{{criterion}}"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0006", DvCoded("final", "local", "at0018"))))));

        Resources(result.Value.ShouldNotBeNull()).Count.ShouldBe(runs ? 1 : 0);
        result.Issues.Select(issue => issue.Code).ShouldBe(runs ? [] : [FhirConnectIssueCodes.MappingSkipped]);
    }

    [Theory]
    [InlineData(true, "Quantity", false)]
    [InlineData(true, "string", true)]
    [InlineData(false, "Quantity", true)]
    public void GivenAFhirTypeConditionOnAnotherPathThanTheWrite_WhenMapping_ThenTheGuardReadsThatPathInTheOutputBuiltSoFar(bool valueWritten, string criterion, bool runs)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "value"
                  with:
                    fhir: "$resource.value"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0005]"
                - name: "code"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                  fhirCondition:
                    targetRoot: "$resource.value"
                    operator: "type"
                    criteria: "{{criterion}}"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));
        string[] items = valueWritten ? [Element("at0004", DvText("code")), Element("at0005", DvText("a string value"))] : [Element("at0004", DvText("code"))];

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", items))));

        ((string?)SingleResource(result)["code"]?["text"]).ShouldBe(runs ? "code" : null);
        var issues = result.Issues.Select(issue => (issue.Code, issue.MappingName, issue.FhirPath)).ToList();
        issues.ShouldBe(runs ? [] : [(FhirConnectIssueCodes.MappingSkipped, "code", "Observation.value")]);
    }

    [Fact]
    public void GivenAConditionWhoseTargetRootDoesNotParse_WhenMapping_ThenTheMappingIsSkippedWithAnUnresolvedPathIssue()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "code"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                  openehrCondition:
                    targetRoot: "$nowhere/items"
                    targetAttribute: "value"
                    operator: "not empty"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("x"))))));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.File).ShouldBe((FhirConnectIssueCodes.UnresolvedPath, "code", "maps/OBSERVATION.a.yml"));
    }

    [Fact]
    public void GivenAConditionOnAnAncestorWhoseAttributePathCrossesTheRepeatingEvent_WhenMapping_ThenOnlyTheMatchesOwnEventIsRead()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "note"
                  with:
                    fhir: "$resource.component.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                  openehrCondition:
                    targetRoot: "$archetype/data[at0001]"
                    targetAttribute: "events[at0002]/data[at0003]/items[at0006]/defining_code/code_string"
                    operator: "one of"
                    criteria: "at0018"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(
            Event("2024-02-15T10:00:00Z", Element("at0004", DvText("first")), Element("at0006", DvCoded("final", "local", "at0018"))),
            Event("2024-02-15T11:00:00Z", Element("at0004", DvText("second")), Element("at0006", DvCoded("partial", "local", "at0016"))))));

        Items(SingleResource(result), "component").Select(component => Text(component, "code", "text")).ShouldBe(["first"]);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenEventsWithDifferentNodeIdsAndAnUnqualifiedEventsStepInTheCondition_WhenMapping_ThenOnlyTheMatchesOwnEventIsRead()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "component"
                  with:
                    fhir: "$resource.component.code.text"
                    openehr: "$archetype/data[at0001]/events/data[at0003]/items[at0004]"
                  openehrCondition:
                    targetRoot: "$archetype/data[at0001]"
                    targetAttribute: "events/data[at0003]/items[at0006]/defining_code/code_string"
                    operator: "one of"
                    criteria: "at0018"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));
        var otherEvent = Event("2024-02-15T11:00:00Z", Element("at0004", DvText("second")), Element("at0006", DvCoded("partial", "local", "at0016")))
            .Replace("\"archetype_node_id\":\"at0002\"", "\"archetype_node_id\":\"at0009\"", StringComparison.Ordinal);

        var result = Run(repository, TestComposition(Observation(
            Event("2024-02-15T10:00:00Z", Element("at0004", DvText("first")), Element("at0006", DvCoded("final", "local", "at0018"))),
            otherEvent)));

        Items(SingleResource(result), "component").Select(component => Text(component, "code", "text")).ShouldBe(["first"]);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAConditionOnASiblingField_WhenMapping_ThenItIsUnalignedSoEachMatchIsSkippedWithAPositionedIssue()
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: "note"
                  with:
                    fhir: "$resource.note.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                  openehrCondition:
                    targetRoot: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0006]"
                    targetAttribute: "defining_code/code_string"
                    operator: "one of"
                    criteria: "at0018"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(
            Event("2024-02-15T10:00:00Z", Element("at0004", DvText("first")), Element("at0006", DvCoded("final", "local", "at0018"))),
            Event("2024-02-15T11:00:00Z", Element("at0004", DvText("second")), Element("at0006", DvCoded("partial", "local", "at0016"))))));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        result.Issues.Select(issue => (issue.Code, issue.MappingName, issue.Line, issue.FhirPath, issue.OpenEhrPath)).ShouldBe(
        [
            (FhirConnectIssueCodes.MappingSkipped, "note", 18, "$resource.note.text", $"/content[{ObservationArchetype}][1]/data[at0001]/events[at0002][1]/data[at0003]/items[at0004][1]"),
            (FhirConnectIssueCodes.MappingSkipped, "note", 18, "$resource.note.text", $"/content[{ObservationArchetype}][1]/data[at0001]/events[at0002][2]/data[at0003]/items[at0004][1]"),
        ]);
        result.Issues.ShouldAllBe(issue => issue.Message.Contains("not aligned"));
    }

    [Theory]
    [InlineData("$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]", "no_such_attribute", "empty")]
    [InlineData("$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]", "no_such_attribute", "not of")]
    [InlineData("$archetype/data[at0001]/no_such_attribute", "value", "empty")]
    [InlineData("$archetype/data[at0001]/no_such_attribute", "value", "not of")]
    public void GivenAConditionPathThatDoesNotResolve_WhenMapping_ThenEmptyOrNotOfDoesNotHoldAndTheMatchIsSkippedWithAnIssue(string targetRoot, string targetAttribute, string op)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "code"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                  openehrCondition:
                    targetRoot: "{{targetRoot}}"
                    targetAttribute: "{{targetAttribute}}"
                    operator: "{{op}}"
                    criteria: "anything"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("x"))))));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName, issue.OpenEhrPath).ShouldBe(
            (FhirConnectIssueCodes.UnresolvedPath, "code", $"/content[{ObservationArchetype}][1]/data[at0001]/events[at0002][1]/data[at0003]/items[at0004][1]"));
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("not of")]
    public void GivenAConditionWhoseTargetRootFindsNoDataAndWhoseAttributeNoReachableTypeHas_WhenMapping_ThenItDoesNotHoldAndIsAnUnresolvedPathIssue(string op)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "code"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                  openehrCondition:
                    targetRoot: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0099]"
                    targetAttribute: "value/defining_code/code_strin"
                    operator: "{{op}}"
                    criteria: "anything"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("x"))))));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName).ShouldBe((FhirConnectIssueCodes.UnresolvedPath, "code"));
        issue.Message.ShouldContain("'code_strin'");
    }

    [Theory]
    [InlineData("$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0099]", "../no_such_attribute", "empty", "'no_such_attribute'")]
    [InlineData("$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0099]", "../no_such_attribute", "not of", "'no_such_attribute'")]
    [InlineData("$composition", "../content", "empty", "cannot be validated")]
    [InlineData("$composition", "../content", "not of", "cannot be validated")]
    [InlineData("$archetype/data/events/data/items[at0099]", "defining_code/../null_flavour", "empty", "'null_flavour'")]
    [InlineData("$archetype/data/events/data/items[at0099]", "defining_code/../null_flavour", "not of", "'null_flavour'")]
    public void GivenAConditionAttributeWithAParentStep_WhenItsNamesCannotBeResolved_ThenTheConditionDoesNotHoldWithAnIssue(string targetRoot, string targetAttribute, string op, string message)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "code"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                  openehrCondition:
                    targetRoot: "{{targetRoot}}"
                    targetAttribute: "{{targetAttribute}}"
                    operator: "{{op}}"
                    criteria: "anything"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("x"))))));

        Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.MappingName).ShouldBe((FhirConnectIssueCodes.UnresolvedPath, "code"));
        issue.Message.ShouldContain(message);
    }

    [Theory]
    [InlineData("empty", "code_string", true)]
    [InlineData("not of", "code_string", true)]
    [InlineData("empty", "typo", false)]
    public void GivenANullFlavouredElement_WhenReadingAnImplicitValueAttribute_ThenOnlyValidPathsCountAsAbsent(string op, string leaf, bool valid)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: status
                  with: { fhir: "$resource.status", value: final, openehr: "$archetype/data/events/data/items[at0004]" }
                  openehrCondition:
                    targetRoot: "$archetype/data/events/data/items[at0004]"
                    targetAttribute: "defining_code/{{leaf}}"
                    operator: "{{op}}"
                    {{(op == "not of" ? "criteria: absent" : string.Empty)}}
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));
        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", NullFlavourElement("at0004")))));

        if (valid)
        {
            ((string?)SingleResource(result)["status"]).ShouldBe("final");
            result.Issues.ShouldBeEmpty();
        }
        else
        {
            Resources(result.Value.ShouldNotBeNull()).ShouldBeEmpty();
            var issue = result.Issues.ShouldHaveSingleItem();
            issue.Code.ShouldBe(FhirConnectIssueCodes.UnresolvedPath);
            issue.Message.ShouldContain("'typo'");
        }
    }

    [Theory]
    [InlineData("defining_code/../defining_code")]
    [InlineData("defining_code/../../null_flavour")]
    public void GivenAnAbsentCodedElement_WhenReturningThroughItsImplicitValue_ThenValidParentAttributesAreAbsentData(string attribute)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: status
                  with:
                    fhir: "$resource.status"
                    value: "final"
                  openehrCondition:
                    targetRoot: "$archetype/data/events/data/items[at0099]"
                    targetAttribute: "{{attribute}}"
                    operator: empty
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z"))));

        ((string?)SingleResource(result)["status"]).ShouldBe("final");
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("empty", true)]
    [InlineData("not of", true)]
    [InlineData("not empty", false)]
    [InlineData("one of", false)]
    public void GivenAConditionWhoseTargetRootFindsNoData_WhenMapping_ThenItIsEvaluatedAsAbsentWithoutAnIssue(string op, bool runs)
    {
        var repository = Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
                - name: "code"
                  with:
                    fhir: "$resource.code.text"
                    openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0004]"
                  openehrCondition:
                    targetRoot: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0099]"
                    targetAttribute: "value"
                    operator: "{{op}}"
                    criteria: "anything"
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation(Event("2024-02-15T10:00:00Z", Element("at0004", DvText("x"))))));

        Resources(result.Value.ShouldNotBeNull()).Count.ShouldBe(runs ? 1 : 0);
        result.Issues.ShouldBeEmpty();
    }
}
