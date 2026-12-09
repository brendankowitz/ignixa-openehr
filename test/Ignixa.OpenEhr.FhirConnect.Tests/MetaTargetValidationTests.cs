// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.FhirConnect.Tests.DocumentReading;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.EngineHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

public class MetaTargetValidationTests
{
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
