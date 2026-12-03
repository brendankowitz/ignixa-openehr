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
        var yaml = DocumentReading.ModelHeader + "\n  conceptmap: http://example.org/ConceptMap/x\n";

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
    public void GivenContextVariable_WhenReading_ThenOperationalFeatureIssueAtItsKey(string value)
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
    [InlineData("$contexts")]
    [InlineData("$resource.context")]
    [InlineData("see $context")]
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
    public void GivenContextVariableUnderAnUnknownKey_WhenReading_ThenBothTheFeatureAndTheUnknownKeyAreReported()
    {
        // Same pointer, but 'extra' is not a feature key, so the schema error is not subsumed.
        var result = DocumentReading.ReadModel("""
              - name: m
                extra: $context.who
            """);

        result.Issues.Select(i => (i.Code, i.Pointer)).ShouldBe(
            [(FhirConnectIssueCodes.UnsupportedFeature, "/mappings/0/extra"), (FhirConnectIssueCodes.UnknownKey, "/mappings/0/extra")],
            ignoreOrder: true);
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

    private static void AssertFeature(FhirConnectIssue issue, string featureId, string pointer, int line, int column)
    {
        (issue.Severity, issue.Code, issue.FeatureId).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.UnsupportedFeature, featureId));
        (issue.File, issue.Pointer, issue.Line, issue.Column).ShouldBe((DocumentReading.File, pointer, line, column));
    }
}
