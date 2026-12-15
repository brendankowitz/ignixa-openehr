// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.Tests.DocumentReading;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

public class ForwardTargetValidationTests
{
    [Theory]
    [InlineData("meta")]
    [InlineData("m\u0435ta")]
    public void GivenAQuotedMetadataStep_WhenLoading_ThenTheModelCannotEmitItsUnlabelledContent(string member)
    {
        var source = MapModel("OBSERVATION.a", ObservationArchetype, "Observation", $$"""
            - name: status
              with: { fhir: '$resource.status', value: final }
            - name: content
              with: { fhir: '$resource.code.text', value: 'sample content' }
            - name: label
              with: { fhir: "$resource.'{{member}}'.security.code", value: R }
            """);
        var load = FhirConnectRepository.Load([source, Context("OBSERVATION.a", ["OBSERVATION.a"])]);

        load.HasFatal.ShouldBeTrue("a quoted element step must reject the forward mapping before it can emit the resource");
        var issue = load.Issues.Single(i => i.Code == FhirConnectIssueCodes.FhirPath);
        (issue.Severity, issue.File, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, source.Path, "/mappings/2/with/fhir"));
        issue.Line.ShouldBeGreaterThan(0);
        issue.Column.ShouldBeGreaterThan(0);
        load.Repository.TryGetRootContextByTemplateId("T", out _, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("code.'text'")]
    [InlineData("code.`text`")]
    [InlineData("code.42")]
    [InlineData("code._text")]
    [InlineData("code.text!")]
    [InlineData("code[0].text")]
    [InlineData("code..text")]
    [InlineData("$other.code")]
    [InlineData("$re\u017Fource.code")] // Long s must not case-fold to the ASCII anchor.
    [InlineData("code.resolve().text")]
    [InlineData("code.first()")]
    [InlineData("code.as('Coding')")]
    [InlineData("code.as(1)")]
    [InlineData("code.as(FHIR.Coding)trailing")]
    [InlineData("code.where('system'='x')")]
    [InlineData("code.where(system='x')suffix")]
    [InlineData("code.where(system='x' or code='y')")]
    [InlineData("code.where(system=1.2.3)")]
    [InlineData("code.where(system='unterminated)")]
    [InlineData("code.where(_system='x')")]
    [InlineData("where(system='x').code")]
    [InlineData("code.ofType(Coding).as(Coding)")]
    public void GivenAnUnsupportedForwardTarget_WhenLoading_ThenTheEntirePathMustBeRejected(string path)
    {
        var issue = ReadModel($$"""
              - name: ordinary
                with: { fhir: "{{path}}" }
            """).SingleIssue();
        (issue.Severity, issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath, "/mappings/0/with/fhir"));
    }

    [Theory]
    [InlineData("$resource")]
    [InlineData("$fhirRoot.as(Reference).display")]
    [InlineData("unknownField_1")]
    [InlineData("$resource.value.ofType(FHIR.Quantity).unit")]
    [InlineData("$resource.component.where(code.coding.system='urn:test.a').code.text")]
    [InlineData("code.coding.where(display='mеta.équipe').code")]
    [InlineData("component.where(value.value=-12.50).code.text")]
    public void GivenASupportedForwardTarget_WhenLoading_ThenItIsAcceptedWithoutRequiringActualSourceData(string path)
    {
        var result = ReadModel($$"""
              - name: target
                with: { fhir: "{{path}}" }
            """);
        result.Document.ShouldNotBeNull(string.Join("\n", result.Issues));
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenABadRelativeManualTarget_WhenNestedBelowAReference_ThenTheErrorNamesThatEntry()
    {
        var issue = ReadModel("""
              - name: subject
                with: { fhir: '$resource.subject' }
                reference:
                  resourceType: Patient
                  mappings:
                    - name: fields
                      with: { fhir: '$fhirRoot.name' }
                      manual:
                        - name: set
                          fhir: { path: "'text'", value: sample }
            """).SingleIssue();
        (issue.Severity, issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath,
            "/mappings/0/reference/mappings/0/manual/0/fhir/path"));
    }

    [Fact]
    public void GivenACastOnTheParent_WhenTheChildCastsTheSameOccurrenceAgain_ThenTheComposedTargetIsRejected()
    {
        var result = ReadModel("""
              - name: parent
                with: { fhir: '$resource.value.as(Quantity)' }
                followedBy:
                  mappings:
                    - name: child
                      with: { fhir: '$fhirRoot.ofType(Quantity).unit', value: sample }
            """);

        result.SingleIssue().Pointer.ShouldBe("/mappings/0/followedBy/mappings/0/with/fhir");
    }

    [Fact]
    public void GivenAHierarchySplitPathInASlottedModel_WhenLoading_ThenItIsRejectedInItsOwnFile()
    {
        // The engine never applies a split with a FHIR path, so it is rejected per document wherever a slot binds the model.
        var result = FhirConnectRepository.Load([
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: slot
                  with: { fhir: '$resource.meta.tag' }
                  slotArchetype: CLUSTER.check
                """),
            MapModel("CLUSTER.check", ClusterArchetype, "Coding", "", """
                preprocessor:
                  hierarchy:
                    with: { fhir: '$resource', openehr: '$archetype' }
                    split:
                      fhir: { create: resource, path: 'code' }
                """), Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.check"])]);

        var issue = result.Issues.Where(i => i.Code != FhirConnectIssueCodes.DependencyRejected).ShouldHaveSingleItem();
        (issue.Code, issue.File, issue.Pointer).ShouldBe((FhirConnectIssueCodes.FhirPath, "maps/CLUSTER.check.yml", "/preprocessor/hierarchy/split/fhir/path"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenAQuotedHierarchyDestination_WhenLoading_ThenTheForwardTargetIsRejected(bool inSplit)
    {
        var result = Read(ModelHeader + "\n" + $$"""
            preprocessor:
              hierarchy:
                with: { fhir: "{{(inSplit ? "$resource" : "$resource.'meta'")}}", openehr: '$archetype' }
                split:
                  fhir: { create: resource{{(inSplit ? ", path: \"'meta'.profile\"" : "")}} }
            mappings: []
            """);

        var issue = result.SingleIssue();
        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.FhirPath, inSplit ? "/preprocessor/hierarchy/split/fhir/path" : "/preprocessor/hierarchy/with/fhir"));
    }

    [Fact]
    public void GivenANumericWhereArgument_WhenWriting_ThenTheWriterUsesTheParsedNumber()
    {
        var model = MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
            - name: referenceRange
              with: { fhir: '$resource.referenceRange.where(low.value=-12.50).text', value: sample }
            """);
        var result = Run(Load(model, Context("OBSERVATION.a", ["OBSERVATION.a"])), TestComposition(Observation()));

        var range = SingleResource(result)["referenceRange"]![0]!;
        ((decimal?)range["low"]!["value"]).ShouldBe(-12.50m);
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenQuotedAndUnsupportedReadSteps_WhenTheMappingIsReverseOnly_ThenForwardValidationDoesNotRun()
    {
        var result = ReadModel("""
              - name: reverse
                unidirectional: 'fhir->openehr'
                with: { fhir: "$resource.'meta'.security[0].code" }
                followedBy:
                  mappings:
                    - name: nested
                      with: { fhir: '$fhirRoot.resolve()' }
            """);
        result.Document.ShouldNotBeNull();
        result.Issues.ShouldBeEmpty();
    }
}
