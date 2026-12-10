// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.Tests.DocumentReading;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// Load-time checks of forward (openEHR to FHIR) targets against what the engine will actually address: the R4 type of a
/// resource root, the elements of R4 Meta, and the resource types a reference creates. Reverse-only mappings are exempt.
/// </summary>
public class EffectiveTargetValidationTests
{
    private const string ModelFile = "maps/OBSERVATION.a.yml";
    private const string Status = "- name: status\n  with: { fhir: '$resource.status', value: final }\n";

    [Theory]
    [InlineData("$resource.as(Quantity).value")]
    [InlineData("$resource.as(Meta).security.code")]
    [InlineData("$resource.ofType(Meta).security.code")]
    [InlineData("$fhirRoot.as(FHIR.Coding).code")]
    [InlineData("$resource.as(DomainResource).id")]
    public void GivenARootCastToANonResourceType_WhenLoadingAResourceStart_ThenTheTargetIsRejectedAtItsField(string target)
    {
        var load = LoadObservation(Status + $$"""
            - name: cast
              with: { fhir: "{{target}}", value: R }
            """);

        AssertSingleFatal(load, FhirConnectIssueCodes.FhirPath, ModelFile, "/mappings/1/with/fhir");
    }

    [Theory]
    [InlineData("- name: cast\n          with: { fhir: '$fhirRoot.as(HumanName).text', value: R }", "/mappings/0/reference/mappings/0/with/fhir")]
    [InlineData("- name: cast\n          with: { fhir: '$fhirRoot' }\n          manual:\n            - name: set\n              fhir: { path: 'ofType(Quantity).unit', value: R }", "/mappings/0/reference/mappings/0/manual/0/fhir/path")]
    public void GivenARootCastInsideAReference_WhenReadingTheModel_ThenTheReferencedResourceRootIsChecked(string child, string field)
    {
        var issue = ReadModel($$"""
              - name: subject
                with: { fhir: '$resource.subject' }
                reference:
                  resourceType: Patient
                  mappings:
                    {{child}}
            """).SingleIssue();

        (issue.Severity, issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath, field));
        issue.Line.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GivenASlottedModelBoundAtAResourceRoot_WhenItCastsItsRootToADatatype_ThenTheComposedTargetIsRejectedInTheSlottedFile()
    {
        var load = FhirConnectRepository.Load([
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status + """
                - name: subject
                  with: { fhir: '$resource.subject' }
                  reference:
                    resourceType: Patient
                    mappings:
                      - name: slot
                        with: { fhir: '$fhirRoot' }
                        slotArchetype: CLUSTER.x
                """),
            MapModel("CLUSTER.x", ClusterArchetype, "BackboneElement", """
                - name: cast
                  with: { fhir: '$resource.as(Quantity).unit', value: R }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.x"])]);

        AssertSingleFatal(load, FhirConnectIssueCodes.FhirPath, "maps/CLUSTER.x.yml", "/mappings/0/with/fhir");
    }

    [Fact]
    public void GivenResourceAndDatatypeCasts_WhenTheyNameTheTypeTheEngineWrites_ThenTheForwardModelLoads()
    {
        Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status + """
                - name: own
                  with: { fhir: '$resource.as(Observation).code.text', value: sample }
                - name: qualified
                  with: { fhir: '$fhirRoot.ofType(FHIR.Observation).issued', value: '2020-01-01T00:00:00Z' }
                - name: value
                  with: { fhir: '$resource.value.as(Quantity).unit', value: mm }
                - name: subject
                  with: { fhir: '$resource.subject' }
                  reference:
                    resourceType: Patient
                    mappings:
                      - name: active
                        with: { fhir: '$fhirRoot.as(Patient).active', value: 'true' }
                - name: slot
                  with: { fhir: '$resource.value' }
                  slotArchetype: CLUSTER.x
                """),
            MapModel("CLUSTER.x", ClusterArchetype, "Quantity", """
                - name: unit
                  with: { fhir: '$resource.as(Quantity).unit', value: mm }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.x"]));
    }

    [Fact]
    public void GivenARootCastToADatatypeInAReverseOnlyMapping_WhenLoading_ThenItIsNotValidatedAsAWrite()
    {
        Load(
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", Status + """
                - name: read
                  unidirectional: 'fhir->openehr'
                  with: { fhir: '$resource.as(Quantity).value' }
                - name: subject
                  unidirectional: 'fhir->openehr'
                  with: { fhir: '$resource.subject' }
                  reference:
                    resourceType: Patient
                    mappings:
                      - name: name
                        with: { fhir: '$fhirRoot.as(HumanName).text' }
                """),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));
    }

    [Theory]
    [InlineData("$resource.meta.securityLabel.code")]
    [InlineData("$resource.meta.foo")]
    [InlineData("$fhirRoot.meta.label.code")]
    [InlineData("$resource.entry.resource.meta.tags.code")]
    public void GivenAMetaElementThatR4DoesNotDefine_WhenReading_ThenTheTargetIsRejectedAtItsField(string target)
    {
        var issue = ReadModel($$"""
              - name: metadata
                with: { fhir: "{{target}}", value: R }
            """).SingleIssue();

        (issue.Severity, issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath, "/mappings/0/with/fhir"));
        issue.Line.ShouldBe(11);
    }

    [Theory]
    [InlineData("followedBy:\n      mappings:\n        - name: child\n          with: { fhir: 'foo', value: R }", "/mappings/0/followedBy/mappings/0/with/fhir")]
    [InlineData("manual:\n      - name: set\n        fhir: { path: 'securityLabel.code', value: R }", "/mappings/0/manual/0/fhir/path")]
    public void GivenAComposedMetaChildThatR4DoesNotDefine_WhenReading_ThenTheChildIsRejected(string children, string field)
    {
        var issue = ReadModel($$"""
              - name: metadata
                with: { fhir: '$resource.meta' }
                {{children}}
            """).SingleIssue();

        (issue.Severity, issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath, field));
    }

    [Fact]
    public void GivenEveryWritableR4MetaElementAndAReverseOnlyUnknownOne_WhenReading_ThenTheModelLoads()
    {
        var result = ReadModel("""
              - name: versionId
                with: { fhir: '$resource.meta.versionId', value: '1' }
              - name: lastUpdated
                with: { fhir: '$resource.meta.lastUpdated', value: '2020-01-01T00:00:00Z' }
              - name: source
                with: { fhir: '$resource.meta.source', value: 'urn:test' }
              - name: profile
                with: { fhir: '$resource.meta.profile', value: 'urn:test' }
              - name: security
                with: { fhir: '$resource.meta.security.code', value: R }
              - name: tag
                with: { fhir: '$resource.meta.tag.code', value: T }
              - name: read
                unidirectional: 'fhir->openehr'
                with: { fhir: '$resource.meta.foo' }
            """);

        result.Document.ShouldNotBeNull(string.Join("\n", result.Issues));
        result.Issues.ShouldBeEmpty();
    }

    private static FhirConnectLoadResult LoadObservation(string mappings) =>
        FhirConnectRepository.Load([MapModel("OBSERVATION.a", ObservationArchetype, "Observation", mappings), Context("OBSERVATION.a", ["OBSERVATION.a"])]);

    private static void AssertSingleFatal(FhirConnectLoadResult load, string code, string file, string pointer)
    {
        var issue = load.Issues.ShouldHaveSingleItem(string.Join("\n", load.Issues));
        (issue.Severity, issue.Code, issue.File, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, code, file, pointer));
        issue.Line.ShouldBeGreaterThan(0);
        issue.Column.ShouldBeGreaterThan(0);
        load.Repository.TryGetRootContextByTemplateId("T", out _, out _).ShouldBeFalse();
    }
}
