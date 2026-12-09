// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.Tests.DocumentReading;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

public class MetaTargetValidationTests
{
    private const string ForwardStatus = "- name: status\n  with: { fhir: '$resource.status', value: final }\n";

    [Theory]
    [InlineData("mapping")]
    [InlineData("subtree")]
    [InlineData("manual")]
    public void GivenAReverseOnlyPath_WhenLoadingAndMappingToFhir_ThenItDoesNotInvalidateTheForwardMapping(string placement)
    {
        var reverse = placement switch
        {
            "mapping" => """
                - name: read
                  unidirectional: 'fhir->openehr'
                  with: { fhir: '$resource.meta.security[0].code' }
                """,
            "subtree" => """
                - name: read
                  unidirectional: 'fhir->openehr'
                  with: { fhir: '$resource.meta' }
                  followedBy:
                    mappings:
                      - name: readCode
                        with: { fhir: 'security[0].code' }
                """,
            _ => """
                - name: mixed
                  with: { fhir: '$resource.meta' }
                  manual:
                    - name: read
                      unidirectional: 'fhir->openehr'
                      fhir: { path: 'security[0].code', value: TEST }
                """,
        };
        var repository = Load(MapModel("OBSERVATION.a", ObservationArchetype, "Observation", ForwardStatus + reverse),
            Context("OBSERVATION.a", ["OBSERVATION.a"]));

        var result = Run(repository, TestComposition(Observation()));
        SingleResource(result).ToJsonString().ShouldBe("""{"resourceType":"Observation","status":"final"}""");
        result.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAReverseOnlyModel_WhenReadingIt_ThenFhirReadPathsNeedNotParseAsWrites()
    {
        var result = Read(ModelHeaderWithSpec("  unidirectional: 'fhir->openehr'") + "\nmappings:\n" + """
              - name: read
                with: { fhir: '$resource.meta.security[0].code' }
            """);
        result.Document.ShouldNotBeNull(string.Join("\n", result.Issues));
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenAReverseOnlySlotOrSlottedModel_WhenResolvingTheContext_ThenRelativeReadsAreNotValidatedAsMetaWrites(bool reverseSlot)
    {
        var slot = "- name: slot\n" + (reverseSlot ? "  unidirectional: 'fhir->openehr'\n" : "") +
            "  with: { fhir: '$resource.meta' }\n  slotArchetype: CLUSTER.label";
        var child = MapModel("CLUSTER.label", ClusterArchetype, "Meta", "- name: read\n  with: { fhir: '$resource.security[0].code' }");
        if (!reverseSlot)
        {
            child = new FhirConnectSource(child.Path, child.Content.Replace("spec:\n", "spec:\n  unidirectional: 'fhir->openehr'\n", StringComparison.Ordinal));
        }

        var repository = Load(MapModel("OBSERVATION.a", ObservationArchetype, "Observation", ForwardStatus + slot), child,
            Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.label"]));
        var result = Run(repository, TestComposition(Observation()));
        SingleResource(result).ToJsonString().ShouldBe("""{"resourceType":"Observation","status":"final"}""");
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("$resource.meta.where(security.code='TEST').extension.value.ofType(Meta).versionId.")]
    [InlineData("$resource.meta[0]")]
    [InlineData("$fhirRoot.meta.first()")]
    [InlineData("meta.security.code.")]
    [InlineData("$resource .meta.security.code")]
    public void GivenMalformedResourceMetadata_WhenReadingTheModel_ThenTheTargetFieldIsRejected(string target)
    {
        var result = ReadModel($$"""
              - name: metadata
                with:
                  fhir: "{{target}}"
            """);

        var issue = result.SingleIssue();
        (issue.Code, issue.Pointer, issue.File, issue.Line).ShouldBe((FhirConnectIssueCodes.FhirPath, "/mappings/0/with/fhir", DocumentReading.File, 12));
        issue.Column.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GivenAManualPathRelativeToMeta_WhenReadingTheModel_ThenTheErrorNamesTheEntryPath()
    {
        var issue = ReadModel("""
              - name: parent
                with: { fhir: '$resource.meta' }
                manual:
                  - name: entry
                    fhir: { path: 'security.code.', value: TEST }
            """).SingleIssue();
        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.FhirPath, "/mappings/0/manual/0/fhir/path"));
    }

    [Fact]
    public void GivenAMalformedRelativePathUnderASlot_WhenTheSlotBindsMeta_ThenTheEffectiveContextIsRejected()
    {
        var result = FhirConnectRepository.Load([
            MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
                - name: slot
                  with: { fhir: '$resource.meta' }
                  slotArchetype: CLUSTER.label
                """),
            MapModel("CLUSTER.label", ClusterArchetype, "Meta", """
                - name: field
                  with: { fhir: '$resource.security.code.', value: TEST }
                """), Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.label"])]);
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code, issue.File).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath, "maps/CLUSTER.label.yml"));
        result.Repository.TryGetRootContextByTemplateId("T", out _, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("code.where(text='meta').first()")]
    [InlineData("$resource.extension.value.ofType(Meta).security.code.")]
    public void GivenMalformedSyntaxOutsideResourceMetadata_WhenReadingTheModel_ThenItIsNotANewLoadError(string path)
    {
        ReadModel($$"""
              - name: ordinary
                with: { fhir: "{{path}}" }
            """).Issues.ShouldBeEmpty();
    }
}
