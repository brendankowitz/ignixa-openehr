// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests;

public class FeatureCheckTests
{
    [Fact]
    public void GivenLinkOnMapping_WhenReading_ThenOnlyTheFeatureIssueAtTheKey()
    {
        var issue = DocumentReading.ReadModel("""
              - name: partOf
                with:
                  fhir: $resource.partOf
                  openehr: $archetype/links
                link:
                  meaning: Part of referenced event
                  type: partOf
            """).SingleIssue();

        AssertFeature(issue, FhirConnectFeatures.Link, "/mappings/0/link", 14, 5);
    }

    [Fact]
    public void GivenLinkOnManualItem_WhenReading_ThenFeatureIssueAndNoUnknownKey()
    {
        var issue = DocumentReading.ReadModel("""
              - name: m
                manual:
                  - name: item
                    link:
                      type: partOf
            """).SingleIssue();

        AssertFeature(issue, FhirConnectFeatures.Link, "/mappings/0/manual/0/link", 13, 9);
    }

    [Fact]
    public void GivenMappingCode_WhenReading_ThenOnlyTheFeatureIssue()
    {
        var issue = DocumentReading.ReadModel("""
              - name: feederAudit
                with:
                  fhir: $resource.entry
                  openehr: $composition/feeder_audit
                mappingCode: feederAudit
            """).SingleIssue();

        AssertFeature(issue, FhirConnectFeatures.MappingCode, "/mappings/0/mappingCode", 14, 5);
    }

    [Fact]
    public void GivenConceptMapOnMapping_WhenReading_ThenOnlyTheFeatureIssue()
    {
        var issue = DocumentReading.ReadModel("""
              - name: code
                with:
                  fhir: $resource.code
                conceptmap: http://example.org/ConceptMap/x
            """).SingleIssue();

        AssertFeature(issue, FhirConnectFeatures.ConceptMap, "/mappings/0/conceptmap", 13, 5);
    }

    [Fact]
    public void GivenConceptMapInSpecHeader_WhenReading_ThenFeatureIssue()
    {
        var yaml = DocumentReading.ModelHeaderWithSpec("  conceptmap: http://example.org/ConceptMap/x");

        AssertFeature(DocumentReading.Read(yaml).SingleIssue(), FhirConnectFeatures.ConceptMap, "/spec/conceptmap", 9, 3);
    }

    [Fact]
    public void GivenOperationalContextKey_WhenReading_ThenFeatureIssue()
    {
        var issue = DocumentReading.Read("""
            grammar: FHIRConnect/v1.0.0
            type: context
            metadata:
              name: c
              version: 1.0.0
            spec:
              system: FHIR
              version: R4
            context:
              profile:
                url: Bundle
              template:
                id: t
              archetypes:
                - a
              start: a
              operational:
                - provenance
            """).SingleIssue();

        AssertFeature(issue, FhirConnectFeatures.Operational, "/context/operational", 17, 3);
    }

    [Theory]
    [InlineData("$context")]
    [InlineData("$context.who")]
    [InlineData("$context/who")]
    [InlineData("$context[0]")]
    [InlineData("$contexts")]
    [InlineData("$context_x")]
    [InlineData("$context-who")]
    public void GivenValueStartingWithContextVariable_WhenReading_ThenOperationalFeatureIssueAtItsKey(string value)
    {
        var issue = DocumentReading.ReadModel($"""
              - name: agentWho
                with:
                  fhir: $resource.agent.who
                manual:
                  - name: who
                    fhir:
                      - path: $fhirRoot
                        value: {value}
            """).SingleIssue();

        AssertFeature(issue, FhirConnectFeatures.Operational, "/mappings/0/manual/0/fhir/0/value", 17, 13);
    }

