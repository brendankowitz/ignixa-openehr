// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>Checks the typed loader adds where the pinned schema is open (manual items, with.type, condition semantics, directions).</summary>
public class TypedValidationTests
{
    [Theory]
    [InlineData("openEHR->fhir", MappingDirection.OpenEhrToFhir)]
    [InlineData("openehr->fhir", MappingDirection.OpenEhrToFhir)]
    [InlineData("fhir->openEHR", MappingDirection.FhirToOpenEhr)]
    [InlineData("FHIR->OPENEHR", MappingDirection.FhirToOpenEhr)]
    public void GivenUnidirectionalInAnyCase_WhenReading_ThenDirectionParsed(string value, MappingDirection expected)
    {
        var result = DocumentReading.ReadModel($"""
              - name: m
                unidirectional: {value}
                with:
                  fhir: $resource
            """);

        result.Issues.ShouldBeEmpty();
        result.Document.ShouldBeOfType<ModelDocument>().Mappings[0].Unidirectional.ShouldBe(expected);
    }

    [Fact]
    public void GivenSpecLevelUnidirectional_WhenReading_ThenSpecDirectionParsed()
    {
        var yaml = DocumentReading.ModelHeaderWithSpec("  unidirectional: openehr->fhir");

        DocumentReading.Read(yaml).Document.ShouldNotBeNull().Spec.Unidirectional.ShouldBe(MappingDirection.OpenEhrToFhir);
    }

