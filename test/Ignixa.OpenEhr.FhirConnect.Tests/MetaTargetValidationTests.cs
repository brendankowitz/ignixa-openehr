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
    [InlineData("$resource.m\u0435ta.security.code")] // Cyrillic e
    [InlineData("$fhirRoot.\uFF4D\uFF45\uFF54\uFF41.security.code")] // fullwidth meta
    [InlineData("$resource.entry.resource.meta\u0301.security.code")] // combining mark at the token boundary
    [InlineData("$resource.meta.s\u0435curity.code")]
    [InlineData("$resource.meta.security.cod\u00E9")]
    public void GivenANonAsciiMetadataIdentifier_WhenLoading_ThenTheWriterPathIsRejectedAtItsField(string target)
    {
        var issue = ReadModel($$"""
              - name: metadata
                with: { fhir: "{{target}}", value: R }
            """).SingleIssue();
        (issue.Code, issue.Severity, issue.Pointer, issue.File, issue.Line).ShouldBe(
            (FhirConnectIssueCodes.FhirPath, FhirConnectIssueSeverity.Fatal, "/mappings/0/with/fhir", DocumentReading.File, 11));
        issue.Column.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GivenAUnicodeMetadataSpellingInAManualPath_WhenLoading_ThenTheManualEntryIsPositioned()
    {
        var issue = ReadModel("""
              - name: parent
                with: { fhir: '$resource' }
                manual:
                  - name: fields
                    fhir: { path: 'métà.security.code', value: TEST }
            """).SingleIssue();
        issue.Pointer.ShouldBe("/mappings/0/manual/0/fhir/path");
        issue.Severity.ShouldBe(FhirConnectIssueSeverity.Fatal);
    }

    [Fact]
    public void GivenUnicodeDataAndAReverseOnlyRead_WhenValidatingForwardIdentifiers_ThenNeitherIsRejected()
    {
        var result = ReadModel("""
              - name: label
                with: { fhir: '$resource.meta.security.display', value: 'restreint à équipe' }
              - name: ordinary
                with: { fhir: "$resource.code.coding.where(display='l\\'équipe').code", value: R }
              - name: inbound
                unidirectional: 'fhir->openehr'
                with: { fhir: '$resource.métà.security[0].code' }
            """);
        result.Document.ShouldNotBeNull(string.Join("\n", result.Issues));
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenABundleEntryAndANoncanonicalLabel_WhenLoading_ThenNeitherPlacementCanReleaseAnUnlabelledEntry(bool insideReference)
    {
        const string Entry = """
            - name: entry
              with: { fhir: '$resource.entry.resource' }
              reference:
                resourceType: Observation
                mappings:
                  - name: content
                    with: { fhir: '$fhirRoot.code.text', value: sample }
            """;
        const string Label = """
            - name: label
              with: { fhir: "$resource.entry.resource.meta.where(security.code='R').extension.value.ofType(Meta).versionId", value: sample }
            """;
        var mappings = Entry + "\n" + (insideReference ? "      " + Label.Replace("\n", "\n      ", StringComparison.Ordinal) : Label);
        var load = FhirConnectRepository.Load([
            MapModel("OBSERVATION.a", ObservationArchetype, "Bundle", mappings), Context("OBSERVATION.a", ["OBSERVATION.a"])]);
        var issue = load.Issues.Single(i => i.Code == FhirConnectIssueCodes.FhirPath);
        issue.Severity.ShouldBe(FhirConnectIssueSeverity.Fatal);
        issue.Pointer.ShouldBe(insideReference ? "/mappings/0/reference/mappings/1/with/fhir" : "/mappings/1/with/fhir");
        load.Repository.TryGetRootContextByTemplateId("T", out _, out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenAMetaBindingWithAValueSource_WhenRunningItsCanonicalChild_ThenTheParentDoesNotConvertAWholeMeta()
    {
        var model = MapModel("OBSERVATION.a", ObservationArchetype, "Observation", """
            - name: bind
              with: { fhir: '$resource.meta', openehr: '$archetype/name' }
              followedBy:
                mappings:
                  - name: profile
                    with: { fhir: '$fhirRoot.profile', value: 'urn:test' }
            """);
        var result = Run(Load(model, Context("OBSERVATION.a", ["OBSERVATION.a"])), TestComposition(Observation()));

        SingleResource(result).ToJsonString().ShouldBe("""{"resourceType":"Observation","meta":{"profile":["urn:test"]}}""");
        result.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("$resource.entry.resource.meta.where(security.code='R').extension.value.ofType(Meta).versionId")]
    [InlineData("$resource.component.meta.security.code")]
    [InlineData("$resource.entry.resource.meta")]
    [InlineData("$resource.meta")]
    [InlineData("$resource.meta.security.code.id")]
    [InlineData("$resource.meta.security.extension")]
    [InlineData("$resource.meta.tag.valueString")]
    [InlineData("$resource.meta.as(Meta).security")]
    [InlineData("$resource.as(Observation).meta.security")]
    public void GivenANoncanonicalMetaTarget_WhenLoading_ThenItsTargetIsAFatalPositionedError(string target)
    {
        var result = ReadModel($$"""
              - name: metadata
                with: { fhir: "{{target}}", value: TEST }
            """);
        var issue = result.SingleIssue();
        (issue.Severity, issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath, "/mappings/0/with/fhir"));
        issue.Line.ShouldBeGreaterThan(0);
        issue.Column.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData("profile", true)]
    [InlineData("$fhirRoot.security.code", true)]
    [InlineData("security.code.id", false)]
    [InlineData("security[0].code", false)]
    [InlineData("where(security.code='TEST').profile", false)]
    [InlineData("extension.valueMeta", false)]
    [InlineData("$resource.status", false)]
    [InlineData("$fhirRoot", false)]
    public void GivenABareMetaWithAManualChild_WhenLoading_ThenTheComposedWriteMustBeCanonical(string path, bool accepted)
    {
        var result = ReadModel($$"""
              - name: metaURL
                with: { fhir: '$resource.meta' }
                manual:
                  - name: profileUrl
                    fhir:
                      - { path: "{{path}}", value: 'urn:test' }
            """);
        if (accepted)
        {
            result.Document.ShouldNotBeNull();
            result.Issues.ShouldBeEmpty();
        }
        else
        {
            result.SingleIssue().Pointer.ShouldBe("/mappings/0/manual/0/fhir/0/path");
        }
    }

    [Theory]
    [InlineData("security.code", true)]
    [InlineData("security.code.display", false)]
    [InlineData("as(Meta).security", false)]
    public void GivenAComposedEntryResourceMetaParent_WhenLoadingFollowedBy_ThenDepthAndPlainStepsAreChecked(string child, bool accepted)
    {
        var result = ReadModel($$"""
              - name: entry
                type: NONE
                with: { fhir: '$resource.entry' }
                followedBy:
                  mappings:
                    - name: metadata
                      with: { fhir: '$fhirRoot.resource.meta' }
                      followedBy:
                        mappings:
                          - name: field
                            with: { fhir: '{{child}}', value: TEST }
            """);
        if (accepted)
        {
            result.Document.ShouldNotBeNull();
            result.Issues.ShouldBeEmpty();
        }
        else
        {
            result.SingleIssue().Pointer.ShouldBe("/mappings/0/followedBy/mappings/0/followedBy/mappings/0/with/fhir");
        }
    }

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
            "  with: { fhir: '$resource.meta.tag' }\n  slotArchetype: CLUSTER.label";
        var child = MapModel("CLUSTER.label", ClusterArchetype, "Meta", "- name: read\n  with: { fhir: '$resource.security.code' }");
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
                  with: { fhir: '$resource.meta.tag' }
                  slotArchetype: CLUSTER.label
                """),
            MapModel("CLUSTER.label", ClusterArchetype, "Meta", """
                - name: field
                  with: { fhir: '$resource.security.code', value: TEST }
                """), Context("OBSERVATION.a", ["OBSERVATION.a", "CLUSTER.label"])]);
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code, issue.File).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirPath, "maps/CLUSTER.label.yml"));
        result.Repository.TryGetRootContextByTemplateId("T", out _, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("code.where(text='meta').first()")]
    [InlineData("$resource.extension.value.ofType(Meta).security.code.")]
    public void GivenMalformedSyntaxOutsideResourceMetadata_WhenReadingTheModel_ThenItIsAlsoALoadError(string path)
    {
        var issue = ReadModel($$"""
              - name: ordinary
                with: { fhir: "{{path}}" }
            """).SingleIssue();
        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.FhirPath, "/mappings/0/with/fhir"));
    }
}