    [Theory]
    [InlineData("$resource.context")]
    [InlineData("code.where(text='see $context')")]
    public void GivenStringThatOnlyResemblesTheContextVariable_WhenReading_ThenAccepted(string value)
    {
        var result = DocumentReading.ReadModel($"""
              - name: m
                with:
                  fhir: "{value}"
            """);

        result.Issues.ShouldBeEmpty();
        result.Document.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("reference:\n      resourceType: Encounter\n      mappings:\n        - name: inner\n          with:\n            fhir: $fhirRoot.status", "reference")]
    [InlineData("slotArchetype: CLUSTER.c", "slotArchetype")]
    [InlineData("slotContext: S", "slotContext")]
    [InlineData("manual:\n      - name: item\n        fhir:\n          - path: status\n            value: final", "manual")]
    public void GivenWithValueCombinedWithAReferenceSlotOrManual_WhenReading_ThenAWithValueCombinationFeatureIssueAtTheValue(string construct, string key)
    {
        var result = DocumentReading.ReadModel($"""
              - name: m
                with:
                  fhir: $resource.encounter
                  value: x
                {construct}
            """);

        result.Document.ShouldBeNull();
        var issue = result.Issues.ShouldHaveSingleItem();
        AssertFeature(issue, FhirConnectFeatures.WithValueCombination, "/mappings/0/with/value", 13, 7);
        issue.Message.ShouldContain($"'{key}'");
    }

    [Fact]
    public void GivenWithValueInANestedMappingWithASlot_WhenReading_ThenItIsReportedAtItsPointer()
    {
        var result = DocumentReading.ReadModel("""
              - name: parent
                with:
                  fhir: $resource.code
                followedBy:
                  mappings:
                    - name: child
                      with:
                        fhir: $fhirRoot
                        value: x
                      slotArchetype: CLUSTER.c
            """);

        result.Document.ShouldBeNull();
        result.Issues.ShouldHaveSingleItem().Pointer.ShouldBe("/mappings/0/followedBy/mappings/0/with/value");
    }

    [Fact]
    public void GivenDosageMappingTypeInEitherPlace_WhenReading_ThenFeatureIssueForEach()
    {
        var result = DocumentReading.ReadModel("""
              - name: dosage
                type: DOSAGE
                with:
                  fhir: $resource.dosage
              - name: dosage2
                with:
                  fhir: $resource.dosage
                  type: dosage
            """);

        result.Document.ShouldBeNull();
        result.Issues.Count.ShouldBe(2);
        AssertFeature(result.Issues[0], FhirConnectFeatures.TypeDosage, "/mappings/0/type", 11, 5);
        AssertFeature(result.Issues[1], FhirConnectFeatures.TypeDosage, "/mappings/1/with/type", 17, 7);
    }

    [Fact]
    public void GivenOlderGrammar_WhenReading_ThenOneGrammarIssueAndNoTypedValidation()
    {
        // The unknown operator would be a typed-validation issue; typed mapping stops for an unsupported grammar.
        var yaml = DocumentReading.ModelHeader.Replace("FHIRConnect/v1.0.0", "FHIRConnect/v0.0.1", StringComparison.Ordinal) + """

            mappings:
              - name: m
                fhirCondition:
                  targetRoot: $resource
                  operator: contains
                  criteria: x
            """;

        var issue = DocumentReading.Read(yaml).SingleIssue();

        AssertFeature(issue, FhirConnectFeatures.Grammar, "/grammar", 1, 1);
        issue.Message.ShouldContain("FHIRConnect/v0.0.1");
    }