    [Fact]
    public void GivenUnknownUnidirectionalValue_WhenReading_ThenFatalInvalidValueAtTheKey()
    {
        var issue = DocumentReading.ReadModel("""
              - name: m
                unidirectional: both
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/mappings/0/unidirectional", 11, 5));
    }

    [Theory]
    [InlineData("one of", ConditionOperator.OneOf)]
    [InlineData("not of", ConditionOperator.NotOf)]
    [InlineData("type", ConditionOperator.Type)]
    [InlineData("One Of", ConditionOperator.OneOf)]
    public void GivenConditionOperatorWithCriteria_WhenReading_ThenOperatorParsed(string op, ConditionOperator expected)
    {
        var result = DocumentReading.ReadModel($"""
              - name: m
                fhirCondition:
                  targetRoot: $resource.identifier
                  targetAttribute: type.coding.code
                  operator: {op}
                  criteria: room
            """);

        result.Issues.ShouldBeEmpty();
        var condition = result.Document.ShouldBeOfType<ModelDocument>().Mappings[0].FhirCondition.ShouldNotBeNull();
        condition.ShouldBe(condition with
        {
            TargetRoot = "$resource.identifier",
            Operator = expected,
            Identifying = false,
            Location = new SourceLocation(DocumentReading.File, 11, 5),
        });
        condition.TargetAttributes.ShouldBe(["type.coding.code"]);
        condition.Criteria.ShouldBe(["room"]);
    }

    [Theory]
    [InlineData("one of")]
    [InlineData("not of")]
    [InlineData("type")]
    public void GivenOperatorNeedingCriteriaWithAnEmptyList_WhenReading_ThenFatalInvalidValueAtTheList(string op)
    {
        var issue = DocumentReading.ReadModel($"""
              - name: m
                fhirCondition:
                  targetRoot: $resource.code
                  operator: {op}
                  criterias: []
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/mappings/0/fhirCondition/criterias", 14, 7));
    }

    [Fact]
    public void GivenConditionWithListsAndScalarCriteria_WhenReading_ThenCriteriaAreText()
    {
        var result = DocumentReading.ReadModel("""
              - name: m
                openehrCondition:
                  targetRoot: $archetype
                  targetAttributes:
                    - items[at0001]
                    - items[at0002]
                  operator: one of
                  criterias:
                    - 253
                    - true
                    - "524"
                    - 1.10
                  identifying: true
            """);

        result.Issues.ShouldBeEmpty();
        var condition = result.Document.ShouldBeOfType<ModelDocument>().Mappings[0].OpenEhrCondition.ShouldNotBeNull();
        condition.TargetAttributes.ShouldBe(["items[at0001]", "items[at0002]"]);
        condition.Criteria.ShouldBe(["253", "true", "524", "1.10"]);
        condition.Identifying.ShouldBeTrue();
    }

    [Theory]
    [InlineData("empty", ConditionOperator.Empty)]
    [InlineData("not empty", ConditionOperator.NotEmpty)]
    public void GivenEmptinessOperatorWithoutCriteria_WhenReading_ThenAccepted(string op, ConditionOperator expected)
    {
        var result = DocumentReading.ReadModel($"""
              - name: m
                fhirCondition:
                  targetRoot: $resource.bodySite
                  targetAttribute: coding
                  operator: {op}
            """);

        result.Issues.ShouldBeEmpty();
        var condition = result.Document.ShouldBeOfType<ModelDocument>().Mappings[0].FhirCondition.ShouldNotBeNull();
        condition.Operator.ShouldBe(expected);
        condition.Criteria.ShouldBeEmpty();
    }

    [Fact]
    public void GivenEmptinessOperatorWithCriteria_WhenReading_ThenWarningAndCriteriaIgnored()
    {
        var result = DocumentReading.ReadModel("""
              - name: m
                fhirCondition:
                  targetRoot: $resource.bodySite
                  targetAttribute: coding
                  operator: empty
                  criteria: x
            """);

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code, issue.Pointer, issue.Line).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.InvalidValue, "/mappings/0/fhirCondition/criteria", 15));
        result.Document.ShouldBeOfType<ModelDocument>().Mappings[0].FhirCondition.ShouldNotBeNull().Criteria.ShouldBeEmpty();
    }

    [Fact]
    public void GivenMatchingOperatorWithoutCriteria_WhenReading_ThenFatalMissingKeyAtTheCondition()
    {
        var issue = DocumentReading.ReadModel("""
              - name: m
                fhirCondition:
                  targetRoot: $resource.identifier
                  targetAttribute: type
                  operator: one of
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.MissingKey, "/mappings/0/fhirCondition", 11, 5));
    }

    [Fact]
    public void GivenUnknownOperator_WhenReading_ThenFatalInvalidValueAtTheOperator()
    {
        var issue = DocumentReading.ReadModel("""
              - name: m
                fhirCondition:
                  targetRoot: $resource.identifier
                  targetAttribute: type
                  operator: contains
                  criteria: x
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/mappings/0/fhirCondition/operator", 14, 7));
    }

    [Fact]
    public void GivenManualItems_WhenReading_ThenEntriesConditionsAndValuesAreTyped()
    {
        var result = DocumentReading.ReadModel("""
              - name: ISMTransition
                with:
                  fhir: $resource
                  openehr: $archetype/ism_transition/current_state
                manual:
                  - name: initial
                    fhir:
                      - path: status
                        value: unknown
                    openehrCondition:
                      targetRoot: $openehrRoot
                      targetAttribute: defining_code/code_string
                      operator: one of
                      criteria: "524"
                    openehr:
                      - path: defining_code/code_string
                        value: 524
                      - path: null_flavour/defined
                        value: true
                    fhirCondition:
                      targetRoot: $fhirRoot
                      targetAttribute: status
                      operator: one of
                      criteria: unknown
                    unidirectional: fhir->openehr
                  - name: constant
                    value: fixed
                    fhir:
                      path: url
                      value: http://example.org/ext
            """);

        result.Issues.ShouldBeEmpty();
        var manual = result.Document.ShouldBeOfType<ModelDocument>().Mappings[0].Manual;
        manual.Count.ShouldBe(2);
        var initial = manual[0];
        initial.Name.ShouldBe("initial");
        initial.Fhir.ShouldBe([new ManualEntry("status", "unknown")]);
        initial.OpenEhr.ShouldBe([new ManualEntry("defining_code/code_string", "524"), new ManualEntry("null_flavour/defined", "true")]);
        initial.OpenEhrCondition.ShouldNotBeNull().Criteria.ShouldBe(["524"]);
        initial.FhirCondition.ShouldNotBeNull().TargetRoot.ShouldBe("$fhirRoot");
        initial.Unidirectional.ShouldBe(MappingDirection.FhirToOpenEhr);
        initial.Value.ShouldBeNull();
        initial.Location.ShouldBe(new SourceLocation(DocumentReading.File, 15, 9));
        manual[1].Value.ShouldBe("fixed");
        manual[1].Fhir.ShouldBe([new ManualEntry("url", "http://example.org/ext")]);
        manual[1].OpenEhr.ShouldBeEmpty();
    }

    [Fact]
    public void GivenManualEntriesWithNonStringScalars_WhenReading_ThenPathAndValueAreTheirText()
    {
        var result = DocumentReading.ReadModel("""
              - name: m
                manual:
                  - name: item
                    openehr:
                      - path: 253
                        value: 1.5
                      - path: true
                        value: false
                      - path: magnitude
                        value: 0.00
            """);

        result.Issues.ShouldBeEmpty();
        result.Document.ShouldBeOfType<ModelDocument>().Mappings[0].Manual[0].OpenEhr
            .ShouldBe([new ManualEntry("253", "1.5"), new ManualEntry("true", "false"), new ManualEntry("magnitude", "0.00")]);
    }

    [Fact]
    public void GivenManualEntryWithExplicitNullValue_WhenReading_ThenEntryHasNullValueAndNoIssue()
    {
        var result = DocumentReading.ReadModel("""
              - name: m
                manual:
                  - name: item
                    value: null
                    openehr:
                      - path: null_flavour
                        value: null
                      - path: other
                        value:
            """);

        result.Issues.ShouldBeEmpty();
        var item = result.Document.ShouldBeOfType<ModelDocument>().Mappings[0].Manual[0];
        item.Value.ShouldBeNull();
        item.OpenEhr.Select(e => e.Path).ShouldBe(["null_flavour", "other"]);
        item.OpenEhr.ShouldAllBe(e => e.Value == null);
    }

    [Fact]
    public void GivenManualEntryWithExplicitNullPath_WhenReading_ThenFatalInvalidValueAtThePathKey()
    {
        var issue = DocumentReading.ReadModel("""
              - name: m
                manual:
                  - name: item
                    openehr:
                      - path: null
                        value: x
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column, issue.Message)
            .ShouldBe((FhirConnectIssueCodes.InvalidValue, "/mappings/0/manual/0/openehr/0/path", 14, 13, "path must not be null"));
    }

    [Fact]
    public void GivenManualItemWithUnknownKeys_WhenReading_ThenEachIsAFatalUnknownKeyAtTheKey()
    {
        var result = DocumentReading.ReadModel("""
              - name: m
                manual:
                  - name: item
                    fhirCondtion: {}
                    fhir:
                      - path: status
                        vaule: x
            """);

        result.Document.ShouldBeNull();
        result.Issues.Select(i => (i.Code, i.Pointer, i.Line, i.Column)).ShouldBe(
        [
            (FhirConnectIssueCodes.UnknownKey, "/mappings/0/manual/0/fhirCondtion", 13, 9),
            (FhirConnectIssueCodes.MissingKey, "/mappings/0/manual/0/fhir/0", 15, 13),
            (FhirConnectIssueCodes.UnknownKey, "/mappings/0/manual/0/fhir/0/vaule", 16, 13),
        ]);
    }

    [Fact]
    public void GivenManualItemWithoutName_WhenReading_ThenFatalMissingKeyAtTheItem()
    {
        var issue = DocumentReading.ReadModel("""
              - name: m
                manual:
                  - value: x
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.MissingKey, "/mappings/0/manual/0", 12, 9));
    }

    [Fact]
    public void GivenManualConditionWithUnknownKey_WhenReading_ThenFatalUnknownKey()
    {
        var issue = DocumentReading.ReadModel("""
              - name: m
                manual:
                  - name: item
                    fhirCondition:
                      targetRoot: $fhirRoot
                      operator: empty
                      target: x
            """).SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.UnknownKey, "/mappings/0/manual/0/fhirCondition/target"));
    }

    [Fact]
    public void GivenPreprocessorWithConditionAndHierarchy_WhenReading_ThenPreprocessorIsTyped()
    {
        // The mapping-lib medication hierarchy selects below the root, which only a reverse-only model may read.
        var yaml = DocumentReading.ModelHeaderWithSpec("  unidirectional: 'fhir->openehr'") + """

            preprocessor:
              fhirCondition:
                targetRoot: $resource.verificationStatus
                targetAttribute: coding
                operator: not of
                criteria: entered-in-error
              hierarchy:
                with:
                  fhir: $resource.dosage
                  openehr: $archetype/data[at0001]/events[at0002]
                split:
                  fhir:
                    create: resource
                    unique:
                      - data[at0003]/items[openEHR-EHR-CLUSTER.medication.v2]/items[at0132]
                  openehr:
                    create: event
                    path: $archetype/data[at0001]/events[at0002]
                    unique:
                      - route
                      - timing.event
            """;

        var result = DocumentReading.Read(yaml);

        result.Issues.ShouldBeEmpty();
        var preprocessor = result.Document.ShouldBeOfType<ModelDocument>().Preprocessor.ShouldNotBeNull();
        preprocessor.FhirCondition.ShouldNotBeNull().Operator.ShouldBe(ConditionOperator.NotOf);
        preprocessor.OpenEhrCondition.ShouldBeNull();
        var hierarchy = preprocessor.Hierarchy.ShouldNotBeNull();
        hierarchy.With.ShouldBe(new WithClause("$resource.dosage", "$archetype/data[at0001]/events[at0002]", null));
        var fhir = hierarchy.Fhir.ShouldNotBeNull();
        (fhir.Create, fhir.Path).ShouldBe(("resource", null));
        fhir.Unique.ShouldBe(["data[at0003]/items[openEHR-EHR-CLUSTER.medication.v2]/items[at0132]"]);
        var openEhr = hierarchy.OpenEhr.ShouldNotBeNull();
        (openEhr.Create, openEhr.Path).ShouldBe(("event", "$archetype/data[at0001]/events[at0002]"));
        openEhr.Unique.ShouldBe(["route", "timing.event"]);
    }

    [Fact]
    public void GivenAReverseOnlyHierarchyWithValue_WhenReading_ThenAcceptedAndKeptInTheWithClause()
    {
        // A forward hierarchy constant is rejected (EffectiveTargetValidationTests); a reverse-only model keeps it typed.
        var yaml = DocumentReading.ModelHeaderWithSpec("  unidirectional: 'fhir->openehr'") + """

            preprocessor:
              hierarchy:
                with:
                  fhir: $resource.dosage
                  openehr: $archetype/data[at0001]/events[at0002]
                  value: constant
            """;

        var result = DocumentReading.Read(yaml);

        result.Issues.ShouldBeEmpty();
        result.Document.ShouldBeOfType<ModelDocument>().Preprocessor.ShouldNotBeNull().Hierarchy.ShouldNotBeNull()
            .With.ShouldBe(new WithClause("$resource.dosage", "$archetype/data[at0001]/events[at0002]", "constant"));
    }

    [Fact]
    public void GivenHierarchyWithoutWith_WhenReading_ThenFatalMissingKeyAtTheHierarchy()
    {
        var yaml = DocumentReading.ModelHeader + """

            preprocessor:
              hierarchy:
                split:
                  fhir:
                    create: resource
            """;

        var issue = DocumentReading.Read(yaml).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.MissingKey, "/preprocessor/hierarchy", 10, 3));
    }

    [Fact]
    public void GivenMappingTypeAndWithTypeThatAgreeInDifferentCase_WhenReading_ThenAccepted()
    {
        var result = DocumentReading.ReadModel("""
              - name: m
                type: CODEABLECONCEPT
                with:
                  fhir: $resource.code
                  type: CodeableConcept
            """);

        result.Issues.ShouldBeEmpty();
        result.Document.ShouldBeOfType<ModelDocument>().Mappings[0].Type.ShouldBe(MappingType.CodeableConcept);
    }

    [Fact]
    public void GivenMappingTypeAndWithTypeThatDisagree_WhenReading_ThenFatalInvalidValueAtWithType()
    {
        var issue = DocumentReading.ReadModel("""
              - name: m
                type: QUANTITY
                with:
                  fhir: $resource.code
                  type: CODING
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/mappings/0/with/type", 14, 7));
    }

    [Theory]
    [InlineData("BLOB")]
    [InlineData("3")]
    public void GivenUnknownWithType_WhenReading_ThenFatalInvalidValue(string type)
    {
        var issue = DocumentReading.ReadModel($"""
              - name: m
                with:
                  fhir: $resource.code
                  type: "{type}"
            """).SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/mappings/0/with/type"));
    }

    [Fact]
    public void GivenNestedAddExtensionMarker_WhenReading_ThenWarningAndMarkerIgnored()
    {
        var result = DocumentReading.ReadModel("""
              - name: parent
                with:
                  fhir: $resource
                followedBy:
                  mappings:
                    - name: child
                      extension: add
                      with:
                        fhir: code
            """);

        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Pointer, issue.Line).ShouldBe((FhirConnectIssueSeverity.Warning, "/mappings/0/followedBy/mappings/0/extension", 16));
        result.Document.ShouldBeOfType<ModelDocument>().Mappings[0].FollowedBy[0].Extension.ShouldBeNull();
    }

    [Theory]
    [InlineData("append")]
    [InlineData("overwrite")]
    public void GivenNestedAppendOrOverwrite_WhenReading_ThenFatalInvalidValue(string method)
    {
        var issue = DocumentReading.ReadModel($"""
              - name: parent
                reference:
                  resourceType: Specimen
                  mappings:
                    - name: child
                      extension: {method}
            """).SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/mappings/0/reference/mappings/0/extension"));
    }
}