    [Fact]
    public void GivenSeveralOccurrences_WhenReading_ThenEveryOccurrenceIsReported()
    {
        var result = DocumentReading.ReadModel("""
              - name: a
                link:
                  type: partOf
              - name: b
                link:
                  type: basedOn
                followedBy:
                  mappings:
                    - name: c
                      link:
                        type: focus
                      reference:
                        resourceType: Specimen
                        mappings:
                          - name: d
                            mappingCode: specimenCode
            """);

        result.Document.ShouldBeNull();
        result.Issues.Select(i => (i.FeatureId, i.Pointer, i.Line)).ShouldBe(
        [
            (FhirConnectFeatures.Link, "/mappings/0/link", 11),
            (FhirConnectFeatures.Link, "/mappings/1/link", 14),
            (FhirConnectFeatures.Link, "/mappings/1/followedBy/mappings/0/link", 19),
            (FhirConnectFeatures.MappingCode, "/mappings/1/followedBy/mappings/0/reference/mappings/0/mappingCode", 25),
        ]);
    }

    [Fact]
    public void GivenLinkWithMisspelledSiblingAndNoName_WhenReading_ThenAllThreeIssues()
    {
        var result = DocumentReading.ReadModel("""
              - wiht:
                  fhir: $resource.partOf
                link:
                  type: partOf
            """);

        result.Document.ShouldBeNull();
        result.Issues.Select(i => (i.Code, i.Pointer, i.Line, i.Column, i.FeatureId)).ShouldBe(
            [
                (FhirConnectIssueCodes.UnsupportedFeature, "/mappings/0/link", 12, 5, FhirConnectFeatures.Link),
                (FhirConnectIssueCodes.UnknownKey, "/mappings/0/wiht", 10, 5, null),
                (FhirConnectIssueCodes.MissingKey, "/mappings/0", 10, 5, null),
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void GivenContextVariableUnderAnUnknownKey_WhenReading_ThenOnlyTheUnknownKeyIsReported()
    {
        // $context is only checked in path and expression fields; 'extra' is neither, but it is unknown.
        var issue = DocumentReading.ReadModel("""
              - name: m
                extra: $context.who
            """).SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.UnknownKey, "/mappings/0/extra"));
    }

    [Theory]
    [InlineData("with", "\n    with:\n      fhir: $context.x", "/mappings/0/with/fhir")]
    [InlineData("with", "\n    with:\n      openehr: $context.x", "/mappings/0/with/openehr")]
    [InlineData("with", "\n    with:\n      value: $context.x", "/mappings/0/with/value")]
    [InlineData("condition", "\n      targetRoot: $context.x\n      operator: empty", "/mappings/0/fhirCondition/targetRoot")]
    [InlineData("condition", "\n      targetRoot: $resource\n      targetAttribute: $context.x\n      operator: empty", "/mappings/0/fhirCondition/targetAttribute")]
    [InlineData("condition", "\n      targetRoot: $resource\n      targetAttributes: [a, $context.x]\n      operator: empty", "/mappings/0/fhirCondition/targetAttributes/1")]
    [InlineData("condition", "\n      targetRoot: $resource\n      operator: one of\n      criteria: $context.x", "/mappings/0/fhirCondition/criteria")]
    [InlineData("condition", "\n      targetRoot: $resource\n      operator: one of\n      criterias: [$context.x]", "/mappings/0/fhirCondition/criterias/0")]
    [InlineData("manual", "\n      - name: i\n        openehr:\n          - path: $context.x\n            value: v", "/mappings/0/manual/0/openehr/0/path")]
    [InlineData("manual", "\n      - name: i\n        value: $context.x", "/mappings/0/manual/0/value")]
    [InlineData("manual", "\n      - name: i\n        fhirCondition:\n          targetRoot: $context.x\n          operator: empty", "/mappings/0/manual/0/fhirCondition/targetRoot")]
    public void GivenContextVariableInAPathOrExpressionField_WhenReading_ThenOperationalFeatureIssue(string section, string body, string expectedPointer)
    {
        var mapping = section switch
        {
            "with" => "  - name: m" + body,
            "condition" => "  - name: m\n    fhirCondition:" + body,
            _ => "  - name: m\n    manual:" + body,
        };

        var issue = DocumentReading.ReadModel(mapping).SingleIssue();

        (issue.FeatureId, issue.Pointer).ShouldBe((FhirConnectFeatures.Operational, expectedPointer));
    }

    [Theory]
    [InlineData("$context.x", "$archetype/data", "route", "/preprocessor/hierarchy/with/fhir")]
    [InlineData("$resource", "$context.x", "route", "/preprocessor/hierarchy/split/openehr/path")]
    [InlineData("$resource", "$archetype/data", "$context.x", "/preprocessor/hierarchy/split/openehr/unique/0")]
    public void GivenContextVariableInAHierarchyPath_WhenReading_ThenOperationalFeatureIssue(string withFhir, string path, string unique, string expectedPointer)
    {
        var yaml = DocumentReading.ModelHeader + $"""

            preprocessor:
              hierarchy:
                with:
                  fhir: {withFhir}
                  openehr: $archetype
                split:
                  openehr:
                    create: event
                    path: {path}
                    unique: [{unique}]
            """;

        var issue = DocumentReading.Read(yaml).SingleIssue();

        (issue.FeatureId, issue.Pointer).ShouldBe((FhirConnectFeatures.Operational, expectedPointer));
    }

    [Fact]
    public void GivenMetadataNameStartingWithContextVariable_WhenReading_ThenAccepted()
    {
        var yaml = DocumentReading.ModelHeader.Replace("name: OBSERVATION.test.v1", "name: $context.names", StringComparison.Ordinal);

        var result = DocumentReading.Read(yaml);

        result.Issues.ShouldBeEmpty();
        result.Document.ShouldNotBeNull();
    }

    [Fact]
    public void GivenContextVariableUnderAMisplacedFeatureKey_WhenReading_ThenTheUnknownKeyIsStillReported()
    {
        // 'link' under 'with' is not a reported link feature, so its schema error must not be subsumed by
        // another feature issue that merely shares the pointer.
        var result = DocumentReading.ReadModel("""
              - name: m
                with:
                  fhir: $resource
                  link: $context.who
            """);

        result.Document.ShouldBeNull();
        result.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.UnknownKey && i.Pointer == "/mappings/0/with/link");
    }

    [Fact]
    public void GivenModelWithoutOpenEhrConfig_WhenReading_ThenRejectedAsAnOperationalModelAtSpec()
    {
        // The spec's Provenance example: a type: model without openEhrConfig is an operational mapping.
        const string Provenance = """
            grammar: FHIRConnect/v1.0.0
            type: model
            metadata:
              name: provenance
              version: 1.0.0
            spec:
              system: FHIR
              version: R4
              fhirConfig:
                structureDefinition: http://hl7.org/fhir/StructureDefinition/Provenance
              unidirectional: openehr->fhir
            mappings:
              - name: activity
                with:
                  fhir: $resource.activity.coding
            """;

        AssertFeature(DocumentReading.Read(Provenance).SingleIssue(), FhirConnectFeatures.Operational, "/spec", 6, 1);
        FhirConnectRepository.Load([new FhirConnectSource("provenance.yml", Provenance)]).Repository.Models.ShouldBeEmpty();
    }

    [Fact]
    public void GivenExtensionWithoutOpenEhrConfig_WhenReading_ThenNotAnOperationalModel()
    {
        var result = DocumentReading.Read("""
            grammar: FHIRConnect/v1.0.0
            type: extension
            metadata:
              name: e
              version: 1.0.0
            spec:
              system: FHIR
              version: R4
              extends: OBSERVATION.test.v1
            mappings:
              - name: added
                extension: add
            """);

        result.Issues.ShouldBeEmpty();
    }

    private static void AssertFeature(FhirConnectIssue issue, string featureId, string pointer, int line, int column)
    {
        (issue.Severity, issue.Code, issue.FeatureId).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.UnsupportedFeature, featureId));
        (issue.File, issue.Pointer, issue.Line, issue.Column).ShouldBe((DocumentReading.File, pointer, line, column));
    }
}
